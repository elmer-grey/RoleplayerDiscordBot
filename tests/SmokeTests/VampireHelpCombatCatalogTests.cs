using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты боевого каталога справки (<c>/v_combat_help</c>): 6 секций,
/// изоляция от общего /v_help, embed-пагинация в Discord-лимиты,
/// боевой префикс кнопок <c>vtm_chelp:*</c>.
/// </summary>
[Collection("BotConfig")]
public class VampireHelpCombatCatalogTests : IsolatedDataTestBase
{
    public VampireHelpCombatCatalogTests() : base("vtm_help_combat") { }

    private static readonly string[] ExpectedKeys =
    {
        "basics", "maneuvers", "damage_types", "armor", "weapons", "diablerie",
    };

    /// <summary>Боевой каталог: ровно 6 секций в фиксированном порядке.</summary>
    [Fact]
    public void Combat_Catalog_HasSixSections_InOrder()
    {
        var sections = VampireHelpCombatCatalog.AllSections();
        Assert.Equal(6, sections.Count);
        Assert.Equal(ExpectedKeys, sections.Select(s => s.Key).ToArray());
    }

    /// <summary>Ключи секций уникальны; у каждой секции есть title/items.</summary>
    [Fact]
    public void Combat_Catalog_KeysUnique_SectionsNotEmpty()
    {
        var sections = VampireHelpCombatCatalog.AllSections();
        var keys = sections.Select(s => s.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(System.StringComparer.OrdinalIgnoreCase).Count());

        foreach (var s in sections)
        {
            Assert.False(string.IsNullOrEmpty(s.Title));
            Assert.False(string.IsNullOrEmpty(s.Topic));
            Assert.NotEmpty(s.Items);
        }
    }

    /// <summary>FindSection находит все боевые секции и null для мусора.</summary>
    [Fact]
    public void Combat_FindSection_ResolvesAllKeys()
    {
        foreach (var key in ExpectedKeys)
        {
            var found = VampireHelpCombatCatalog.FindSection(key);
            Assert.NotNull(found);
            Assert.Equal(key, found!.Key, ignoreCase: true);
        }
        Assert.Null(VampireHelpCombatCatalog.FindSection("__нет__"));
    }

    /// <summary>Диаблери теперь только в боевом каталоге: общий /v_help её не находит.</summary>
    [Fact]
    public void Combat_Diablerie_MissingFromGeneralCatalog()
    {
        Assert.Null(VampireHelpCatalog.FindSection("diablerie"));
        Assert.NotNull(VampireHelpCombatCatalog.FindSection("diablerie"));
        // Боевые ключи не в общем списке секций.
        Assert.DoesNotContain(VampireHelpCatalog.AllSections(), s => s.Key == "diablerie");
        Assert.DoesNotContain(VampireHelpCatalog.AllSections(), s => s.Key == "weapons");
        Assert.DoesNotContain(VampireHelpCatalog.AllSections(), s => s.Key == "armor");
    }

    /// <summary>Манёвры/оружие/броня генерируются из каталогов: счётчик items согласован.</summary>
    [Fact]
    public void Combat_Sections_GenerateItemsFromManeuverCatalog()
    {
        var maneuvers = VampireHelpCombatCatalog.FindSection("maneuvers")!;
        var expected = VampireManeuverCatalog.Melee.Count + VampireManeuverCatalog.Ranged.Count
            + VampireManeuverCatalog.General.Count;
        Assert.Equal(expected, maneuvers.Items.Count);

        var weapons = VampireHelpCombatCatalog.FindSection("weapons")!;
        var expectedWeapons = VampireManeuverCatalog.MeleeWeapons.Count + VampireManeuverCatalog.RangedWeapons.Count;
        Assert.Equal(expectedWeapons, weapons.Items.Count);

        var armor = VampireHelpCombatCatalog.FindSection("armor")!;
        // Классы брони + 2 правила (защита/ограничения).
        Assert.Equal(VampireManeuverCatalog.Armor.Count + 2, armor.Items.Count);
    }

