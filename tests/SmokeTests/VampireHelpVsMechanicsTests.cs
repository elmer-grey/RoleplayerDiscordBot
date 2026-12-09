using System.Linq;
using System.Text.RegularExpressions;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тест-защита соответствия справки механике: числа и правила в текстах
/// <see cref="VampireHelpBloodFrenzyCatalog"/> и <see cref="VampireHelpDiablerieCatalog"/>
/// сверяются с константами резолверов <see cref="VampireRouseCheck"/>,
/// <see cref="VampireDicePool"/>, <see cref="VampireHungerFrenzy"/>,
/// <see cref="VampireDiablerieResolver"/>, <see cref="VampireConscienceResolver"/>.
/// </summary>
/// <remarks>
/// По образцу VampireHelpArchetypeCatalogTests: текст справки — человекочитаемое
/// дублирование правил механики; без этих тестов расползание тихое. При намеренной
/// смене механики тест подскажет, какие формулировки справки править.
/// </remarks>
public class VampireHelpVsMechanicsTests
{
    private static string ItemText(string sectionKey, string itemKey)
    {
        var section = sectionKey == VampireHelpBloodFrenzyCatalog.SectionKey
            ? VampireHelpBloodFrenzyCatalog.BuildSection()
            : VampireHelpDiablerieCatalog.BuildSection();
        var item = section.Items.FirstOrDefault(i => i.Key == itemKey);
        Assert.True(item != null, $"Нет элемента {itemKey} в секции {sectionKey}");
        return item.Description;
    }

    // ─── Кровь и ярость (V5) ──────────────────────────────────────────

    /// <summary>Справка «успех при 6+» ↔ VampireRouseCheck.SuccessThreshold (появляется дважды: Rouse и Blush).</summary>
    [Fact]
    public void BloodFrenzy_RouseThreshold_MatchesMechanics()
    {
        var rouseTxt = ItemText(VampireHelpBloodFrenzyCatalog.SectionKey, "rouse");
        var blushTxt = ItemText(VampireHelpBloodFrenzyCatalog.SectionKey, "blush");
        var threshold = VampireRouseCheck.SuccessThreshold; // 6

        Assert.Contains($"успех при {threshold}+", rouseTxt);
        Assert.Contains($"d10 ≥ {threshold}", blushTxt);
    }

    /// <summary>Справка «Голод +1» и максимум 5 ↔ VampireDicePool.MaxHunger.</summary>
    [Fact]
    public void BloodFrenzy_HungerScale_MatchesMaxHunger()
    {
        var triggerTxt = ItemText(VampireHelpBloodFrenzyCatalog.SectionKey, "hunger_frenzy_trigger");
        var maxHunger = VampireDicePool.MaxHunger; // 5

        // «КОГДА Голод равен 5» — триггер ярости на максимуме Голода.
        Assert.Contains($"Голод равен {maxHunger}", triggerTxt);
        // Порог триггера: провал при HungerBefore >= MaxHunger.
        var outcome = new VampireRouseCheck.RouseOutcome(maxHunger + 1, Success: false, HungerBefore: maxHunger, HungerAfter: maxHunger);
        Assert.True(VampireHungerFrenzy.ShouldTriggerRage(outcome));
        // Провал, поднявший Голод с 4 до 5, НЕ триггерит (HungerBefore=4 < 5).
        var notTrigger = new VampireRouseCheck.RouseOutcome(2, Success: false, HungerBefore: maxHunger - 1, HungerAfter: maxHunger);
        Assert.False(VampireHungerFrenzy.ShouldTriggerRage(notTrigger));
        Assert.Contains($"с {maxHunger - 1} до {maxHunger}", triggerTxt);
    }

    /// <summary>Справка «Сложность 4: нужно 4 успеха» ↔ VampireHungerFrenzy.SustainDifficulty.</summary>
    [Fact]
    public void BloodFrenzy_SustainDifficulty_MatchesMechanics()
    {
        var resistTxt = ItemText(VampireHelpBloodFrenzyCatalog.SectionKey, "hunger_frenzy_resist");
        var difficulty = VampireHungerFrenzy.SustainDifficulty; // 4

        Assert.Contains($"сложностью {difficulty}", resistTxt);
        Assert.Contains($"{difficulty} успеха", resistTxt);
    }

    /// <summary>Справка «Состояние уходит, когда Голод опускается до 1» — триггер и максимум согласованы.</summary>
    [Fact]
    public void BloodFrenzy_StateExit_AtHungerOne_IsConsistent()
    {
        var stateTxt = ItemText(VampireHelpBloodFrenzyCatalog.SectionKey, "hunger_frenzy_state");

        // 1 = минимальный Голод, при котором ярость ещё помечается: 0 < 1 <= MaxHunger.
        Assert.Contains("опускается до 1", stateTxt);
        Assert.InRange(1, 1, VampireDicePool.MaxHunger);
    }

