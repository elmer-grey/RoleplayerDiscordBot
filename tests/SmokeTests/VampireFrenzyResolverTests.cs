using System;
using System.Linq;
using RPBot.VtM;
using Xunit;

namespace RPBot.Tests;

/// <summary>
/// Тесты чистой логики <see cref="VampireFrenzyResolver"/>.
/// </summary>
public class VampireFrenzyResolverTests
{
    private static VampireCharacter Make(string clan = "Гангрел",
        int selfControl = 3, int courage = 3, string? instincts = null)
    {
        var c = new VampireCharacter
        {
            Clan = clan,
            CharacterId = Guid.NewGuid(),
            PlayerId = 1,
        };
        c.Virtues[VampireParameterCatalog.VirtueConscience] = 3;
        c.Virtues[VampireParameterCatalog.VirtueSelfControl] = selfControl;
        c.Virtues[VampireParameterCatalog.VirtueCourage] = courage;
        if (instincts != null)
            c.Virtues["Инстинкты"] = 1;
        return c;
    }

    [Fact]
    public void ComputePoolSize_Frenzy_UsesSelfControl()
    {
        var c = Make(selfControl: 4);
        Assert.Equal(4, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    [Fact]
    public void ComputePoolSize_Rotschreck_UsesCourage()
    {
        var c = Make(courage: 2);
        Assert.Equal(2, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Rötschreck));
    }

    [Fact]
    public void ComputePoolSize_ClampsToFive()
    {
        var c = Make(selfControl: 99);
        Assert.Equal(5, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    // Решение владельца 17.10.2026 (адаптация V20 стр. 287):
    // пул ярости = Самоконтроль − (Голод − 1), минимум 0.
    [Fact]
    public void ComputePoolSize_Frenzy_CappedByHunger()
    {
        var c = Make(selfControl: 4);
        c.Hunger = 3; // 4 − (3−1) = 2
        Assert.Equal(2, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    [Fact]
    public void ComputePoolSize_Frenzy_HungerOneLeavesPoolIntact()
    {
        var c = Make(selfControl: 3);
        c.Hunger = 1; // 3 − 0 = 3
        Assert.Equal(3, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    [Fact]
    public void ComputePoolSize_Frenzy_HungerFloorsPoolAtZero()
    {
        var c = Make(selfControl: 1);
        c.Hunger = 5; // 1 − 4 < 0 → 0
        Assert.Equal(0, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    [Fact]
    public void ComputePoolSize_Rotschreck_NotCappedByHunger()
    {
        // Книга ограничивает кровью только самоконтроль/инстинкты; смелость — нет.
        var c = Make(courage: 3);
        c.Hunger = 5;
        Assert.Equal(3, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Rötschreck));
    }

    // Достоинство «Спокойный» (V20 стр. 524): пул сопротивления ярости +2 d10.
    [Fact]
    public void ComputePoolSize_ComposedMerits_GainsTwoDice()
    {
        var c = Make(selfControl: 4);
        c.Merits["Спокойный"] = 3;
        Assert.Equal(6, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    [Fact]
    public void ComputePoolSize_ComposedMerits_RotschreckAlsoGains()
    {
        var c = Make(courage: 2);
        c.Merits["Спокойный"] = 3;
        Assert.Equal(4, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Rötschreck));
    }

    [Fact]
    public void ComputePoolSize_ComposedMerits_StacksAfterHungerCut()
    {
        // Голод режет добродетель, а бонус мерита прибавляется после.
        var c = Make(selfControl: 4);
        c.Hunger = 3;                                    // 4 − (3−1) = 2
        c.Merits["Спокойный"] = 3;                       // 2 + 2 = 4
        Assert.Equal(4, VampireFrenzyResolver.ComputePoolSize(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
    }

    // Недостаток «Вспыльчивость» (V20 стр. 525): сложность сопротивления ярости +2.
    [Fact]
    public void ComputeDifficulty_HotTempered_FrenzyDifficultyUp()
    {
        var c = Make(selfControl: 3);
        c.Flaws["Вспыльчивость"] = 2;
        Assert.Equal(8, VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 3, "Вентру", c));
    }

    [Fact]
    public void ComputeDifficulty_HotTempered_CappedAtTen()
    {
        var c = Make(selfControl: 3);
        c.Flaws["Вспыльчивость"] = 2;
        Assert.Equal(10, VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 8, 3, "Вентру", c));
    }

    [Fact]
    public void ComputeDifficulty_HotTempered_WithoutCharacterParameter_NoChange()
    {
        // Вызовы без листа (существующие сайты) не ломаются.
        Assert.Equal(6, VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 3, "Вентру"));
    }

    [Fact]
    public void ComputeDifficulty_AddsBrujahBonus()
    {
        Assert.Equal(8, VampireFrenzyResolver.ComputeDifficulty(VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 3, "Бруха"));
    }

    [Fact]
    public void ComputeDifficulty_BrujahCappedAtTen()
    {
        Assert.Equal(10, VampireFrenzyResolver.ComputeDifficulty(VampireFrenzyResolver.FrenzyKind.Frenzy, 8, 3, "Бруха"));
    }

    [Fact]
    public void ComputeDifficulty_NonBrujah_NoBonus()
    {
        Assert.Equal(6, VampireFrenzyResolver.ComputeDifficulty(VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 3, "Вентру"));
    }

    [Fact]
    public void HorrorActDifficulty_MapsConscienceToDifficulty()
    {
        Assert.Equal(6, VampireFrenzyResolver.HorrorActDifficulty(3)); // 9-3
        Assert.Equal(8, VampireFrenzyResolver.HorrorActDifficulty(1)); // 9-1=8
        Assert.Equal(4, VampireFrenzyResolver.HorrorActDifficulty(5)); // 9-5=4
    }

    [Fact]
    public void IsInstinctDriven_NoSelfControl_NoInstincts_False()
    {
        var c = Make(selfControl: 0);
        Assert.False(VampireFrenzyResolver.IsInstinctDriven(c));
    }

    [Fact]
    public void IsInstinctDriven_HasInstincts_NoSelfControl_True()
    {
        var c = Make(selfControl: 0, instincts: "Инстинкты");
        Assert.True(VampireFrenzyResolver.IsInstinctDriven(c));
    }

    [Fact]
    public void IsInstinctDriven_HasSelfControl_FalseEvenIfInstinctsPresent()
    {
        var c = Make(selfControl: 3, instincts: "Инстинкты");
        Assert.False(VampireFrenzyResolver.IsInstinctDriven(c));
    }

    [Fact]
    public void Roll_InstinctDriven_AlwaysUnleashed_AndPicksAtavism()
    {
        var c = Make(clan: "Гангрел", selfControl: 0, instincts: "Инстинкты");
        var rng = new RPBot.VtM.SeededRandom(42);

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, rng, rollAtavism: true);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.Unleashed, result.Outcome);
        Assert.NotNull(result.ActiveAtavism);
        Assert.Single(c.ActiveAtavisms);
        Assert.Contains(result.ActiveAtavism!, c.ActiveAtavisms);
    }

    [Fact]
    public void Roll_InstinctDriven_NonGangrel_NoAtavism()
    {
        var c = Make(clan: "Вентру", selfControl: 0, instincts: "Инстинкты");
        var rng = new RPBot.VtM.SeededRandom(42);

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, rng, rollAtavism: true);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.Unleashed, result.Outcome);
        Assert.Null(result.ActiveAtavism);
        Assert.Empty(c.ActiveAtavisms);
    }

    [Fact]
    public void Roll_NoSuccesses_Unleashed_WithGangrelAtavism()
    {
        var c = Make(clan: "Гангрел", selfControl: 3);
        // Подсовываем 3 единицы — все < 6, успехов 0. Picker вернёт индекс 1.
        var fake = new FixedDiceRandom(new[] { 1, 1, 1 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake, rollAtavism: true);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.Unleashed, result.Outcome);
        Assert.Equal(0, result.Successes);
        Assert.NotNull(result.ActiveAtavism);
    }

    [Fact]
    public void Roll_SomeSuccesses_PartiallyContained()
    {
        var c = Make(selfControl: 3);
        // 2 успеха (7, 8), 1 провал (3).
        var fake = new FixedDiceRandom(new[] { 7, 8, 3 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.PartiallyContained, result.Outcome);
        Assert.Equal(2, result.Successes);
        Assert.Equal(2, result.RoundsContained);
        Assert.Equal(2, result.AccumulatedSuccesses);
        Assert.Null(result.ActiveAtavism); // не Гангрел
    }

    [Fact]
    public void Roll_HighDifficulty_SixCubeIsNotSuccess()
    {
        var c = Make(selfControl: 3);
        // Сложность 8 (Ротшрек — солнце): куб 6 не даёт успеха, куб 8 — даёт.
        var fake = new FixedDiceRandom(new[] { 6, 7, 8 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Rötschreck, 8, 0, fake);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.PartiallyContained, result.Outcome);
        Assert.Equal(1, result.Successes);
    }

    [Fact]
    public void Roll_LowDifficulty_FiveCubeIsSuccess()
    {
        var c = Make(selfControl: 3);
        // Сложность 3 (Запах крови): кубы 5 и 4 дают два успеха.
        var fake = new FixedDiceRandom(new[] { 5, 4 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 3, 0, fake);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.PartiallyContained, result.Outcome);
        Assert.Equal(2, result.Successes);
    }

    [Fact]
    public void Roll_AccumulatedSuccesses_ReachesFive_FullySuppressed()
    {
        var c = Make(selfControl: 3);
        // 2 успеха — добавим ещё 3 накопленных.
        var fake = new FixedDiceRandom(new[] { 7, 8, 3 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 3, fake);

        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.FullySuppressed, result.Outcome);
        Assert.Equal(5, result.AccumulatedSuccesses);
    }

    [Fact]
    public void Roll_DeterministicWithSameDice()
    {
        var c1 = Make(selfControl: 3);
        var c2 = Make(selfControl: 3);
        var fake1 = new FixedDiceRandom(new[] { 7, 8, 3 });
        var fake2 = new FixedDiceRandom(new[] { 7, 8, 3 });

        var r1 = VampireFrenzyResolver.Roll(c1, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake1);
        var r2 = VampireFrenzyResolver.Roll(c2, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake2);

        Assert.Equal(r1.Outcome, r2.Outcome);
        Assert.Equal(r1.Successes, r2.Successes);
        Assert.Equal(r1.PoolSize, r2.PoolSize);
    }

    [Fact]
    public void Roll_AtavismAddedOnce_OnRepeatedRolls()
    {
        var c = Make(clan: "Гангрел", selfControl: 3);
        // Подсовываем 1 — успехов нет, но атавизм добавляется по индексу 1.
        var fake = new FixedDiceRandom(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 });

        VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake, rollAtavism: true);
        var firstAtavism = c.ActiveAtavisms.Single();

        // Повторный бросок с тем же рандомом — тот же атавизм, дубликат не добавляется.
        var fake2 = new FixedDiceRandom(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 });
        VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake2, rollAtavism: true);

        Assert.Single(c.ActiveAtavisms);
        Assert.Equal(firstAtavism, c.ActiveAtavisms[0]);
    }

    [Fact]
    public void Roll_CustomAtavismPicker_Respected()
    {
        var c = Make(clan: "Гангрел", selfControl: 3);
        var fake = new FixedDiceRandom(new[] { 1, 1, 1 });

        var result = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake,
            rollAtavism: true,
            atavismPicker: idx => $"CUSTOM_{idx}");

        Assert.Equal("CUSTOM_1", result.ActiveAtavism);
        Assert.Contains("CUSTOM_1", c.ActiveAtavisms);
    }