    /// <summary>Каждая боевая секция строится в Discord-лимиты на каждой странице.</summary>
    [Fact]
    public void Combat_Embed_WithinDiscordLimits()
    {
        foreach (var s in VampireHelpCombatCatalog.AllSections())
        {
            int pageCount = VampireHelpEmbed.CalcPageCount(s.Key);
            Assert.True(pageCount >= 1);
            for (int p = 0; p < pageCount; p++)
            {
                var e = VampireHelpEmbed.Build(s.Key, null, p);
                Assert.NotNull(e);
                Assert.True(e.Fields.Length <= 25, $"[{s.Key} стр.{p}] полей {e.Fields.Length} > 25");
                foreach (var f in e.Fields)
                {
                    Assert.True((f.Value?.Length ?? 0) <= 1024, $"[{s.Key} стр.{p}] поле {f.Name} > 1024");
                }
            }
        }
    }

    /// <summary>CalcPageCount/embed резолвят боевые ключи через общий API (fallback общий+боевой).</summary>
    [Fact]
    public void Combat_Embed_ResolvesCombatSectionKeys()
    {
        var embed = VampireHelpEmbed.Build("basics", null);
        Assert.NotNull(embed);
        Assert.NotEmpty(embed.Fields);
        // Диаблери после переноса всё ещё строится через общий Build (fallback в боевой каталог).
        var diablerie = VampireHelpEmbed.Build("diablerie", null);
        Assert.NotEmpty(diablerie.Fields);
    }

    /// <summary>Боевой оверлей: кнопки nav/page несут префикс vtm_chelp и парсятся назад.</summary>
    [Fact]
    public void Combat_Overlay_UsesCombatPrefix()
    {
        var sections = VampireHelpCombatCatalog.AllSections();
        var overlay = VampireHelpComponents.BuildFullOverlay(
            "maneuvers", 1, 3, sections, VampireHelpComponents.CombatPrefix);
        Assert.NotNull(overlay);
        Assert.True(VampireHelpComponents.IsCombatButton(
            VampireHelpComponents.BuildNavId(VampireHelpComponents.CombatPrefix, "armor")));
        // Roundtrip: nav c боевым префиксом распознаётся TryParsePrefix.
        var id = VampireHelpComponents.BuildNavId(VampireHelpComponents.CombatPrefix, "armor");
        Assert.True(VampireHelpComponents.TryParsePrefix(id, out var prefix, out var action, out var key));
        Assert.Equal(VampireHelpComponents.CombatPrefix, prefix);
        Assert.Equal("nav", action);
        Assert.Equal("armor", key);
        // Roundtrip для page.
        var pageId = VampireHelpComponents.BuildPageId(VampireHelpComponents.CombatPrefix, "basics", 2);
        Assert.True(VampireHelpComponents.TryParsePrefix(pageId, out var p2, out var a2, out var s2));
        Assert.Equal(VampireHelpComponents.CombatPrefix, p2);
        Assert.Equal("page", a2);
        Assert.Equal("basics/2", s2);
        // Общий префикс не распознаётся как боевой.
        Assert.False(VampireHelpComponents.IsCombatButton(
            VampireHelpComponents.BuildNavId("virtues")));
    }

    /// <summary>Навигация по боевому каталогу: первая секция без «Назад», последняя без «Вперёд».</summary>
    [Fact]
    public void Combat_Navigation_Bounds()
    {
        var sections = VampireHelpCombatCatalog.AllSections();
        var first = VampireHelpComponents.BuildNavigationRow(
            sections[0].Key, sections, VampireHelpComponents.CombatPrefix);
        var last = VampireHelpComponents.BuildNavigationRow(
            sections[^1].Key, sections, VampireHelpComponents.CombatPrefix);

        // У первой нет кнопки «◀ Назад», у последней нет «Вперёд ▶» (иначе
        // nav привёл бы в каталог общей справки — списки разные).
        string LabelsOf(MessageComponent m)
            => string.Join("|", m.Components.OfType<ActionRowComponent>()
                .SelectMany(r => r.Components)
                .OfType<ButtonComponent>()
                .Select(b => b.Label));

        var firstLabels = LabelsOf(first);
        var lastLabels = LabelsOf(last);
        Assert.False(firstLabels.Contains("◀ Назад"), $"У первой секции не должно быть «Назад»: {firstLabels}");
        Assert.True(firstLabels.Contains("Вперёд ▶"), $"У первой секции должна быть «Вперёд»: {firstLabels}");
        Assert.True(lastLabels.Contains("◀ Назад"), $"У последней секции должен быть «Назад»: {lastLabels}");
        Assert.False(lastLabels.Contains("Вперёд ▶"), $"У последней секции не должно быть «Вперёд»: {lastLabels}");
    }
}
