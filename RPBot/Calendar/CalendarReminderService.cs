using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Discord.WebSocket;

namespace RPBot.Calendar
{
    /// <summary>
    /// Фоновые напоминания календаря: свип каждые 10 минут, две ветки.
    /// 1) Персональные — подписчикам (LeadDay = за 24 ч, LeadHour = за 1 ч), ровно то,
    ///    что выбрал подписчик; Discord → DM, ТГ → в личный чат. Маркеры per-наступление:
    ///    CalendarSubscription.SentKeyDay/SentKeyHour (ключ yyyy-MM-dd).
    /// 2) Публичный пост — в сам день в установленное время наступления («Сегодня — …»)
    ///    в Discord-канал анонсов (CalendarGuildData.ChannelId) и, если настроено зеркало,
    ///    в ТГ-канал. Маркер CalendarEvent.SentPublicKey per-наступление. Подписка не нужна.
    /// Зеркальные записи (Source=Mirror, из /event и ТГ-визарда) календарными
    /// напоминаниями не обслуживаются — у Discord-событий своя логика.
    /// </summary>
    public sealed class CalendarReminderService
    {
        private static readonly TimeSpan SweepPeriod = TimeSpan.FromMinutes(10);

        private readonly Func<DiscordSocketClient?> _clientProvider;
        private readonly CalendarStore _store;
        private readonly Func<TelegramNotifier?> _telegramNotifierProvider;
        private readonly Func<ulong, ServerConfig?>? _serverConfigResolver;

        public CalendarReminderService(
            Func<DiscordSocketClient?> clientProvider,
            CalendarStore store,
            Func<TelegramNotifier?> telegramNotifierProvider)
            : this(clientProvider, store, telegramNotifierProvider, null)
        {
        }

