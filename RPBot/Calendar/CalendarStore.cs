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

        /// <summary>Снимок всех событий всех гильдий (копии ссылок под локом — безопасно для итерации в фоновом свипе).</summary>
        public List<(ulong GuildId, CalendarEvent Event)> SnapshotEvents()
        {
            lock (_lock)
            {
                var list = new List<(ulong, CalendarEvent)>();
                foreach (var kv in _state.Guilds)
                {
                    if (kv.Value.Events == null) continue;
                    foreach (var e in kv.Value.Events)
                        list.Add((kv.Key, e));
                }
                return list;
            }
        }

        private void Save()
        {
            lock (_lock) SaveLocked();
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
                    foreach (var g in _state.Guilds.Values)
                    {
                        if (g.Events == null) g.Events = new List<CalendarEvent>();
                        if (g.Managers == null) g.Managers = new List<ulong>();
                        if (g.ManagerRoleIds == null) g.ManagerRoleIds = new List<ulong>();
                        foreach (var e in g.Events)
                        {
                            if (e.Subscribers == null) e.Subscribers = new List<ulong>();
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
