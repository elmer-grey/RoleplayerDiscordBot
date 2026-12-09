using System;
using System.Collections.Generic;
using System.Linq;

namespace RPBot.Calendar
{
    /// <summary>Категория события календаря — для отдельных списков («все дни рождения» и т.п.).</summary>
    public enum CalendarCategory
    {
        /// <summary>Прочее (дефолт и для записей до миграции).</summary>
        Other = 0,
        /// <summary>День рождения.</summary>
        Birthday = 1,
        /// <summary>Праздник.</summary>
        Holiday = 2,
        /// <summary>Игровая сессия.</summary>
        Session = 3,
    }

    /// <summary>Источник записи: создана вручную в календаре или зеркалирована из Discord-события.</summary>
    public enum CalendarEventSource
    {
        /// <summary>Создано вручную через календарь (/calendar, заявки, ТГ).</summary>
        Manual = 0,
        /// <summary>Зеркало Discord-события (/event или ТГ-визард) — напоминаниями календаря не обслуживается.</summary>
        Mirror = 1,
    }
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

        /// <summary>Категория — для отдельных списков («все дни рождения» и т.п.).</summary>
        public CalendarCategory Category { get; set; } = CalendarCategory.Other;

        /// <summary>Личное событие: не показывается в общем календаре и списке, доступно только автору.</summary>
        public bool IsPrivate { get; set; }

        /// <summary>Ссылка на картинку события (только в карточке; в меню/списках — чисто текст).</summary>
        public string ImageUrl { get; set; } = string.Empty;

        /// <summary>Discord ID автора события.</summary>
        public ulong CreatedBy { get; set; }

        /// <summary>Момент создания (UTC).</summary>
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Источник записи: вручную или зеркало Discord-события.</summary>
        public CalendarEventSource Source { get; set; } = CalendarEventSource.Manual;

        /// <summary>ID Discord-события-источника для зеркала (0 — ручная запись).</summary>
        public ulong EventId { get; set; }

        /// <summary>Персональные подписки на напоминания (Discord-юзер и/или ТГ-чат).</summary>
        public List<CalendarSubscription> Subscriptions { get; set; } = new();

        /// <summary>Маркер «публичный пост „сегодня — событие“ уже отправлен» для этого наступления (ключ yyyy-MM-dd).</summary>
        public string SentPublicKey { get; set; } = string.Empty;

        public bool IsYearly => Year == 0;

        /// <summary>
        /// Год создания события в локальном UTC+3 — нижняя граница для ежегодных
        /// событий (созданное в 2026 не показывается в декабре 2025 и т.п.).
        /// </summary>
        public int CreatedYearLocal => CreatedAtUtc == default
            ? CalendarTime.NowLocal().Year
            : (CreatedAtUtc + CalendarConst.ZoneOffset).Year;

        /// <summary>Видно ли ежегодное событие в году year (не раньше года создания).</summary>
        public bool VisibleInYear(int year)
            => !IsYearly || year >= CreatedYearLocal;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsMirror => Source == CalendarEventSource.Mirror;

        /// <summary>Подписка по Discord-адресу (или null).</summary>
        public CalendarSubscription? FindSubscription(ulong discordId)
            => discordId == 0 ? null : Subscriptions.FirstOrDefault(s => s.Matches(discordId, 0));

        /// <summary>Подписка по ТГ-чату (или null).</summary>
        public CalendarSubscription? FindSubscriptionTg(long tgChatId)
            => tgChatId == 0 ? null : Subscriptions.FirstOrDefault(s => s.TgChatId == tgChatId);

        /// <summary>Все подписки адреса (Discord-юзер и/или ТГ-чат).</summary>
        public List<CalendarSubscription> FindSubscriptions(ulong discordId, long tgChatId)
            => Subscriptions.Where(s => s.Matches(discordId, tgChatId)).ToList();

        /// <summary>Есть ли у адреса активная подписка (любой лид).</summary>
        public bool IsSubscribed(ulong discordId, long tgChatId = 0)
            => FindSubscriptions(discordId, tgChatId).Any(s => s.HasAnyLead);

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