        public CalendarReminderService(
            Func<DiscordSocketClient?> clientProvider,
            CalendarStore store,
            Func<TelegramNotifier?> telegramNotifierProvider,
            Func<ulong, ServerConfig?>? serverConfigResolver)
        {
            _clientProvider = clientProvider ?? throw new ArgumentNullException(nameof(clientProvider));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _telegramNotifierProvider = telegramNotifierProvider ?? throw new ArgumentNullException(nameof(telegramNotifierProvider));
            _serverConfigResolver = serverConfigResolver;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            // Даём боту время подключиться к шлюзу (DM/TG уходят после Ready).
            try { await Task.Delay(TimeSpan.FromSeconds(45), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await SweepAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    BotLogger.Error(LogCategory.System, $"[CalendarReminder] sweep failed: {ex.GetType().Name}: {ex.Message}");
                }

                try { await Task.Delay(SweepPeriod, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        private async Task SweepAsync(CancellationToken ct)
        {
            var nowLocal = CalendarTime.NowLocal();

            foreach (var (guildId, data) in _store.SnapshotGuilds())
            {
                if (ct.IsCancellationRequested) return;

                var changed = false;

                // Прошедшие одноразовые события: чистка (ежегодные не трогаем никогда).
                for (var i = data.Events.Count - 1; i >= 0; i--)
                {
                    var ev = data.Events[i];
                    if (ev.IsExpired(nowLocal))
                    {
                        data.Events.RemoveAt(i);
                        changed = true;
                        BotLogger.Info(LogCategory.System, $"[CalendarReminder] pruned expired guild={guildId} id={ev.Id} «{ev.Title}»");
                    }
                }

                // Просроченные заявки: чистка по ApplicationTtl.
                for (var i = data.Applications.Count - 1; i >= 0; i--)
                {
                    if (data.Applications[i].CreatedAtUtc < DateTime.UtcNow - CalendarConst.ApplicationTtl)
                    {
                        var app = data.Applications[i];
                        data.Applications.RemoveAt(i);
                        changed = true;
                        BotLogger.Info(LogCategory.System, $"[CalendarReminder] pruned stale application guild={guildId} id={app.Id} «{app.Title}»");
                    }
                }

                foreach (var e in data.Events)
                {
                    // Зеркало Discord-событий: календарные напоминания не обслуживаются.
                    if (e.IsMirror) continue;

                    var occ = e.NextOccurrence(nowLocal);
                    if (occ == null) continue;

                    var timeToOcc = occ.LocalAt - nowLocal;

                    // --- Ветка 1: персональные напоминания подписчикам ---
                    foreach (var sub in e.Subscriptions.ToList())
                    {
                        if (!sub.HasAnyLead || !sub.HasDelivery) continue;

                        // «За день»: окно ReminderLeadDay..ReminderLeadHour, маркер per-наступление.
                        if (sub.LeadDay
                            && timeToOcc <= CalendarConst.ReminderLeadDay
                            && timeToOcc > CalendarConst.ReminderLeadHour
                            && !string.Equals(sub.SentKeyDay, occ.Key, StringComparison.Ordinal))
                        {
                            try
                            {
                                await SendPersonalAsync(guildId, data, e, occ, sub, CalendarConst.ReminderLeadDay).ConfigureAwait(false);
                                sub.SentKeyDay = occ.Key;
                                changed = true;
                                BotLogger.Info(LogCategory.System,
                                    $"[CalendarReminder] personal day guild={guildId} id={e.Id} «{e.Title}» occ={occ.Key} sub={sub.DiscordId}/{sub.TgChatId}");
                            }
                            catch (Exception ex)
                            {
                                BotLogger.Warn(LogCategory.System,
                                    $"[CalendarReminder] personal day send failed guild={guildId} id={e.Id}: {ex.GetType().Name}: {ex.Message}");
                            }
                        }

                        // «За час»: окно ReminderLeadHour..0 (с грейсом на догон при простое бота).
                        if (sub.LeadHour
                            && timeToOcc <= CalendarConst.ReminderLeadHour
                            && timeToOcc > TimeSpan.Zero - TimeSpan.FromMinutes(CalendarConst.OccurrenceGraceMinutes)
                            && !string.Equals(sub.SentKeyHour, occ.Key, StringComparison.Ordinal))
                        {
                            try
                            {
                                await SendPersonalAsync(guildId, data, e, occ, sub, CalendarConst.ReminderLeadHour).ConfigureAwait(false);
                                sub.SentKeyHour = occ.Key;
                                changed = true;
                                BotLogger.Info(LogCategory.System,
                                    $"[CalendarReminder] personal hour guild={guildId} id={e.Id} «{e.Title}» occ={occ.Key} sub={sub.DiscordId}/{sub.TgChatId}");
                            }
                            catch (Exception ex)
                            {
                                BotLogger.Warn(LogCategory.System,
                                    $"[CalendarReminder] personal hour send failed guild={guildId} id={e.Id}: {ex.GetType().Name}: {ex.Message}");
                            }
                        }
                    }

                    // --- Ветка 2: публичный пост «сегодня — событие» в момент наступления ---
                    var isOccurring = timeToOcc <= TimeSpan.Zero
                        && timeToOcc > TimeSpan.Zero - TimeSpan.FromMinutes(CalendarConst.OccurrenceGraceMinutes);
                    if (isOccurring
                        && !string.Equals(e.SentPublicKey, occ.Key, StringComparison.Ordinal))
                    {
                        try
                        {
                            await SendPublicPostAsync(guildId, data, e, occ).ConfigureAwait(false);
                            e.SentPublicKey = occ.Key;
                            changed = true;
                            BotLogger.Info(LogCategory.System,
                                $"[CalendarReminder] public post guild={guildId} id={e.Id} «{e.Title}» occ={occ.Key}");
                        }
                        catch (Exception ex)
                        {
                            BotLogger.Warn(LogCategory.System,
                                $"[CalendarReminder] public post failed guild={guildId} id={e.Id}: {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }

                if (changed) _store.Update();
            }
        }

        /// <summary>Персональное напоминание: Discord → DM, ТГ → личный чат (там, где адрес задан).</summary>
        private async Task SendPersonalAsync(
            ulong guildId, CalendarGuildData data, CalendarEvent e, CalendarOccurrence occ,
            CalendarSubscription sub, TimeSpan lead)
        {
            var client = _clientProvider();
            var prefix = lead >= CalendarConst.ReminderLeadDay ? "⏰ Через день" : "⏰ Через час";

            // Discord-адрес.
            if (sub.DiscordId != 0)
            {
                var embed = CalendarViews.EventCard(data, e, occ, sub.DiscordId,
                    prependText: $"{prefix} начинается «{e.Title}».");
                await DmSendAsync(client, sub.DiscordId, embed).ConfigureAwait(false);
            }

            // ТГ-адрес: нужен токен гильдии — берём из настроек сервера.
            if (sub.TgChatId != 0)
            {
                var notifier = _telegramNotifierProvider();
                var token = _serverConfigResolver?.Invoke(guildId)?.TelegramBotToken;
                if (notifier == null || string.IsNullOrWhiteSpace(token))
                {
                    BotLogger.Warn(LogCategory.System, $"[CalendarReminder] ТГ-подписчик {sub.TgChatId} пропущен: notifier/token не готовы guild={guildId}");
                    return;
                }
                var text = CalendarViews.TelegramPersonalText(e, occ, prefix);
                var ok = await notifier.SendChatTextAsync(token, sub.TgChatId, text).ConfigureAwait(false);
                if (!ok)
                    BotLogger.Warn(LogCategory.System, $"[CalendarReminder] ТГ-личка не доставлена: chat={sub.TgChatId} guild={guildId}");
            }
        }

        /// <summary>Пост «сегодня — событие» в канал(а) анонсов: Discord (ChannelId) + ТГ (если настроен).</summary>
        private async Task SendPublicPostAsync(ulong guildId, CalendarGuildData data, CalendarEvent e, CalendarOccurrence occ)
        {
            var client = _clientProvider();
            var guildName = client?.GetGuild(guildId)?.Name ?? guildId.ToString();

            // Discord-канал анонсов.
            if (data.ChannelId != 0
                && client?.GetGuild(guildId)?.GetTextChannel(data.ChannelId) is { } ch)
            {
                var embed = CalendarViews.EventCard(data, e, occ, viewerId: 0, prependText: $"📅 Сегодня — «{e.Title}»!");
                await ch.SendMessageAsync(embed: embed, allowedMentions: Discord.AllowedMentions.None).ConfigureAwait(false);
            }

            // ТГ-канал — если зеркало настроено на гильдии (ChannelId ТГ-нотификатора — это mirror-канал).
            var notifier = _telegramNotifierProvider();
            if (notifier != null)
            {
                var cfg = _serverConfigResolver?.Invoke(guildId);
                if (cfg is { TelegramMirrorEnabled: true, TelegramMirrorChannelID: var tgCh } && tgCh != 0)
                {
                    var text = CalendarViews.TelegramReminderText(e, occ, guildName);
                    if (!string.IsNullOrWhiteSpace(e.ImageUrl))
                    {
                        var ok = await notifier.SendPhotoAsync(guildId, e.ImageUrl, text).ConfigureAwait(false);
                        if (!ok)
                        {
                            // Фото может упасть (ссылка недоступна с сервера TG) — досылаем текстом.
                            await notifier.SendMessageAsync(guildId, text).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        await notifier.SendMessageAsync(guildId, text).ConfigureAwait(false);
                    }
                }
            }
        }

        private static async Task DmSendAsync(DiscordSocketClient? client, ulong userId, Discord.Embed embed)
        {
            if (client == null)
            {
                BotLogger.Warn(LogCategory.System, "[CalendarReminder] DiscordSocketClient недоступен — DM пропущен.");
                return;
            }
            try
            {
                var user = client.GetUser(userId)
                           ?? client.Guilds.Select(g => g.GetUser(userId)).FirstOrDefault(u => u != null);
                if (user == null)
                {
                    BotLogger.Warn(LogCategory.System, $"[CalendarReminder] user {userId} недоступен для DM (не в кэше и нет общих гильдий)");
                    return;
                }
                var dm = await user.CreateDMChannelAsync().ConfigureAwait(false);
                await dm.SendMessageAsync(embed: embed, allowedMentions: Discord.AllowedMentions.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Частные случаи: пользователь закрыл ЛС от бота (50007) и пр. — не роняем свип.
                BotLogger.Warn(LogCategory.System, $"[CalendarReminder] DM to {userId} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
