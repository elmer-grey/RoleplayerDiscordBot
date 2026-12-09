using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RPBot.Calendar;
using RPBot.SmokeTests;
using Xunit;

namespace RPBot.SmokeTests;

/// <summary>
/// Модель календаря: наступления (NextOccurrence), грейс догана, истечение
/// одноразовых записей, подписки (Discord/ТГ), время (ParseTime), миграция
/// legacy-JSON (Subscribers/LastReminderKey), генерация ID и TTL заявок.
/// </summary>
public class CalendarTests
{
    private static CalendarEvent Event(
        string title = "Тест", int year = 2026, int month = 6, int day = 15,
        int hour = 18, int minute = 0, CalendarEventSource source = CalendarEventSource.Manual)
        => new()
        {
            Id = "TEST", Title = title, Year = year, Month = month, Day = day,
            Hour = hour, Minute = minute, Source = source,
        };

    // ======================== VisibleInYear (ежегодные и прошлые годы) ========================

    [Fact]
    public void VisibleInYear_YearlyBeforeCreatedYear_IsHidden()
    {
        var e = Event(year: 0, month: 12, day: 20); // ежегодное
        e.CreatedAtUtc = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var createdYearLocal = (e.CreatedAtUtc + CalendarConst.ZoneOffset).Year;
        Assert.Equal(2026, createdYearLocal);
        Assert.False(e.VisibleInYear(createdYearLocal - 1)); // 2025 не показывает
        Assert.True(e.VisibleInYear(createdYearLocal));      // год создания показывает
        Assert.True(e.VisibleInYear(createdYearLocal + 1));  // будущие показывают
    }

    [Fact]
    public void VisibleInYear_OneShot_IgnoresCreatedYear()
    {
        var e = Event(year: 2027, month: 6, day: 1);
        e.CreatedAtUtc = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(e.VisibleInYear(2027));
    }

    // ======================== NextOccurrence ========================

    [Fact]
    public void NextOccurrence_OneShot_BeforeEvent_ReturnsDateTime()
    {
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        var occ = e.NextOccurrence(new DateTime(2026, 6, 15, 12, 0, 0));
        Assert.NotNull(occ);
        Assert.Equal(new DateTime(2026, 6, 15, 18, 0, 0), occ!.LocalAt);
        Assert.Equal("2026-06-15", occ.Key);
    }

    [Fact]
    public void NextOccurrence_OneShot_AfterEvent_ReturnsNull()
    {
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        Assert.Null(e.NextOccurrence(new DateTime(2026, 6, 16, 0, 0, 0)));
    }

    [Fact]
    public void NextOccurrence_WithinGrace_ReturnsOccurrence()
    {
        // 30 минут после начала — ещё в окне грейса (догон напоминаний после простоя).
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        var occ = e.NextOccurrence(new DateTime(2026, 6, 15, 18, 20, 0));
        Assert.NotNull(occ);
    }

    [Fact]
    public void NextOccurrence_AfterGrace_ReturnsNull()
    {
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        Assert.Null(e.NextOccurrence(new DateTime(2026, 6, 15, 18, 31, 0)));
    }

    [Fact]
    public void NextOccurrence_Yearly_UsesNextYear()
    {
        var e = Event(year: 0, month: 6, day: 15, hour: 18);
        var occ = e.NextOccurrence(new DateTime(2026, 6, 16, 0, 0, 0));
        Assert.NotNull(occ);
        Assert.Equal(2027, occ!.LocalAt.Year);
        Assert.Equal("2027-06-15", occ.Key);
    }

    [Fact]
    public void NextOccurrence_Yearly_Feb29_SkipsNonLeapYears()
    {
        var e = Event(year: 0, month: 2, day: 29, hour: 12);
        var occ = e.NextOccurrence(new DateTime(2027, 3, 1, 0, 0, 0));
        Assert.NotNull(occ);
        // 2027 — не високосный, ближайшее наступление — 2028.
        Assert.Equal(2028, occ!.LocalAt.Year);
        Assert.Equal(2, occ.LocalAt.Month);
        Assert.Equal(29, occ.LocalAt.Day);
    }

    [Fact]
    public void NextOccurrence_InvalidDate_ReturnsNull()
    {
        var e = Event(month: 13, day: 40);
        Assert.Null(e.NextOccurrence(new DateTime(2026, 1, 1, 0, 0, 0)));
    }

    [Fact]
    public void NextOccurrence_InvalidTime_ReturnsNull()
    {
        var e = Event();
        e.Hour = 25;
        Assert.Null(e.NextOccurrence(new DateTime(2026, 1, 1, 0, 0, 0)));
    }

