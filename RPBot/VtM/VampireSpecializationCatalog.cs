using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Пункт 25 v2: каталог примеров специализаций для VtM V20 (стр. 101).
/// Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.specialization_examples.v20.json</c>; в рантайме
/// записи читаются из <see cref="BotConfig.GetDataDirectory"/>/
/// <c>vampire/specialization_examples.json</c> (см. <see cref="EnsureSeeded"/>).
/// </summary>
/// <remarks>
/// <para>Структура JSON:</para>
/// <code>
/// {
///   "schema_version": 1,
///   "examples": [
///     { "category": "Attribute:Physical",
///       "examples": { "Сила": "«…»", "_default": "«…»" } },
///     ...
///   ]
/// }
/// </code>
/// <para>Примеры специализаций отображаются пользователю в подсказке при
/// вводе специализации Шага 5 (через <c>HandleVampireWizardSpecializationChoiceAsync</c>).</para>
/// </remarks>
public static class VampireSpecializationCatalog
{
    private const string ResourceName = "RPBot.Resources.specialization_examples.v20.json";
    private const string TargetRelativePath = "vampire/specialization_examples.json";

    /// <summary>Одна запись (категория + словарь «имя параметра → пример»).</summary>
    public sealed class Entry
    {
        [JsonPropertyName("category")] public string Category { get; set; } = "";
        [JsonPropertyName("examples")] public Dictionary<string, string> Examples { get; set; } = new();
    }

    /// <summary>
    /// Корневой документ. Содержит версию схемы и массив записей.
    /// </summary>
    public sealed class Document
    {
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("examples")] public List<Entry> Examples { get; set; } = new();
    }

    private static readonly object _gate = new();
    private static List<Entry>? _cache;
    private static string _loadedFrom = "";
    private const string FallbackExamples = "«бег», «клинки», «Тёмные ритуалы»";

    /// <summary>Абсолютный путь к файлу на диске.</summary>
    public static string FilePath =>
        Path.Combine(BotConfig.GetDataDirectory(), TargetRelativePath);

    /// <summary>Откуда загружены данные (для диагностики).</summary>
    public static string LoadedFrom => _loadedFrom;

    /// <summary>
    /// Гарантирует, что JSON существует на диске; если нет — копирует
    /// из embedded-ресурса. Не перезаписывает существующий файл —
    /// для апгрейда по версии используйте <see cref="UpgradeIfStale"/>.
    /// </summary>
    public static bool EnsureSeeded()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(FilePath)) return true;

        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(ResourceName);
            if (stream == null) return false;
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            return true;
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System, $"Не удалось посеять {FilePath}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Сравнить версию на диске с embedded и при необходимости пересеять.
    /// Используется из <c>VampireStartService</c> Шаг 2 (апгрейд словарей).
    /// </summary>
    public static CatalogUpdater.UpgradeResult UpgradeIfStale()
        => CatalogUpdater.UpgradeIfStaleAsync(FilePath, ResourceName);

    private static IReadOnlyList<Entry> LoadEntries()
    {
        lock (_gate)
        {
            if (_cache != null) return _cache;

            EnsureSeeded();
            try
            {
                if (!File.Exists(FilePath))
                {
                    _loadedFrom = "(none)";
                    _cache = new List<Entry>();
                    return _cache;
                }
                var json = File.ReadAllText(FilePath);
                var doc = JsonSerializer.Deserialize<Document>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                _loadedFrom = FilePath;
                _cache = doc?.Examples ?? new List<Entry>();
                return _cache;
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.System, $"Не удалось прочитать {FilePath}: {ex.Message}");
                _loadedFrom = "(error)";
                _cache = new List<Entry>();
                return _cache;
            }
        }
    }

    /// <summary>
    /// Сбросить статический кеш каталога. Вызывается из
    /// <see cref="VampireCatalogCacheReset.ResetAll"/> после пересева словарей
    /// (и в изолированных тестах, меняющих RPBOT_DATA_DIR).
    /// </summary>
    public static void ResetForTests()
    {
        lock (_gate)
        {
            _cache = null;
            _loadedFrom = "";
        }
    }

    /// <summary>
    /// Возвращает пример специализации для <paramref name="paramName"/>.
    /// Если ни категория, ни имя не нашлись — возвращает дефолт
    /// «бег / клинки / Тёмные ритуалы».
    /// </summary>
    public static string Get(string paramName)
    {
        if (string.IsNullOrEmpty(paramName)) return FallbackExamples;

        var entries = LoadEntries();
        foreach (var entry in entries)
        {
            // Сначала ищем явное имя в любой категории.
            if (entry.Examples != null
                && entry.Examples.TryGetValue(paramName, out var direct)
                && !string.IsNullOrEmpty(direct))
            {
                return direct;
            }
        }

        // Иначе — первый дефолт из подходящей категории. Категорию выбираем
        // по группам атрибутов/способностей.
        string? categoryToFind = null;
        if (VampireAttributeCatalog.Physical.Contains(paramName)) categoryToFind = "Attribute:Physical";
        else if (VampireAttributeCatalog.Social.Contains(paramName)) categoryToFind = "Attribute:Social";
        else if (VampireAttributeCatalog.Mental.Contains(paramName)) categoryToFind = "Attribute:Mental";
        else if (VampireAbilitiesCatalog.NamesInGroup(VampireAbilityGroup.Talents).Contains(paramName)) categoryToFind = "Ability:Talents";
        else if (VampireAbilitiesCatalog.NamesInGroup(VampireAbilityGroup.Skills).Contains(paramName)) categoryToFind = "Ability:Skills";
        else if (VampireAbilitiesCatalog.NamesInGroup(VampireAbilityGroup.Knowledges).Contains(paramName)) categoryToFind = "Ability:Knowledges";

        if (categoryToFind != null)
        {
            var entry = entries.FirstOrDefault(e => e.Category == categoryToFind);
            if (entry != null && entry.Examples != null
                && entry.Examples.TryGetValue("_default", out var def)
                && !string.IsNullOrEmpty(def))
            {
                return def;
            }
        }

        return FallbackExamples;
    }
}
