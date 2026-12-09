using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Discord;
using Discord.WebSocket;

namespace RPBot.Calendar
{
    /// <summary>
    /// Кнопочное меню календаря (дизайн files/calendar-redesign.md): главное меню,
    /// ближайшие (10), категории, выбор месяца, мои подписки, заявки, управление.
    /// Всё ephemeral; конвенция customId: cal_menu_* / cal_menu_ml:&lt;gid&gt;:&lt;yyyy-mm&gt;
    /// / селекты cal_pick:&lt;gid&gt;:&lt;scope&gt; и cal_monthpick:&lt;gid&gt;.
    /// </summary>
    public static class CalendarMenuViews
    {
        private static readonly Color AccentColor = new(0x6A, 0x5A, 0xCD);

        // ---------- customId ----------

        public const string IdHome = "cal_menu_home";
        public const string IdUpcoming = "cal_menu_upcoming";
        public const string IdCategories = "cal_menu_categories";
        public const string IdMonth = "cal_menu_month";
        public const string IdMy = "cal_menu_my";
        public const string IdPropose = "cal_menu_propose";
        public const string IdManage = "cal_menu_manage";

        public static string CategoryViewId(ulong guildId, CalendarCategory category)
            => $"cal_menu_cat:{guildId}:{CategoryKey(category)}";

        public static string MonthListViewId(ulong guildId, int year, int month)
            => $"cal_menu_ml:{guildId}:{year:D4}-{month:D2}";

        public static string BackId(ulong guildId, string scope)
            => $"cal_menu_back:{guildId}:{scope}";

        public static string PickId(ulong guildId, string scope)
            => $"cal_pick:{guildId}:{scope}";

        public static string MonthPickId(ulong guildId)
            => $"cal_monthpick:{guildId}";

        /// <summary>Ключ категории в customId.</summary>
        public static string CategoryKey(CalendarCategory category) => category switch
        {
            CalendarCategory.Birthday => "bday",
            CalendarCategory.Holiday => "holiday",
            CalendarCategory.Session => "session",
            _ => "other",
        };

        /// <summary>Категория из customId-ключа.</summary>
        public static CalendarCategory? CategoryFromKey(string? key) => key switch
        {
            "bday" => CalendarCategory.Birthday,
            "holiday" => CalendarCategory.Holiday,
            "session" => CalendarCategory.Session,
            "other" => CalendarCategory.Other,
            _ => null,
        };

        // ---------- ГЛАВНОЕ МЕНЮ ----------

        public static (Embed embed, MessageComponent component) HomeView(
            CalendarGuildData data, SocketGuildUser user, bool isManager)
        {
            var eb = new EmbedBuilder()
                .WithTitle("📅 Меню календаря")
                .WithColor(AccentColor)
                .WithDescription(
                    "Просмотр и подписки на события сервера. Время всех событий — **UTC+3** (московское).\n" +
                    "События Discord (/event) и ТГ-визарда попадают сюда автоматически.");
            if (data.ChannelId != 0)
                eb.WithFooter($"Канал анонсов: <#{data.ChannelId}>");

            var firstRow = new ComponentBuilder()
                .WithButton("⏰ Ближайшие", IdUpcoming, ButtonStyle.Primary, row: 0)
                .WithButton("📚 Категории", IdCategories, ButtonStyle.Secondary, row: 0)
                .WithButton("🗓 По месяцу", IdMonth, ButtonStyle.Secondary, row: 0)
                .WithButton("🔔 Мои подписки", IdMy, ButtonStyle.Secondary, row: 0)
                .WithButton("➕ Предложить событие", IdPropose, ButtonStyle.Success, row: 1)
                .WithButton(isManager ? "✏️ Управление" : "❓ Как это работает",
                    isManager ? IdManage : "cal_menu_help", ButtonStyle.Secondary, row: 1);
            if (isManager)
                firstRow.WithButton("❓ Как это работает", "cal_menu_help", ButtonStyle.Secondary, row: 2);

            return (eb.Build(), firstRow.Build());
        }

        // ---------- БЛИЖАЙШИЕ ----------

