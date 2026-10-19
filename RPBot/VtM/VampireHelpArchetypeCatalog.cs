using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки: архетипы / Натура / Маска / Consonance.
/// Источник истины — embedded JSON <c>RPBot.Resources.help_archetype.v20.json</c>;
/// в рантайме читается из <see cref="BotConfig.GetDataDirectory"/>/<c>vampire/help_archetype.json</c>.
/// </summary>
/// <remarks>
/// <para>Структура JSON:</para>
/// <code>
/// {
///   "schema_version": 5,
///   "source": "...",
///   "topic": "Архетипы / Натура / Маска",
///   "lead": "...",                    // общий текст про Архетип, Натуру, Маску, Consonance
///   "archetypes": [
///     { "name": "Автократ", "restore": "каждый раз, когда добивается власти …" },
///     ...
///   ]
/// }
/// </code>
/// <para>Используется <see cref="VampireHelpBundleBuilder"/> при сборке bundle персонажа —
/// для секции «Архетип / Натура».</para>
/// <para>Точные формулировки <c>restore</c> совпадают с
/// <see cref="VampireParameterCatalog.GetArchetypeRestoreCondition"/> — это та же формула,
/// только вынесенная в справку. Расхождение считается ошибкой и должно правиться
/// одновременно в обоих местах.</para>
/// </remarks>
public static class VampireHelpArchetypeCatalog
{
    private const string ResourceName = "RPBot.Resources.help_archetype.v20.json";
    private const string TargetRelativePath = "vampire/help_archetype.json";

    /// <summary>Один архетип из каталога.</summary>
    public sealed class ArchetypeEntry
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("restore")] public string Restore { get; set; } = "";
    }

    /// <summary>Корневой документ.</summary>
    public sealed class Document
    {
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("source")] public string Source { get; set; } = "";
        [JsonPropertyName("topic")] public string Topic { get; set; } = "";
        [JsonPropertyName("lead")] public string Lead { get; set; } = "";
        [JsonPropertyName("archetypes")] public List<ArchetypeEntry> Archetypes { get; set; } = new();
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
    /// Гарантирует, что JSON существует на диске; если нет — копирует из embedded-ресурса.
    /// Не перезаписывает существующий файл — для апгрейда по версии используйте
    /// <see cref="UpgradeIfStale"/>.
    /// </summary>
    public static bool EnsureSeeded()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Миграция: раньше файл лежал в vampire/help/archetype.json.
        // Если нового пути ещё нет, а старый есть — переносим (и удаляем пустую подпапку help).
        if (!File.Exists(FilePath))
        {
            TryMigrateLegacyHelpPath();
        }

        if (File.Exists(FilePath)) return true;

        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                BotLogger.Warn(LogCategory.System,
                    $"HelpArchetypeCatalog: embedded resource '{ResourceName}' не найден.");
                return false;
            }
            using var fs = File.Create(FilePath);
            stream.CopyTo(fs);
            BotLogger.Info(LogCategory.System,
                $"HelpArchetypeCatalog: посеяно {FilePath} из embedded.");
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

    /// <summary>
    /// Одноразовая миграция со старого пути <c>vampire/help/archetype.json</c>
    /// на новый <c>vampire/help_archetype.json</c>. После копирования
    /// удаляет старый файл и (если та стала пустой) — пустую подпапку <c>help</c>.
    /// </summary>
    private static void TryMigrateLegacyHelpPath()
    {
        try
        {
            var dataDir = BotConfig.GetDataDirectory();
            var legacyDir = Path.Combine(dataDir, "vampire", "help");
            var legacyPath = Path.Combine(legacyDir, "archetype.json");
            if (!File.Exists(legacyPath)) return;

            File.Copy(legacyPath, FilePath);
            File.Delete(legacyPath);
            BotLogger.Info(LogCategory.System,
                $"HelpArchetypeCatalog: мигрировано {legacyPath} → {FilePath}.");

            if (Directory.Exists(legacyDir)
                && Directory.EnumerateFileSystemEntries(legacyDir).FirstOrDefault() == null)
            {
                Directory.Delete(legacyDir);
                BotLogger.Info(LogCategory.System,
                    $"HelpArchetypeCatalog: удалена пустая подпапка {legacyDir}.");
            }
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"HelpArchetypeCatalog: миграция со старого пути не удалась: {ex.Message}");
        }
    }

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
    /// Сбрасывает статический кеш каталога. Используется в изолированных
    /// тестах (<see cref="RPBot.IsolatedDataTestBase"/>), которые меняют
    /// переменную окружения <c>RPBOT_DATA_DIR</c> между прогонами: без сброса
    /// кеш продолжает возвращать данные из старого каталога.
    /// </summary>
    public static void ResetForTests()
    {
        lock (_gate)
        {
            _cache = null;
            _loadedFrom = "";
        }
    }

    /// <summary>Тема раздела («Архетипы / Натура / Маска»). Пустая строка при ошибке загрузки.</summary>
    public static string GetTopic()
        => LoadDocument().Topic ?? "";

    /// <summary>
    /// Вводный текст раздела: что такое Архетип, Натура, Маска и правило Consonance
    /// (восстановление воли за поведение в духе Натуры).
    /// </summary>
    public static string GetLead()
        => LoadDocument().Lead ?? "";

    /// <summary>Полный список архетипов из каталога (в порядке определения).</summary>
    public static IReadOnlyList<ArchetypeEntry> AllArchetypes()
        => LoadDocument().Archetypes ?? new List<ArchetypeEntry>();

    /// <summary>
    /// Найти архетип по нормализованному имени (как в <see cref="VampireParameterCatalog.NormalizeArchetype"/>).
    /// Регистронезависимо. null если не нашли.
    /// </summary>
    public static ArchetypeEntry? FindByName(string? archetypeName)
    {
        if (string.IsNullOrWhiteSpace(archetypeName)) return null;
        var trimmed = archetypeName.Trim();
        return AllArchetypes()
            .FirstOrDefault(a => string.Equals(a.Name, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Полный текст «{Имя} восстанавливает пункт Воли {условие}» для конкретного архетипа
    /// — дословно по V20 (рус. стр. 92–101):
    /// «Автократ восстанавливает пункт Воли каждый раз, когда добивается власти над другими индивидами».
    /// Используется в bundle персонажа.
    /// </summary>
    public static string FormatForArchetype(string? archetypeName)
    {
        var entry = FindByName(archetypeName);
        if (entry == null) return "";
        return string.IsNullOrEmpty(entry.Restore)
            ? entry.Name
            : $"{entry.Name} восстанавливает пункт Воли {entry.Restore}.";
    }

    /// <summary>
    /// Собрать секцию <see cref="VampireHelpSection"/> для каталога
    /// <see cref="VampireHelpCatalog"/>. Используется bundle'ом и пагинацией.
    /// </summary>
    public static VampireHelpSection BuildSection()
    {
        var doc = LoadDocument();
        var items = new List<VampireHelpItem>();
        foreach (var a in doc.Archetypes ?? new List<ArchetypeEntry>())
        {
            items.Add(new VampireHelpItem(
                key: a.Name,
                name: a.Name,
                description: string.IsNullOrEmpty(a.Restore)
                    ? ""
                    : $"Восстанавливает пункт Воли {a.Restore}.",
                extra: a.Restore));
        }
        return new VampireHelpSection(
            key: "archetype",
            title: "Архетипы / Натура / Маска",
            topic: doc.Topic,
            lead: doc.Lead,
            items: items);
    }
}
