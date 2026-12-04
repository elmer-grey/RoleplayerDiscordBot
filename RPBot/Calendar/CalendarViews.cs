using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Discord;
using Discord.WebSocket;

namespace RPBot.Calendar
{
    /// <summary>
    /// Рендеринг embed'ов календаря: сетка месяца с навигацией, списки событий, карточки.
    /// Приватные события показываются только их автору — фильтрация по viewerId во всех вьюхах.
    /// </summary>
    public static class CalendarViews
    {
        private static readonly Color AccentColor = new(0x6A, 0x5A, 0xCD);

        /// <summary>customId кнопки навигации.</summary>
        public static string NavId(ulong guildId, string action, int year, int month)
            => $"cal_{action}:{guildId}:{year:D4}-{month:D2}";

        /// <summary>customId кнопки подписки/отписки на событие.</summary>
        public static string SubId(ulong guildId, string eventId)
            => $"cal_sub:{guildId}:{eventId}";

        /// <summary>
        /// Embed сетки месяца: «настенные» дни Пн..Вс, маркер • у дней с событиями,
        /// список событий месяца ниже. Приватные события чужие — скрыты.
        /// </summary>
        public static (Embed embed, MessageComponent component) MonthView(
            ulong guildId, CalendarGuildData data, int year, int month, ulong viewerId, SocketUser? viewer)
        {
            var monthEvents = data.Events
                .Where(e => e.Month == month)
                .Where(e => e.IsYearly || e.Year == year)
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .Select(e => (e, LocalDate: e.IsYearly ? new DateTime(year, e.Month, e.Day) : new DateTime(e.Year, e.Month, e.Day, e.Hour, e.Minute, 0)))
                .OrderBy(x => x.LocalDate)
                .ToList();

            var eventsByDay = monthEvents
                .GroupBy(x => x.LocalDate.Day)
                .ToDictionary(g => g.Key, g => g.Count());

            var sb = new StringBuilder();
            sb.AppendLine("```");
            sb.Append(" Пн  Вт  Ср  Чт  Пт  Сб  Вс").AppendLine();
            sb.Append("────────────────────────────").AppendLine();

            var first = new DateTime(year, month, 1);
            var startCol = ((int)first.DayOfWeek + 6) % 7; // Пн=0
            var cells = startCol + DateTime.DaysInMonth(year, month);
            var rows = (cells + 6) / 7;

            for (var r = 0; r < rows; r++)
            {
                var line = new StringBuilder();
                for (var c = 0; c < 7; c++)
                {
                    var cellIndex = r * 7 + c;
                    if (cellIndex < startCol || cellIndex >= cells)
                    {
                        line.Append("     ");
                        continue;
                    }
                    var day = cellIndex - startCol + 1;
                    var marker = eventsByDay.ContainsKey(day) ? "•" : " ";
                    line.Append($"{day,3}{marker} ");
                }
                sb.AppendLine(line.ToString().TrimEnd());
            }
            sb.Append("```");

            var title = $"📅 Календарь — {CalendarTime.MonthName(month)} {year}";
            var embed = new EmbedBuilder()
                .WithTitle(title)
                .WithColor(AccentColor)
                .WithDescription(sb.ToString())
                .WithFooter($"Время событий: {CalendarTime.ZoneLabel} (московское). • — день с событиями");

            // Список событий месяца — не более 12 полей, чтобы embed не разросся.
            const int maxEventFields = 12;
            foreach (var (e, local) in monthEvents.Take(maxEventFields))
            {
                var name = $"{local.Day:00}.{local.Month:00}" + (e.IsYearly ? " ♻️" : "") + (e.IsPrivate ? " 🔒" : "");
                var value = new StringBuilder();
                value.Append($"**{e.Title}** — ");
                if (e.IsYearly)
                    value.Append($"{local.Day:00}.{local.Month:00} ").Append($"{e.Hour:00}:{e.Minute:00}");
                else
                    value.Append(CalendarTime.FormatWithZone(local, yearly: false));
                if (!string.IsNullOrWhiteSpace(e.Description))
                {
                    var desc = e.Description;
                    if (desc.Length > 80) desc = desc[..77] + "…";
                    value.Append('\n').Append(desc);
                }
                value.Append($"\n`ID {e.Id}` · {(e.Subscribers.Contains(viewerId) ? "🔔 вы подписаны" : "🔔 /calendar notify " + e.Id)}");
                embed.AddField(name, value.ToString());
            }

            if (monthEvents.Count == 0)
                embed.AddField("События", "*В этом месяце событий нет. Добавить: `/calendar add`*");
            else if (monthEvents.Count > maxEventFields)
                embed.AddField("…", $"и ещё {monthEvents.Count - maxEventFields} событий — подробнее: `/calendar list`");

            if (viewer != null && data.Managers.Contains(viewer.Id))
                embed.AddField("\u200b", "Ты указан менеджером календаря — можешь добавлять и изменять события.");

            var navRow = new ComponentBuilder()
                .WithButton("◀️", customId: NavId(guildId, "prev", year, month), style: ButtonStyle.Secondary)
                .WithButton("Сегодня", customId: NavId(guildId, "today", 0, 0), style: ButtonStyle.Secondary)
                .WithButton("▶️", customId: NavId(guildId, "next", year, month), style: ButtonStyle.Secondary)
                .Build();

            return (embed.Build(), navRow);
        }

