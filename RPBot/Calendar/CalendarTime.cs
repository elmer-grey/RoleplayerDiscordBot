using System;
using System.Collections.Generic;
using System.Globalization;

namespace RPBot.Calendar
{
    /// <summary>
    /// Хелперы времени календаря: фиксированный пояс UTC+3 (Москва, без перехода на летнее время).
    /// Все «настенные» значения событий трактовались как время UTC+3; напоминания и
    /// валидация прошлых дат сравниваются с текущим временем UTC+3.
    /// </summary>
    public static class CalendarTime
    {
        private static readonly string[] MonthNames =
        {
            "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь",
            "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"
        };

        private static readonly string[] MonthNamesGen =
        {
            "января", "февраля", "марта", "апреля", "мая", "июня",
            "июля", "августа", "сентября", "октября", "ноября", "декабря"
        };

        public static string MonthName(int month) => MonthNames[Math.Min(Math.Max(month, 1), 12) - 1];
        public static string MonthNameGen(int month) => MonthNamesGen[Math.Min(Math.Max(month, 1), 12) - 1];
        public static string ZoneLabel => "UTC+3";

        /// <summary>Текущее «настенное» время UTC+3 (Kind=Unspecified).</summary>
        public static DateTime NowLocal() => DateTime.UtcNow + CalendarConst.ZoneOffset;

        public static bool IsValidDate(int year, int month, int day)
        {
            if (month < 1 || month > 12 || day < 1) return false;
            if (year < CalendarConst.MinYear - 2 || year > CalendarConst.MaxYear + 2) return false;
            return day <= DateTime.DaysInMonth(year, month);
        }

        /// <summary>
        /// Разбирает время в формате «ЧЧ:ММ» или «ЧЧ ММ» / «ЧЧ MM» (разделитель — ':', '.' или пробел).
        /// Пусто — null. Возвращает (час, минута) либо null.
        /// </summary>
        public static (int hour, int minute)? ParseTime(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var norm = input.Trim().Replace('.', ':').Replace(' ', ':');
            var parts = norm.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return null;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m))
                return null;
            if (h < 0 || h > 23 || m < 0 || m > 59) return null;
            return (h, m);
        }

        /// <summary>Форматирует "14 декабря 2026, 18:00" (локальное UTC+3).</summary>
        public static string FormatLocal(DateTime local, int yearOverride)
        {
            var year = yearOverride != 0 ? yearOverride : local.Year;
            return $"{local.Day} {MonthNameGen(local.Month)} {year}, {local:HH:mm}";
        }

        /// <summary>Форматирует дату+время локального наступления с пометкой пояса.</summary>
        public static string FormatWithZone(DateTime local, bool yearly)
        {
            var yearlySuffix = yearly ? $" (ежегодно)" : "";
            return $"{FormatLocal(local, yearly ? 0 : local.Year)}{yearlySuffix} ({ZoneLabel})";
        }

        /// <summary>Собирает локальное наступление из частей; null если дата/время неверны.</summary>
        public static DateTime? ComposeLocal(int year, int month, int day, int hour, int minute)
        {
            if (!IsValidDate(year, month, day)) return null;
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59) return null;
            return new DateTime(year, month, day, hour, minute, 0);
        }

        /// <summary>"dd.mm" для грида списка.</summary>
        public static string ShortDate(DateTime local) => $"{local.Day:00}.{local.Month:00}";
    }
}
