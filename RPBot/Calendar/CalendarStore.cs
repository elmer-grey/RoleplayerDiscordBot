using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Encodings.Web;
using RPBot.Util;

namespace RPBot.Calendar
{
    /// <summary>
    /// JSON-хранилище календаря всех гильдий (один файл Data/calendar.json).
    /// Паттерн повторяет EventAnnouncementStore: lock + SafeJsonIO (межпроцессные
    /// advisory-замок и атомарная запись), некритичные сбои не затирают state.
    /// </summary>
    public sealed class CalendarStore
    {
        private readonly string _path;
        private readonly object _lock = new();
        private CalendarState _state = new();

        public CalendarStore(string path)
        {
            _path = BotConfig.ResolvePath(path);
            Load();
        }

        /// <summary>Данные гильдии (создаёт, если отсутствует). Мутирует state — после правок звать Update()/Save().</summary>
        public CalendarGuildData GetOrAdd(ulong guildId)
        {
            lock (_lock)
            {
                if (!_state.Guilds.TryGetValue(guildId, out var g))
                {
                    g = new CalendarGuildData();
                    _state.Guilds[guildId] = g;
                    SaveLocked();
                }
                return g;
            }
        }

        /// <summary>Снимок данных гильдии (null, если гильдия не заведена).</summary>
        public CalendarGuildData? TryGet(ulong guildId)
        {
            lock (_lock)
            {
                return _state.Guilds.TryGetValue(guildId, out var g) ? g : null;
            }
        }

        /// <summary>Событие по короткому ID (без приватных фильтров; регистр игнорируется).</summary>
        public CalendarEvent? FindEvent(ulong guildId, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (_lock)
            {
                if (!_state.Guilds.TryGetValue(guildId, out var g)) return null;
                return g.Events.FirstOrDefault(e => string.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Сохраняет текущее состояние на диск (вызывать после правок сущностей).</summary>
        public void Update() => Save();

        /// <summary>Снимок всех данных гильдий (копии ссылок под локом — безопасно для итерации в фоновом свипе).</summary>
        public List<(ulong GuildId, CalendarGuildData Data)> SnapshotGuilds()
        {
            lock (_lock)
            {
                return _state.Guilds.Select(kv => (kv.Key, kv.Value)).ToList();
            }
        }

        private void Save()
        {
            lock (_lock) SaveLocked();
        }

        /// <summary>Миграция сырого JSON-дерева: legacy Subscribers/LastReminderKey → Subscriptions.</summary>
        private static void MigrateLegacyJson(System.Text.Json.JsonElement guildElement, CalendarGuildData g)
        {
            try
            {
                if (guildElement.ValueKind != System.Text.Json.JsonValueKind.Object) return;
                if (!guildElement.TryGetProperty("Events", out var eventsEl) ||
                    eventsEl.ValueKind != System.Text.Json.JsonValueKind.Array) return;

                var idx = 0;
                foreach (var evEl in eventsEl.EnumerateArray())
                {
                    if (idx >= g.Events.Count) break;
                    var e = g.Events[idx++];
                    if (evEl.ValueKind != System.Text.Json.JsonValueKind.Object) continue;

                    // Subscribers: ["123", "456"] → подписки LeadDay=true.
                    if (evEl.TryGetProperty("Subscribers", out var subsEl) && subsEl.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var s in subsEl.EnumerateArray())
                        {
                            var raw = s.ValueKind == System.Text.Json.JsonValueKind.String ? s.GetString() : s.ToString();
                            if (!ulong.TryParse(raw, out var uid) || uid == 0) continue;
                            if (e.FindSubscription(uid) != null) continue;
                            e.Subscriptions.Add(new CalendarSubscription { DiscordId = uid, LeadDay = true });
                        }
                    }

                    // LastReminderKey → маркер «за день уже отправлено» каждому подписчику.
                    if (evEl.TryGetProperty("LastReminderKey", out var lrmEl) && lrmEl.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        var key = lrmEl.GetString();
                        if (!string.IsNullOrEmpty(key))
                        {
                            foreach (var sub in e.Subscriptions.Where(s => s.LeadDay))
                                sub.SentKeyDay = key;
                        }
                    }

                    // SentPublicKey может отсутствовать — дефолт пустой, норм.
                }
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.System, $"[CalendarStore] legacy migration skipped: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void Load()
        {
            try
            {
                lock (_lock)
                {
                    if (!File.Exists(_path)) return;
                    var json = File.ReadAllText(_path);
                    if (string.IsNullOrWhiteSpace(json)) return;

                    _state = JsonSerializer.Deserialize<CalendarState>(json) ?? new CalendarState();
                    if (_state.Guilds == null) _state.Guilds = new Dictionary<ulong, CalendarGuildData>();

                    // Миграция со старой модели: до типизации legacy-поля Subscribers /
                    // LastReminderKey уже утеряны типизированным десериализатором (в новой
                    // модели их нет), поэтому достаём их из сырого JSON отдельно и вносим
                    // в уже созданные объекты.
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                            doc.RootElement.TryGetProperty("Guilds", out var guildsEl) &&
                            guildsEl.ValueKind == System.Text.Json.JsonValueKind.Object)
                        {
                            foreach (var gkvp in guildsEl.EnumerateObject())
                            {
                                if (!ulong.TryParse(gkvp.Name, out var gid)) continue;
                                if (_state.Guilds.TryGetValue(gid, out var g))
                                    MigrateLegacyJson(gkvp.Value, g);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        BotLogger.Warn(LogCategory.System,
                            $"[CalendarStore] legacy migration pass failed: {ex.GetType().Name}: {ex.Message}");
                    }

                    foreach (var g in _state.Guilds.Values)
                    {
                        if (g.Events == null) g.Events = new List<CalendarEvent>();
                        if (g.Managers == null) g.Managers = new List<ulong>();
                        if (g.ManagerRoleIds == null) g.ManagerRoleIds = new List<ulong>();
                        if (g.Applications == null) g.Applications = new List<CalendarApplication>();
                        foreach (var e in g.Events)
                        {
                            if (e.Subscriptions == null) e.Subscriptions = new List<CalendarSubscription>();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[CalendarStore] failed to load '{_path}': {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void SaveLocked()
        {
            try
            {
                var dir = Path.GetDirectoryName(_path) ?? AppContext.BaseDirectory;
                Directory.CreateDirectory(dir);
                var opts = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                var json = JsonSerializer.Serialize(_state, opts);
                FileStream? lockHandle = SafeJsonIO.AcquireLock(_path, retries: 5, retryDelayMs: 50);
                try
                {
                    SafeJsonIO.WriteAtomic(_path, json);
                }
                finally
                {
                    SafeJsonIO.ReleaseLock(lockHandle, _path);
                }
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.System,
                    $"[CalendarStore] failed to save '{_path}': {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
