using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.Calendar
{
    /// <summary>
    /// Slash-модуль календаря событий сервера и обработчики его кнопок.
    /// Права на события: админ, суперюзер (SuperUserRoleId), менеджеры (пользователи/роли в CalendarGuildData).
    /// Время событий — фиксированный UTC+3; приватные события видит только автор.
    /// </summary>
    public sealed class CalendarCommands
    {
        private readonly Func<DiscordSocketClient?> _clientProvider;
        private readonly CalendarStore _store;
        private readonly Func<ulong, ServerConfig?> _serverConfigResolver;
        private readonly Func<TelegramNotifier?> _telegramNotifierProvider;

        private static readonly Random _idRandom = new();

        public CalendarCommands(
            Func<DiscordSocketClient?> clientProvider,
            CalendarStore store,
            Func<ulong, ServerConfig?> serverConfigResolver,
            Func<TelegramNotifier?> telegramNotifierProvider)
        {
            _clientProvider = clientProvider ?? throw new ArgumentNullException(nameof(clientProvider));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _serverConfigResolver = serverConfigResolver ?? throw new ArgumentNullException(nameof(serverConfigResolver));
            _telegramNotifierProvider = telegramNotifierProvider ?? throw new ArgumentNullException(nameof(telegramNotifierProvider));
        }

        // ---------- РЕГИСТРАЦИЯ КОМАНДЫ ----------

        /// <summary>SlashCommandBuilder "/calendar" с подкомандами — добавляется в CommandHandler.GetAllCommands().</summary>
        public static SlashCommandBuilder BuildCommand() => new SlashCommandBuilder()
            .WithName("calendar")
            .WithDescription("Календарь событий сервера (время UTC+3)")
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("show")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Показать календарь месяца с переключением")
                .AddOption("month", ApplicationCommandOptionType.Integer, "Месяц (1-12), по умолчанию текущий", isRequired: false, minValue: 1, maxValue: 12)
                .AddOption("year", ApplicationCommandOptionType.Integer, "Год, по умолчанию текущий", isRequired: false, minValue: CalendarConst.MinYear, maxValue: CalendarConst.MaxYear))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("list")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Список событий месяца")
                .AddOption("month", ApplicationCommandOptionType.Integer, "Месяц (1-12), по умолчанию текущий", isRequired: false, minValue: 1, maxValue: 12)
                .AddOption("year", ApplicationCommandOptionType.Integer, "Год, по умолчанию текущий", isRequired: false, minValue: CalendarConst.MinYear, maxValue: CalendarConst.MaxYear))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("add")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Добавить событие в календарь")
                .AddOption("title", ApplicationCommandOptionType.String, "Название события", isRequired: true)
                .AddOption("day", ApplicationCommandOptionType.Integer, "День (1-31)", isRequired: true, minValue: 1, maxValue: 31)
                .AddOption("time", ApplicationCommandOptionType.String, "Время ЧЧ:ММ (UTC+3), например 18:30", isRequired: true)
                .AddOption("month", ApplicationCommandOptionType.Integer, "Месяц (1-12), по умолчанию текущий", isRequired: false, minValue: 1, maxValue: 12)
                .AddOption("year", ApplicationCommandOptionType.Integer, "Год — не указывать, чтобы сделать событие ежегодным", isRequired: false, minValue: CalendarConst.MinYear, maxValue: CalendarConst.MaxYear)
                .AddOption("description", ApplicationCommandOptionType.String, "Описание события", isRequired: false)
                .AddOption("private", ApplicationCommandOptionType.Boolean, "Личное событие — будет видно только вам", isRequired: false)
                .AddOption("image_url", ApplicationCommandOptionType.String, "Ссылка на картинку события", isRequired: false))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("edit")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Изменить событие по его ID")
                .AddOption("id", ApplicationCommandOptionType.String, "ID события, напр. ABCD", isRequired: true)
                .AddOption("title", ApplicationCommandOptionType.String, "Новое название", isRequired: false)
                .AddOption("day", ApplicationCommandOptionType.Integer, "Новый день (1-31)", isRequired: false, minValue: 1, maxValue: 31)
                .AddOption("month", ApplicationCommandOptionType.Integer, "Новый месяц (1-12)", isRequired: false, minValue: 1, maxValue: 12)
                .AddOption("year", ApplicationCommandOptionType.Integer, "Новый год (0 — сделать ежегодным)", isRequired: false, minValue: 0, maxValue: CalendarConst.MaxYear)
                .AddOption("time", ApplicationCommandOptionType.String, "Новое время ЧЧ:ММ (UTC+3)", isRequired: false)
                .AddOption("description", ApplicationCommandOptionType.String, "Новое описание", isRequired: false)
                .AddOption("private", ApplicationCommandOptionType.Boolean, "Личное событие", isRequired: false)
                .AddOption("image_url", ApplicationCommandOptionType.String, "Новая ссылка на картинку («-» — убрать)", isRequired: false))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("delete")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Удалить событие по его ID")
                .AddOption("id", ApplicationCommandOptionType.String, "ID события, напр. ABCD", isRequired: true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("notify")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Подписка/отписка на напоминание за день до события")
                .AddOption("id", ApplicationCommandOptionType.String, "ID события, напр. ABCD", isRequired: true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("my")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Мои события и подписки"))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("managers")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Кто может управлять событиями (админ/суперюзер)")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("action")
                    .WithDescription("Что сделать")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(true)
                    .AddChoice("добавить", "add")
                    .AddChoice("убрать", "remove")
                    .AddChoice("список", "list"))
                .AddOption("user", ApplicationCommandOptionType.User, "Пользователь (для add/remove)", isRequired: false)
                .AddOption("role", ApplicationCommandOptionType.Role, "Роль (для add/remove)", isRequired: false))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("channel")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Канал анонсов календаря (напоминания и посты; админ/суперюзер)")
                .AddOption("channel", ApplicationCommandOptionType.Channel, "Канал анонсов", isRequired: true))
            .AddOption(new SlashCommandOptionBuilder()
                .WithName("help")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Как пользоваться календарём"));

        // ---------- SLASH ДИСПЕТЧЕР ----------

        public async Task HandleAsync(SocketSlashCommand command)
        {
            try
            {
                if (command.GuildId is not { } guildId)
                {
                    await command.RespondAsync("Календарь доступен только на сервере.", ephemeral: true).ConfigureAwait(false);
                    return;
                }

                if (command.User is not SocketGuildUser user)
                {
                    await command.RespondAsync("Календарь доступен только участникам сервера.", ephemeral: true).ConfigureAwait(false);
                    return;
                }

                var sub = command.Data.Options.FirstOrDefault();
                var subName = sub?.Name ?? "help";
                var data = _store.GetOrAdd(guildId);

                switch (subName)
                {
                    case "show":
                        await HandleShowAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "list":
                        await HandleListAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "add":
                        await HandleAddAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "edit":
                        await HandleEditAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "delete":
                        await HandleDeleteAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "notify":
                        await HandleNotifyAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "my":
                        await HandleMyAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "managers":
                        await HandleManagersAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "channel":
                        await HandleChannelAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    default:
                        await HandleHelpAsync(command).ConfigureAwait(false);
                        return;
                }
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Cmd, $"[Calendar:{command.Data.Name}] {ex.GetType().Name}: {ex.Message}");
                try
                {
                    if (!command.HasResponded)
                        await command.RespondAsync("⚠️ Ошибка календаря. Подробности в логах.", ephemeral: true).ConfigureAwait(false);
                }
                catch { }
            }
        }

        // ---------- ПОДКОМАНДЫ ----------

        private async Task HandleShowAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var sub = command.Data.Options.First();
            var (year, month) = ResolveYearMonth(sub);
            var (embed, components) = CalendarViews.MonthView(guildId, data, year, month, user.Id, user);
            await command.RespondAsync(embed: embed, components: components).ConfigureAwait(false);
        }

        private async Task HandleListAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var sub = command.Data.Options.First();
            var (year, month) = ResolveYearMonth(sub);

            var events = data.Events
                .Where(e => e.Month == month)
                .Where(e => e.IsYearly || e.Year == year)
                .Where(e => !e.IsPrivate || e.CreatedBy == user.Id)
                .Select(e => (e, local: e.IsYearly ? new DateTime(year, e.Month, e.Day) : new DateTime(e.Year, e.Month, e.Day, e.Hour, e.Minute, 0)))
                .OrderBy(x => x.local)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle($"📋 События: {CalendarTime.MonthName(month)} {year}")
                .WithColor(new Color(0x6A, 0x5A, 0xCD))
                .WithFooter($"Время {CalendarTime.ZoneLabel} (московское)");

            if (events.Count == 0)
            {
                eb.WithDescription("Событий нет. Добавить: `/calendar add`.");
            }
            else
            {
                const int maxFields = 25; // лимит Discord
                foreach (var (e, local) in events.Take(maxFields))
                {
                    var line = new System.Text.StringBuilder();
                    line.Append(CalendarTime.FormatWithZone(local, e.IsYearly));
                    if (e.IsPrivate) line.Append(" 🔒 личное");
                    line.Append('\n').Append($"**{e.Title}** | `ID {e.Id}` {(e.Subscribers.Contains(user.Id) ? "🔔 подписка есть" : "🔔 /calendar notify " + e.Id)}");
                    if (!string.IsNullOrWhiteSpace(e.Description))
                        line.Append('\n').Append(Trunc(e.Description, 400));
                    eb.AddField($"**{local.Day:00}.{local.Month:00}** {(e.IsYearly ? "♻️" : "")}{(e.IsPrivate ? "🔒" : "")}", line.ToString());
                }
                if (events.Count > maxFields)
                    eb.WithDescription($"Показаны первые {maxFields} из {events.Count} событий.");
            }

            await command.RespondAsync(embed: eb.Build(), ephemeral: true).ConfigureAwait(false);
        }

        private async Task HandleAddAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            if (!await RequireManagerAsync(command, data, user).ConfigureAwait(false)) return;

            var sub = command.Data.Options.First();
            var title = GetString(sub, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                await command.RespondAsync("❌ Укажите название события.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            title = title.Trim();
            if (title.Length > 250) title = title[..250];

            var day = GetInt(sub, "day") ?? -1;
            var month = GetInt(sub, "month") ?? CalendarTime.NowLocal().Month;
            var yearOpt = GetInt(sub, "year");
            var yearly = yearOpt is null;
            var year = yearOpt ?? CalendarTime.NowLocal().Year;
            var time = CalendarTime.ParseTime(GetString(sub, "time"));
            if (time == null)
            {
                await command.RespondAsync("❌ Время укажите в формате ЧЧ:ММ, например `18:30` (часы 0-23, минуты 0-59).", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (!CalendarTime.IsValidDate(year, month, day))
            {
                await command.RespondAsync($"❌ Неверная дата {day:00}.{month:00}.{year:0000}: такой день не существует в этом месяце/году.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var nowLocal = CalendarTime.NowLocal();
            if (!yearly)
            {
                var dt = CalendarTime.ComposeLocal(year, month, day, time.Value.hour, time.Value.minute);
                if (dt == null || dt.Value < nowLocal.Date)
                {
                    await command.RespondAsync("❌ Дата события в прошлом. Указывайте будущее время.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
            }

            var description = GetString(sub, "description")?.Trim() ?? string.Empty;
            if (description.Length > 2000) description = description[..2000];
            var isPrivate = GetBool(sub, "private") ?? false;
            var imageUrl = NormalizeImageUrl(GetString(sub, "image_url"));

            var e = new CalendarEvent
            {
                Id = GenerateId(data),
                Title = title,
                Description = description,
                Day = day,
                Month = month,
                Year = yearly ? 0 : year,
                Hour = time.Value.hour,
                Minute = time.Value.minute,
                IsPrivate = isPrivate,
                ImageUrl = imageUrl ?? string.Empty,
                CreatedBy = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
                Subscribers = new List<ulong>(),
            };
            data.Events.Add(e);
            _store.Update();

            var occ = e.NextOccurrence(nowLocal);
            var eb = occ != null
                ? CalendarViews.EventCard(data, e, occ, user.Id, prependText: "✅ Событие создано. Напоминание придёт за день до начала (личные события — только вам; публичные — также в ТГ-канал, если настроен).")
                : (Embed?)null;

            if (eb != null)
            {
                await command.RespondAsync(
                    embed: eb,
                    components: CalendarViews.EventCardComponents(guildId, e, user.Id),
                    allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            }
            else
            {
                await command.RespondAsync("✅ Событие создано, но ближайшее наступление не вычислено — проверьте параметры.", ephemeral: true).ConfigureAwait(false);
            }

            BotLogger.Info(LogCategory.Cmd, $"[Calendar:add] guild={guildId} id={e.Id} «{e.Title}» {e.Day:00}.{e.Month:00}.{(e.IsYearly ? "*" : e.Year)} {e.Hour:00}:{e.Minute:00} by {user.Id} private={e.IsPrivate}");
        }

        private async Task HandleEditAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var sub = command.Data.Options.First();
            var id = GetString(sub, "id");
            var e = _store.FindEvent(guildId, id ?? string.Empty);
            if (e == null)
            {
                await command.RespondAsync($"❌ Событие `{id}` не найдено. Посмотрите ID в `/calendar list`.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (!CanManageEvent(data, user, e, _serverConfigResolver))
            {
                await command.RespondAsync("❌ Изменять событие может только его автор или менеджер календаря.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var title = GetString(sub, "title")?.Trim();
            var day = GetInt(sub, "day");
            var month = GetInt(sub, "month");
            var yearOpt = GetInt(sub, "year");
            var time = CalendarTime.ParseTime(GetString(sub, "time"));
            var descriptionRaw = GetString(sub, "description");
            var isPrivate = GetBool(sub, "private");
            var imageUrlRaw = GetString(sub, "image_url");

            var newDay = day ?? e.Day;
            var newMonth = month ?? e.Month;
            var yearly = yearOpt == 0 || (yearOpt == null && e.IsYearly);
            var newYear = yearly ? 0 : (yearOpt ?? e.Year);

            if (newDay != e.Day || newMonth != e.Month || newYear != e.Year || time != null)
            {
                var (h, m) = time ?? (e.Hour, e.Minute);
                if (!CalendarTime.IsValidDate(newYear == 0 ? CalendarTime.NowLocal().Year : newYear, newMonth, newDay))
                {
                    await command.RespondAsync($"❌ Неверная дата {newDay:00}.{newMonth:00}: такого дня не существует.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
                var checkYear = newYear == 0 ? CalendarTime.NowLocal().Year : newYear;
                var dt = CalendarTime.ComposeLocal(checkYear, newMonth, newDay, h, m);
                if (!yearly && (dt == null || dt.Value < CalendarTime.NowLocal().Date))
                {
                    await command.RespondAsync("❌ Итоговая дата события в прошлом.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
                e.Day = newDay;
                e.Month = newMonth;
                e.Year = newYear;
                if (time != null)
                {
                    e.Hour = h;
                    e.Minute = m;
                }
                // Меняется время — старый маркер напоминания сбрасываем.
                e.LastReminderKey = string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(title))
            {
                var t = title.Trim();
                e.Title = t.Length > 250 ? t[..250] : t;
            }
            e.IsPrivate = isPrivate ?? e.IsPrivate;

            if (descriptionRaw != null)
            {
                var d = descriptionRaw.Trim();
                if (d.Length > 2000) d = d[..2000];
                e.Description = d;
            }

            if (!string.IsNullOrWhiteSpace(imageUrlRaw))
            {
                var img = NormalizeImageUrl(imageUrlRaw);
                e.ImageUrl = img ?? string.Empty;
            }

            _store.Update();

            var nowLocal = CalendarTime.NowLocal();
            var occ = e.NextOccurrence(nowLocal);
            var eb = occ != null
                ? CalendarViews.EventCard(data, e, occ, user.Id, prependText: "✏️ Событие обновлено.")
                : (Embed?)null;
            await command.RespondAsync(
                text: "✅ Изменения сохранены.",
                embed: eb,
                components: CalendarViews.EventCardComponents(guildId, e, user.Id),
                allowedMentions: AllowedMentions.None).ConfigureAwait(false);

            BotLogger.Info(LogCategory.Cmd, $"[Calendar:edit] guild={guildId} id={e.Id} by {user.Id}");
        }

        private async Task HandleDeleteAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var sub = command.Data.Options.First();
            var id = GetString(sub, "id");
            var e = _store.FindEvent(guildId, id ?? string.Empty);
            if (e == null)
            {
                await command.RespondAsync($"❌ Событие `{id}` не найдено.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            if (!CanManageEvent(data, user, e, _serverConfigResolver))
            {
                await command.RespondAsync("❌ Удалять событие может только его автор или менеджер календаря.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            data.Events.Remove(e);
            _store.Update();
            await command.RespondAsync($"🗑 Событие «{e.Title}» (`ID {e.Id}`) удалено.", ephemeral: true).ConfigureAwait(false);
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:delete] guild={guildId} id={e.Id} «{e.Title}» by {user.Id}");
        }

        private async Task HandleNotifyAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var sub = command.Data.Options.First();
            var id = GetString(sub, "id");
            var e = _store.FindEvent(guildId, id ?? string.Empty);
            if (e == null)
            {
                await command.RespondAsync($"❌ Событие `{id}` не найдено. Посмотрите ID в `/calendar list`.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            if (e.IsPrivate && e.CreatedBy != user.Id)
            {
                await command.RespondAsync("❌ Личное событие видно только его автору.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (e.Subscribers.Contains(user.Id))
            {
                e.Subscribers.Remove(user.Id);
                _store.Update();
                await command.RespondAsync($"🔕 Подписка на «{e.Title}» (`ID {e.Id}`) отключена.", ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                var occ = e.NextOccurrence(CalendarTime.NowLocal());
                if (occ == null)
                {
                    await command.RespondAsync("❌ У этого события нет будущих наступлений — подписываться не на что.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
                e.Subscribers.Add(user.Id);
                _store.Update();
                await command.RespondAsync(
                    $"🔔 Подписка оформлена: напомню в личку за день до «{e.Title}» — {CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly)}.",
                    ephemeral: true).ConfigureAwait(false);
            }
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:notify] guild={guildId} id={e.Id} user={user.Id} subs={e.Subscribers.Count}");
        }

        private async Task HandleMyAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var nowLocal = CalendarTime.NowLocal();
            var mine = data.Events
                .Where(e => (e.CreatedBy == user.Id || e.Subscribers.Contains(user.Id)))
                .Select(e => (e, occ: e.NextOccurrence(nowLocal)))
                .OrderBy(x => x.occ != null)
                .ThenBy(x => x.occ?.LocalAt ?? DateTime.MaxValue)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle("🗂 Мои события календаря")
                .WithColor(new Color(0x6A, 0x5A, 0xCD))
                .WithFooter($"Время {CalendarTime.ZoneLabel} (московское)");

            if (mine.Count == 0)
            {
                eb.WithDescription("Вы не создали событий и не подписаны ни на одно. `/calendar list` — посмотреть, что запланировано.");
            }
            else
            {
                const int maxFields = 25;
                foreach (var (e, occ) in mine.Take(maxFields))
                {
                    var when = occ != null ? CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly) : "наступления нет";
                    var role = e.CreatedBy == user.Id ? "автор" : "подписчик";
                    var line = new System.Text.StringBuilder()
                        .Append($"🕐 {when} | `ID {e.Id}` | роль: {role}")
                        .Append(e.IsPrivate ? " 🔒 личное" : "")
                        .Append('\n').Append(e.Title);
                    eb.AddField(e.Title.Length > 60 ? e.Title[..57] + "…" : e.Title, line.ToString());
                }
            }

            await command.RespondAsync(embed: eb.Build(), ephemeral: true).ConfigureAwait(false);
        }

        private async Task HandleManagersAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            if (!await RequireAdminAsync(command, data, user).ConfigureAwait(false)) return;

            var sub = command.Data.Options.First();
            var action = GetString(sub, "action") ?? "list";

            var targetUser = ExtractId(sub, "user");
            var targetRole = ExtractId(sub, "role");

            switch (action)
            {
                case "add":
                    if (targetUser == null && targetRole == null)
                    {
                        await command.RespondAsync("❌ Укажите пользователя или роль через опции `user`/`role`.", ephemeral: true).ConfigureAwait(false);
                        return;
                    }
                    if (targetUser != null)
                    {
                        if (!data.Managers.Contains(targetUser.Value)) data.Managers.Add(targetUser.Value);
                        data.Managers.Sort();
                    }
                    if (targetRole != null)
                    {
                        if (!data.ManagerRoleIds.Contains(targetRole.Value)) data.ManagerRoleIds.Add(targetRole.Value);
                        data.ManagerRoleIds.Sort();
                    }
                    _store.Update();
                    await command.RespondAsync("✅ Менеджеры обновлены:\n" + FormatManagers(data), ephemeral: true).ConfigureAwait(false);
                    break;
                case "remove":
                    bool removedAny = false;
                    if (targetUser != null) removedAny |= data.Managers.Remove(targetUser.Value);
                    if (targetRole != null) removedAny |= data.ManagerRoleIds.Remove(targetRole.Value);
                    if (!removedAny)
                    {
                        await command.RespondAsync("❌ Указанный пользователь/роль в списке менеджеров не было.", ephemeral: true).ConfigureAwait(false);
                        return;
                    }
                    _store.Update();
                    await command.RespondAsync("✅ Менеджеры обновлены:\n" + FormatManagers(data), ephemeral: true).ConfigureAwait(false);
                    break;
                default:
                    await command.RespondAsync("👥 Менеджеры календаря:\n" + FormatManagers(data), ephemeral: true).ConfigureAwait(false);
                    break;
            }
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:managers] guild={guildId} action={action} user={user.Id}");
        }

        private async Task HandleChannelAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            if (!await RequireAdminAsync(command, data, user).ConfigureAwait(false)) return;

            var sub = command.Data.Options.First();
            var channelOpt = sub.Options?.FirstOrDefault(o => o.Name == "channel");
            var channelIdOpt = ExtractId(channelOpt?.Value);
            var channel = channelIdOpt != null
                ? _clientProvider()?.GetGuild(guildId)?.GetChannel(channelIdOpt.Value) as SocketGuildChannel
                : null;
            if (channel == null)
            {
                await command.RespondAsync("❌ Не удалось определить канал. Выберите канал из списка.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            if (channel is not SocketTextChannel && channel is not SocketThreadChannel)
            {
                await command.RespondAsync("❌ Нужен текстовый канал (или ветка), а не голосовой/форумный.", ephemeral: true).ConfigureAwait(false);
                return;
            }
            data.ChannelId = channel.Id;
            _store.Update();
            await command.RespondAsync($"✅ Канал анонсов календаря: <#{channel.Id}>. Напоминания будут отправлены в него и подписчикам в личку.", ephemeral: true).ConfigureAwait(false);
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:channel] guild={guildId} channel={channel.Id} by {user.Id}");
        }

        private async Task HandleHelpAsync(SocketSlashCommand command)
        {
            var eb = new EmbedBuilder()
                .WithTitle("📅 Календарь — справка")
                .WithColor(new Color(0x6A, 0x5A, 0xCD))
                .WithDescription(
                    "**/calendar show** [месяц] [год] — сетка месяца с кнопками ◀️ ▶️\n" +
                    "**/calendar list** [месяц] [год] — полный список событий (личное)\n" +
                    "**/calendar add** — создать событие (день, время ЧЧ:ММ, не указанный год = ежегодное)\n" +
                    "**/calendar edit** id — изменить событие\n" +
                    "**/calendar delete** id — удалить событие\n" +
                    "**/calendar notify** id — подписка на напоминание за день (личка)\n" +
                    "**/calendar my** — мои события и подписки\n" +
                    "**/calendar managers** add/remove/list — управлять списком менеджеров (админ)\n" +
                    "**/calendar channel** #канал — канал анонсов (админ)")
                .AddField("Время и даты", "Все события в **UTC+3** (московское время). Дата проверяется: несуществующие дни и прошлые одноразовые события не создаются.")
                .AddField("Картинки", "В `add`/`edit` укажите `image_url` — ссылку на картинку (прикрепите картинку в сообщение и скопируйте ссылку, либо любой прямой URL).")
                .AddField("Приватность", "🔒 Личные события (`private: да`) видны только автору и не показываются в общем календаре; напоминание о них приходит только автору.")
                .AddField("Кто управляет", "Администраторы, суперюзер и менеджеры из `/calendar managers`. Изменять/удалять конкретное событие может также его автор.");
            await command.RespondAsync(embed: eb.Build(), ephemeral: true).ConfigureAwait(false);
        }

        // ---------- КНОПКИ ----------

        public async Task HandleNavButtonAsync(SocketMessageComponent component)
        {
            var cid = component.Data.CustomId;
            var parts = cid.Split(':');
            // cal_prev:|cal_next:|cal_today:<guildId>:<yyyy>-<mm>
            var action = parts[0].Substring(4); // cal_ убираем
            if (!ulong.TryParse(parts.ElementAtOrDefault(1), out var guildId))
            {
                await RespondEphemeral(component, "Не удалось определить сервер.").ConfigureAwait(false);
                return;
            }
            if (component.User is not SocketGuildUser user)
            {
                await RespondEphemeral(component, "Календарь доступен только участникам сервера.").ConfigureAwait(false);
                return;
            }

            var nowLocal = CalendarTime.NowLocal();
            var dateStr = parts.ElementAtOrDefault(2);
            DateTime anchor;
            if (action == "today" || string.IsNullOrWhiteSpace(dateStr))
            {
                anchor = nowLocal;
            }
            else
            {
                var seg = dateStr.Split('-');
                if (seg.Length != 2 || !int.TryParse(seg[0], out var y) || !int.TryParse(seg[1], out var m) || m < 1 || m > 12)
                {
                    await RespondEphemeral(component, "Слыш... Не удалось разобрать месяц. Нажмите «Сегодня».").ConfigureAwait(false);
                    return;
                }
                anchor = new DateTime(y, m, 1);
            }

            int year, month;
            switch (action)
            {
                case "prev":
                    {
                        var d = anchor.AddMonths(-1);
                        year = d.Year;
                        month = d.Month;
                        break;
                    }
                case "next":
                    {
                        var d = anchor.AddMonths(1);
                        year = d.Year;
                        month = d.Month;
                        break;
                    }
                default:
                    year = nowLocal.Year;
                    month = nowLocal.Month;
                    break;
            }

            var data = _store.GetOrAdd(guildId);
            var (embed, components) = CalendarViews.MonthView(guildId, data, year, month, user.Id, user);
            try
            {
                await component.UpdateAsync(x =>
                {
                    x.Embed = embed;
                    x.Components = components;
                    x.Content = null;
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Discord, $"[Calendar:nav] update failed: {ex.GetType().Name}: {ex.Message}");
                try { await component.RespondAsync("Не удалось обновить сообщение календаря.", ephemeral: true).ConfigureAwait(false); } catch { }
            }
        }

        public async Task HandleSubButtonAsync(SocketMessageComponent component)
        {
            var parts = component.Data.CustomId.Split(':');
            // cal_sub:<guildId>:<eventId>
            if (!ulong.TryParse(parts.ElementAtOrDefault(1), out var guildId) ||
                !string.Equals(parts.ElementAtOrDefault(0), "cal_sub", StringComparison.Ordinal))
            {
                return;
            }
            var eventId = parts.ElementAtOrDefault(2) ?? string.Empty;
            var e = _store.FindEvent(guildId, eventId);
            if (e == null)
            {
                await RespondEphemeral(component, "Событие уже не существует (удалено).").ConfigureAwait(false);
                return;
            }
            var userId = component.User.Id;
            if (e.Subscribers.Contains(userId))
            {
                e.Subscribers.Remove(userId);
                _store.Update();
                await RespondEphemeral(component, $"🔕 Напоминание отключено: «{e.Title}».").ConfigureAwait(false);
            }
            else
            {
                e.Subscribers.Add(userId);
                _store.Update();
                await RespondEphemeral(component, $"🔔 Напомню за день: «{e.Title}».").ConfigureAwait(false);
            }
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:sub] guild={guildId} id={e.Id} user={userId} subs={e.Subscribers.Count}");
        }

        private static async Task RespondEphemeral(SocketMessageComponent component, string text)
        {
            try { await component.RespondAsync(text, ephemeral: true).ConfigureAwait(false); } catch { }
        }

        // ---------- ПРАВА ----------

        private static bool IsAdminOrSuper(SocketGuildUser user, ServerConfig? cfg)
        {
            if (user.GuildPermissions.Administrator) return true;
            if (cfg?.SuperUserRoleId is { } su && user.Roles.Any(r => r.Id == su)) return true;
            return false;
        }

        private static bool CanManageEvent(CalendarGuildData data, SocketGuildUser user, CalendarEvent e, Func<ulong, ServerConfig?> serverConfigResolver)
        {
            if (e.CreatedBy == user.Id) return true;
            if (IsAdminOrSuper(user, serverConfigResolver(user.Guild.Id))) return true;
            if (data.Managers.Contains(user.Id)) return true;
            if (user.Roles.Any(r => data.ManagerRoleIds.Contains(r.Id))) return true;
            return false;
        }

        private bool IsManager(CalendarGuildData data, SocketGuildUser user)
        {
            var cfg = _serverConfigResolver(user.Guild.Id);
            if (IsAdminOrSuper(user, cfg)) return true;
            if (data.Managers.Contains(user.Id)) return true;
            if (user.Roles.Any(r => data.ManagerRoleIds.Contains(r.Id))) return true;
            return false;
        }

        private async Task<bool> RequireManagerAsync(SocketSlashCommand command, CalendarGuildData data, SocketGuildUser user)
        {
            if (IsManager(data, user)) return true;
            await command.RespondAsync(
                "❌ Управление событиями доступно менеджерам календаря: администраторам, суперюзеру (SuperUserRoleId) и списку из `/calendar managers add`.",
                ephemeral: true).ConfigureAwait(false);
            return false;
        }

        private async Task<bool> RequireAdminAsync(SocketSlashCommand command, CalendarGuildData data, SocketGuildUser user)
        {
            var guildId = command.GuildId ?? (user.Guild?.Id ?? 0);
            var cfg = _serverConfigResolver(guildId);
            if (IsAdminOrSuper(user, cfg)) return true;
            await command.RespondAsync("❌ Настройка календаря доступна только администраторам и суперюзерам.", ephemeral: true).ConfigureAwait(false);
            return false;
        }

        // ---------- УТИЛИТЫ ----------

        /// <summary>Месяц/год из опций подкоманды (по умолчанию — текущие UTC+3).</summary>
        private static (int year, int month) ResolveYearMonth(SocketSlashCommandDataOption sub)
        {
            var nowLocal = CalendarTime.NowLocal();
            var month = GetInt(sub, "month") ?? nowLocal.Month;
            var year = GetInt(sub, "year") ?? nowLocal.Year;
            if (month < 1 || month > 12) month = nowLocal.Month;
            if (year < CalendarConst.MinYear - 2 || year > CalendarConst.MaxYear + 2) year = nowLocal.Year;
            return (year, month);
        }

        private static string? GetString(SocketSlashCommandDataOption sub, string name)
            => sub.Options?.FirstOrDefault(o => o.Name == name)?.Value as string;

        private static int? GetInt(SocketSlashCommandDataOption sub, string name)
        {
            var opt = sub.Options?.FirstOrDefault(o => o.Name == name);
            return opt?.Value switch
            {
                int i => i,
                long l => unchecked((int)l),
                string s => int.TryParse(s, out var v) ? v : null,
                _ => null,
            };
        }

        private static bool? GetBool(SocketSlashCommandDataOption sub, string name)
            => sub.Options?.FirstOrDefault(o => o.Name == name)?.Value switch
            {
                bool b => b,
                string s => bool.TryParse(s, out var v) ? v : null,
                _ => null,
            };

        /// <summary>
        /// Достаёт ID из значения опции. Для user/role/channel-опций Discord.Net кладёт
        /// объект (IUser/IRole/IChannel), для числовых — ulong/long/string.
        /// Паттерн как в Program.ResolveChannelIdAsync («объект, а не ulong»).
        /// </summary>
        private static ulong? ExtractId(object? value) => value switch
        {
            IChannel ch => ch.Id,
            IUser u => u.Id,
            IRole r => r.Id,
            ulong u => u,
            int i => i >= 0 ? (ulong)i : null,
            long l => l >= 0 ? unchecked((ulong)l) : null,
            string { } s => ulong.TryParse(s, out var id) ? id : null,
            _ => null,
        };

        private static ulong? ExtractId(SocketSlashCommandDataOption? sub, string name)
            => sub?.Options?.FirstOrDefault(o => o.Name == name)?.Value is { } val ? ExtractId(val) : null;

        private static string? NormalizeImageUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            var u = url.Trim();
            if (u == "-") return string.Empty;
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return null;
            if (u.Length > 512) u = u[..512];
            return u;
        }

        private static string GenerateId(CalendarGuildData data)
        {
            var existing = new HashSet<string>(data.Events.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            for (var attempt = 0; attempt < 64; attempt++)
            {
                var id = NewRandomId();
                if (!existing.Contains(id)) return id;
            }
            // Практически недостижимо — расширяем ID.
            return NewRandomId() + NewRandomId();
        }

        private static string NewRandomId()
        {
            var buf = new char[4];
            for (var i = 0; i < buf.Length; i++)
                buf[i] = CalendarConst.IdAlphabet[_idRandom.Next(CalendarConst.IdAlphabet.Length)];
            return new string(buf);
        }

        private static string FormatManagers(CalendarGuildData data)
        {
            var parts = new List<string>();
            parts.AddRange(data.Managers.Select(m => $"<@{m}>"));
            parts.AddRange(data.ManagerRoleIds.Select(r => $"<@&{r}>"));
            var text = parts.Count > 0 ? string.Join(", ", parts) : "— список пуст (только админы и суперюзер)";
            return text;
        }

        private static string Trunc(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
