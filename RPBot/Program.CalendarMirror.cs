using System;
using System.Linq;
using System.Threading.Tasks;
using Discord.WebSocket;

namespace RPBot
{
    /// <summary>
    /// Зеркалирование Discord-событий (/event, ТГ-визард) в календарь.
    /// Created → CalendarEvent(Source=Mirror, EventId) по анти-дублю EventId;
    /// Updated → синхронизация времени/названия; Cancelled → удаление зеркала.
    /// Зеркальные записи Source=Mirror календарными напоминаниями НЕ обслуживаются:
    /// у Discord-событий своя логика напоминаний (EventOpsLifecycle).
    /// </summary>
    public static partial class ProgramCalendarMirror
    {
        /// <summary>Created: зеркалируем новое Discord-событие в календарь (анти-дубль по EventId).</summary>
        public static Task MirrorCreatedAsync(
            RPBot.Calendar.CalendarStore store, SocketGuildEvent e)
        {
            try
            {
                var data = store.GetOrAdd(e.Guild.Id);
                if (data.Events.Any(x => x.EventId == e.Id))
                {
                    BotLogger.Info(RPBot.LogCategory.Discord,
                        $"[CalendarMirror] Created пропущено (уже есть): guild={e.Guild.Id} eventId={e.Id}");
                    return Task.CompletedTask;
                }

                // Discord-событие хранит время в UTC; календарь — настенное UTC+3.
                var startUtc = e.StartTime.ToUniversalTime();
                var local = startUtc + RPBot.Calendar.CalendarConst.ZoneOffset;

                var mirror = new RPBot.Calendar.CalendarEvent
                {
                    Id = NewMirrorCalendarId(data),
                    Title = string.IsNullOrWhiteSpace(e.Name) ? "Событие без названия" : e.Name,
                    Description = string.Empty,
                    Day = local.Day,
                    Month = local.Month,
                    Year = local.Year,
                    Hour = local.Hour,
                    Minute = local.Minute,
                    Category = RPBot.Calendar.CalendarCategory.Session,
                    IsPrivate = false,
                    CreatedBy = e.Creator?.Id ?? 0,
                    Source = RPBot.Calendar.CalendarEventSource.Mirror,
                    EventId = e.Id,
                    CreatedAtUtc = DateTime.UtcNow,
                };
                data.Events.Add(mirror);
                store.Update();
                BotLogger.Info(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Created: guild={e.Guild.Id} eventId={e.Id} → cal={mirror.Id} {local:yyyy-MM-dd HH:mm} лок.");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Created failed: {ex.GetType().Name}: {ex.Message}");
            }
            return Task.CompletedTask;
        }

        /// <summary>Updated: перенос/переименование Discord-события синхронизируем в зеркало (без сброса подписок).</summary>
        public static Task MirrorUpdatedAsync(
            RPBot.Calendar.CalendarStore store, SocketGuildEvent e, SocketGuildEvent? previous)
        {
            try
            {
                var data = store.GetOrAdd(e.Guild.Id);
                var mirror = data.Events.FirstOrDefault(x => x.EventId == e.Id && x.IsMirror);
                if (mirror == null)
                {
                    // Зеркала не было (событие создано до внедрения зеркала) — создаём.
                    return MirrorCreatedAsync(store, e);
                }

                var startUtc = e.StartTime.ToUniversalTime();
                var local = startUtc + RPBot.Calendar.CalendarConst.ZoneOffset;
                mirror.Day = local.Day;
                mirror.Month = local.Month;
                mirror.Year = local.Year;
                mirror.Hour = local.Hour;
                mirror.Minute = local.Minute;
                if (!string.IsNullOrWhiteSpace(e.Name)) mirror.Title = e.Name;
                store.Update();
                BotLogger.Info(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Updated: guild={e.Guild.Id} eventId={e.Id} → cal={mirror.Id} {local:yyyy-MM-dd HH:mm} лок.");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Updated failed: {ex.GetType().Name}: {ex.Message}");
            }
            return Task.CompletedTask;
        }

        /// <summary>Cancelled: удаляем зеркальную запись из календаря.</summary>
        public static Task MirrorCancelledAsync(
            RPBot.Calendar.CalendarStore store, SocketGuildEvent e)
        {
            try
            {
                var data = store.TryGet(e.Guild.Id);
                if (data == null) return Task.CompletedTask;
                var mirror = data.Events.FirstOrDefault(x => x.EventId == e.Id && x.IsMirror);
                if (mirror == null) return Task.CompletedTask;
                data.Events.Remove(mirror);
                store.Update();
                BotLogger.Info(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Cancelled: guild={e.Guild.Id} eventId={e.Id} → удалено cal={mirror.Id}");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(RPBot.LogCategory.Discord,
                    $"[CalendarMirror] Cancelled failed: {ex.GetType().Name}: {ex.Message}");
            }
            return Task.CompletedTask;
        }

        /// <summary>Короткий ID для зеркальных записей (тот же алфавит, анти-дубль внутри календаря).</summary>
        private static string NewMirrorCalendarId(RPBot.Calendar.CalendarGuildData data)
        {
            var existing = new System.Collections.Generic.HashSet<string>(
                data.Events.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            var rnd = new Random();
            for (var attempt = 0; attempt < 64; attempt++)
            {
                var buf = new char[4];
                for (var i = 0; i < buf.Length; i++)
                    buf[i] = RPBot.Calendar.CalendarConst.IdAlphabet[rnd.Next(RPBot.Calendar.CalendarConst.IdAlphabet.Length)];
                var id = new string(buf);
                if (!existing.Contains(id)) return id;
            }
            return Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        }
    }
}
