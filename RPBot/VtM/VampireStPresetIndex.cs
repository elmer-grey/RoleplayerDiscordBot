using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RPBot.Util;

namespace RPBot.VtM
{
    /// <summary>
    /// Пресет быстрого броска рассказчика: заготовка пул/голод/сложность/
    /// специализация/ярлык для <c>/vampire_stroll</c> (блок B ST-инструментария).
    /// </summary>
    public sealed class StPreset
    {
        /// <summary>Имя пресета (ключ, регистронезависимый).</summary>
        public string Name { get; set; } = "";

        /// <summary>Размер пула d10 (1..VampireDicePool.MaxTotalDice).</summary>
        public int Pool { get; set; } = 1;

        /// <summary>Кубы голода V5 (0..VampireDicePool.MaxHunger).</summary>
        public int Hunger { get; set; }

        /// <summary>Сложность проверки (2..10).</summary>
        public int Difficulty { get; set; } = 6;

        /// <summary>
        /// Специализация V20 (каждая «10» даёт +1). Пусто — без неё.
        /// </summary>
        public string Specialization { get; set; } = "";

        /// <summary>Свободная подпись броска. Пусто — без неё.</summary>
        public string Label { get; set; } = "";
    }

    /// <summary>
    /// Хранилище пресетов быстрого броска одной гильдии (блок B ST-инструментария).
    /// </summary>
    /// <remarks>
    /// <para>Путь к файлу: <c>&lt;DataRoot&gt;/Data/vtm_characters/st_presets_{guildId}.json</c>.</para>
    /// <para>Образец — <see cref="VampireDmBlockIndex"/>: экземпляр создаётся на
    /// одну операцию, LoadAsync читает диск (отсутствие файла не ошибка),
    /// SaveAsync атомарная перезапись (SafeJsonIO.WriteAtomicAsync). Никаких
    /// проверок прав — по решению владельца (Пункт 11) новые ST-гейты не
    /// вводятся: управление пресетами открыто всем участникам сервера.</para>
    /// </remarks>
    public sealed class VampireStPresetIndex
    {
        private readonly string _filePath;
        private readonly SemaphoreSlim _gate = new(1, 1);

        private static readonly JsonSerializerOptions _json = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
        };

        // Нормализованное имя (lower invariant) → пресет. Оригинальное имя
        // хранится внутри StPreset.Name, так что JSON сохраняет написание.
        private readonly Dictionary<string, StPreset> _data =
            new(StringComparer.OrdinalIgnoreCase);

        public VampireStPresetIndex(ulong guildId)
        {
            if (guildId == 0)
                throw new ArgumentException("guildId обязателен", nameof(guildId));
            var dataDir = BotConfig.GetDataDirectory();
            var vtmDir = Path.Combine(dataDir, "vtm_characters");
            Directory.CreateDirectory(vtmDir);
            _filePath = Path.Combine(vtmDir, $"st_presets_{guildId}.json");
        }

        /// <summary>Путь к JSON-файлу (для диагностики и тестов).</summary>
        public string FilePath => _filePath;

        /// <summary>Загрузить индекс с диска. Безопасен при отсутствии файла.</summary>
        public async Task LoadAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!File.Exists(_filePath)) return;
                try
                {
                    var text = await File.ReadAllTextAsync(_filePath, ct).ConfigureAwait(false);
                    var loaded = JsonSerializer.Deserialize<Dictionary<string, StPreset>>(text, _json);
                    _data.Clear();
                    if (loaded != null)
                        foreach (var kv in loaded)
                            _data[kv.Key] = kv.Value;
                }
                catch
                {
                    // Битый файл не должен ронять бот после рестарта.
                    _data.Clear();
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Получить все пресеты (копия; ключи — имена пресетов).</summary>
        public IReadOnlyDictionary<string, StPreset> GetAll()
            => _data.ToDictionary(kv => kv.Value.Name, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        /// <summary>Получить пресет по имени (регистронезависимо) или null.</summary>
        public StPreset? Get(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            _data.TryGetValue(name, out var preset);
            return preset;
        }

        /// <summary>
        /// Добавить или перезаписать пресет (upsert по имени) и сохранить.
        /// </summary>
        public async Task AddAsync(StPreset preset, CancellationToken ct = default)
        {
            if (preset == null)
                throw new ArgumentNullException(nameof(preset));
            if (string.IsNullOrWhiteSpace(preset.Name))
                throw new ArgumentException("Имя пресета обязательно", nameof(preset));

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var key = preset.Name.Trim();
                preset = new StPreset
                {
                    Name = key,
                    Pool = preset.Pool,
                    Hunger = preset.Hunger,
                    Difficulty = preset.Difficulty,
                    Specialization = preset.Specialization ?? "",
                    Label = preset.Label ?? "",
                };
                _data[key] = preset;
                var json = JsonSerializer.Serialize(_data, _json);
                await SafeJsonIO.WriteAtomicAsync(_filePath, json, ct).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Удалить пресет по имени (регистронезависимо). Возвращает true, если был.
        /// </summary>
        public async Task<bool> DeleteAsync(string name, CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return false;
                if (!_data.Remove(name.Trim()))
                    return false;
                var json = JsonSerializer.Serialize(_data, _json);
                await SafeJsonIO.WriteAtomicAsync(_filePath, json, ct).ConfigureAwait(false);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}