        /// <summary>
        /// Одноразовое событие, окончательно прошедшее (наступление было больше
        /// PruneAfterHours назад) — кандидат на удаление свипом. Ежегодные не удаляются никогда.
        /// </summary>
        public bool IsExpired(DateTime nowLocal)
        {
            if (IsYearly) return false;
            if (Day < 1 || Day > 31 || Month < 1 || Month > 12) return true;
            var fixedAt = new DateTime(Year, Month, Day, Hour, Minute, 0, DateTimeKind.Unspecified);
            return fixedAt < nowLocal.AddHours(-CalendarConst.PruneAfterHours);
        }
    }

    /// <summary>Конкретное наступление события: время (локальное UTC+3) и ключ для маркеров напоминаний.</summary>
    public sealed record CalendarOccurrence(DateTime LocalAt, string Key);

    /// <summary>
    /// Персональная подписка на напоминания события. Адрес — Discord-юзер и/или
    /// ТГ-чат. Лид-окна LeadDay/LeadHour — подписчик получает ровно то, что выбрал.
    /// </summary>
    public sealed class CalendarSubscription
    {
        /// <summary>Discord ID подписчика (0 — адрес не задан).</summary>
        public ulong DiscordId { get; set; }

        /// <summary>ТГ-чат подписчика (0 — адрес не задан).</summary>
        public long TgChatId { get; set; }

        /// <summary>Напоминание за 24 часа.</summary>
        public bool LeadDay { get; set; }

        /// <summary>Напоминание за 1 час.</summary>
        public bool LeadHour { get; set; }

        /// <summary>Маркер «напоминание за день на это наступление отправлено» (ключ yyyy-MM-dd).</summary>
        public string SentKeyDay { get; set; } = string.Empty;

        /// <summary>Маркер «напоминание за час на это наступление отправлено» (ключ yyyy-MM-dd).</summary>
        public string SentKeyHour { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasDelivery => DiscordId != 0 || TgChatId != 0;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasAnyLead => LeadDay || LeadHour;

        /// <summary>Совпадает ли подписка с адресом (Discord-юзер и/или ТГ-чат). Нулевые стороны не сравниваются.</summary>
        public bool Matches(ulong discordId, long tgChatId)
            => (discordId != 0 && DiscordId == discordId)
            || (tgChatId != 0 && TgChatId == tgChatId);

        /// <summary>Короткое описание выбранного лида: «за день», «за час», «день+час», «нет».</summary>
        public string LeadLabel => (LeadDay, LeadHour) switch
        {
            (true, true) => "день+час",
            (true, false) => "за день",
            (false, true) => "за час",
            _ => "нет",
        };
    }

    /// <summary>Заявка обычного пользователя на добавление события в календарь.</summary>
    public sealed class CalendarApplication
    {
        /// <summary>Идентификатор заявки (GUID — для кнопок принять/отклонить).</summary>
        public string Id { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int Day { get; set; }
        public int Month { get; set; }
        /// <summary>0 — ежегодное.</summary>
        public int Year { get; set; }
        public int Hour { get; set; }
        public int Minute { get; set; }
        public CalendarCategory Category { get; set; } = CalendarCategory.Other;

        /// <summary>Discord ID заявителя (0 — заявка из ТГ).</summary>
        public ulong RequestorDiscordId { get; set; }

        /// <summary>ТГ-чат заявителя (0 — заявка из Discord).</summary>
        public long RequestorTgChatId { get; set; }

        /// <summary>ТГ-хендл заявителя (для показа доверенному; возможен без chatId).</summary>
        public string RequestorTgHandle { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsYearly => Year == 0;

        /// <summary>Куда отвечать о решении: Discord DM (DiscordId != 0) или ТГ-чат (TgChatId != 0).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool ReplyToDiscord => RequestorDiscordId != 0;
    }

    /// <summary>Настройки и события календаря одной гильдии.</summary>
    public sealed class CalendarGuildData
    {
        /// <summary>Discord ID канала, в который постится публичное «сегодня — событие» (0 — не задан).</summary>
        public ulong ChannelId { get; set; }

        /// <summary>Discord ID пользователей с правами управления событиями (сверх админа и суперюзера).</summary>
        public List<ulong> Managers { get; set; } = new();

        /// <summary>Discord ID ролей с правами управления событиями.</summary>
        public List<ulong> ManagerRoleIds { get; set; } = new();

        /// <summary>
        /// Discord ID доверенного — получателя заявок (0 — не задан). Приоритет у
        /// календарного ключа ServerConfig (calendar_application_admin); это поле —
        /// локальный fallback и хранит последнюю установленную пару.
        /// </summary>
        public ulong ApprovalUserId { get; set; }

        /// <summary>Ожидающие решения заявки на добавление событий.</summary>
        public List<CalendarApplication> Applications { get; set; } = new();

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

        /// <summary>Лид-окно персонального напоминания «за день».</summary>
        public static readonly TimeSpan ReminderLeadDay = TimeSpan.FromDays(1);

        /// <summary>Лид-окно персонального напоминания «за час».</summary>
        public static readonly TimeSpan ReminderLeadHour = TimeSpan.FromHours(1);

        /// <summary>Алфавит коротких ID событий (без похожих символов 0/O/1/I).</summary>
        public const string IdAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public const int MinYear = 2020;
        public const int MaxYear = 2126;

        /// <summary>Грейс для прошедших наступлений: до скольких минут после конца события считаем его "ещё не наступившим" (окно догона напоминаний при простое бота).</summary>
        public const double OccurrenceGraceMinutes = 30;

        /// <summary>Через сколько часов после наступления одноразовое событие удаляется свипом.</summary>
        public const int PruneAfterHours = 24;

        /// <summary>Заявки старше этого срока удаляются свипом.</summary>
        public static readonly TimeSpan ApplicationTtl = TimeSpan.FromDays(3);
    }
}