    [Fact]
    public void Roll_SavesAccumulatedToCharacter()
    {
        var c = Make(selfControl: 3);
        var fake = new FixedDiceRandom(new[] { 7, 8, 3 }); // 2 успеха

        VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0, fake);

        Assert.Equal(2, VampireFrenzyResolver.GetAccumulated(c, VampireFrenzyResolver.FrenzyKind.Frenzy));
        Assert.Equal(0, VampireFrenzyResolver.GetAccumulated(c, VampireFrenzyResolver.FrenzyKind.Rötschreck));
    }

    [Fact]
    public void Roll_AccumulatesBetweenCalls_UntilFive()
    {
        var c = Make(selfControl: 3);

        // 1-й бросок: 2 успеха (7, 8, 3). Аккумулятор = 2.
        VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0,
            new FixedDiceRandom(new[] { 7, 8, 3 }));
        Assert.Equal(2, c.FrenzyAccumulatedSuccesses);

        // 2-й бросок: ещё 3 успеха (7, 8, 9). Аккумулятор 2 + 3 = 5 → FullySuppressed.
        var second = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6,
            c.FrenzyAccumulatedSuccesses,
            new FixedDiceRandom(new[] { 7, 8, 9 }));
        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.FullySuppressed, second.Outcome);
        Assert.Equal(5, c.FrenzyAccumulatedSuccesses);
    }

    [Fact]
    public void Roll_FailedAttempt_ResetsAccumulator()
    {
        var c = Make(clan: "Вентру", selfControl: 3);

        // 1-й бросок: 2 успеха. Аккумулятор = 2.
        VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6, 0,
            new FixedDiceRandom(new[] { 7, 8, 3 }));
        Assert.Equal(2, c.FrenzyAccumulatedSuccesses);

        // 2-й бросок: 0 успехов (все 1). Аккумулятор сбрасывается в 0.
        var second = VampireFrenzyResolver.Roll(c, VampireFrenzyResolver.FrenzyKind.Frenzy, 6,
            c.FrenzyAccumulatedSuccesses,
            new FixedDiceRandom(new[] { 1, 1, 1 }));
        Assert.Equal(VampireFrenzyResolver.FrenzyRollOutcome.Unleashed, second.Outcome);
        Assert.Equal(0, c.FrenzyAccumulatedSuccesses);
    }

    [Fact]
    public void ResetAccumulators_ClearsBoth()
    {
        var c = Make();
        c.FrenzyAccumulatedSuccesses = 4;
        c.RötschreckAccumulatedSuccesses = 3;

        VampireFrenzyResolver.ResetAccumulators(c);

        Assert.Equal(0, c.FrenzyAccumulatedSuccesses);
        Assert.Equal(0, c.RötschreckAccumulatedSuccesses);
    }

    [Fact]
    public void FrenzyRollResult_Describe_HasExpectedSubstrings()
    {
        var noDice = System.Array.Empty<int>();
        var r1 = new VampireFrenzyResolver.FrenzyRollResult(
            VampireFrenzyResolver.FrenzyRollOutcome.FullySuppressed, 3, noDice, 5, 6, 5, 0, null);
        Assert.Contains("усмирён", r1.Describe());

        var r2 = new VampireFrenzyResolver.FrenzyRollResult(
            VampireFrenzyResolver.FrenzyRollOutcome.PartiallyContained, 3, noDice, 2, 6, 2, 2, null);
        Assert.Contains("сдерживается 2", r2.Describe());

        var r3 = new VampireFrenzyResolver.FrenzyRollResult(
            VampireFrenzyResolver.FrenzyRollOutcome.Unleashed, 3, noDice, 0, 6, 0, 0, null);
        Assert.Contains("вырвался", r3.Describe());
    }

    /// <summary>Адаптер фиксированных бросков — для детерминизма тестов.
    /// Реализует <see cref="IRandom"/> напрямую, минуя <see cref="SystemRandomAdapter"/>
    /// (он sealed).</summary>
    private sealed class FixedDiceRandom : RPBot.VtM.IRandom
    {
        private readonly System.Collections.Generic.Queue<int> _values;
        public FixedDiceRandom(System.Collections.Generic.IEnumerable<int> values)
        {
            _values = new System.Collections.Generic.Queue<int>(values);
        }
        public int Next(int minValue, int maxValue)
        {
            // Внешний код вызывает Next(min,max) — нам нужно отдать значение из очереди,
            // игнорируя границы.
            if (_values.Count == 0) return minValue;
            return _values.Dequeue();
        }
    }
}
