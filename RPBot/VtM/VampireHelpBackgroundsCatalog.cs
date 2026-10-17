using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Фоны (Backgrounds).
/// </summary>
/// <remarks>
/// <para>Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.help_backgrounds.v20.json</c>; в рантайме читается из
/// <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_backgrounds.json</c>
/// (см. <see cref="EnsureSeeded"/>).</para>
/// <para>Для фонов, у которых в JSON нет <c>levels</c>, описание уровней
/// выводится из короткого <c>description</c>.</para>
/// </remarks>
public static class VampireHelpBackgroundsCatalog
{
    private const string ResourceName = "RPBot.Resources.help_backgrounds.v20.json";
    private const string TargetRelativePath = "vampire/help_backgrounds.json";

    /// <summary>Один фон из каталога.</summary>
    public sealed class BackgroundEntry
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
        [JsonPropertyName("backgrounds")] public List<BackgroundEntry> Backgrounds { get; set; } = new();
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
                    $"HelpBackgroundsCatalog: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpBackgroundsCatalog: посеяно {FilePath} из embedded.");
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
            _loadedFrom = string.Empty;
        }
    }

    /// <summary>
    /// Собрать секцию для отображения в справке. Используется
    /// <see cref="VampireHelpBundleBuilder"/> и общим embed-каталогом.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = (doc.Backgrounds ?? new List<BackgroundEntry>())
            .Select(BuildItem)
            .ToList();

        return new VampireHelpSection(
            key: "backgrounds",
            title: "Фоны",
            topic: string.IsNullOrEmpty(doc.Topic)
                ? "Шпаргалка по фонам V20"
                : doc.Topic,
            lead: doc.Lead,
            items: items);
    }

    private static VampireHelpItem BuildItem(BackgroundEntry e)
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
    /// Найти запись фона по русскому имени (например, «Союзники» из «Союзники (Allies)»).
    /// Формат имён — «Русское (English)», но для устойчивости к старым данным
    /// русская часть определяется по кириллице (до скобок или внутри скобок).
    /// Регистронезависимо. null если не нашли.
    /// </summary>
    public static VampireHelpItem? FindByRussianName(string? russianName)
    {
        if (string.IsNullOrWhiteSpace(russianName)) return null;
        var needle = russianName.Trim();
        foreach (var item in BuildSection().Items)
        {
            if (MatchesRussianName(item.Name, needle)) return item;
        }
        return null;
    }

    private static bool MatchesRussianName(string? name, string needle)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (string.Equals(name, needle, System.StringComparison.OrdinalIgnoreCase))
            return true;
        var open = name.IndexOf('(');
        var close = name.LastIndexOf(')');
        if (open >= 0 && close > open)
        {
            var before = name.Substring(0, open).Trim();
            var inside = name.Substring(open + 1, close - open - 1).Trim();
            // Русской считается та часть, где есть кириллица.
            var ru = HasCyrillic(before) ? before : (!string.IsNullOrEmpty(inside) && HasCyrillic(inside) ? inside : before);
            if (string.Equals(ru, needle, System.StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool HasCyrillic(string text)
    {
        foreach (var ch in text)
            if (ch >= 'а' && ch <= 'я' || ch >= 'А' && ch <= 'Я' || ch == 'ё' || ch == 'Ё')
                return true;
        return false;
    }
}
