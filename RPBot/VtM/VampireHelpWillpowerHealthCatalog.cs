using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Воля и Здоровье.
/// </summary>
/// <remarks>
/// <para>Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.help_willpower_health.v20.json</c>; в рантайме читается из
/// <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_willpower_health.json</c>.</para>
/// </remarks>
public static class VampireHelpWillpowerHealthCatalog
{
    private const string ResourceName = "RPBot.Resources.help_willpower_health.v20.json";
    private const string TargetRelativePath = "vampire/help_willpower_health.json";

    /// <summary>Один параметр из каталога.</summary>
    public sealed class ItemEntry
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("description")] public string Description { get; set; } = "";
        [JsonPropertyName("levels")] public Dictionary<string, string> Levels { get; set; } = new();
    }

    /// <summary>Корневой документ.</summary>
    public sealed class Document
    {
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("source")] public string Source { get; set; } = "";
        [JsonPropertyName("topic")] public string Topic { get; set; } = "";
        [JsonPropertyName("lead")] public string Lead { get; set; } = "";
        [JsonPropertyName("items")] public List<ItemEntry> Items { get; set; } = new();
    }

    private static readonly object _gate = new();
    private static Document? _cache;
    private static string _loadedFrom = "";

    /// <summary>Абсолютный путь к файлу на диске.</summary>
    public static string FilePath =>
        Path.Combine(BotConfig.GetDataDirectory(), TargetRelativePath);

    /// <summary>Откуда загружены данные (для диагностики).</summary>
    public static string LoadedFrom => _loadedFrom;

    /// <summary>
    /// Гарантирует, что JSON существует на диске; если нет — копирует
    /// из embedded-ресурса. Не перезаписывает существующий файл — для
    /// апгрейда по версии используйте <see cref="UpgradeIfStale"/>.
    /// </summary>
    public static bool EnsureSeeded()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (File.Exists(FilePath)) return true;

        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                BotLogger.Warn(LogCategory.System,
                    $"HelpWillpowerHealthCatalog: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpWillpowerHealthCatalog: посеяно {FilePath} из embedded.");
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

    private static Document LoadDocument()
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
                    _cache = new Document();
                    return _cache;
                }
                var json = File.ReadAllText(FilePath);
                var doc = JsonSerializer.Deserialize<Document>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                _loadedFrom = FilePath;
                _cache = doc ?? new Document();
                if (_cache.Lead != null) _cache.Lead = CatalogUpdater.UnescapeHelpText(_cache.Lead);
                return _cache;
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.System, $"Не удалось прочитать {FilePath}: {ex.Message}");
                _loadedFrom = "(error)";
                _cache = new Document();
                return _cache;
            }
        }
    }

    /// <summary>
    /// Сбросить статический кеш каталога. Используется в изолированных тестах
    /// (см. IsolatedDataTestBase), которые меняют RPBOT_DATA_DIR между прогонами.
    /// </summary>
    public static void ResetForTests()
    {
        lock (_gate)
        {
            _cache = null;
            _loadedFrom = "";
        }
    }

    private static VampireHelpItem BuildItem(ItemEntry e)
    {
        IReadOnlyDictionary<int, string>? levels = null;
        if (e.Levels != null && e.Levels.Count > 0)
        {
            levels = e.Levels
                .Select(kv =>
                {
                    if (!int.TryParse(kv.Key, out var lvl)) return (Lvl: -1, Desc: "");
                    return (Lvl: lvl, Desc: kv.Value);
                })
                .Where(x => x.Lvl > 0 && !string.IsNullOrEmpty(x.Desc))
                .ToDictionary(x => x.Lvl, x => x.Desc);
        }
        return new VampireHelpItem(e.Key, e.Name, e.Description, levels);
    }

    /// <summary>
    /// Собрать секцию для отображения в справке.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = (doc.Items ?? new List<ItemEntry>())
            .Select(BuildItem)
            .ToList();

        return new VampireHelpSection(
            key: "willpower_health",
            title: "Воля и Здоровье",
            topic: string.IsNullOrEmpty(doc.Topic)
                ? "Воля / Здоровье / Человечность"
                : doc.Topic,
            lead: doc.Lead,
            items: items);
    }
}
