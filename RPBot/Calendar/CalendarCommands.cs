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
                .AddOption("year", ApplicationCommandOptionType.Integer, "Год (для одноразового события)", isRequired: false, minValue: CalendarConst.MinYear, maxValue: CalendarConst.MaxYear)
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("repeat")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithDescription("Тип повтора")
                    .WithRequired(false)
                    .AddChoice("ежегодное", "yearly")
                    .AddChoice("одноразовое", "once"))
                .AddOption("description", ApplicationCommandOptionType.String, "Описание события", isRequired: false)
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("category")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithDescription("Категория события")
                    .WithRequired(false)
                    .AddChoice("Другое", "other")
                    .AddChoice("День рождения", "birthday")
                    .AddChoice("Праздник", "holiday")
                    .AddChoice("Игровая сессия", "session"))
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
                .WithName("propose")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Предложить событие в календарь (пойдёт доверенному)")
                .AddOption("title", ApplicationCommandOptionType.String, "Название события", isRequired: true)
                .AddOption("day", ApplicationCommandOptionType.Integer, "День (1-31)", isRequired: true, minValue: 1, maxValue: 31)
                .AddOption("time", ApplicationCommandOptionType.String, "Время ЧЧ:ММ (UTC+3), например 18:30", isRequired: true)
                .AddOption("month", ApplicationCommandOptionType.Integer, "Месяц (1-12), по умолчанию текущий", isRequired: false, minValue: 1, maxValue: 12)
                .AddOption("year", ApplicationCommandOptionType.Integer, "Год — не указывать, чтобы предложить ежегодное", isRequired: false, minValue: CalendarConst.MinYear, maxValue: CalendarConst.MaxYear)
                .AddOption("description", ApplicationCommandOptionType.String, "Описание события", isRequired: false)
                .AddOption("category", ApplicationCommandOptionType.String, "Категория", isRequired: false)
                .AddChoice("Другое", "other")
                .AddChoice("День рождения", "birthday")
                .AddChoice("Праздник", "holiday")
                .AddChoice("Игровая сессия", "session"))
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
                .WithName("menu")
                .WithType(ApplicationCommandOptionType.SubCommand)
                .WithDescription("Кнопочное меню календаря — просмотр, подписки, заявки"))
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
                    case "propose":
                        await HandleProposeAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "managers":
                        await HandleManagersAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "channel":
                        await HandleChannelAsync(command, guildId, data, user).ConfigureAwait(false);
                        return;
                    case "menu":
                        await HandleMenuAsync(command, guildId, data, user).ConfigureAwait(false);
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
                    line.Append('\n').Append($"**{e.Title}** | `ID {e.Id}` {(e.IsSubscribed(user.Id) ? "🔔 подписка есть" : "🔔 подписка — откройте карточку (`/calendar menu` → «Подробнее»)")}");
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
            var repeatRaw = GetString(sub, "repeat");
            var categoryRaw = GetString(sub, "category");
            var category = categoryRaw switch
            {
                "birthday" => CalendarCategory.Birthday,
                "holiday" => CalendarCategory.Holiday,
                "session" => CalendarCategory.Session,
                _ => CalendarCategory.Other,
            };
            // Тип повтора — явный выбор (п.7/13): yearly из опции repeat,
            // а не косвенно из наличия года.
            var yearly = repeatRaw != "once";
            var year = yearOpt ?? CalendarTime.NowLocal().Year;
            if (yearly) yearOpt = null; // ежегодное хранится с Year=0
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
                Category = category,
                IsPrivate = isPrivate,
                ImageUrl = imageUrl ?? string.Empty,
                CreatedBy = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
            };
            data.Events.Add(e);
            _store.Update();

            var occ = e.NextOccurrence(nowLocal);
            var eb = occ != null ? CalendarViews.EventCard(data, e, occ, user.Id) : (Embed?)null;

            if (eb != null)
            {
                await command.RespondAsync(
                    embed: eb,
                    components: CalendarViews.EventCardComponents(guildId, e, user.Id),
                    allowedMentions: AllowedMentions.None,
                    ephemeral: true).ConfigureAwait(false);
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
                // Меняется время — маркеры напоминаний per-наступление сбрасываем.
                foreach (var s in e.Subscriptions) { s.SentKeyDay = string.Empty; s.SentKeyHour = string.Empty; }
                e.SentPublicKey = string.Empty;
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
            var eb = occ != null ? CalendarViews.EventCard(data, e, occ, user.Id) : (Embed?)null;
            await command.RespondAsync(
                embed: eb,
                ephemeral: true).ConfigureAwait(false);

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

            // Цикл подписки: нет → день → час → день+час → нет.
            var cur = e.FindSubscription(user.Id);
            var nextSub = (cur is { HasAnyLead: true }) switch
            {
                false => new CalendarSubscription { DiscordId = user.Id, LeadDay = true },
                _ when cur!.LeadDay && !cur.LeadHour => new CalendarSubscription { DiscordId = user.Id, LeadHour = true },
                _ when cur.LeadHour && !cur.LeadDay => new CalendarSubscription { DiscordId = user.Id, LeadDay = true, LeadHour = true },
                _ => null, // день+час → отписка
            };

            e.Subscriptions.RemoveAll(s => s.Matches(user.Id, 0));
            if (nextSub != null)
            {
                if (e.NextOccurrence(CalendarTime.NowLocal()) == null)
                {
                    e.Subscriptions.Add(cur ?? new CalendarSubscription { DiscordId = user.Id });
                    await command.RespondAsync("❌ У этого события нет будущих наступлений — подписываться не на что.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
                e.Subscriptions.Add(nextSub);
            }
            _store.Update();

            var occ2 = e.NextOccurrence(CalendarTime.NowLocal());
            var when2 = occ2 != null ? CalendarTime.FormatWithZone(occ2.LocalAt, e.IsYearly) : "";
            var label2 = nextSub?.LeadLabel ?? "нет";
            await command.RespondAsync(
                $"🔔 Подписка на «{e.Title}» (`ID {e.Id}`): {label2}" + (nextSub != null && occ2 != null ? $" — напомню в личку, событие {when2}." : " — напоминания отключены."),
                ephemeral: true).ConfigureAwait(false);
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:notify] guild={guildId} id={e.Id} user={user.Id} lead={label2}");
        }

        private async Task HandleMyAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var nowLocal = CalendarTime.NowLocal();
            var mine = data.Events
                .Where(e => e.CreatedBy == user.Id || e.IsSubscribed(user.Id))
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

        // ---------- КНОПОЧНОЕ МЕНЮ ----------

        /// <summary>/calendar menu — главное меню (ephemeral). Дальше всё на кнопках.</summary>
        private async Task HandleMenuAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            var isManager = IsManager(data, user);
            var (embed, components) = CalendarMenuViews.HomeView(data, user, isManager);
            await command.RespondAsync(embed: embed, components: components, ephemeral: true).ConfigureAwait(false);
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:menu] guild={guildId} user={user.Id}");
        }

        /// <summary>Есть ли назначенный доверенный для заявок (ServerConfig приоритет).</summary>
        public bool HasApprover(ulong guildId, CalendarGuildData data)
        {
            var cfgAdmin = _serverConfigResolver(guildId)?.CalendarApplicationAdminId ?? 0;
            return cfgAdmin != 0 || data.ApprovalUserId != 0;
        }

        /// <summary>
        /// Роутер кнопок/селектов меню. Возвращает true, если customId обработан.
        /// Подключается в Program.cs до case'ов cal_prev/cal_next/cal_sub.
        /// </summary>
        public async Task<bool> HandleMenuInteractionAsync(SocketMessageComponent component)
        {
            var cid = component.Data.CustomId;
            if (!cid.StartsWith("cal_menu", StringComparison.Ordinal) &&
                !cid.StartsWith("cal_pick:", StringComparison.Ordinal) &&
                !cid.StartsWith("cal_monthpick:", StringComparison.Ordinal))
                return false;

            try
            {
                if (cid.StartsWith("cal_pick:", StringComparison.Ordinal))
                {
                    await HandleEventPickAsync(component).ConfigureAwait(false);
                    return true;
                }
                if (cid.StartsWith("cal_monthpick:", StringComparison.Ordinal))
                {
                    await HandleMonthPickAsync(component).ConfigureAwait(false);
                    return true;
                }

                var parts = cid.Split(':');
                var head = parts[0];
                ulong guildId = component.GuildId ?? 0;
                if (guildId == 0 && parts.Length > 1) ulong.TryParse(parts[1], out guildId);

                switch (head)
                {
                    case "cal_menu_cat":
                    {
                        // cal_menu_cat:<guildId>:<key>
                        if (ulong.TryParse(parts.ElementAtOrDefault(1), out var catGuild) &&
                            CalendarMenuViews.CategoryFromKey(parts.ElementAtOrDefault(2)) is { } category)
                        {
                            var dataCat = _store.GetOrAdd(catGuild);
                            var (emb2, cmp2) = CalendarMenuViews.CategoryListView(catGuild, dataCat, category, component.User.Id);
                            await UpdateOrRespondAsync(component, emb2, cmp2).ConfigureAwait(false);
                        }
                        else
                            await RespondEphemeral(component, "Не удалось определить категорию.").ConfigureAwait(false);
                        break;
                    }

                    case "cal_menu_ml":
                    {
                        // cal_menu_ml:<guildId>:<yyyy-mm>
                        var g2 = ulong.TryParse(parts.ElementAtOrDefault(1), out var g) ? g : component.GuildId ?? 0;
                        if (TryParseYearMonth(parts.ElementAtOrDefault(2), out var y2, out var m2))
                        {
                            var dataMl = _store.GetOrAdd(g2);
                            var (emb3, cmp3) = CalendarMenuViews.MonthListView(g2, dataMl, y2, m2, component.User.Id);
                            await UpdateOrRespondAsync(component, emb3, cmp3).ConfigureAwait(false);
                        }
                        else
                            await RespondEphemeral(component, "Не удалось определить месяц.").ConfigureAwait(false);
                        break;
                    }

                    case "cal_menu_back":
                    {
                        // cal_menu_back:<guildId>:<scope>
                        var g3 = ulong.TryParse(parts.ElementAtOrDefault(1), out var g) ? g : component.GuildId ?? 0;
                        var scope = parts.ElementAtOrDefault(2) ?? "home";
                        var dataB = _store.GetOrAdd(g3);
                        var (embB, cmpB) = BuildScopeView(g3, dataB, scope, component.User as SocketGuildUser, component.User.Id);
                        await UpdateOrRespondAsync(component, embB, cmpB).ConfigureAwait(false);
                        break;
                    }

                    default:
                    {
                        // cal_menu_home/upcoming/categories/month/my/propose/manage/help — без параметров.
                        if (component.User is not SocketGuildUser user)
                        {
                            await RespondEphemeral(component, "Меню календаря доступно участникам сервера.").ConfigureAwait(false);
                            break;
                        }
                        var gid = component.GuildId ?? 0;
                        if (gid == 0)
                        {
                            await RespondEphemeral(component, "Не удалось определить сервер.").ConfigureAwait(false);
                            break;
                        }
                        var data2 = _store.GetOrAdd(gid);
                        var (emb, cmp) = BuildHeadView(head, data2, user);
                        await UpdateOrRespondAsync(component, emb, cmp).ConfigureAwait(false);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Cmd, $"[Calendar:menu] {cid}: {ex.GetType().Name}: {ex.Message}");
                await RespondEphemeral(component, "⚠️ Ошибка меню календаря. Подробности в логах.").ConfigureAwait(false);
            }
            return true;
        }

        /// <summary>Вьюха по head кнопки главного меню.</summary>
        private (Embed, MessageComponent) BuildHeadView(string head, CalendarGuildData data, SocketGuildUser user)
        {
            var isManager = IsManager(data, user);
            return head switch
            {
                "cal_menu_home" => CalendarMenuViews.HomeView(data, user, isManager),
                "cal_menu_upcoming" => CalendarMenuViews.UpcomingView(user.Guild.Id, data, user.Id),
                "cal_menu_categories" => CalendarMenuViews.CategoriesView(user.Guild.Id, data, user.Id),
                "cal_menu_month" => CalendarMenuViews.MonthPickerView(user.Guild.Id, data, user.Id),
                "cal_menu_my" => CalendarMenuViews.MySubsView(user.Guild.Id, data, user.Id),
                "cal_menu_propose" => CalendarMenuViews.ProposeInfoView(
                    user.Guild.Id, data, user.Id, isManager, HasApprover(user.Guild.Id, data)),
                "cal_menu_manage" => isManager
                    ? CalendarMenuViews.ManageView(user.Guild.Id, data)
                    : DeniedView("Управление календаря доступно менеджерам: администраторам, суперюзеру и списку из `/calendar managers add`."),
                _ => CalendarMenuViews.HelpView(user.Guild.Id),
            };
        }

        /// <summary>Вьюха по scope кнопки «назад». Scope может быть составным:
        /// «month:yyyy-MM» (список месяца) и «cat:key» (список категории) —
        // раньше любые кроме home/categories падали в справку (баг п.11/16.1).</summary>
        private (Embed, MessageComponent) BuildScopeView(ulong guildId, CalendarGuildData data, string scope, SocketGuildUser? user, ulong userId)
        {
            if (scope != "home" && user == null)
                return DeniedView("Меню календаря доступно участникам сервера.");
            switch (scope)
            {
                case "home":
                    return CalendarMenuViews.HomeView(data, user!, IsManager(data, user!));
                case "categories":
                    return CalendarMenuViews.CategoriesView(guildId, data, userId);
                case "upcoming":
                    return CalendarMenuViews.UpcomingView(guildId, data, userId);
                case "my":
                    return CalendarMenuViews.MySubsView(guildId, data, userId);
                case "month":
                case "month:":
                    // Старые сообщения без даты в scope — открываем текущий месяц.
                    return CalendarMenuViews.MonthPickerView(guildId, data, userId);
                case "cat":
                    // Старые сообщения со scope без ключа категории (баг Split(':')).
                    return CalendarMenuViews.CategoriesView(guildId, data, userId);
            }
            if (scope.StartsWith("month:", StringComparison.Ordinal)
                && TryParseYearMonth(scope[6..], out var backYear, out var backMonth))
                return CalendarMenuViews.MonthListView(guildId, data, backYear, backMonth, userId);
            if (scope.StartsWith("cat:", StringComparison.Ordinal)
                && CalendarMenuViews.CategoryFromKey(scope[4..]) is { } backCat)
                return CalendarMenuViews.CategoryListView(guildId, data, backCat, userId);
            return CalendarMenuViews.HelpView(guildId);
        }

        private static (Embed, MessageComponent) DeniedView(string text)
        {
            var eb = new EmbedBuilder().WithTitle("🚫 Недоступно").WithDescription(text).WithColor(new Color(0xB0, 0x30, 0x60));
            return (eb.Build(), new ComponentBuilder().Build());
        }

        /// <summary>Селект «Подробнее»: карточка события с кнопкой подписки и возвратом.</summary>
        private async Task HandleEventPickAsync(SocketMessageComponent component)
        {
            // cal_pick:<guildId>:<scope> — scope может быть составным («cat:bday»,
            // «month:2026-01»), поэтому склеиваем хвост обратно, а не берём только parts[2].
            var parts = component.Data.CustomId.Split(':');
            var guildId = ulong.TryParse(parts.ElementAtOrDefault(1), out var g) ? g : component.GuildId ?? 0;
            var scope = parts.Length > 2 ? string.Join(':', parts.Skip(2)) : "home";
            var eventId = component.Data.Values.FirstOrDefault();
            var e = _store.FindEvent(guildId, eventId ?? string.Empty);
            if (e == null)
            {
                await RespondEphemeral(component, "Событие не найдено — список мог устареть.").ConfigureAwait(false);
                return;
            }
            if (e.IsPrivate && e.CreatedBy != component.User.Id)
            {
                await RespondEphemeral(component, "Это личное событие — видно только его автору.").ConfigureAwait(false);
                return;
            }
            var occ = e.NextOccurrence(CalendarTime.NowLocal());
            if (occ == null)
            {
                await RespondEphemeral(component, "У события нет будущих наступлений.").ConfigureAwait(false);
                return;
            }
            var embed = CalendarViews.EventCard(_store.GetOrAdd(guildId), e, occ, component.User.Id);
            await UpdateOrRespondAsync(component, embed, CalendarMenuViews.CardComponents(guildId, e, component.User.Id, scope)).ConfigureAwait(false);
        }

        /// <summary>Селект месяца: список событий месяца.</summary>
        private async Task HandleMonthPickAsync(SocketMessageComponent component)
        {
            // cal_monthpick:<guildId>
            var parts = component.Data.CustomId.Split(':');
            var guildId = ulong.TryParse(parts.ElementAtOrDefault(1), out var g) ? g : component.GuildId ?? 0;
            var value = component.Data.Values.FirstOrDefault();
            if (!TryParseYearMonth(value, out var year, out var month))
            {
                await RespondEphemeral(component, "Не удалось определить месяц.").ConfigureAwait(false);
                return;
            }
            var data = _store.GetOrAdd(guildId);
            var (embed, components) = CalendarMenuViews.MonthListView(guildId, data, year, month, component.User.Id);
            await UpdateOrRespondAsync(component, embed, components).ConfigureAwait(false);
        }

        private static bool TryParseYearMonth(string? value, out int year, out int month)
        {
            year = 0; month = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var seg = value.Split('-');
            if (seg.Length != 2 || !int.TryParse(seg[0], out year) || !int.TryParse(seg[1], out month)) return false;
            return month >= 1 && month <= 12 && year >= CalendarConst.MinYear && year <= CalendarConst.MaxYear;
        }

        /// <summary>Обновление ephemeral-сообщения меню; фолбэк — новый ephemeral-ответ.</summary>
        private static async Task UpdateOrRespondAsync(SocketMessageComponent component, Embed embed, MessageComponent components)
        {
            try
            {
                await component.UpdateAsync(x =>
                {
                    x.Embed = embed;
                    x.Components = components;
                    x.Content = null;
                }).ConfigureAwait(false);
            }
            catch
            {
                try { await component.RespondAsync(embed: embed, components: components, ephemeral: true).ConfigureAwait(false); } catch { }
            }
        }

        // ---------- ЗАЯВКИ НА СОБЫТИЯ ----------

        /// <summary>customId кнопки решения по заявке: cal_app_accept/reject:&lt;guildId&gt;:&lt;appGuid&gt;.</summary>
        // ---------- ЗАЯВКИ НА СОБЫТИЯ ----------

        /// <summary>customId кнопки решения по заявке: cal_app_accept/reject:&lt;guildId&gt;:&lt;appGuid&gt;.</summary>
        public static string AppDecisionId(string action, ulong guildId, string appId)
            => $"{CalendarConst.CustomIdPrefix}_app_{action}:{guildId}:{appId}";

        private async Task HandleProposeAsync(SocketSlashCommand command, ulong guildId, CalendarGuildData data, SocketGuildUser user)
        {
            // Доверенный: приоритет у ключа ServerConfig, fallback — локальный ApprovalUserId.
            var cfgAdmin = _serverConfigResolver(guildId)?.CalendarApplicationAdminId ?? 0;
            var approver = cfgAdmin != 0 ? cfgAdmin : data.ApprovalUserId;
            if (approver == 0)
            {
                await command.RespondAsync(
                    "❌ Заявки пока не принимаются: не назначен доверенный. Попросите администратора настроить `/settings calendar_application_admin`.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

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
            if (!CalendarTime.IsValidDate(yearly ? CalendarTime.NowLocal().Year : year, month, day))
            {
                await command.RespondAsync($"❌ Неверная дата {day:00}.{month:00}{(yearly ? "" : $".{year}")}: такой день не существует.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var catRaw = GetString(sub, "category") ?? "other";
            var category = catRaw switch
            {
                "birthday" => CalendarCategory.Birthday,
                "holiday" => CalendarCategory.Holiday,
                "session" => CalendarCategory.Session,
                _ => CalendarCategory.Other,
            };

            var app = new CalendarApplication
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Title = title,
                Description = (GetString(sub, "description")?.Trim() ?? string.Empty) is { Length: > 0 } d ? (d.Length > 2000 ? d[..2000] : d) : string.Empty,
                Day = day,
                Month = month,
                Year = yearly ? 0 : year,
                Hour = time.Value.hour,
                Minute = time.Value.minute,
                Category = category,
                RequestorDiscordId = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
            };
            data.Applications.Add(app);
            _store.Update();

            // Карточка заявки доверенному в ЛС: кнопки принять/отклонить.
            var eb = AppCardEmbed(app, user, guildId);
            var components = new ComponentBuilder()
                .WithButton("✅ Принять", customId: AppDecisionId("accept", guildId, app.Id), style: ButtonStyle.Success)
                .WithButton("❌ Отклонить", customId: AppDecisionId("reject", guildId, app.Id), style: ButtonStyle.Danger)
                .Build();

            var client = _clientProvider();
            var approverUser = client?.GetUser(approver)
                ?? client?.Guilds.Select(g => g.GetUser(approver)).FirstOrDefault(u => u != null);
            if (approverUser == null)
            {
                // Доверенный недоступен (не в кэше) — заявку оставляем, но честно сообщаем.
                await command.RespondAsync(
                    "⚠️ Заявка сохранена, но доверенный сейчас недоступен для личных сообщений — решение будет позже.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }
            try
            {
                var dm = await approverUser.CreateDMChannelAsync().ConfigureAwait(false);
                await dm.SendMessageAsync(embed: eb, components: components, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Cmd, $"[Calendar:propose] DM доверенному {approver} не доставлен: {ex.GetType().Name}: {ex.Message}");
                await command.RespondAsync(
                    "⚠️ Заявка сохранена, но доверенному не удалось доставить личное сообщение — он увидит заявку позже.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            await command.RespondAsync(
                $"📨 Предложение «{app.Title}» отправлено доверенному. После решения вам придёт ответ в личные сообщения.",
                ephemeral: true).ConfigureAwait(false);
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:propose] guild={guildId} app={app.Id} «{app.Title}» by {user.Id} → approver={approver}");
        }

        /// <summary>
        /// Подача заявки на событие из ТГ-лички (без Discord-ID): сохраняет заявку
        /// и ставит карточку доверенному в личку Discord. Возвращает true, если заявка
        /// принята в очередь (доверенный настроен); false — доверенный не назначен.
        /// Ответ о недоступности доверенного — false с reason; ответ заявителю шлёт вызвавшая ТГ-сторона.
        /// </summary>
        public async Task<(bool Ok, string Reason)> SubmitTgApplicationAsync(
            ulong guildId, CalendarApplication app)
        {
            var data = _store.GetOrAdd(guildId);
            var cfgAdmin = _serverConfigResolver(guildId)?.CalendarApplicationAdminId ?? 0;
            var approver = cfgAdmin != 0 ? cfgAdmin : data.ApprovalUserId;
            if (approver == 0)
                return (false, "❌ Заявки пока не принимаются: не назначен доверенный.");

            // Анти-дубль: у того же заявителя есть нерешённая заявка с тем же названием.
            if (data.Applications.Any(a => a.RequestorTgChatId == app.RequestorTgChatId &&
                    string.Equals(a.Title.Trim(), app.Title.Trim(), StringComparison.OrdinalIgnoreCase)))
                return (false, "⚠️ Ваша заявка с таким названием уже на рассмотрении.");

            data.Applications.Add(app);
            _store.Update();

            var eb = AppCardEmbed(app, null, guildId);
            var components = new ComponentBuilder()
                .WithButton("✅ Принять", customId: AppDecisionId("accept", guildId, app.Id), style: ButtonStyle.Success)
                .WithButton("❌ Отклонить", customId: AppDecisionId("reject", guildId, app.Id), style: ButtonStyle.Danger)
                .Build();

            var client = _clientProvider();
            var approverUser = client?.GetUser(approver)
                ?? client?.Guilds.Select(g => g.GetUser(approver)).FirstOrDefault(u => u != null);
            if (approverUser == null)
            {
                BotLogger.Warn(LogCategory.Cmd, $"[Calendar:tg_propose] доверенный {approver} недоступен (guild={guildId} app={app.Id})");
                return (true, "⚠️ Заявка сохранена, но доверенный сейчас недоступен — решение будет позже.");
            }
            try
            {
                var dm = await approverUser.CreateDMChannelAsync().ConfigureAwait(false);
                await dm.SendMessageAsync(embed: eb, components: components, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Cmd, $"[Calendar:tg_propose] DM доверенному {approver} не доставлен: {ex.GetType().Name}: {ex.Message}");
                return (true, "⚠️ Заявка сохранена, но доверенному не удалось доставить личное сообщение — он увидит заявку позже.");
            }

            BotLogger.Info(LogCategory.Cmd, $"[Calendar:tg_propose] guild={guildId} app={app.Id} «{app.Title}» by tg:{app.RequestorTgChatId} → approver={approver}");
            return (true, $"📨 Предложение «{app.Title}» отправлено доверенному. После решения ответ придёт сюда.");
        }

        /// <summary>Карточка заявки для доверенного (и для ответа заявителю).</summary>
        private static Embed AppCardEmbed(CalendarApplication app, SocketUser? requestor, ulong guildId)
        {
            var eb = new EmbedBuilder()
                .WithTitle($"📨 Заявка на событие: {app.Title}")
                .WithColor(new Color(0x6A, 0x5A, 0xCD))
                .WithFooter($"Заявка {app.Id} · сервер {guildId} · подана {app.CreatedAtUtc:dd.MM HH:mm} UTC");

            var whenText = app.IsYearly
                ? $"ежегодно {app.Day:00}.{app.Month:00} в {app.Hour:00}:{app.Minute:00} ({CalendarTime.ZoneLabel})"
                : $"{app.Year:0000}-{app.Month:00}-{app.Day:00} в {app.Hour:00}:{app.Minute:00} ({CalendarTime.ZoneLabel})";
            eb.AddField("Когда", whenText);
            eb.AddField("Категория", CalendarViews.CategoryName(app.Category), inline: true);
            // Заявитель из ТГ (RequestorDiscordId == 0) — упоминания <@0> не существует.
            var who = requestor?.Mention
                ?? (app.RequestorDiscordId != 0
                    ? $"<@{app.RequestorDiscordId}>"
                    : $"Telegram: {(string.IsNullOrWhiteSpace(app.RequestorTgHandle) ? app.RequestorTgChatId.ToString() : "@" + app.RequestorTgHandle.TrimStart('@'))}");
            eb.AddField("Заявитель", who, inline: true);
            if (!string.IsNullOrWhiteSpace(app.Description))
                eb.AddField("Описание", app.Description.Length > 900 ? app.Description[..897] + "…" : app.Description);
            return eb.Build();
        }

        /// <summary>Кнопка решения по заявке (accept/reject) от доверенного.</summary>
        public async Task HandleAppDecisionButtonAsync(SocketMessageComponent component, string[] parts)
        {
            // cal_app_accept/reject:<guildId>:<appGuid>
            var action = parts[0].Substring("cal_app_".Length); // accept | reject
            if (!ulong.TryParse(parts.ElementAtOrDefault(1), out var guildId))
            {
                await RespondEphemeral(component, "Не удалось определить сервер.").ConfigureAwait(false);
                return;
            }
            var appId = parts.ElementAtOrDefault(2) ?? string.Empty;
            var data = _store.GetOrAdd(guildId);
            var app = data.Applications.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
            if (app == null)
            {
                await RespondEphemeral(component, "Заявка уже решена или удалена.").ConfigureAwait(false);
                return;
            }

            // Решать может только доверенный (приоритет ServerConfig, fallback локальный) и админ.
            var cfgAdmin = _serverConfigResolver(guildId)?.CalendarApplicationAdminId ?? 0;
            var approver = cfgAdmin != 0 ? cfgAdmin : data.ApprovalUserId;
            var user = component.User as SocketGuildUser;
            var isApprover = component.User.Id == approver;
            var isAdmin = user != null && (user.GuildPermissions.Administrator
                || (cfgAdmin == 0 && IsAdminOrSuper(user, _serverConfigResolver(guildId))));
            if (!isApprover && !isAdmin)
            {
                await RespondEphemeral(component, "Решение по заявке принимает только доверенный.").ConfigureAwait(false);
                return;
            }

            data.Applications.Remove(app);

            var replyToDiscord = app.RequestorDiscordId != 0;
            var replyText = action == "accept"
                ? $"✅ Событие «{app.Title}» было добавлено в календарь."
                : $"❌ Предложение добавить событие «{app.Title}» отклонено.";

            // Принято → создаём событие календаря.
            var created = (CalendarEvent?)null;
            if (action == "accept")
            {
                created = new CalendarEvent
                {
                    Id = GenerateId(data),
                    Title = app.Title,
                    Description = app.Description,
                    Day = app.Day,
                    Month = app.Month,
                    Year = app.Year,
                    Hour = app.Hour,
                    Minute = app.Minute,
                    Category = app.Category,
                    CreatedBy = app.RequestorDiscordId,
                    CreatedAtUtc = DateTime.UtcNow,
                };
                data.Events.Add(created);
            }
            _store.Update();

            // Ответ заявителю: Discord DM или ТГ-чат.
            if (replyToDiscord)
                await DmTextAsync(_clientProvider(), app.RequestorDiscordId, replyText).ConfigureAwait(false);
            if (app.RequestorTgChatId != 0)
            {
                var token = _serverConfigResolver(guildId)?.TelegramBotToken;
                var notifier = _telegramNotifierProvider();
                if (notifier != null && !string.IsNullOrWhiteSpace(token))
                    await notifier.SendChatTextAsync(token, app.RequestorTgChatId, replyText).ConfigureAwait(false);
            }

            // Обновляем сообщение доверенного: убираем кнопки, фиксируем решение.
            var decided = $"Решение: {(action == "accept" ? "✅ принято" : "❌ отклонено")} ({component.User.Username})";
            try
            {
                await component.UpdateAsync(x =>
                {
                    x.Embed = AppCardEmbed(app, null, guildId);
                    x.Content = decided;
                    x.Components = null;
                }).ConfigureAwait(false);
            }
            catch
            {
                await RespondEphemeral(component, decided).ConfigureAwait(false);
            }

            BotLogger.Info(LogCategory.Cmd, $"[Calendar:app:{action}] guild={guildId} app={app.Id} «{app.Title}» by {component.User.Id} event={created?.Id ?? "—"}");
        }

        /// <summary>Короткий текст в личку Discord (без embed), ошибки не роняют поток.</summary>
        private static async Task DmTextAsync(Discord.WebSocket.DiscordSocketClient? client, ulong userId, string text)
        {
            if (client == null) return;
            try
            {
                var user = client.GetUser(userId)
                    ?? client.Guilds.Select(g => g.GetUser(userId)).FirstOrDefault(u => u != null);
                if (user == null) return;
                var dm = await user.CreateDMChannelAsync().ConfigureAwait(false);
                await dm.SendMessageAsync(text, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Cmd, $"[Calendar:app] DM to {userId} failed: {ex.GetType().Name}: {ex.Message}");
            }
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
                    await RespondEphemeral(component, "Не удалось разобрать месяц. Нажмите «Сегодня».").ConfigureAwait(false);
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
            if (e.IsMirror)
            {
                // Зеркало /event: календарные напоминания не обслуживаются (EventOps шлёт свои
                // reminder1h + посты). Кнопка в карточке disable, но id мог остаться со старых
                // сообщений — отвечаем пояснением, а не молча.
                await RespondEphemeral(component, "🎫 Это событие Discord (/event) — напоминание за час приходит по логике события и подписки /event_notify. Календарная кнопка 🔔 для него не действует.").ConfigureAwait(false);
                return;
            }
            var userId = component.User.Id;
            // Цикл подписки кнопкой: нет → день → час → день+час → нет.
            var sub = e.FindSubscription(userId);
            var next = (sub is { HasAnyLead: true }) switch
            {
                false => new CalendarSubscription { DiscordId = userId, LeadDay = true },
                _ when sub!.LeadDay && !sub.LeadHour => new CalendarSubscription { DiscordId = userId, LeadHour = true },
                _ when sub.LeadHour && !sub.LeadDay => new CalendarSubscription { DiscordId = userId, LeadDay = true, LeadHour = true },
                _ => null, // день+час → отписка
            };
            e.Subscriptions.RemoveAll(s => s.Matches(userId, 0));
            if (next != null) e.Subscriptions.Add(next);
            _store.Update();

            // Перерисовываем кнопку 🔔 под карточкой, чтобы «Напоминание: нет» сразу
            // менялось на выбранный лид (замечание владельца 2025-12-10, п.6).
            // Не выходит (карточка удалена/старый токен) — остаётся ephemeral-тост.
            try
            {
                var occ2 = e.NextOccurrence(CalendarTime.NowLocal());
                var eb2 = occ2 != null
                    ? CalendarViews.EventCard(_store.TryGet(guildId)!, e, occ2, userId)
                    : null;
                await component.UpdateAsync(m =>
                {
                    m.Embed = eb2;
                    m.Components = CalendarViews.EventCardComponents(guildId, e, userId);
                }).ConfigureAwait(false);
            }
            catch
            {
                await RespondEphemeral(component, next != null
                    ? $"🔔 «{e.Title}»: напоминание {next.LeadLabel}."
                    : $"🔕 «{e.Title}»: напоминания отключены.").ConfigureAwait(false);
            }
            var toast = next != null
                ? $"🔔 «{e.Title}»: напоминание {next.LeadLabel}."
                : $"🔕 «{e.Title}»: напоминания отключены.";
            if (!component.HasResponded)
            {
                try { await component.RespondAsync(toast, ephemeral: true).ConfigureAwait(false); }
                catch { }
            }
            BotLogger.Info(LogCategory.Cmd, $"[Calendar:sub] guild={guildId} id={e.Id} user={userId} lead={next?.LeadLabel ?? "нет"}");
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

        /// <summary>Публичная сводка менеджеров (для кнопочного меню «Управление»).</summary>
        public static string FormatManagersPublic(CalendarGuildData data) => FormatManagers(data);

        private static string Trunc(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
