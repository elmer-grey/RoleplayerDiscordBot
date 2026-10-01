using System.Collections.Generic;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты на гибридный подсчёт V20+V5 (v2):
///   • 3 этапа: сырые → кровавая проверка → отмена «1» с приоритетом «свой→чужой»;
///   • специализация применяется после отмен и только при не-кровавом броске;
///   • V20-ступени: Условный/Умеренный/Безусловный/Исключительный/Феноменальный;
///   • Провал vs Неудача по `sum_ones > sum_raw`.
///
/// Полная спецификация и нумерация примеров — в файле-эталоне
/// <c>files/hybrid-roll-v20v5-v2.md</c> состояния сессии.
/// </summary>
public class VampireHybridV2Tests
{
    private static int[] A(params int[] xs) => xs;

    // ─────────────── Примеры 11–20 (первая десятка) ───────────────

    [Fact]
    public void Ex11_ModerateAndHunger()
    {
        var regular = A(7, 7);
        var hunger = A(9);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Unconditional, r.Outcome); // 3 успеха
        Assert.Equal(3, r.Total);
    }

    [Fact]
    public void Ex12_MessyTriumph_RegularSuccess_AndTenInHunger()
    {
        var regular = A(5, 6);
        var hunger = A(10, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyTriumph, r.Outcome);
    }

    [Fact]
    public void Ex13_TwoOnesFromRegular_EatHungerSuccesses_Failure()
    {
        var regular = A(1, 1);
        var hunger = A(6, 8);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Failure, r.Outcome); // sum_ones=2 == sum_raw=2
        Assert.Equal(0, r.Total);
    }

    [Fact]
    public void Ex14_TwoOnesFromHunger_EatRegularSuccesses_Failure()
    {
        var regular = A(6, 6);
        var hunger = A(1, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Failure, r.Outcome); // sum_ones=2 == sum_raw=2
        Assert.Equal(0, r.Total);
    }

    [Fact]
    public void Ex15_OneHungerEatsRegular_Moderate()
    {
        var regular = A(6, 6, 6);
        var hunger = A(1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Moderate, r.Outcome); // 3-1=2
        Assert.Equal(2, r.Total);
    }

    [Fact]
    public void Ex16_MessyTriumph_WithTenInRegular()
    {
        var regular = A(1, 8, 10);
        var hunger = A(10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyTriumph, r.Outcome);
    }

    [Fact]
    public void Ex17_MessyFailure_OneInHunger_NoRegularSuccess()
    {
        var regular = A(4);
        var hunger = A(1, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyFailure, r.Outcome);
    }

    [Fact]
    public void Ex18_ThreeOnesFromRegular_EatTwoHungerTens_Botch()
    {
        var regular = A(1, 1, 1);
        var hunger = A(10, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Botch, r.Outcome); // sum_ones=3 > sum_raw=2
        Assert.Equal(0, r.Total);
    }

    [Fact]
    public void Ex19_OneRegularEatsRegular_OneHungerEatsRegular_Conditional()
    {
        var regular = A(9, 9, 9, 1);
        var hunger = A(1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Conditional, r.Outcome); // 3 -1 (regular) -1 (hunger→regular) = 1
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void Ex20_ThreeOnesRegular_OneHunger_Botch()
    {
        var regular = A(1, 1, 1, 8);
        var hunger = A(5, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Botch, r.Outcome); // sum_ones=4 > sum_raw=1
        Assert.Equal(0, r.Total);
    }

    // ─────────────── Примеры 21–30 (вторая десятка) ───────────────

    [Fact]
    public void Ex21_OnlyRegular_Moderate()
    {
        var regular = A(6, 7);
        var hunger = A(5);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Moderate, r.Outcome);
        Assert.Equal(2, r.Total);
    }

    [Fact]
    public void Ex22_HungerTensWithoutRegularSuccess_Exceptional()
    {
        // Не кровавый триумф: reg_raw=0. Специализация даёт +2 за две «10».
        var regular = A(3, 4);
        var hunger = A(10, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        Assert.Equal(HybridOutcome.Exceptional, r.Outcome); // 2 (hunger) + 2 (spec) = 4
        Assert.Equal(4, r.Total);
    }

    [Fact]
    public void Ex23_TwoRegularOnes_EatHungerTen_Botch()
    {
        var regular = A(1, 1);
        var hunger = A(10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Botch, r.Outcome); // sum_ones=2 > sum_raw=1
    }

    [Fact]
    public void Ex24_RegularOneEatsHunger_Moderate()
    {
        var regular = A(1);
        var hunger = A(7, 8, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Moderate, r.Outcome); // 0 + 2 = 2
        Assert.Equal(2, r.Total);
    }

    [Fact]
    public void Ex25_RegularOneEatsRegularHungerOneEatsHunger_Conditional()
    {
        var regular = A(7, 7, 1);
        var hunger = A(7, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.Conditional, r.Outcome); // 1+0
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void Ex26_MessyTriumph_WithRegularOne()
    {
        var regular = A(1, 6);
        var hunger = A(1, 10);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyTriumph, r.Outcome);
    }

    [Fact]
    public void Ex27_MessyFailure_NoRegularSuccesses_OneInHunger()
    {
        var regular = A(5, 5, 5, 1);
        var hunger = A(3, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyFailure, r.Outcome);
    }

    [Fact]
    public void Ex28_HungerOneEatsRegularTen_SpecSaves_Conditional()
    {
        var regular = A(10);
        var hunger = A(1, 5);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        // Кровавая: reg_raw=1, в hunger нет «10» → мимо.
        // Отмен: hunger_one=1, hun_raw=0 → идёт в regular, reg_after=0.
        // Специализация: +1 за «10» в regular.
        // total = 1 → Условный.
        Assert.Equal(HybridOutcome.Conditional, r.Outcome);
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void Ex29_HungerOneEatsRegularEight_Failure()
    {
        var regular = A(8, 8, 1);
        var hunger = A(5, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        // reg_ones=1 ест 8 → reg_after=1. hun_ones=1: hun=0 → ест reg, reg_after=0.
        // sum_ones=2 == sum_raw=2 → Неудача.
        Assert.Equal(HybridOutcome.Failure, r.Outcome);
        Assert.Equal(0, r.Total);
    }

    [Fact]
    public void Ex30_TwoHungerOnesEatTwoRegularTens_SpecSaves_Moderate()
    {
        var regular = A(10, 10);
        var hunger = A(1, 1);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        // Кровавая: reg=2, в hunger нет «10» → мимо.
        // hun_ones=2 → обе в regular, reg_after=0.
        // Специализация: 2 «10» → +2.
        // total = 2 → Умеренный.
        Assert.Equal(HybridOutcome.Moderate, r.Outcome);
        Assert.Equal(2, r.Total);
    }

    // ─────────────── Контрольные edge-cases ───────────────

    [Fact]
    public void EmptyHunger_OnlyV20_NoBloodOutcomes()
    {
        // Для воли/Человечности hunger-пула нет → кровавых пометок не бывает.
        var regular = A(10, 10, 1);
        var hunger = System.Array.Empty<int>();
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.False(r.IsMessy);
        // reg_raw=2 (10+10), reg_ones=1, reg_after=1 → Условный.
        Assert.Equal(HybridOutcome.Conditional, r.Outcome);
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void EmptyHunger_WithSpec_RegularTen_Conditional()
    {
        // L8 (аудит): пустой hunger + специализация + одна «10» в regular.
        // По правилу (c) одна «10» → 2 успеха после спецы.
        // 0 единиц для отмен → total=2 → Умеренный.
        var regular = A(10);
        var hunger = System.Array.Empty<int>();
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        Assert.False(r.IsMessy);
        Assert.Equal(HybridOutcome.Moderate, r.Outcome);
        Assert.Equal(2, r.Total);
    }

    [Fact]
    public void EmptyHunger_WithSpec_RegularTenPlusOne_Conditional()
    {
        // L8 (аудит): пустой hunger + спеца + regular=[10, 1].
        // reg_raw=2 (спеца даёт +1 за «10»). reg_ones=1 ест успех → 1.
        // sum_ones=1 == sum_raw=1 → Неудача по таблице, но спеца даёт
        // ещё 1 за «10» (правило (c)) → 1 → Условный.
        var regular = A(10, 1);
        var hunger = System.Array.Empty<int>();
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        Assert.False(r.IsMessy);
        Assert.Equal(HybridOutcome.Conditional, r.Outcome);
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void EmptyRegular_MessyFailureIfHungerOne()
    {
        var regular = System.Array.Empty<int>();
        var hunger = A(1, 5);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        Assert.Equal(HybridOutcome.MessyFailure, r.Outcome);
    }

    [Fact]
    public void EmptyRegular_NoHungerOne_NoMessy_BotchFromSpec()
    {
        var regular = System.Array.Empty<int>();
        var hunger = A(5);
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, null);
        // reg=0, hun=1, но hun нет «1» → не кровавый. total=0. sum_ones=0, sum_raw=1 → Неудача.
        Assert.Equal(HybridOutcome.Failure, r.Outcome);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<System.ArgumentNullException>(
            () => VampireDicePool.EvaluateHybrid(null!, System.Array.Empty<int>(), null));
        Assert.Throws<System.ArgumentNullException>(
            () => VampireDicePool.EvaluateHybrid(System.Array.Empty<int>(), null!, null));
    }

    [Fact]
    public void SpecSavesFromBotch_Conditional()
    {
        // Правило (c): 10 → 2 успеха, потом 1 ест успех.
        // regular [1,1,1,10,10]: reg_raw=2 → +2 от спецы = 4. 3 «1» едят → 1.
        var regular = A(1, 1, 1, 10, 10);
        var hunger = System.Array.Empty<int>();
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        Assert.Equal(HybridOutcome.Conditional, r.Outcome);
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void SpecNotEnough_RemainsBotch()
    {
        // regular [1,1,1,1,10]: 4 «1» + 1 «10»=2 успеха. 2−4 → 0. sum_ones=4 > sum_raw=1 → Провал.
        // Специализация: 1 «10» → +1, но reg_after=−4 уже зажат в 0. Спеца прибавляется СВЕРХУ отмен → 0+1=1 → Условный.
        // По правилу (c) «специализация расщепляет ДО отмен»: было 1 успех, спеца=2, отмены 4 «1» едят 2 → 0. Провал.
        var regular = A(1, 1, 1, 1, 10);
        var hunger = System.Array.Empty<int>();
        var r = VampireDicePool.EvaluateHybrid(regular, hunger, "тени");
        // С моим порядком (спеца до отмен): 2 − 4 = 0. sum_ones=4>sum_raw=1 → Провал.
        Assert.Equal(HybridOutcome.Botch, r.Outcome);
    }

    [Fact]
    public void Label_RussianValues_AsSpecified()
    {
        var r1 = VampireDicePool.EvaluateHybrid(A(6), A(), null);
        Assert.Equal(HybridRollResult.LabelConditional, r1.Label());

        var r2 = VampireDicePool.EvaluateHybrid(A(6, 6), A(), null);
        Assert.Equal(HybridRollResult.LabelModerate, r2.Label());

        var r3 = VampireDicePool.EvaluateHybrid(A(6, 6, 6, 6, 6), A(), null);
        Assert.Equal(HybridRollResult.LabelPhenomenal, r3.Label());
    }

    // ───── L9: локализованные константы ──────────────────────────────────

    [Theory]
    [InlineData(HybridOutcome.MessyTriumph, "🩸 Кровавый триумф")]
    [InlineData(HybridOutcome.MessyFailure, "🩸 Кровавый провал")]
    [InlineData(HybridOutcome.Botch, "⚫ Провал")]
    [InlineData(HybridOutcome.Failure, "❌ Неудача")]
    [InlineData(HybridOutcome.Conditional, "✅ Условный успех")]
    [InlineData(HybridOutcome.Moderate, "✅ Умеренный успех")]
    [InlineData(HybridOutcome.Unconditional, "✅ Безусловный успех")]
    [InlineData(HybridOutcome.Exceptional, "✅ Исключительный успех")]
    [InlineData(HybridOutcome.Phenomenal, "✅ Феноменальный успех")]
    public void Label_AllOutcomes_HaveExpectedText(HybridOutcome outcome, string expected)
    {
        var rec = new HybridRollResult(
            outcome, Total: 0,
            RegRaw: 0, HunRaw: 0,
            RegOnes: 0, HunOnes: 0,
            RegAfter: 0, HunAfter: 0,
            SpecBonus: 0, HasHungerPool: true);
        Assert.Equal(expected, rec.Label());
    }

    [Fact]
    public void Label_AllConstants_AreUnique()
    {
        var labels = new[]
        {
            HybridRollResult.LabelMessyTriumph,
            HybridRollResult.LabelMessyFailure,
            HybridRollResult.LabelBotch,
            HybridRollResult.LabelFailure,
            HybridRollResult.LabelConditional,
            HybridRollResult.LabelModerate,
            HybridRollResult.LabelUnconditional,
            HybridRollResult.LabelExceptional,
            HybridRollResult.LabelPhenomenal,
            HybridRollResult.LabelUnknown,
        };
        Assert.Equal(labels.Length, labels.Distinct().Count());
    }
}
