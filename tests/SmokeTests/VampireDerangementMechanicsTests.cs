using System;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Механика расстройств (V20 стр. 313–317), сплит «автомeханика / решение
/// мастера» (решение владельца 2026-11-17).
/// </summary>
public class VampireDerangementMechanicsTests
{
    private static VampireCharacter Char(params string[] derangements) => new()
    {
        CharacterId = Guid.NewGuid(),
        CharacterName = "Тест",
        Derangements = derangements.ToList(),
    };

    // ─── Константы V20 ────────────────────────────────────────────────────

    [Fact]
    public void V20_Numbers()
    {
        Assert.Equal(7, VampireDerangementMechanics.BulimiaConscienceDifficulty);
        Assert.Equal(6, VampireDerangementMechanics.AnimismDifficultyVictimAlive);
        Assert.Equal(9, VampireDerangementMechanics.AnimismDifficultyVictimDead);
        Assert.Equal(3, VampireDerangementMechanics.SchizophreniaFrenzyPenalty);
        Assert.Equal(1, VampireDerangementMechanics.MegalomaniaWillpoolBonus);
        Assert.Equal(3, VampireDerangementMechanics.SchizophreniaWillpoolPenalty);
        Assert.Equal(8, VampireDerangementMechanics.HysteriaFrenzyDifficulty);
    }

    // ─── Пул авто-проверок Воли: моды Мегаломании/Шизофрении ──────────────

    [Fact]
    public void Willpool_Plain_EqualsCurrentPoints()
    {
        var c = WithWillpower(5);
        var p = VampireDerangementMechanics.WillpoolForAutoRoll(c);
        Assert.Equal(5, p.BasePool);
        Assert.Equal(5, p.AdjustedPool);
        Assert.Empty(p.Adjustments);
    }

    [Fact]
    public void Willpool_Megalomania_PlusOne()
    {
        var p = VampireDerangementMechanics.WillpoolForAutoRoll(WithWillpower(5, "Мегаломания"));
        Assert.Equal(5, p.BasePool);
        Assert.Equal(6, p.AdjustedPool);
        Assert.Contains(p.Adjustments, a => a.Contains("Мегаломания") && a.Contains("+1"));
    }

    [Fact]
    public void Willpool_Schizophrenia_MinusThree()
    {
        var p = VampireDerangementMechanics.WillpoolForAutoRoll(WithWillpower(6, "Шизофрения"));
        Assert.Equal(6, p.BasePool);
        Assert.Equal(3, p.AdjustedPool);
        Assert.Contains(p.Adjustments, a => a.Contains("Шизофрения") && a.Contains("−3"));
    }

    [Fact]
    public void Willpool_Both_ClampedAtZero()
    {
        // 2 + 1 − 3 = 0: кламп вниз не даёт отрицательного пула.
        var p = VampireDerangementMechanics.WillpoolForAutoRoll(
            WithWillpower(2, "Мегаломания", "Шизофрения"));
        Assert.Equal(2, p.BasePool);
        Assert.Equal(0, p.AdjustedPool);
        Assert.Equal(2, p.Adjustments.Count);
    }

    [Fact]
    public void Willpool_NullCharacter_RaisesZero()
    {
        var p = VampireDerangementMechanics.WillpoolForAutoRoll(null);
        Assert.Equal(0, p.BasePool);
        Assert.Equal(0, p.AdjustedPool);
    }

    // ─── Истерия: авто-проверка Воли при деградации Человечности ─────────

    [Fact]
    public void Hysteria_NoDerangement_ReturnsNull()
    {
        Assert.Null(VampireDerangementMechanics.RollHysteriaCheck(WithWillpower(4), new FixedDie(1)));
        Assert.Null(VampireDerangementMechanics.RollHysteriaCheck(null, new FixedDie(1)));
    }

    [Fact]
    public void Hysteria_Fail_TriggersFrenzy()
    {
        // 4 куба FixedDie(3): 0 успехов (нужно ≥ 8) → Triggered.
        var r = VampireDerangementMechanics.RollHysteriaCheck(
            WithWillpower(4, "Истерия"), new FixedDie(3))!;
        Assert.True(r.Triggered);
        Assert.Equal(0, r.Successes);
        Assert.Equal(8, r.Difficulty);
        Assert.Equal(4, r.Dice.Length);
        Assert.Null(r.Note);
    }

    [Fact]
    public void Hysteria_Success_Held()
    {
        // 3 куба FixedDie(9): 3 успеха ≥ 1 → сдержался.
        var r = VampireDerangementMechanics.RollHysteriaCheck(
            WithWillpower(3, "Истерия"), new FixedDie(9))!;
        Assert.False(r.Triggered);
        Assert.Equal(3, r.Successes);
    }

    [Fact]
    public void Hysteria_NoWillpool_TriggersWithNote()
    {
        // Пул 0 → немедленный приступ с примечанием.
        var r = VampireDerangementMechanics.RollHysteriaCheck(
            WithWillpower(0, "Истерия"), new FixedDie(9))!;
        Assert.True(r.Triggered);
        Assert.Empty(r.Dice);
        Assert.NotNull(r.Note);
    }

