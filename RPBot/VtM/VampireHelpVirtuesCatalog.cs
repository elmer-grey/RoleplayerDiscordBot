using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Добродетели (Conscience / Self-Control / Courage).
/// </summary>
/// <remarks>
/// <para>Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.help_virtues.v20.json</c>; в рантайме читается из
/// <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_virtues.json</c>.</para>
/// </remarks>
public static class VampireHelpVirtuesCatalog
{
    private const string ResourceName = "RPBot.Resources.help_virtues.v20.json";
    private const string TargetRelativePath = "vampire/help_virtues.json";

    /// <summary>Одна добродетель из каталога.</summary>
    public sealed class VirtueEntry
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("description")] public string Description { get; set; } = "";
    }

    /// <summary>Корневой документ.</summary>
    public sealed class Document
    {
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("source")] public string Source { get; set; } = "";
        [JsonPropertyName("topic")] public string Topic { get; set; } = "";
        [JsonPropertyName("lead")] public string Lead { get; set; } = "";
        [JsonPropertyName("virtues")] public List<VirtueEntry> Virtues { get; set; } = new();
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
                    $"HelpVirtuesCatalog: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpVirtuesCatalog: посеяно {FilePath} из embedded.");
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
    /// Собрать секцию для отображения в справке.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = (doc.Virtues ?? new List<VirtueEntry>())
            .Select(e => new VampireHelpItem(e.Key, e.Name, e.Description))
            .ToList();

        return new VampireHelpSection(
            key: "virtues",
            title: "Добродетели",
            topic: string.IsNullOrEmpty(doc.Topic)
                ? "Conscience / Self-Control / Courage (шпаргалка)"
                : doc.Topic,
            lead: doc.Lead,
            items: items);
    }

    /// <summary>
    /// Описание конкретной добродетели для bundle (по level 1..5).
    /// </summary>
    public static string Format(int dots, string kind)
    {
        var tier = dots switch
        {
            >= 5 => "высочайший",
            4 => "превосходный",
            3 => "выраженный",
            2 => "прочный",
            _ => "базовый"
        };
        return $"{KindRu(kind)} — {dots} ({tier})";
    }

    private static string KindRu(string? kind) => kind?.ToLowerInvariant() switch
    {
        "conscience" => "Совесть",
        "self_control" or "selfcontrol" => "Самообладание",
        "courage" => "Храбрость",
        _ => kind ?? ""
    };
}
