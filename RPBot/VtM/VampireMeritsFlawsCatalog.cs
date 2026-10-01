using System;
using System.Collections.Generic;
using System.Linq;

namespace RPBot.VtM;

/// <summary>
/// Каталог канонических Достоинств (Merits) и Недостатков (Flaws) VtM V20.
/// </summary>
/// <remarks>
/// <para>Источник: VtM V20 Corebook, Приложение «Достоинства и недостатки», стр. 519–535
/// (PDF-страницы 529–545, см. <c>rules-source/v20_din_525-545.txt</c>).</para>
/// <para>Каталог загружается из JSON-справочника <c>Resources/help_merits_flaws.v20.json</c>
/// через <see cref="VampireHelpMeritsFlawsCatalogFromJson"/>. Содержит все 163 записи
/// (42 физических + 36 ментальных + 56 социальных + 29 сверхъестественных).</para>
/// <para>Цены в диапазоне 1..7. На Шаге 5 игрок распределяет freebie-пул:
/// Merits покупаются за freebie, Flaws дают бонусные пункты к пулу.</para>
/// <para>Перечень не исчерпывающий — игрок может попросить рассказчика
/// добавить произвольное Merit/Flaw через свободный ввод имени, если
/// его нет в каталоге. В таком случае цена выбирается рассказчиком.</para>
/// </remarks>
public static class VampireMeritsFlawsCatalog
{
    /// <summary>Достоинство из каталога.</summary>
    public sealed record MeritEntry(string Name, int Cost, string Category, string Description);

    /// <summary>Недостаток из каталога.</summary>
    public sealed record FlawEntry(string Name, int Cost, string Category, string Description);

    private static IReadOnlyList<MeritEntry>? _meritsCache;
    private static IReadOnlyList<FlawEntry>? _flawsCache;
    private static bool _loadFailed;

    /// <summary>
    /// Канонические Merits V20 (42 физических + 15 ментальных + 19 социальных +
    /// 14 сверхъестественных = 90 достоинств). Источник: V20 Corebook, Приложение.
    /// </summary>
    public static IReadOnlyList<MeritEntry> Merits
        => _meritsCache ??= LoadEntries(includeMerits: true)
            .Select(e => new MeritEntry(e.Name, e.Cost, e.Category, e.Description))
            .ToList();

    /// <summary>
    /// Канонические Flaws V20 (30 физических + 21 ментальных + 34 социальных +
    /// 15 сверхъестественных = 100 недостатков). Источник: V20 Corebook, Приложение.
    /// </summary>
    public static IReadOnlyList<FlawEntry> Flaws
        => _flawsCache ??= LoadEntries(includeMerits: false)
            .Select(e => new FlawEntry(e.Name, e.Cost, e.Category, e.Description))
            .ToList();

    private readonly record struct RawEntry(string Name, int Cost, string Category, string Description);

    private static IReadOnlyList<RawEntry> LoadEntries(bool includeMerits)
    {
        if (_loadFailed)
            return Array.Empty<RawEntry>();

        try
        {
            var json = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
            var wantedType = includeMerits ? "merit" : "flaw";
            var result = new List<RawEntry>(capacity: 256);
            foreach (var category in json.Categories)
            {
                var categoryName = category.Name;
                foreach (var item in category.Items)
                {
                    if (!string.Equals(item.Type, wantedType, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var cost = ParseCost(item.Cost);
                    result.Add(new RawEntry(item.Name, cost, categoryName, item.Description));
                }
            }
            return result;
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            Console.Error.WriteLine($"[MeritsFlawsCatalog] Не удалось загрузить каталог ДиН: {ex.Message}");
            return Array.Empty<RawEntry>();
        }
    }

    /// <summary>
    /// Парсит строку цены из JSON ("4 пункта", "1-3 пункта", "5") в int.
    /// Берёт первое число диапазона, округление вниз.
    /// </summary>
    internal static int ParseCost(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return 1;
        var digits = new string(raw.TakeWhile(c => char.IsDigit(c) || c == '-' || c == ' ').ToArray()).Trim();
        if (string.IsNullOrEmpty(digits))
            return 1;

        // Может быть диапазон "1-3 пункта" — берём первую цифру.
        var dashIdx = digits.IndexOf('-', 1);
        var first = dashIdx > 0 ? digits[..dashIdx].Trim() : digits;
        return int.TryParse(first, out var n) ? n : 1;
    }

    /// <summary>Получить Merit по имени (null, если нет в каталоге).</summary>
    public static MeritEntry? FindMerit(string name)
        => Merits.FirstOrDefault(m => m.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));

    /// <summary>Получить Flaw по имени (null, если нет в каталоге).</summary>
    public static FlawEntry? FindFlaw(string name)
        => Flaws.FirstOrDefault(f => f.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));

    /// <summary>Разрешённая цена (1..7).</summary>
    public static bool IsValidCost(int cost) => cost >= 1 && cost <= 7;
}
