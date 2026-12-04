using System;
using System.Collections.Generic;
using System.Linq;

namespace RPBot.Calendar
{
    /// <summary>
    /// Событие календаря сервера. Время хранится в "настенном" формате UTC+3
    /// (московское время, фиксированный пояс без перехода на летнее/зимнее время).
    /// </summary>
    public sealed class CalendarEvent
    {
        /// <summary>Короткий человекочитаемый ID (4 симв. A-Z2-9), по нему работают /calendar edit и /calendar delete.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Название события.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Описание события (необязательно).</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>День (1-31) локального времени UTC+3.</summary>
        public int Day { get; set; }

        /// <summary>Месяц (1-12) локального времени UTC+3.</summary>
        public int Month { get; set; }

        /// <summary>
        /// Год события в UTC+3. 0 = ежегодное событие («праздник» без года) —
        /// напоминание срабатывает каждый год в тот же месяц/день.
        /// </summary>
        public int Year { get; set; }

        /// <summary>Час (0-23) локального времени UTC+3.</summary>
        public int Hour { get; set; }

        /// <summary>Минута (0-59) локального времени UTC+3.</summary>
        public int Minute { get; set; }

        /// <summary>Личное событие: не показывается в общем календаре и списке, доступно только автору.</summary>
        public bool IsPrivate { get; set; }

        /// <summary>Ссылка на картинку события (Discord CDN или другой публичный URL).</summary>
        public string ImageUrl { get; set; } = string.Empty;

        /// <summary>Discord ID автора события.</summary>
        public ulong CreatedBy { get; set; }

        /// <summary>Момент создания (UTC).</summary>
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Discord ID пользователей, подписанных на напоминание за день до события.</summary>
        public List<ulong> Subscribers { get; set; } = new();

        /// <summary>
        /// Маркер «напоминание за это наступление уже отправлено» — ключ в формате "yyyy-MM-dd"
        /// (локальная дата наступления). Для ежегодных событий меняется каждый год.
        /// </summary>
        public string LastReminderKey { get; set; } = string.Empty;

        public bool IsYearly => Year == 0;

        /// <summary>
        /// Дата+время ближайшего наступления события (локальное "настенное" UTC+3).
        /// Для прошедших одноразовых событий — null.
        /// </summary>
        public CalendarOccurrence? NextOccurrence(DateTime nowLocal)
        {
            if (Day < 1 || Day > 31 || Month < 1 || Month > 12 || Hour < 0 || Hour > 23 || Minute < 0 || Minute > 59)
                return null;

            if (IsYearly)
            {
                // Ежегодное: ближайший год (текущий или следующий), в котором дата существует (29.02 — только високосные).
                var baseYear = nowLocal.Year;
                for (var y = baseYear; y <= baseYear + 1; y++)
                {
                    if (!CalendarTime.IsValidDate(y, Month, Day)) continue;
                    var dt = new DateTime(y, Month, Day, Hour, Minute, 0);
                    if (dt >= nowLocal.AddMinutes(-CalendarConst.OccurrenceGraceMinutes))
                        return new CalendarOccurrence(dt, $"{dt:yyyy-MM-dd}");
                }
                return null;
            }

            var fixedAt = new DateTime(Year, Month, Day, Hour, Minute, 0, DateTimeKind.Unspecified);
            if (fixedAt < nowLocal.AddMinutes(-CalendarConst.OccurrenceGraceMinutes))
                return null;
            return new CalendarOccurrence(fixedAt, $"{fixedAt:yyyy-MM-dd}");
        }
    }

    /// <summary>Конкретное наступление события: время (локальное UTC+3) и ключ для маркеров напоминаний.</summary>
    public sealed record CalendarOccurrence(DateTime LocalAt, string Key);

    /// <summary>Настройки и события календаря одной гильдии.</summary>
    public sealed class CalendarGuildData
    {
        /// <summary>Discord ID канала, в который публикуются анонсы и напоминания календаря (0 — не задан).</summary>
        public ulong ChannelId { get; set; }

        /// <summary>Discord ID пользователей с правами управления событиями (сверх админа и суперюзера).</summary>
        public List<ulong> Managers { get; set; } = new();

        /// <summary>Discord ID ролей с правами управления событиями.</summary>
        public List<ulong> ManagerRoleIds { get; set; } = new();

        /// <summary>События гильдии.</summary>
        public List<CalendarEvent> Events { get; set; } = new();
    }

    /// <summary>Корень JSON-хранилища календаря (Data/calendar.json).</summary>
    public sealed class CalendarState
    {
        public Dictionary<ulong, CalendarGuildData> Guilds { get; set; } = new();
    }

    /// <summary>Фиксированные настройки модуля.</summary>
    public static class CalendarConst
    {
        public const string CustomIdPrefix = "cal";

        /// <summary>Смещение времени событий от UTC (UTC+3, Москва, без летнего времени).</summary>
        public static readonly TimeSpan ZoneOffset = TimeSpan.FromHours(3);

        /// <summary>За сколько до события отправляется напоминание.</summary>
        public static readonly TimeSpan ReminderLead = TimeSpan.FromDays(1);

        /// <summary>Алфавит коротких ID событий (без похожих символов 0/O/1/I).</summary>
        public const string IdAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public const int MinYear = 2020;
        public const int MaxYear = 2126;

        /// <summary>Грейс для прошедших наступлений: до скольких минут после конца события считаем его "ещё не наступившим" (окно догона напоминаний при простое бота).</summary>
        public const double OccurrenceGraceMinutes = 30;
    }
}