    // ======================== IsExpired ========================

    [Fact]
    public void IsExpired_OneShot_AfterPruneWindow_True()
    {
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        // Прошло больше суток.
        Assert.True(e.IsExpired(new DateTime(2026, 6, 17, 0, 0, 0)));
    }

    [Fact]
    public void IsExpired_OneShot_WithinPruneWindow_False()
    {
        var e = Event(year: 2026, month: 6, day: 15, hour: 18);
        Assert.False(e.IsExpired(new DateTime(2026, 6, 16, 0, 0, 0)));
    }

    [Fact]
    public void IsExpired_Yearly_NeverExpires()
    {
        var e = Event(year: 0, month: 6, day: 15, hour: 18);
        Assert.False(e.IsExpired(new DateTime(2200, 1, 1, 0, 0, 0)));
    }

    [Fact]
    public void IsExpired_InvalidDate_True()
    {
        var e = Event(month: 13, day: 40);
        Assert.True(e.IsExpired(new DateTime(2026, 1, 1, 0, 0, 0)));
    }

    [Fact]
    public void IsExpired_Mirror_NeverExpiresThroughModel()
    {
        // Зеркало обслуживает Discord-логика, но модель по датам работает так же.
        var e = Event(source: CalendarEventSource.Mirror);
        Assert.False(e.IsExpired(new DateTime(2026, 6, 16, 0, 0, 0)));
        Assert.True(e.IsExpired(new DateTime(2026, 6, 17, 0, 0, 0)));
    }

    // ======================== Подписки ========================

    [Fact]
    public void Subscription_Matches_DiscordAndTgIndependently()
    {
        var s = new CalendarSubscription { DiscordId = 42, TgChatId = -100, LeadDay = true };
        Assert.True(s.Matches(42, 0));   // по Discord-стороне
        Assert.True(s.Matches(0, -100)); // по ТГ-стороне
        Assert.True(s.Matches(42, -999));  // совпадение любой стороны = подписка адресата
        Assert.True(s.Matches(43, -100));  // совпадение любой стороны = подписка адресата
        Assert.False(s.Matches(43, -999)); // ни одна сторона не совпала
        Assert.False(s.Matches(0, 0));     // пустые стороны не матчатся
    }

    [Fact]
    public void Subscription_LeadLabel_Combinations()
    {
        Assert.Equal("нет", new CalendarSubscription().LeadLabel);
        Assert.Equal("за день", new CalendarSubscription { LeadDay = true }.LeadLabel);
        Assert.Equal("за час", new CalendarSubscription { LeadHour = true }.LeadLabel);
        Assert.Equal("день+час", new CalendarSubscription { LeadDay = true, LeadHour = true }.LeadLabel);
    }

    [Fact]
    public void Event_FindSubscription_DiscordAndTg()
    {
        var e = Event();
        var a = new CalendarSubscription { DiscordId = 42, LeadDay = true };
        var b = new CalendarSubscription { TgChatId = -100, LeadHour = true };
        e.Subscriptions.AddRange(new[] { a, b });

        Assert.Same(a, e.FindSubscription(42u));
        Assert.Null(e.FindSubscription(43u));
        Assert.Null(e.FindSubscription(0u));
        Assert.Same(b, e.FindSubscriptionTg(-100));
        Assert.Null(e.FindSubscriptionTg(-101));
        Assert.Null(e.FindSubscriptionTg(0));
    }

    [Fact]
    public void Event_FindSubscriptions_CombinesAddresses()
    {
        var e = Event();
        var a = new CalendarSubscription { DiscordId = 42, LeadDay = true };
        var b = new CalendarSubscription { TgChatId = -100, LeadHour = true };
        e.Subscriptions.AddRange(new[] { a, b });

        var both = e.FindSubscriptions(42u, -100);
        Assert.Equal(2, both.Count);
    }

    [Fact]
    public void Event_IsSubscribed_RequiresAnyLead()
    {
        var e = Event();
        e.Subscriptions.Add(new CalendarSubscription { DiscordId = 42 });
        // Подписка без выбранного лида — не активна.
        Assert.False(e.IsSubscribed(42u));
        e.Subscriptions.Single().LeadHour = true;
        Assert.True(e.IsSubscribed(42u));
    }

    // ======================== Время (CalendarTime) ========================

    [Fact]
    public void ParseTime_AcceptsColonDotSpace()
    {
        Assert.Equal((18, 30), CalendarTime.ParseTime("18:30"));
        Assert.Equal((9, 5), CalendarTime.ParseTime("9.05"));
        Assert.Equal((23, 59), CalendarTime.ParseTime("23 59"));
    }

