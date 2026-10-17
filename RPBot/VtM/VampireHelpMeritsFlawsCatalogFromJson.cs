using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Достоинства и Недостатки (Merits/Flaws) — версия из JSON.
/// </summary>
/// <remarks>
/// <para>Источник истины — JSON в embedded-ресурсе
/// <c>RPBot.Resources.help_merits_flaws.v20.json</c>; в рантайме читается из
/// <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_merits_flaws.json</c>
/// (см. <see cref="EnsureSeeded"/>).</para>
/// <para>Каталог содержит 163 позиции (42 физ + 36 мент + 56 соц + 29 сверхъест.)
/// с дословными описаниями из V20 Corebook (Приложение, стр. 515–535).</para>
/// <para>Этот каталог пришёл на замену <see cref="VampireHelpMeritsFlawsCatalog"/>,
/// который остаётся в коде для обратной совместимости, но не используется
/// в <see cref="VampireHelpCatalog.AllSections"/>.</para>
/// </remarks>
public static class VampireHelpMeritsFlawsCatalogFromJson
{
    private const string ResourceName = "RPBot.Resources.help_merits_flaws.v20.json";
    private const string TargetRelativePath = "vampire/help_merits_flaws.json";

    /// <summary>Один пункт каталога (достоинство или недостаток).</summary>
    public sealed class MeritFlawEntry
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = ""; // "merit" | "flaw"
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("cost")] public string Cost { get; set; } = "";
        [JsonPropertyName("description")] public string Description { get; set; } = "";
    }

    /// <summary>Одна категория каталога (Физические / Ментальные / Социальные / Сверхъестественные).</summary>
    public sealed class Category
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("items")] public List<MeritFlawEntry> Items { get; set; } = new();
    }

    /// <summary>Корневой документ.</summary>
    public sealed class Document
    {
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("source")] public string Source { get; set; } = "";
        [JsonPropertyName("topic")] public string Topic { get; set; } = "";
        [JsonPropertyName("lead")] public string Lead { get; set; } = "";
        [JsonPropertyName("categories")] public List<Category> Categories { get; set; } = new();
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
                    $"HelpMeritsFlawsCatalogFromJson: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpMeritsFlawsCatalogFromJson: посеяно {FilePath} из embedded.");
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
    /// </summary>
    public static CatalogUpdater.UpgradeResult UpgradeIfStale()
        => CatalogUpdater.UpgradeIfStaleAsync(FilePath, ResourceName);

    /// <summary>
    /// Загружает и кэширует корневой документ из файла на диске
    /// (предварительно вызывает <see cref="EnsureSeeded"/>).
    /// </summary>
    public static Document LoadDocument()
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
    /// Сбросить статический кеш каталога. Используется в изолированных тестах.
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
    /// В V20 каноне ДиН живут в 4 категориях, поэтому вместо одного плоского
    /// списка Items возвращаются все 4 категории как отдельные вложенные
    /// секции — для совместимости с фреймворком отображения они склеиваются
    /// в один BundleItems с префиксом категории.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = new List<VampireHelpItem>();

        if (doc.Categories != null)
        {
            foreach (var cat in doc.Categories)
            {
                if (cat.Items == null) continue;
                foreach (var entry in cat.Items)
                {
                    var costLabel = entry.Cost ?? "";
                    var typeRu = string.Equals(entry.Type, "flaw", StringComparison.OrdinalIgnoreCase)
                        ? "недостаток"
                        : "достоинство";
                    var name = $"{entry.Name} [{costLabel} {ShortCategory(cat.Name)}]";
                    // Extra содержит категорию и тип — пригодится фильтрам bundle.
                    var extra = $"{typeRu}|{cat.Id}|{entry.Type}";
                    items.Add(new VampireHelpItem(
                        key: entry.Id,
                        name: name,
                        description: entry.Description,
                        levels: null,
                        extra: extra));
                }
            }
        }

        return new VampireHelpSection(
            key: "merits_flaws",
            title: "Достоинства и Недостатки",
            topic: string.IsNullOrEmpty(doc.Topic)
                ? "Достоинства и недостатки V20 (Приложение, 163 позиции)"
                : doc.Topic,
            lead: doc.Lead,
            items: items);
    }

    private static string ShortCategory(string name)
    {
        // "Физические" -> "Физ", "Ментальные" -> "Мент", "Социальные" -> "Соц",
        // "Сверхъестественные" -> "Сверхъест."
        return name switch
        {
            "Физические" => "Физ",
            "Ментальные" => "Мент",
            "Социальные" => "Соц",
            "Сверхъестественные" => "Сверхъест.",
            _ => name,
        };
    }

    /// <summary>
    /// Найти запись по русскому имени (например, «Амбидекстр»).
    /// Регистронезависимо. null если не нашли.
    /// </summary>
    public static VampireHelpItem? FindByRussianName(string? russianName)
    {
        if (string.IsNullOrWhiteSpace(russianName)) return null;
        var needle = russianName.Trim();
        foreach (var item in BuildSection().Items)
        {
            var name = item.Name ?? "";
            var open = name.IndexOf('[');
            if (open > 0)
            {
                var ru = name.Substring(0, open).Trim();
                if (string.Equals(ru, needle, StringComparison.OrdinalIgnoreCase)) return item;
            }
            else if (string.Equals(name, needle, StringComparison.OrdinalIgnoreCase)) return item;
        }
        return null;
    }

    /// <summary>
    /// Вернуть все записи указанной категории (например, "physical").
    /// Используется визардом Шага 5.1 для подгрузки в селектор.
    /// </summary>
    public static List<MeritFlawEntry> ItemsByCategory(string categoryId)
    {
        var doc = LoadDocument();
        if (doc.Categories == null) return new List<MeritFlawEntry>();
        var cat = doc.Categories.FirstOrDefault(c =>
            string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase));
        return cat?.Items ?? new List<MeritFlawEntry>();
    }

    /// <summary>
    /// Полный список имён категорий (для фильтров UI).
    /// </summary>
    public static List<string> CategoryIds()
    {
        var doc = LoadDocument();
        if (doc.Categories == null) return new List<string>();
        return doc.Categories.Select(c => c.Id).ToList();
    }
}