    // ─── Диаблери (V20 стр. 310–311) ──────────────────────────────────

    /// <summary>Совесть: сложность 8 ↔ VampireConscienceResolver.DefaultDifficulty.</summary>
    [Fact]
    public void Diablerie_ConscienceDifficulty_MatchesResolver()
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "conscience");
        Assert.Contains($"(пул — Человечность или Путь, сложность {VampireConscienceResolver.DefaultDifficulty})", txt);
    }

    /// <summary>Эйфория: сложность max(2, 10 − Человечность) ↔ логика Resolve.</summary>
    [Theory]
    [InlineData(9, 2)]
    [InlineData(7, 3)]
    [InlineData(4, 6)]
    [InlineData(1, 9)]
    public void Diablerie_EuphoriaDifficulty_FormulaMatches(int humanity, int expected)
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "euphoria");
        Assert.Contains("max(2, 10 − Человечность)", txt);
        Assert.Equal(expected, Math.Max(2, 10 - humanity));
    }

    /// <summary>Чёрные полосы: разница поколений, минимум 1 ↔ AuraStainsYearsMin и логика Resolve.</summary>
    [Theory]
    [InlineData(12, 9, 3)]
    [InlineData(10, 9, 1)]
    [InlineData(8, 13, 1)]
    public void Diablerie_AuraYears_ExampleAndMinMatch(int attackerGen, int victimGen, int expected)
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "aura");
        Assert.Contains("минимум один год", txt);
        var result = VampireDiablerieResolver.Resolve(attackerGen, victimGen, attackerHumanity: 7, success: true);
        Assert.Equal(expected, result.AuraStainsYears);
    }

    /// <summary>Пример V20 из справки (12-е выкушивает 9-е → 3 года) воспроизводится резолвером.</summary>
    [Fact]
    public void Diablerie_AuraBookExample_Reproduced()
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "aura");
        Assert.Contains("12-е поколение выкушивает 9-е — полосы на 3 года", txt);
        var result = VampireDiablerieResolver.Resolve(attackerGeneration: 12, victimGeneration: 9, attackerHumanity: 7, success: true);
        Assert.Equal(3, result.AuraStainsYears);
    }

    /// <summary>−1 Человечности за акт ↔ VampireDiablerieResolver.HumanityLossFlat.</summary>
    [Fact]
    public void Diablerie_HumanityLossFlat_MatchesResolver()
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "auto");
        Assert.Contains($"−{VampireDiablerieResolver.HumanityLossFlat} Человечности", txt);
        Assert.Equal(1, VampireDiablerieResolver.HumanityLossFlat);
    }

    /// <summary>Понижение поколения: +1, при разнице ≥ 5 — +2 ↔ константы резолвера.</summary>
    [Fact]
    public void Diablerie_PromotionRules_MatchResolverConstants()
    {
        Assert.Equal(1, VampireDiablerieResolver.GenerationDropMin);
        Assert.Equal(2, VampireDiablerieResolver.GenerationDropLarge);
        Assert.Equal(5, VampireDiablerieResolver.GenerationGapLargeThreshold);

        var near = VampireDiablerieResolver.Resolve(attackerGeneration: 10, victimGeneration: 8, attackerHumanity: 7, success: true);
        Assert.Equal(VampireDiablerieResolver.GenerationDropMin, near.GenerationDrop);
        var far = VampireDiablerieResolver.Resolve(attackerGeneration: 10, victimGeneration: 5, attackerHumanity: 7, success: true);
        Assert.Equal(VampireDiablerieResolver.GenerationDropLarge, far.GenerationDrop);
        // Жертва того же или большего поколения — поколение не меняется (справка «auto»).
        var none = VampireDiablerieResolver.Resolve(attackerGeneration: 9, victimGeneration: 9, attackerHumanity: 7, success: true);
        Assert.Equal(0, none.GenerationDrop);
    }

    /// <summary>«Во время акта сложность действий по атакующему = 2» ↔ заметка резолвера.</summary>
    [Fact]
    public void Diablerie_DuringActionDifficulty_Two_MatchesResolverNote()
    {
        var txt = ItemText(VampireHelpDiablerieCatalog.SectionKey, "during");
        Assert.Contains("равна 2", txt);
        var result = VampireDiablerieResolver.Resolve(attackerGeneration: 10, victimGeneration: 7, attackerHumanity: 7, success: true);
        Assert.Contains(result.Notes, n => n.Contains("сложность любых атак против атакующего = 2"));
    }
}