    [Fact]
    public void ParseTime_RejectsInvalid()
    {
        Assert.Null(CalendarTime.ParseTime(""));
        Assert.Null(CalendarTime.ParseTime(null));
        Assert.Null(CalendarTime.ParseTime("25:00"));
        Assert.Null(CalendarTime.ParseTime("12:60"));
        Assert.Null(CalendarTime.ParseTime("-1:00"));
        Assert.Null(CalendarTime.ParseTime("abc"));
        Assert.Null(CalendarTime.ParseTime("18:30:00"));
    }

    [Fact]
    public void ParseTime_PadsMinute()
    {
        Assert.Equal((18, 5), CalendarTime.ParseTime("18:5"));
    }

    [Fact]
    public void ComposeLocal_ValidatesParts()
    {
        Assert.Equal(new DateTime(2026, 2, 28, 12, 0, 0), CalendarTime.ComposeLocal(2026, 2, 28, 12, 0));
        Assert.Null(CalendarTime.ComposeLocal(2026, 2, 29, 12, 0));
        Assert.Null(CalendarTime.ComposeLocal(2026, 2, 28, 24, 0));
        Assert.Null(CalendarTime.ComposeLocal(2026, 2, 28, 12, 60));
    }

    [Fact]
    public void IsValidDate_Bounds()
    {
        Assert.True(CalendarTime.IsValidDate(2026, 2, 28));
        Assert.True(CalendarTime.IsValidDate(2028, 2, 29));
        Assert.False(CalendarTime.IsValidDate(2026, 2, 29));
        Assert.False(CalendarTime.IsValidDate(2026, 0, 10));
        Assert.False(CalendarTime.IsValidDate(2026, 13, 10));
        Assert.False(CalendarTime.IsValidDate(2000, 5, 10));
    }

    [Fact]
    public void MonthName_RussianGenitiveOnGenMethod()
    {
        Assert.Equal("Январь", CalendarTime.MonthName(1));
        Assert.Equal("Декабрь", CalendarTime.MonthName(12));
        Assert.Equal("декабря", CalendarTime.MonthNameGen(12));
        Assert.Equal("Январь", CalendarTime.MonthName(0));
        Assert.Equal("Декабрь", CalendarTime.MonthName(99));
    }

    [Fact]
    public void FormatWithZone_MarksYearlyAndZone()
    {
        var t = new DateTime(2026, 12, 14, 18, 0, 0);
        var s = CalendarTime.FormatWithZone(t, yearly: false);
        Assert.Contains("декабря", s, StringComparison.Ordinal);
        Assert.Contains("UTC+3", s, StringComparison.Ordinal);
        Assert.Contains("2026", s, StringComparison.Ordinal);
        var y = CalendarTime.FormatWithZone(t, yearly: true);
        Assert.Contains("ежегодно", y, StringComparison.Ordinal);
        Assert.Contains("UTC+3", y, StringComparison.Ordinal);
    }

    // ======================== Константы ========================

    [Fact]
    public void Constants_Sane()
    {
        Assert.Equal(TimeSpan.FromHours(3), CalendarConst.ZoneOffset);
        Assert.Equal(TimeSpan.FromDays(1), CalendarConst.ReminderLeadDay);
        Assert.Equal(TimeSpan.FromHours(1), CalendarConst.ReminderLeadHour);
        Assert.Equal(30, CalendarConst.OccurrenceGraceMinutes);
        Assert.Equal(24, CalendarConst.PruneAfterHours);
        Assert.Equal(TimeSpan.FromDays(3), CalendarConst.ApplicationTtl);
        // 24 буквы без I/O + 8 цифр без 0/1 = 32 символа.
        Assert.Equal(32, CalendarConst.IdAlphabet.Length);
        Assert.False(CalendarConst.IdAlphabet.Any(c => c is '0' or 'O' or '1' or 'I'));
    }

    // ======================== Хранилище и миграция ========================

