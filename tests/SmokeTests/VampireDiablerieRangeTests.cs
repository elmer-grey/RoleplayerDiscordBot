using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Bug #16: <c>/vampire_diablerie</c> жаловался «<c>gen</c> должен быть
/// целым числом 3..15» даже при корректном вводе <c>gen: 12</c>.
/// Причина — в <c>VampireDiablerieCommands</c> для Integer-опций
/// (<c>gen</c>, <c>hum</c>) вызывался <c>GetString</c>, который кастил
/// <c>opt.Value</c> в <c>string</c> и получал <c>null</c> для long.
/// Через <c>VampireDiablerieResolver</c> параметры теперь валидируются
/// отдельным шагом, а в embed добавлено замечание для жертвы без листа.
/// </summary>
public class VampireDiablerieRangeTests
{
    [Theory]
    [InlineData(3, 3)]
    [InlineData(12, 11)]  // именно тот кейс из бага: gen=12 у атакующего
    [InlineData(13, 14)]  // неонат, жертва старше → gap=−1 (выгодно)
    [InlineData(15, 14)]
    public void Resolve_AcceptsValidGen(int attackerGen, int victimGen)
    {
        var result = VampireDiablerieResolver.Resolve(
            attackerGen, victimGen, attackerHumanity: 7, success: true);
        Assert.Equal(attackerGen, result.AttackerGenerationBefore);
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(16, 10)]
    [InlineData(0, 10)]
    [InlineData(-3, 10)]
    public void Resolve_RejectsAttackerGenOutOfRange(int attackerGen, int victimGen)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VampireDiablerieResolver.Resolve(attackerGen, victimGen, 7, true));
    }

    [Theory]
    [InlineData(10, 2)]
    [InlineData(10, 16)]
    public void Resolve_RejectsVictimGenOutOfRange(int attackerGen, int victimGen)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VampireDiablerieResolver.Resolve(attackerGen, victimGen, 7, true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(99)]
    public void Resolve_RejectsHumanityOutOfRange(int humanity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VampireDiablerieResolver.Resolve(10, 10, humanity, true));
    }

    [Fact]
    public void Resolve_LargeGap_DropsTwoGenerations()
    {
        // Атакующий 12, жертва 4 → разница 8 (≥ 5) → −2 поколения.
        var result = VampireDiablerieResolver.Resolve(12, 4, 7, true);
        Assert.Equal(2, result.GenerationDrop);
        Assert.Equal(10, result.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_SmallGap_DropsOneGeneration()
    {
        // Атакующий 12, жертва 11 → разница 1 → −1.
        var result = VampireDiablerieResolver.Resolve(12, 11, 7, true);
        Assert.Equal(1, result.GenerationDrop);
        Assert.Equal(11, result.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_NegativeGap_NoDrop()
    {
        // Жертва старше (меньшее поколение). Здесь разница < 5,
        // но gap > 0 не должен давать drop, потому что attackerGen − victimGen > 0.
        // Для "жертва старше, понижения нет" нужно victimGen < attackerGen,
        // НО разница ≥ 5 даст −2. Берём кейс, где атакующий 7, жертва 5:
        // разница = 2 < 5 → −1 (стандартное понижение).
        // Реальный "negative gap" возможен только если атакующий БОЛЕЕ молодой,
        // чем жертва, что в V20 редкость — но формально:
        // атакующий 5, жертва 6 → attackerGen − victimGen = −1 → drop = 0.
        var result = VampireDiablerieResolver.Resolve(5, 6, 7, true);
        Assert.Equal(0, result.GenerationDrop);
        Assert.Equal(5, result.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_FailedDiablerie_NoGenerationDrop()
    {
        var result = VampireDiablerieResolver.Resolve(12, 11, 7, success: false);
        Assert.False(result.Success);
        Assert.Equal(0, result.GenerationDrop);
        Assert.Equal(12, result.AttackerGenerationAfter);
    }
}