    [Fact]
    public void Hysteria_Pool_UsesWillpoolMods()
    {
        // Шизофрения −3: база 3 → пул 0 → примечание, а не бросок.
        var r = VampireDerangementMechanics.RollHysteriaCheck(
            WithWillpower(3, "Истерия", "Шизофрения"), new FixedDie(9))!;
        Assert.True(r.Triggered);
        Assert.Equal(0, r.Pool.AdjustedPool);
        Assert.NotNull(r.Note);
    }

#pragma warning disable CS0618 // WillpowerPoints хранят фактический запас (канон V20).
    private static VampireCharacter WithWillpower(int willpowerPoints, params string[] derangements) => new()
    {
        CharacterId = Guid.NewGuid(),
        CharacterName = "Тест",
        Derangements = derangements.ToList(),
        WillpowerPointsInitialized = true,
        WillpowerPoints = willpowerPoints,
    };
#pragma warning restore CS0618

    private sealed class FixedDie : IRandom
    {
        private readonly int _value;
        public FixedDie(int value) => _value = value;
        public int Next(int min, int max) => _value;
    }

    // ─── СТ-строки: только контекстные расстройства ───────────────────────

    [Fact]
    public void StLines_OnlyContextualDerangements()
    {
        var c = Char(
            "Паранойя", "Шизофрения", "Мегаломания",
            "Биполярное расстройство", "Истерия", "Диссоциативная фуга",
            "Обсессивно-компульсивное расстройство", "Расстройство идентичности");
        var lines = VampireDerangementMechanics.StDescriptionLines(c);

        // 8 СТ-строк: паранойя-ярость, шизо-воля, мегаломания + 5 контекстных.
        Assert.Equal(8, lines.Count);
        Assert.All(lines, l => Assert.StartsWith("Расстройство «", l));
        Assert.Contains(lines, l => l.Contains("Паранойя"));
        Assert.Contains(lines, l => l.Contains("Шизофрения"));
        Assert.Contains(lines, l => l.Contains("решает мастер"));
    }

    [Fact]
    public void StLines_AutoDerangementsAreExcluded()
    {
        // Булимия и анимизм автоматизированы полностью — СТ-строки не нужны.
        var c = Char("Булимия", "Кровавый анимизм");
        Assert.Empty(VampireDerangementMechanics.StDescriptionLines(c));
    }

    [Fact]
    public void StLines_EmptyForCharactersWithout()
    {
        Assert.Empty(VampireDerangementMechanics.StDescriptionLines(null));
        Assert.Empty(VampireDerangementMechanics.StDescriptionLines(Char()));
        Assert.Empty(VampireDerangementMechanics.StDescriptionLines(
            new VampireCharacter { CharacterId = Guid.NewGuid() }));
    }

    // ─── Паранойя: +1 сложность социальных проверок ──────────────────────

    [Fact]
    public void Paranoia_SocialCharacteristic_AddsDifficulty()
    {
        var c = Char("Паранойя");
        var resolution = VampireRollModifierResolver.ResolveAdvantages(
            c, "Манипуляция", "Эмпатия", 6);
        var paranoia = Assert.Single(
            resolution.Modifiers.Where(m => m.Source == "Паранойя"));
        Assert.Equal(+1, paranoia.DifficultyDelta);
        Assert.Equal(0, paranoia.PoolDelta);
        Assert.True(paranoia.Auto);
    }

    [Fact]
    public void Paranoia_NonSocialCharacteristic_NotApplied()
    {
        var c = Char("Паранойя");
        var resolution = VampireRollModifierResolver.ResolveAdvantages(
            c, "Сила", "Драка", 6);
        Assert.DoesNotContain(resolution.Modifiers, m => m.Source == "Паранойя");
    }

    // ─── Шизофрения: +3 к сложности проверки ярости ──────────────────────

    [Fact]
    public void Schizophrenia_FrenzyDifficulty_PlusThree()
    {
        var plain = Char();
        var skizo = Char("Шизофрения");

        var d0 = VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 5, 3, "Тореадор", plain);
        var d1 = VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 5, 3, "Тореадор", skizo);
        Assert.Equal(5, d0);
        Assert.Equal(8, d1);
    }

    [Fact]
    public void Schizophrenia_FrenzyDifficulty_ClampedMax()
    {
        var skizo = Char("Шизофрения");
        var d = VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 9, 3, "Тореадор", skizo);
        Assert.Equal(10, d);
    }

    [Fact]
    public void Schizophrenia_NoPenalty_ForOtherCharacters()
    {
        var d = VampireFrenzyResolver.ComputeDifficulty(
            VampireFrenzyResolver.FrenzyKind.Frenzy, 5, 3, "Тореадор", null);
        Assert.Equal(5, d);
    }
}