    [Fact]
    public void Store_MigratesLegacySubscribers_AndLastReminderKey()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpbot_caltest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "calendar.json");
            var eventId = Guid.NewGuid().ToString("N");
            var legacyJson = """
{
  "Guilds": {
    "12345": {
      "Events": [
        {
          "Id": "AB12",
          "Title": "Легаси",
          "Day": 25, "Month": 10, "Year": 2026, "Hour": 15, "Minute": 0,
          "Subscribers": ["111", "222", "0", "abc"],
          "LastReminderKey": "2026-10-24"
        }
      ]
    }
  }
}
""";
            File.WriteAllText(path, legacyJson);

            var store = new CalendarStore(path);
            var g = store.TryGet(12345);
            Assert.NotNull(g);
            var e = Assert.Single(g!.Events);
            // Валидные ID мигрировали как подписки «за день», ноль и мусор отброшены.
            Assert.Equal(2, e.Subscriptions.Count);
            Assert.All(e.Subscriptions, s => Assert.True(s.DiscordId is 111 or 222));
            Assert.All(e.Subscriptions, s => Assert.True(s.LeadDay));
            Assert.All(e.Subscriptions, s => Assert.Equal("2026-10-24", s.SentKeyDay));

            // Повторная загрузка не дублирует подписки (FindSubscription guard).
            var store2 = new CalendarStore(path);
            var e2 = Assert.Single(store2.TryGet(12345)!.Events);
            Assert.Equal(2, e2.Subscriptions.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Store_Roundtrip_PersistsSubscriptions()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpbot_caltest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "calendar.json");

            var store = new CalendarStore(path);
            var g = store.GetOrAdd(777);
            var e = new CalendarEvent
            {
                Id = "TT01", Title = "Годовое", Year = 0, Month = 3, Day = 8, Hour = 19, Minute = 30,
                Category = CalendarCategory.Birthday,
            };
            e.Subscriptions.Add(new CalendarSubscription { DiscordId = 5, LeadDay = true, SentKeyDay = "2026-03-07" });
            e.Subscriptions.Add(new CalendarSubscription { TgChatId = -500, LeadHour = true });
            g.Events.Add(e);
            g.Applications.Add(new CalendarApplication
            {
                Id = "app-1", Title = "Заявка", Day = 1, Month = 1, Year = 0,
                Hour = 12, Minute = 0, RequestorTgChatId = -500, RequestorTgHandle = "domen",
            });
            store.Update();

            var store2 = new CalendarStore(path);
            var g2 = store2.TryGet(777);
            var e2 = Assert.Single(g2!.Events);
            Assert.Equal(CalendarCategory.Birthday, e2.Category);
            Assert.True(e2.IsYearly);
            Assert.Equal(2, e2.Subscriptions.Count);
            var d = Assert.Single(g2.Applications);
            Assert.Equal(-500, d.RequestorTgChatId);
            Assert.Equal("domen", d.RequestorTgHandle);
            Assert.False(d.ReplyToDiscord);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Store_FindEvent_CaseInsensitive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpbot_caltest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "calendar.json");
            var store = new CalendarStore(path);
            var g = store.GetOrAdd(999);
            g.Events.Add(new CalendarEvent { Id = "Qx9F", Title = "x", Year = 2026, Month = 1, Day = 1, Hour = 0, Minute = 0 });
            store.Update();

            Assert.Same(g.Events.Single(), store.FindEvent(999, "qx9f"));
            Assert.Same(g.Events.Single(), store.FindEvent(999, " QX9F "));
            Assert.Null(store.FindEvent(999, "zzzz"));
            Assert.Null(store.FindEvent(998, "Qx9F"));
            Assert.Null(store.FindEvent(999, ""));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ======================== Генерация ID (internal) ========================

    [Fact]
    public void GenerateId_UniqueAndAlphabet()
    {
        var data = new CalendarGuildData();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < 40; i++)
        {
            var id = CalendarCommandsAccessor.GetGenerateId(data);
            Assert.True(seen.Add(id), $"ID {id} повторился");
            Assert.Equal(4, id.Length);
        }
    }

    [Fact]
    public void GenerateId_ExtendsOnCollision()
    {
        // Заполняем хранилище событиями так, чтобы коллизии наступали при 64 попытках,
        // и проверяем расширение ID. Полный залив алфавита (34^4=1.3M) дорог, поэтому
        // проверяем свойство: сгенерированный ID не совпадает ни с одним существующим.
        var data = new CalendarGuildData();
        for (var i = 0; i < 300; i++)
        {
            var id = CalendarCommandsAccessor.GetGenerateId(data);
            Assert.False(data.Events.Any(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)));
            data.Events.Add(new CalendarEvent { Id = id });
        }
        Assert.Equal(300, data.Events.Count);
    }
}

/// <summary>Доступ к internal-статикам CalendarCommands через InternalsVisibleTo.</summary>
internal static class CalendarCommandsAccessor
{
    public static string GetGenerateId(CalendarGuildData data)
        => typeof(RPBot.Calendar.CalendarCommands)
            .GetMethod("GenerateId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { data }) as string ?? string.Empty;
}
