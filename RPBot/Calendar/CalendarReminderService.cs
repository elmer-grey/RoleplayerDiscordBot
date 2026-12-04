using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Discord.WebSocket;

namespace RPBot.Calendar
{
    /// <summary>
    /// Фоновые напоминания календаря: раз в 10 минут свипает события и за день до
    /// наступления рассылает уведомления — автор личных событий и подписчикам в личку
    /// (DM), плюс копия в TG-канал для публичных событий (если TG настроен на гильдии).
    /// Дубилирование исключается маркером LastReminderKey (локальная дата наступления).
    /// </summary>
    public sealed class CalendarReminderService
    {
        private static readonly TimeSpan SweepPeriod = TimeSpan.FromMinutes(10);

        private readonly Func<DiscordSocketClient?> _clientProvider;
        private readonly CalendarStore _store;
        private readonly Func<TelegramNotifier?> _telegramNotifierProvider;

        public CalendarReminderService(
            Func<DiscordSocketClient?> clientProvider,
            CalendarStore store,
            Func<TelegramNotifier?> telegramNotifierProvider)
        {
            _clientProvider = clientProvider ?? throw new ArgumentNullException(nameof(clientProvider));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _telegramNotifierProvider = telegramNotifierProvider ?? throw new ArgumentNullException(nameof(telegramNotifierProvider));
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
            var snapshot = _store.SnapshotEvents();
            var changed = false;

            foreach (var (guildId, e) in snapshot)
            {
                if (ct.IsCancellationRequested) return;

                var occ = e.NextOccurrence(nowLocal);
                if (occ == null) continue;

                var timeToOccurrence = occ.LocalAt - nowLocal;
                if (timeToOccurrence > CalendarConst.ReminderLead) continue;
                if (string.Equals(e.LastReminderKey, occ.Key, StringComparison.Ordinal)) continue;

                try
                {
                    await SendReminderAsync(guildId, e, occ).ConfigureAwait(false);
                    e.LastReminderKey = occ.Key;
                    changed = true;
                    BotLogger.Info(LogCategory.System, $"[CalendarReminder] sent guild={guildId} id={e.Id} «{e.Title}» occ={occ.LocalAt:yyyy-MM-dd HH:mm} local");
                }
                catch (Exception ex)
                {
                    BotLogger.Warn(LogCategory.System, $"[CalendarReminder] send failed guild={guildId} id={e.Id}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            if (changed) _store.Update();
        }

        private async Task SendReminderAsync(ulong guildId, CalendarEvent e, CalendarOccurrence occ)
        {
            var client = _clientProvider();
            var data = _store.TryGet(guildId);
            var guildName = client?.GetGuild(guildId)?.Name ?? guildId.ToString();

            if (e.IsPrivate)
            {
                // Личное событие: напоминание только автору.
                if (e.CreatedBy == 0) return;
                var embed = CalendarViews.EventCard(data!, e, occ, e.CreatedBy,
                    prependText: "⏰ Через день начинается ваше личное событие.");
                await DmSendAsync(client, e.CreatedBy, embed).ConfigureAwait(false);
                return;
            }

            // Публичное: DM всем подписчикам + копия в TG-канал (если настроен).
            var leadText = "⏰ Через день:";
            foreach (var userId in e.Subscribers.ToList())
            {
                var embed = CalendarViews.EventCard(data!, e, occ, userId, prependText: leadText);
                await DmSendAsync(client, userId, embed).ConfigureAwait(false);
            }

            // Копия в TG-канал — независимо от числа подписчиков (канал = общий анонс).
            var notifier = _telegramNotifierProvider();
            if (notifier != null && data?.ChannelId != 0)
            {
                var tgText = CalendarViews.TelegramReminderText(e, occ, guildName);
                if (!string.IsNullOrWhiteSpace(e.ImageUrl))
                {
                    var ok = await notifier.SendPhotoAsync(guildId, e.ImageUrl, tgText).ConfigureAwait(false);
                    if (!ok)
                    {
                        // Фото может упасть (ссылка недоступна с сервера TG) — досылаем текстом.
                        await notifier.SendMessageAsync(guildId, tgText).ConfigureAwait(false);
                    }
                }
                else
                {
                    await notifier.SendMessageAsync(guildId, tgText).ConfigureAwait(false);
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
