using Discord;
using Discord.WebSocket;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RPBot
{
    /// <summary>
    /// Визард создания Discord-событий из Telegram-лички (partial Program).
    /// <para>
    /// Мастер из whitelist'а <c>tg_event_wizard_users</c> пишет боту в личку ТГ «паспорт» события:
    /// фото (обложка; можно пропустить) + текст:
    /// <code>
    /// Название: ...
    /// Описание: ... (многострочное, до следующего поля)
    /// Мастер: &lt;discord_id&gt; | @&lt;tg_username&gt;
    /// Дата: 14.12.2025 | 2025-12-14
    /// Время: 18:00
    /// Место: ... (необязательно; пусто — событие без места)
    /// </code>
    /// Бот создаёт GuildScheduledEvent (External, приватное для членов сервера) в Discord;
    /// анонс/напоминания уходят штатно, а автор события подменяется на мастера:
    /// EvCreatorOverrideId в EventAnnouncementStore, поле «👤 Мастер» в анонсе перерисовывается.
    /// Авторство в ТГ определяется по username-паре «discord_id:@tg_username» из whitelist'а.
    /// </para>
    /// </summary>
    public partial class Program
    {
        // ======================= Типы визарда =======================

        /// <summary>Черновик события визарда: накапливается между сообщениями мастера в ТГ.</summary>
        private sealed class TgEventDraft
        {
            public ulong GuildId { get; set; }
            public string? PhotoFileId { get; set; }
            public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        }

        /// <summary>Результат разбора паспорта из текста сообщения.</summary>
        private sealed class TgEventPassport
        {
            public string Name = "";
            public string Description = "";
            public string Master = "";
            public string Date = "";
            public string Time = "";
            public string Place = "";
        }

        /// <summary>Результат разрешения мастера из паспорт-спецификации.</summary>
        private sealed class TgWizardMasterResult
        {
            public ulong MasterId;
            public string DisplayName = "";
            public string? Error;
        }

        /// <summary>Результат валидации даты/времени паспорта.</summary>
        private sealed class TgWizardTimingResult
        {
            public DateTime StartLocal;
            public string Formatted = "";
            public string? Error;
        }

        // ======================== Хранение черновиков ========================

        private readonly object _tgEventWizardLock = new();
        /// <summary>Черновики по ключу tg chatId (только из поллер-потока + лок).</summary>
        private readonly Dictionary<long, TgEventDraft> _tgEventWizardDrafts = new();

        private const int TgEventDraftTtlHours = 24;
        private const int TgEventNameMaxLen = 100;
        private const int TgEventDescMaxLen = 1000;
        private const int TgEventPlaceMaxLen = 100;
        private const int TgEventMaxHorizonDays = 365;

        private const string TgWizardPassportTemplate =
            "Название: ...\n" +
            "Описание: ... (необязательно)\n" +
            "Мастер: <discord_id> или @<tg_username>\n" +
            "Дата: 14.12.2025 (или 2025-12-14)\n" +
            "Время: 18:00\n" +
            "Место: ... (необязательно)";

        // ======================== Входная точка: личка ТГ → визард ========================

        /// <summary>
        /// Обработчик личных ТГ-сообщений (поллер зеркала пробрасывает сюда).
        /// Фото → в черновик (обложка). Текст с паспортом → создание события.
        /// Не-whitelist'енный автор → тихо игнор.
        /// </summary>
        private async Task HandleTgEventWizardPrivateMessageAsync(TelegramMirrorService.TgPrivateMessage pm)
        {
            var (guildId, cfg) = ResolveTgEventWizardGuild(pm);
            if (cfg == null)
            {
                BotLogger.Info(LogCategory.System,
                    $"[tg_wizard] автор chat={pm.ChatId} user={pm.AuthorId} (@{pm.AuthorUsername ?? "-"}) не в whitelist'е визарда — игнор");
                return;
            }

            var svc = _telegramMirrorService;
            if (svc == null)
            {
                BotLogger.Error(LogCategory.System, "[tg_wizard] mirror-сервис недоступен — сообщение пропущено");
                return;
            }

            PruneTgEventDrafts();

            // Фото (с caption или без) → в черновик как обложка.
            var hasPhoto = false;
            if (!string.IsNullOrWhiteSpace(pm.PhotoFileId))
            {
                lock (_tgEventWizardLock)
                {
                    _tgEventWizardDrafts.TryGetValue(pm.ChatId, out var d);
                    d ??= new TgEventDraft();
                    d.GuildId = guildId;
                    d.PhotoFileId = pm.PhotoFileId;
                    d.CreatedAtUtc = DateTime.UtcNow;
                    _tgEventWizardDrafts[pm.ChatId] = d;
                }
                hasPhoto = true;
            }

            var text = (pm.Text ?? "").Trim();
            if (text.Length == 0)
            {
                if (hasPhoto)
                {
                    await SendTgWizardTextAsync(svc, pm,
                        "📷 Обложка сохранена. Теперь пришли паспорт события одним сообщением:\n\n"
                        + TgWizardPassportTemplate);
                }
                return;
            }

            // Паспорт из текста (caption с фото тоже попадает сюда — обложка уже в черновике).
            var p = ParseTgEventPassport(text);
            if (p == null)
            {
                await SendTgWizardTextAsync(svc, pm,
                    "Не удалось распознать паспорт события — он должен начинаться со строки «Название:».\n\nШаблон:\n"
                    + TgWizardPassportTemplate);
                return;
            }

            var missing = new List<string>();
            if (p.Name.Length == 0) missing.Add("Название");
            if (p.Master.Length == 0) missing.Add("Мастер");
            if (p.Date.Length == 0) missing.Add("Дата");
            if (p.Time.Length == 0) missing.Add("Время");
            if (missing.Count > 0)
            {
                await SendTgWizardTextAsync(svc, pm,
                    "Не хватает обязательных полей: " + string.Join(", ", missing) + ".\n\nШаблон:\n"
                    + TgWizardPassportTemplate);
                return;
            }

            var timing = ValidateTgWizardTiming(p.Date, p.Time);
            if (timing.Error != null)
            {
                await SendTgWizardTextAsync(svc, pm, "❌ " + timing.Error);
                return;
            }

            var guild = _client!.GetGuild(guildId);
            if (guild == null)
            {
                await SendTgWizardTextAsync(svc, pm, "❌ Сервер Discord недоступен для бота — попробуйте позже.");
                return;
            }

            var master = ResolveTgWizardMaster(guild, cfg, p.Master);
            if (master.Error != null)
            {
                await SendTgWizardTextAsync(svc, pm, "❌ " + master.Error);
                return;
            }

            // Обложка из черновика (или из caption этого же сообщения).
            string? photoFileId;
            lock (_tgEventWizardLock)
            {
                photoFileId = _tgEventWizardDrafts.TryGetValue(pm.ChatId, out var d) ? d.PhotoFileId : null;
            }

            var name = CutTgWizardText(p.Name, TgEventNameMaxLen);
            var desc = CutTgWizardText(p.Description, TgEventDescMaxLen);
            var place = CutTgWizardText(p.Place, TgEventPlaceMaxLen);

            IGuildScheduledEvent ev;
            try
            {
                var startUtc = new DateTimeOffset(
                    DateTime.SpecifyKind(timing.StartLocal, DateTimeKind.Unspecified),
                    RPBot.Calendar.CalendarConst.ZoneOffset);

                var coverStream = photoFileId == null
                    ? null
                    : await svc.DownloadPhotoToStreamAsync(pm.Token, photoFileId);
                if (photoFileId != null && coverStream == null)
                {
                    BotLogger.Warn(LogCategory.System,
                        $"[tg_wizard] обложка не скачалась file_id={photoFileId} — событие создаётся без обложки");
                }

                if (coverStream != null)
                {
                    using (coverStream)
                    {
                        ev = await guild.CreateEventAsync(
                            name, startUtc, GuildScheduledEventType.External, GuildScheduledEventPrivacyLevel.Private,
                            string.IsNullOrEmpty(desc) ? null : desc,
                            endTime: null, channelId: null, location: string.IsNullOrEmpty(place) ? null : place,
                            coverImage: new Image(coverStream));
                    }
                }
                else
                {
                    ev = await guild.CreateEventAsync(
                        name, startUtc, GuildScheduledEventType.External, GuildScheduledEventPrivacyLevel.Private,
                        string.IsNullOrEmpty(desc) ? null : desc,
                        endTime: null, channelId: null, location: string.IsNullOrEmpty(place) ? null : place);
                }
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[tg_wizard] создание события не удалось guild={guildId}: {ex.GetType().Name}: {ex.Message}");
                await SendTgWizardTextAsync(svc, pm, "❌ Discord не принял событие: " + ex.Message);
                return;
            }

            // Событие создано — черновик больше не нужен.
            lock (_tgEventWizardLock) _tgEventWizardDrafts.Remove(pm.ChatId);

            // Подмена автора в store-анонсов + перерисовка поля «Мастер» после отправки анонса.
            _ = Task.Run(() => TryApplyTgWizardOverrideAsync(guildId, ev.Id, master.MasterId));

            var link = $"https://discord.com/events/{guildId}/{ev.Id}";
            await SendTgWizardTextAsync(svc, pm,
                $"✅ Событие создано: «{name}»\n📅 {timing.Formatted}\n👤 Мастер: {master.DisplayName}\n🔗 {link}");
            BotLogger.Info(LogCategory.System,
                $"[tg_wizard] событие создано guild={guildId} event={ev.Id} master={master.MasterId} from chat={pm.ChatId}");
        }

        // ======================== Whitelist-резолв ========================

        /// <summary>
        /// Гильдия + конфиг, где автор pm попадает в whitelist визарда по username-паре
        /// «discord_id:@tg_username» (у ТГ-аккаунта должен быть username). Без совпадения — null.
        /// </summary>
        private (ulong GuildId, ServerConfig? Cfg) ResolveTgEventWizardGuild(TelegramMirrorService.TgPrivateMessage pm)
        {
            var authorName = (pm.AuthorUsername ?? "").Trim().TrimStart('@');
            if (authorName.Length == 0) return (0, null);

            var snapshot = _serverConfigs;
            foreach (var kvp in snapshot)
            {
                var cfg = kvp.Value;
                var entries = cfg.TelegramEventWizardUserIds;
                if (entries == null || entries.Count == 0) continue;

                foreach (var raw in entries)
                {
                    var e = (raw ?? "").Trim();
                    var sep = e.IndexOf(':');
                    if (sep <= 0) continue; // только пары дают авторство; одиночный id — цель для «Мастер»
                    var handlePart = e[(sep + 1)..].Trim().TrimStart('@');
                    if (handlePart.Length == 0) continue;
                    if (!string.Equals(authorName, handlePart, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!ulong.TryParse(e[..sep], out var discordId) || discordId == 0) continue;
                    return (kvp.Key, cfg);
                }
            }
            return (0, null);
        }

        // ======================== Разбор паспорта ========================

        /// <summary>Парс паспорта: поля-префиксы «Название:» и т.д.; продолжения строк приклеиваются к последнему полю.</summary>
        private static TgEventPassport? ParseTgEventPassport(string text)
        {
            var name = new StringBuilder();
            var desc = new StringBuilder();
            var master = new StringBuilder();
            var date = new StringBuilder();
            var time = new StringBuilder();
            var place = new StringBuilder();

            StringBuilder? current = null;
            foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    current?.Append('\n');
                    continue;
                }

                var m = Regex.Match(line, @"^(название|описание|мастер|дата|время|место)\s*[:：]\s*(.*)$",
                    RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    current = m.Groups[1].Value.ToLowerInvariant() switch
                    {
                        "название" => name,
                        "описание" => desc,
                        "мастер" => master,
                        "дата" => date,
                        "время" => time,
                        _ => place,
                    };
                    AppendTgWizardLine(current, m.Groups[2].Value.Trim());
                }
                else if (current != null)
                {
                    AppendTgWizardLine(current, line);
                }
                // строки до первого поля игнорируем
            }

            var passport = new TgEventPassport
            {
                Name = name.ToString().Trim(),
                Description = desc.ToString().Trim(),
                Master = master.ToString().Trim(),
                Date = date.ToString().Trim(),
                Time = time.ToString().Trim(),
                Place = place.ToString().Trim(),
            };
            if (passport.Name.Length == 0 && passport.Date.Length == 0 && passport.Time.Length == 0
                && passport.Master.Length == 0)
                return null;
            return passport;
        }

        private static void AppendTgWizardLine(StringBuilder sb, string line)
        {
            var trimmedSb = sb.ToString().TrimEnd('\n');
            sb.Clear();
            sb.Append(trimmedSb);
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }

        private static string CutTgWizardText(string value, int maxLen)
            => value.Length <= maxLen ? value : value[..maxLen];

        // ======================== Валидация даты/времени ========================

        /** Валидирует дату (ДД.ММ.ГГГГ или ГГГГ-ММ-ДД) и время (ЧЧ:ММ) в поясе UTC+3;
         *  начало обязано быть в будущем и не дальше года. */
        private static TgWizardTimingResult ValidateTgWizardTiming(string dateSpec, string timeSpec)
        {
            var r = new TgWizardTimingResult();

            int year, month, day;
            var dmy = Regex.Match(dateSpec, @"^(\d{1,2})\.(\d{1,2})\.(\d{4})$");
            var iso = Regex.Match(dateSpec, @"^(\d{4})-(\d{1,2})-(\d{1,2})$");
            if (dmy.Success)
            {
                day = int.Parse(dmy.Groups[1].Value, CultureInfo.InvariantCulture);
                month = int.Parse(dmy.Groups[2].Value, CultureInfo.InvariantCulture);
                year = int.Parse(dmy.Groups[3].Value, CultureInfo.InvariantCulture);
            }
            else if (iso.Success)
            {
                year = int.Parse(iso.Groups[1].Value, CultureInfo.InvariantCulture);
                month = int.Parse(iso.Groups[2].Value, CultureInfo.InvariantCulture);
                day = int.Parse(iso.Groups[3].Value, CultureInfo.InvariantCulture);
            }
            else
            {
                r.Error = "Дата должна быть в формате ДД.ММ.ГГГГ или ГГГГ-ММ-ДД (например, 14.12.2025).";
                return r;
            }

            if (!RPBot.Calendar.CalendarTime.IsValidDate(year, month, day))
            {
                r.Error = $"Такой даты не существует: {dateSpec}.";
                return r;
            }

            var tm = RPBot.Calendar.CalendarTime.ParseTime(timeSpec);
            if (tm == null)
            {
                r.Error = "Время должно быть в формате ЧЧ:ММ (например, 18:00).";
                return r;
            }

            var start = RPBot.Calendar.CalendarTime.ComposeLocal(year, month, day, tm.Value.hour, tm.Value.minute);
            if (start == null)
            {
                r.Error = "Не удалось собрать дату и время события.";
                return r;
            }

            var now = RPBot.Calendar.CalendarTime.NowLocal();
            if (start.Value <= now)
            {
                r.Error = "Время события уже прошло — укажите будущее время (пояс UTC+3).";
                return r;
            }
            if (start.Value > now.AddDays(TgEventMaxHorizonDays))
            {
                r.Error = $"Событие можно назначить не дальше чем на {TgEventMaxHorizonDays} дней вперёд.";
                return r;
            }

            r.StartLocal = start.Value;
            r.Formatted = RPBot.Calendar.CalendarTime.FormatWithZone(start.Value, yearly: false);
            return r;
        }

        // ======================== Резолв мастера ========================

        /// <summary>Мастер-спека: числовой discord_id (должен быть в whitelist'е) или @tg_username (пара whitelist'а);
        /// пользователь обязан существовать на сервере и быть мастером (роль MasterRole или запись в мастер-карте).</summary>
        private TgWizardMasterResult ResolveTgWizardMaster(SocketGuild guild, ServerConfig cfg, string masterSpec)
        {
            var res = new TgWizardMasterResult();
            if (masterSpec.Length == 0)
            {
                res.Error = "Не указан мастер (строка «Мастер:»).";
                return res;
            }

            ulong masterId;
            var spec = masterSpec.Trim().TrimStart('@');
            var wizardIds = cfg.TelegramEventWizardUserIds ?? new List<string>();

            if (ulong.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId))
            {
                var allowed = wizardIds.Any(e =>
                    (e ?? "").Trim().Split(':')[0] == numericId.ToString(CultureInfo.InvariantCulture));
                if (!allowed)
                {
                    res.Error = $"Мастер {numericId} не в whitelist'е визарда. Добавьте: "
                                + $"/settings action:set key:tg_event_wizard_users value:add {numericId}:@<tg_username>";
                    return res;
                }
                masterId = numericId;
            }
            else
            {
                var pair = wizardIds
                    .Select(e => (e ?? "").Trim().Split(':', 2))
                    .FirstOrDefault(parts => parts.Length == 2
                                             && string.Equals(parts[1].TrimStart('@'), spec,
                                                 StringComparison.OrdinalIgnoreCase));
                if (pair == null || pair[0].Length == 0)
                {
                    res.Error = $"ТГ-юзернейм @{spec} не найден в whitelist'е визарда. Добавьте пару: "
                                + $"/settings action:set key:tg_event_wizard_users value:<discord_id>:@{spec}";
                    return res;
                }
                if (!ulong.TryParse(pair[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out masterId)
                    || masterId == 0)
                {
                    res.Error = $"Пара @{spec} в whitelist'е содержит некорректный Discord ID.";
                    return res;
                }
            }

            var user = guild.GetUser(masterId);
            if (user == null)
            {
                res.Error = $"Пользователь {masterId} не найден на сервере «{guild.Name}».";
                return res;
            }

            var isMaster = (cfg.MasterRoleId.HasValue && user.Roles.Any(r => r.Id == cfg.MasterRoleId.Value))
                           || cfg.MasterNameMap.ContainsKey(masterId.ToString(CultureInfo.InvariantCulture));
            if (!isMaster)
            {
                res.Error = $"Пользователь {user.DisplayName} не числится мастером "
                            + "(нужна роль мастера или запись в мастер-карте).";
                return res;
            }

            res.MasterId = masterId;
            res.DisplayName = user.DisplayName;
            return res;
        }

        // ======================== Override автора + перерисовка анонса ========================

        /// <summary>
        /// Ждёт появления записи анонса (до 12 с), пишет EvCreatorOverrideId = мастер,
        /// затем ждёт отправки анонса (до 12 с) и перерисовывает поле «👤 Мастер».
        /// </summary>
        private async Task TryApplyTgWizardOverrideAsync(ulong guildId, ulong eventId, ulong masterId)
        {
            try
            {
                var store = _eventAnnouncementStore;
                if (store == null) return;

                EventAnnouncementEntry? entry = null;
                for (var i = 0; i < 24 && entry == null; i++)
                {
                    entry = store.TryGet(guildId, eventId);
                    if (entry == null) await Task.Delay(500);
                }
                if (entry == null)
                {
                    BotLogger.Warn(LogCategory.System,
                        $"[tg_wizard] запись анонса не появилась за 12с guild={guildId} event={eventId} — override не применён");
                    return;
                }

                entry.EvCreatorOverrideId = masterId;
                try { store.UpdateEntry(entry); }
                catch (Exception ex)
                {
                    BotLogger.Error(LogCategory.System,
                        $"[tg_wizard] store override error guild={guildId} event={eventId}: {ex.Message}");
                }

                for (var i = 0; i < 24; i++)
                {
                    entry = store.TryGet(guildId, eventId);
                    if (entry == null) break;
                    if (entry.AnnounceMessageId != 0)
                    {
                        await ReRenderTgWizardMasterFieldAsync(guildId, entry, masterId);
                        return;
                    }
                    await Task.Delay(500);
                }
                BotLogger.Info(LogCategory.System,
                    $"[tg_wizard] анонс не отправлен за 12с guild={guildId} event={eventId} — поле «Мастер» отрисуется анонсером с override");
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[tg_wizard] override pipeline error guild={guildId} event={eventId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Перерисовка поля «👤 Создал»/«👤 Мастер» в уже отправленном анонсе (как HandleEventAuthorSelectAsync).</summary>
        private async Task ReRenderTgWizardMasterFieldAsync(ulong guildId, EventAnnouncementEntry entry, ulong masterId)
        {
            try
            {
                if (_client?.GetGuild(guildId) is not { } guild) return;
                if (guild.GetTextChannel(entry.AnnounceChannelId) is not { } ch) return;
                if (await ch.GetMessageAsync(entry.AnnounceMessageId) is not IUserMessage msg) return;
                if (msg.Embeds is not { } embeds || embeds.Count == 0) return;

                var embed0 = embeds.First();
                var eb = embed0.ToEmbedBuilder();
                var mention = MentionUtils.MentionUser(masterId);
                var idx = eb.Fields.FindIndex(f => f.Name == "👤 Создал" || f.Name == "👤 Мастер");
                if (idx >= 0)
                {
                    var wasInline = idx < embed0.Fields.Length && embed0.Fields[idx].Inline;
                    eb.Fields[idx] = new EmbedFieldBuilder()
                        .WithName("👤 Мастер")
                        .WithValue(mention)
                        .WithIsInline(wasInline);
                }
                else
                {
                    var f = eb.Fields.FindIndex(f2 => f2.Name == "📍 Где");
                    eb.Fields.Insert(f >= 0 ? f + 1 : eb.Fields.Count,
                        new EmbedFieldBuilder()
                            .WithName("👤 Мастер")
                            .WithValue(mention)
                            .WithIsInline(true));
                }
                await msg.ModifyAsync(m => m.Embed = eb.Build());
                BotLogger.Info(LogCategory.System,
                    $"[tg_wizard] поле «Мастер» перерисовано guild={guildId} event={entry.EventId} master={masterId}");
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[tg_wizard] re-render error guild={guildId} event={entry.EventId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ======================== Утилиты ========================

        private void PruneTgEventDrafts()
        {
            lock (_tgEventWizardLock)
            {
                var cutoff = DateTime.UtcNow.AddHours(-TgEventDraftTtlHours);
                var stale = _tgEventWizardDrafts
                    .Where(kv => kv.Value.CreatedAtUtc < cutoff)
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var key in stale) _tgEventWizardDrafts.Remove(key);
            }
        }

        private static async Task SendTgWizardTextAsync(
            TelegramMirrorService svc, TelegramMirrorService.TgPrivateMessage pm, string text)
        {
            try
            {
                await svc.SendPrivateTextAsync(pm.Token, pm.ChatId, text);
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[tg_wizard] sendMessage error chat={pm.ChatId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Строковое представление whitelist'а для /settings list/get.</summary>
        internal static string FormatTgWizardConfigList(ServerConfig cfg)
        {
            var list = cfg.TelegramEventWizardUserIds;
            return list == null || list.Count == 0 ? "(пусто)" : string.Join(", ", list);
        }
    }
}
