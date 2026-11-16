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