        /// <summary>Embed карточки события (используется в ответе add и в напоминаниях).</summary>
        public static Embed EventCard(CalendarGuildData data, CalendarEvent e, CalendarOccurrence occ, ulong viewerId, string? prependText = null)
        {
            var eb = new EmbedBuilder()
                .WithTitle((e.IsPrivate ? "🔒 " : "") + e.Title)
                .WithColor(e.IsPrivate ? new Color(0xB0, 0x30, 0x60) : AccentColor);

            if (!string.IsNullOrWhiteSpace(prependText))
                eb.WithDescription(prependText);

            var timeText = CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly);
            var fields = new StringBuilder()
                .Append($"🕐 {timeText} | `ID {e.Id}`")
                .Append(e.IsYearly ? " ♻️ ежегодное" : "")
                .ToString();
            eb.AddField("Когда", fields);

            if (!string.IsNullOrWhiteSpace(e.Description))
                eb.AddField("Описание", Truncate(e.Description, 900));

            if (e.CreatedBy != 0)
                eb.AddField("Автор", $"<@{e.CreatedBy}>", inline: true);

            var subscribed = viewerId != 0 && e.Subscribers.Contains(viewerId);
            eb.WithFooter(subscribed
                ? "🔔 Напоминание за день включено"
                : "🔔 Напоминание за день: /calendar notify " + e.Id);

            if (!string.IsNullOrWhiteSpace(e.ImageUrl))
                eb.WithImageUrl(e.ImageUrl);

            return eb.Build();
        }

        /// <summary>Кнопка подписки под карточкой события.</summary>
        public static MessageComponent EventCardComponents(ulong guildId, CalendarEvent e, ulong viewerId)
        {
            var subscribed = e.Subscribers.Contains(viewerId);
            return new ComponentBuilder()
                .WithButton(subscribed ? "🔕 Отписаться от напоминания" : "🔔 Напомнить за день",
                    customId: SubId(guildId, e.Id), style: subscribed ? ButtonStyle.Secondary : ButtonStyle.Primary)
                .Build();
        }

        /// <summary>Публичный текст напоминания для Telegram-канала.</summary>
        public static string TelegramReminderText(CalendarEvent e, CalendarOccurrence occ, string guildName)
        {
            var sb = new StringBuilder();
            sb.Append($"📅 Обратный отсчёт: через день — «{e.Title}»\n");
            sb.Append($"🕐 {CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly)}\n");
            if (!string.IsNullOrWhiteSpace(e.Description))
                sb.Append(Truncate(e.Description, 350)).Append('\n');
            sb.Append($"🗓 Сервер: {guildName}");
            return sb.ToString();
        }

        private static string Truncate(string s, int max)
            => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
