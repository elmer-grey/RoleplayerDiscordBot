using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Дисциплины (канонический набор V20).
/// </summary>
/// <remarks>
/// <para>Канонический набор — 18 дисциплин (17 основных +
/// «Тауматургическая Защита», считающаяся отдельной дисциплиной).</para>
/// <para>Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.help_disciplines.v20.json</c>; в рантайме читается из
/// <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_disciplines.json</c>
/// (см. <see cref="EnsureSeeded"/>).</para>
/// <para>Имена совпадают с <see cref="VampireParameterCatalog.AllDisciplines"/>.</para>
/// </remarks>
public static class VampireHelpDisciplinesCatalog
{
    private const string ResourceName = "RPBot.Resources.help_disciplines.v20.json";
    private const string TargetRelativePath = "vampire/help_disciplines.json";

    /// <summary>Одна дисциплина из каталога.</summary>
    public sealed class DisciplineEntry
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
        [JsonPropertyName("disciplines")] public List<DisciplineEntry> Disciplines { get; set; } = new();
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
                    $"HelpDisciplinesCatalog: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpDisciplinesCatalog: посеяно {FilePath} из embedded.");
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

    private static VampireHelpItem BuildItem(DisciplineEntry e)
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
    /// Собрать секцию для отображения в справке. Используется
    /// <see cref="VampireHelpBundleBuilder"/> и общим embed-каталогом.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = (doc.Disciplines ?? new List<DisciplineEntry>())
            .Select(BuildItem)
            .ToList();

        return new VampireHelpSection(
            key: "disciplines",
            title: "Дисциплины",
            topic: string.IsNullOrEmpty(doc.Topic)
                ? "Шпаргалка по 18 каноническим дисциплинам V20"
                : doc.Topic,
            lead: doc.Lead,
            items: items);
    }

    /// <summary>
    /// Найти запись дисциплины по ключу (slug имени из <see cref="VampireHelpItem.Key"/>).
    /// Регистронезависимо. null если не нашли.
    /// </summary>
    public static VampireHelpItem? FindByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var trimmed = key.Trim();
        return BuildSection().Items
            .FirstOrDefault(i => string.Equals(i.Key, trimmed, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Найти запись дисциплины по русскому имени (<see cref="VampireHelpItem.Name"/>).
    /// Используется при матчинге с <c>VampireCharacter.Disciplines</c> (где ключи — русские):
    /// имя каталога допускает формат «Анимализм (Animalism)», ключ листа — «Анимализм»,
    /// поэтому сравнивается только часть до скобок. Регистронезависимо.
    /// </summary>
    public static VampireHelpItem? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        return BuildSection().Items
            .FirstOrDefault(i => string.Equals(NameBeforeParens(i.Name), NameBeforeParens(trimmed), System.StringComparison.OrdinalIgnoreCase));
    }

    private static string NameBeforeParens(string name)
    {
        var idx = name.IndexOf('(');
        return idx >= 0 ? name[..idx].Trim() : name.Trim();
    }
}