        public static (Embed embed, MessageComponent component) UpcomingView(
            ulong guildId, CalendarGuildData data, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var events = data.Events
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .Select(e => (e, occ: e.NextOccurrence(nowLocal)))
                .Where(x => x.occ != null)
                .OrderBy(x => x.occ!.LocalAt)
                .Take(10)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle("⏰ Ближайшие события")
                .WithColor(AccentColor)
                .WithFooter("Нажмите «Подробнее» — карточка с подпиской");

            if (events.Count == 0)
                eb.WithDescription("*Предстоящих событий нет.*");
            else
                eb.WithDescription(string.Join("\n", events.Select(x => EventLine(x.e, x.occ!, viewerId))));

            var comp = new ComponentBuilder();
            if (events.Count > 0)
                comp.WithSelectMenu(EventSelectMenu(guildId, "upcoming", events));
            comp.WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1);
            return (eb.Build(), comp.Build());
        }

        // ---------- КАТЕГОРИИ ----------

        public static (Embed embed, MessageComponent component) CategoriesView(ulong guildId, CalendarGuildData data, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var count = (CalendarCategory c) => data.Events
                .Where(e => e.Category == c && (!e.IsPrivate || e.CreatedBy == viewerId))
                .Count(e => e.NextOccurrence(nowLocal) != null || e.IsYearly);

            var eb = new EmbedBuilder()
                .WithTitle("📚 Категории событий")
                .WithColor(AccentColor)
                .WithDescription("Выберите категорию — покажем список и карточки с подпиской.");

            var comp = new ComponentBuilder()
                .WithButton($"🎂 Дни рождения ({count(CalendarCategory.Birthday)})", CategoryViewId(guildId, CalendarCategory.Birthday), ButtonStyle.Secondary)
                .WithButton($"🎉 Праздники ({count(CalendarCategory.Holiday)})", CategoryViewId(guildId, CalendarCategory.Holiday), ButtonStyle.Secondary)
                .WithButton($"🎲 Сессии ({count(CalendarCategory.Session)})", CategoryViewId(guildId, CalendarCategory.Session), ButtonStyle.Secondary)
                .WithButton($"📎 Другое ({count(CalendarCategory.Other)})", CategoryViewId(guildId, CalendarCategory.Other), ButtonStyle.Secondary)
                .WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 4)
                .Build();
            return (eb.Build(), comp);
        }

        public static (Embed embed, MessageComponent component) CategoryListView(
            ulong guildId, CalendarGuildData data, CalendarCategory category, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var events = data.Events
                .Where(e => e.Category == category)
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .Select(e => (e, occ: e.NextOccurrence(nowLocal)))
                .Where(x => x.occ != null || x.e.IsYearly)
                .OrderBy(x => x.occ?.LocalAt ?? DateTime.MaxValue)
                .Take(25)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle($"{CategoryBadgeWide(category)} {CalendarViews.CategoryName(category)} — список")
                .WithColor(AccentColor)
                .WithFooter("Подписка — кнопкой в карточке события");

            if (events.Count == 0)
                eb.WithDescription("*В этой категории пока ничего нет.*");
            else
                eb.WithDescription(string.Join("\n", events.Select(x => EventLine(x.e, x.occ, viewerId))));

            var comp = new ComponentBuilder();
            if (events.Count > 0)
                comp.WithSelectMenu(EventSelectMenu(guildId, $"cat:{CategoryKey(category)}", events));
            comp.WithButton("📚 Категории", BackId(guildId, "categories"), ButtonStyle.Secondary, row: 1);
            comp.WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1);
            return (eb.Build(), comp.Build());
        }

        // ---------- МЕСЯЦЫ ----------

        /// <summary>Список событий конкретного месяца (+ ◀ ▶ Сегодня).</summary>
        public static (Embed embed, MessageComponent component) MonthListView(
            ulong guildId, CalendarGuildData data, int year, int month, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var events = data.Events
                .Where(e => e.Month == month)
                .Where(e => e.IsYearly || e.Year == year)
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .Select(e => (e, occ: new CalendarOccurrence(
                    e.IsYearly
                        ? new DateTime(year, e.Month, e.Day, e.Hour, e.Minute, 0)
                        : new DateTime(e.Year, e.Month, e.Day, e.Hour, e.Minute, 0), "")))
                .OrderBy(x => x.occ.LocalAt)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle($"🗓 {CalendarTime.MonthName(month)} {year}")
                .WithColor(AccentColor)
                .WithFooter("Подписка — через «Подробнее» в карточке события");

            if (events.Count == 0)
                eb.WithDescription("*В этом месяце событий нет.*");
            else
                eb.WithDescription(string.Join("\n", events.Select(x => EventLine(x.e, x.occ, viewerId))));

            var comp = new ComponentBuilder();
            if (events.Count > 0)
                comp.WithSelectMenu(EventSelectMenu(guildId, "month", events));
            comp.WithButton("◀️", CalendarViews.NavId(guildId, "prev", year, month), ButtonStyle.Secondary, row: 1);
            comp.WithButton("Сегодня", CalendarViews.NavId(guildId, "today", 0, 0), ButtonStyle.Secondary, row: 1);
            comp.WithButton("▶️", CalendarViews.NavId(guildId, "next", year, month), ButtonStyle.Secondary, row: 1);
            comp.WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 2);
            return (eb.Build(), comp.Build());
        }

        public static (Embed embed, MessageComponent component) MonthPickerView(ulong guildId, CalendarGuildData data, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var visible = data.Events
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .ToList();

            var menu = new SelectMenuBuilder()
                .WithCustomId(MonthPickId(guildId))
                .WithPlaceholder("Выберите месяц…")
                .WithMinValues(1)
                .WithMaxValues(1);

            for (var year = nowLocal.Year; year <= nowLocal.Year + 1; year++)
            for (var month = 1; month <= 12; month++)
            {
                var cnt = visible.Count(e => e.Month == month && (e.IsYearly || e.Year == year));
                menu.AddOption($"{CalendarTime.MonthName(month)} {year}", $"{year:D4}-{month:D2}",
                    cnt > 0 ? $"Событий: {cnt}" : "Событий нет");
            }

            var eb = new EmbedBuilder()
                .WithTitle("🗓 Календарь по месяцам")
                .WithColor(AccentColor)
                .WithDescription("Выберите месяц из списка — покажу его события.");

            var comp = new ComponentBuilder()
                .WithSelectMenu(menu)
                .WithButton("📅 Текущий месяц", MonthListViewId(guildId, nowLocal.Year, nowLocal.Month), ButtonStyle.Primary, row: 1)
                .WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1)
                .Build();
            return (eb.Build(), comp);
        }

        // ---------- МОИ ПОДПИСКИ ----------

        public static (Embed embed, MessageComponent component) MySubsView(
            ulong guildId, CalendarGuildData data, ulong viewerId)
        {
            var nowLocal = CalendarTime.NowLocal();
            var mine = data.Events
                .Where(e => e.CreatedBy == viewerId || e.IsSubscribed(viewerId))
                .Select(e => (e, occ: e.NextOccurrence(nowLocal), sub: e.FindSubscription(viewerId)))
                .OrderBy(x => x.occ != null ? 0 : 1)
                .ThenBy(x => x.occ?.LocalAt ?? DateTime.MaxValue)
                .Take(25)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle("🔔 Мои события и подписки")
                .WithColor(AccentColor)
                .WithFooter("Изменить напоминание — откройте карточку");

            if (mine.Count == 0)
                eb.WithDescription("Вы ничего не создали и ни на что не подписаны.");
            else
            {
                var lines = new List<string>();
                foreach (var (e, occ, sub) in mine)
                {
                    var when = occ != null ? CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly) : "наступлений нет";
                    var role = e.CreatedBy == viewerId ? "автор" : "подписчик";
                    if (e.IsMirror)
                    {
                        // Зеркало /event: календарные напоминания не действуют — работает логика событий.
                        lines.Add($"**{Trim(e.Title, 60)}** {SourceBadgeMirror} `ID {e.Id}`\n" +
                                  $"🕐 {when} · роль: {role}\n" +
                                  $"└ 🎫 Это событие Discord (/event): напоминание за час приходит по его логике, кнопка 🔔 календаря не нужна.");
                    }
                    else
                    {
                        var lead = sub is { HasAnyLead: true } ? sub.LeadLabel : "нет";
                        lines.Add($"**{Trim(e.Title, 60)}** `ID {e.Id}`\n" +
                                  $"🕐 {when} · роль: {role} · 🔔 напоминание: {lead}");
                    }
                }
                eb.WithDescription(string.Join("\n", lines));
            }

            var comp = new ComponentBuilder();
            if (mine.Count > 0)
                comp.WithSelectMenu(EventSelectMenu(guildId, "my", mine.Select(x => (x.e, x.occ)).ToList()));
            comp.WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1);
            return (eb.Build(), comp.Build());
        }

        // ---------- ЗАЯВКИ / СПРАВКА / УПРАВЛЕНИЕ ----------

        public static (Embed embed, MessageComponent component) ProposeInfoView(
            ulong guildId, CalendarGuildData data, ulong viewerId, bool isManager, bool hasApprover)
        {
            var eb = new EmbedBuilder()
                .WithTitle("➕ Предложить событие")
                .WithColor(AccentColor);

            if (isManager)
            {
                eb.WithDescription(
                    "Вы менеджер календаря — создавайте события напрямую:\n" +
                    "`/calendar add` — добавить событие в календарь.");
            }
            else if (!hasApprover)
            {
                eb.WithDescription(
                    "Сейчас заявки не принимаются: не назначен доверенный, который их рассматривает.\n" +
                    "Попросите администратора настроить `/settings calendar_application_admin`.");
            }
            else
            {
                eb.WithDescription(
                    "Предложите событие — его рассмотрит доверенное лицо и решит, добавлять ли его в календарь.\n" +
                    "`/calendar propose` — подать заявку (название, дата, время, категория).\n\n" +
                    "После решения вам придёт ответ в личные сообщения: событие добавлено или предложено отклонить.");
            }

            var comp = new ComponentBuilder()
                .WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary)
                .Build();
            return (eb.Build(), comp);
        }

        public static (Embed embed, MessageComponent component) ManageView(
            ulong guildId, CalendarGuildData data)
        {
            var nowLocal = CalendarTime.NowLocal();
            var managers = CalendarCommands.FormatManagersPublic(data);
            var upcoming = data.Events.Count(e => e.NextOccurrence(nowLocal) != null || e.IsYearly);

            var eb = new EmbedBuilder()
                .WithTitle("✏️ Управление календарём")
                .WithColor(AccentColor)
                .WithDescription(
                    "**Команды менеджера:**\n" +
                    "`/calendar add` — добавить событие\n" +
                    "`/calendar edit` id — изменить\n" +
                    "`/calendar delete` id — удалить\n" +
                    "`/calendar managers` add/remove/list — список менеджеров (админ)\n" +
                    "`/calendar channel` #канал — канал анонсов (админ)\n\n" +
                    $"**Событий всего:** {data.Events.Count} (активных {upcoming})\n" +
                    $"**Менеджеры:** {managers}" +
                    (data.ChannelId != 0 ? $"\n**Канал анонсов:** <#{data.ChannelId}>" : ""));

            var comp = new ComponentBuilder()
                .WithButton("🗓 По месяцу", IdMonth, ButtonStyle.Secondary)
                .WithButton("📚 Категории", IdCategories, ButtonStyle.Secondary)
                .WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1)
                .Build();
            return (eb.Build(), comp);
        }

        public static (Embed embed, MessageComponent component) HelpView(ulong guildId)
        {
            var eb = new EmbedBuilder()
                .WithTitle("❓ Календарь — как пользоваться")
                .WithColor(AccentColor)
                .WithDescription(
                    "**Просмотр:** «⏰ Ближайшие», «📚 Категории» или «🗓 По месяцу» — всё на кнопках.\n" +
                    "**Подписка:** откройте карточку события «Подробнее» и жмите кнопку 🔔 — цикл: «нет» → «за день» → «за час» → «за день и час» → «нет».\n" +
                    "**Напоминание** придёт в личные сообщения Discord в выбранное время (за 24 ч и/или за 1 ч до начала).\n" +
                    "**Пост «сегодня — событие»** публикуется в канал анонсов в момент начала (подписка не нужна).\n" +
                    "**Своё событие:** предложите через `/calendar propose` — его рассмотрит доверенный, ответ придёт в личку.\n" +
                    "**События 🎫 /event Discord и ТГ-визарда** попадают сюда автоматически (бейдж 🎫): напоминание за час у них — по логике события (`/event_notify`), календарная кнопка 🔔 для них не действует.");

            var comp = new ComponentBuilder()
                .WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary)
                .Build();
            return (eb.Build(), comp);
        }

        // ---------- КАРТОЧКА СОБЫТИЯ (из меню) ----------

        /// <summary>Компоненты карточки из меню: кнопка цикла подписки + «Назад к списку». Для зеркал /event — пояснение вместо кнопки.</summary>
        public static MessageComponent CardComponents(ulong guildId, CalendarEvent e, ulong viewerId, string scope)
        {
            var rows = new ComponentBuilder();
            if (e.IsMirror)
            {
                rows.WithButton("🎫 Напоминания — по логике события", "cal_sub_mirror", ButtonStyle.Secondary, disabled: true);
            }
            else
            {
                var sub = e.FindSubscription(viewerId);
                var label = sub is { HasAnyLead: true } ? $"🔔 Напоминание: {sub.LeadLabel}" : "🔔 Напоминание: нет";
                rows.WithButton(label, CalendarViews.SubId(guildId, e.Id),
                    style: sub is { HasAnyLead: true } ? ButtonStyle.Secondary : ButtonStyle.Primary);
            }
            rows.WithButton("⬅️ К списку", BackId(guildId, scope), ButtonStyle.Secondary, row: 1);
            rows.WithButton("🏠 В меню", BackId(guildId, "home"), ButtonStyle.Secondary, row: 1);
            return rows.Build();
        }

        // ---------- СЕЛЕКТЫ ----------

        /// <summary>SelectMenu «Подробнее» для списка событий (value = ID события).</summary>
        public static SelectMenuBuilder EventSelectMenu(
            ulong guildId, string scope, List<(CalendarEvent e, CalendarOccurrence? occ)> events)
        {
            var menu = new SelectMenuBuilder()
                .WithCustomId(PickId(guildId, scope))
                .WithPlaceholder("Подробнее о событии…")
                .WithMinValues(1)
                .WithMaxValues(1);
            foreach (var (e, occ) in events.Take(25))
            {
                var when = occ != null ? $"{occ.LocalAt:dd.MM} {occ.LocalAt:HH:mm}" : $"{e.Day:00}.{e.Month:00} ♻";
                menu.AddOption(Trim(e.Title, 90), e.Id, $"{when} · {CalendarViews.CategoryName(e.Category)}");
            }
            return menu;
        }

        // ---------- ХЕЛПЕРЫ ----------

        /// <summary>Строка списка: бейдж/название/дата/ID + статус подписки зрителя.</summary>
        public static string EventLine(CalendarEvent e, CalendarOccurrence occ, ulong viewerId)
        {
            var sb = new StringBuilder();
            sb.Append(FormatWhen(e, occ)).Append(" — **").Append(Trim(e.Title, 60)).Append("**");
            if (e.Category != CalendarCategory.Other) sb.Append(' ').Append(CalendarViews.CategoryBadge(e.Category));
            if (e.IsMirror) sb.Append(' ').Append(SourceBadgeMirror);
            sb.Append(" · `ID ").Append(e.Id).Append('`');
            var sub = viewerId != 0 ? e.FindSubscription(viewerId) : null;
            sb.Append('\n').Append(" └ 🔔 напоминание: ").Append(sub is { HasAnyLead: true } ? sub.LeadLabel : "нет");
            return sb.ToString();
        }

        /// <summary>Бейдж зеркальной записи: событие создано через /event или ТГ-визард; напоминания — по логике событий.</summary>
        public const string SourceBadgeMirror = "🎫";

        private static string FormatWhen(CalendarEvent e, CalendarOccurrence occ)
        {
            var date = e.IsYearly ? $"{occ.LocalAt.Day:00}.{occ.LocalAt.Month:00} ♻" : $"{occ.LocalAt:dd.MM.yyyy}";
            return $"{date} {occ.LocalAt:HH:mm}";
        }

        private static string CategoryBadgeWide(CalendarCategory category) => category switch
        {
            CalendarCategory.Birthday => "🎂",
            CalendarCategory.Holiday => "🎉",
            CalendarCategory.Session => "🎲",
            _ => "📎",
        };

        /// <summary>Публичная сводка менеджеров для карточки управления.</summary>
        public static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
