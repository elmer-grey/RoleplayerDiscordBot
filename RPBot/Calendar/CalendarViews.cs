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
        /// Embed месяца: события текстовым списком + кнопки ◀️ ▶️ Сегодня.
        /// Сетка-кодблок заменена списком (перенос строк сохраняется, чище в ТГ-зеркале).
        /// Приватные события чужие — скрыты.
        /// </summary>
        public static (Embed embed, MessageComponent component) MonthView(
            ulong guildId, CalendarGuildData data, int year, int month, ulong viewerId, SocketUser? viewer)
        {
            var monthEvents = data.Events
                .Where(e => e.Month == month)
                .Where(e => e.IsYearly || e.Year == year)
                .Where(e => e.VisibleInYear(year))
                .Where(e => !e.IsPrivate || e.CreatedBy == viewerId)
                .Select(e => (e, LocalDate: e.IsYearly ? new DateTime(year, e.Month, e.Day) : new DateTime(e.Year, e.Month, e.Day, e.Hour, e.Minute, 0)))
                .OrderBy(x => x.LocalDate)
                .ToList();

            var eb = new EmbedBuilder()
                .WithTitle($"📅 Календарь — {CalendarTime.MonthName(month)} {year}")
                .WithColor(AccentColor)
                .WithFooter($"Время событий: {CalendarTime.ZoneLabel} (московское)");

            if (monthEvents.Count == 0)
            {
                eb.WithDescription("*В этом месяце событий нет.*");
            }
            else
            {
                const int maxEventFields = 12;
                foreach (var (e, local) in monthEvents.Take(maxEventFields))
                {
                    var name = $"{local.Day:00}.{local.Month:00}" + (e.IsYearly ? " ♻️" : "") + (e.IsPrivate ? " 🔒" : "") + (e.Category != CalendarCategory.Other ? " " + CategoryBadge(e.Category) : "");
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
                    value.Append($"\n`ID {e.Id}` · {(e.IsSubscribed(viewerId) ? "🔔 вы подписаны" : "🔔 подписка в карточке")}");
                    eb.AddField(name, value.ToString());
                }

                if (monthEvents.Count > maxEventFields)
                    eb.AddField("…", $"и ещё {monthEvents.Count - maxEventFields} событий — /calendar list");

                if (viewer != null && data.Managers.Contains(viewer.Id))
                    eb.AddField("\u200b", "Ты указан менеджером календаря — можешь добавлять и изменять события.");
            }

            var navRow = new ComponentBuilder()
                .WithButton("◀️", customId: NavId(guildId, "prev", year, month), style: ButtonStyle.Secondary)
                .WithButton("Сегодня", customId: NavId(guildId, "today", 0, 0), style: ButtonStyle.Secondary)
                .WithButton("▶️", customId: NavId(guildId, "next", year, month), style: ButtonStyle.Secondary)
                .Build();

            return (eb.Build(), navRow);
        }

        /// <summary>Короткий значок категории для заголовка поля.</summary>
        public static string CategoryBadge(CalendarCategory category) => category switch
        {
            CalendarCategory.Birthday => "🎂",
            CalendarCategory.Holiday => "🎉",
            CalendarCategory.Session => "🎲",
            _ => string.Empty,
        };

        /// <summary>Название категории по-русски.</summary>
        public static string CategoryName(CalendarCategory category) => category switch
        {
            CalendarCategory.Birthday => "День рождения",
            CalendarCategory.Holiday => "Праздник",
            CalendarCategory.Session => "Игровая сессия",
            _ => "Другое",
        };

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

            if (e.IsMirror)
                eb.AddField("Источник", "🎫 Событие Discord или ТГ-визарда.\nКалендарные напоминания не действуют — напоминание за час приходит по логике события; пост «сегодня — событие» календарь также не публикует. Подробности и подписка — `/event_notify`.", inline: false);

            if (!string.IsNullOrWhiteSpace(e.Description))
                eb.AddField("Описание", Truncate(e.Description, 900));

            if (e.CreatedBy != 0)
                eb.AddField("Автор", $"<@{e.CreatedBy}>", inline: true);

            var subscribed = viewerId != 0 && e.IsSubscribed(viewerId);
            eb.WithFooter(subscribed
                ? "🔔 Подписка активна — окно в карточке"
                : "🔔 Подписка — кнопкой в карточке");

            if (!string.IsNullOrWhiteSpace(e.ImageUrl))
                eb.WithImageUrl(e.ImageUrl);

            return eb.Build();
        }

        /// <summary>Кнопка цикла подписки под карточкой события: нет → день → час → день+час → нет. Для зеркал /event disable.</summary>
        public static MessageComponent EventCardComponents(ulong guildId, CalendarEvent e, ulong viewerId)
        {
            if (e.IsMirror)
            {
                return new ComponentBuilder()
                    .WithButton("🎫 Напоминания — по логике события", customId: "cal_sub_mirror", ButtonStyle.Secondary, disabled: true)
                    .Build();
            }
            var sub = e.FindSubscription(viewerId);
            var label = sub is { HasAnyLead: true } ? $"🔔 Напоминание: {sub.LeadLabel}" : "🔔 Напоминание: нет";
            return new ComponentBuilder()
                .WithButton(label, customId: SubId(guildId, e.Id), style: sub is { HasAnyLead: true } ? ButtonStyle.Secondary : ButtonStyle.Primary)
                .Build();
        }

        /// <summary>Публичный текст поста «сегодня — событие» для Telegram-канала.</summary>
        public static string TelegramReminderText(CalendarEvent e, CalendarOccurrence occ, string guildName)
        {
            var sb = new StringBuilder();
            sb.Append($"📅 Сегодня — «{e.Title}»\n");
            sb.Append($"🕐 {CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly)}\n");
            if (!string.IsNullOrWhiteSpace(e.Description))
                sb.Append(Truncate(e.Description, 350)).Append('\n');
            sb.Append($"🗓 Сервер: {guildName}");
            return sb.ToString();
        }

        /// <summary>Персональный текст напоминания для личного чата ТГ.</summary>
        public static string TelegramPersonalText(CalendarEvent e, CalendarOccurrence occ, string prefix)
        {
            var sb = new StringBuilder();
            sb.Append($"{prefix} — «{e.Title}»\n");
            sb.Append($"🕐 {CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly)}\n");
            if (!string.IsNullOrWhiteSpace(e.Description))
                sb.Append(Truncate(e.Description, 350)).Append('\n');
            sb.Append($"`ID {e.Id}`");
            return sb.ToString();
        }

        private static string Truncate(string s, int max)
            => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
