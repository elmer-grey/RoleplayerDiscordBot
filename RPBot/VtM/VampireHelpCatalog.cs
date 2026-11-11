using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Фасад каталога справочника VtM: собирает секции из всех частных
/// каталогов (<see cref="VampireHelpArchetypeCatalog"/>,
/// <see cref="VampireHelpVirtuesCatalog"/> и др.) в единый список.
/// </summary>
/// <remarks>
/// <para>Сейчас секции:</para>
/// <list type="bullet">
/// <item><c>archetype</c> — Архетипы / Натура / Маска / Consonance.</item>
/// <item><c>virtues</c> — Добродетели.</item>
/// <item><c>attributes</c> — Атрибуты.</item>
/// <item><c>abilities</c> — Способности.</item>
/// <item><c>disciplines</c> — Дисциплины.</item>
/// <item><c>backgrounds</c> — Фоны.</item>
/// <item><c>clans</c> — Кланы.</item>
/// <item><c>merits_flaws</c> — Достоинства и Недостатки.</item>
/// <item><c>willpower_health</c> — Воля и Здоровье.</item>
/// <item><c>blood_frenzy</c> — Кровь и ярость (V5: испытания, ярость, Искра жизни).</item>
/// <item><c>diablerie</c> — Диаблери (V20: механика выкушенной души, команда мастера).</item>
/// </list>
/// <para>Каждая секция — это <see cref="VampireHelpSection"/>. Bundle
/// фильтрует секции/элементы по выбранным значениям персонажа через
/// <see cref="VampireHelpBundleBuilder"/>.</para>
/// </remarks>
public static class VampireHelpCatalog
{
    /// <summary>Все секции в фиксированном порядке (для пагинации).</summary>
    public static IReadOnlyList<VampireHelpSection> AllSections() => new VampireHelpSection[]
    {
        VampireHelpArchetypeCatalog.BuildSection(),
        VampireHelpVirtuesCatalog.BuildSection(),
        VampireHelpAttributesCatalog.BuildSection(),
        VampireHelpAbilitiesCatalog.BuildSection(),
        VampireHelpDisciplinesCatalog.BuildSection(),
        VampireHelpBackgroundsCatalog.BuildSection(),
        VampireHelpClansCatalog.BuildSection(),
        VampireHelpMeritsFlawsCatalogFromJson.BuildSection(),
        VampireHelpWillpowerHealthCatalog.BuildSection(),
        VampireHelpBloodFrenzyCatalog.BuildSection(),
        VampireHelpDiablerieCatalog.BuildSection(),
    };

    /// <summary>Найти секцию по ключу. null если нет.</summary>
    public static VampireHelpSection? FindSection(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        foreach (var s in AllSections())
        {
            if (string.Equals(s.Key, key, System.StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }
}
