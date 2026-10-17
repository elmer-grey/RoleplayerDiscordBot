using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты V5-модели лечения и голодных кнопок (согласовано с владельцем 2026-10-17):
/// <list type="bullet">
///   <item>целевые залечивания «/», «✕», «■» — зеркала книжной записи со сдвигом;</item>
///   <item>испытание Крови — одиночный d10 ≥ 6;</item>
///   <item>блокировки: мёртв / торпор;</item>
///   <item>кнопки третьего ряда: «Пробуждение» и «Охота» (−1 Голод за нажатие).</item>
/// </list>
/// Книжный лимит «■»-залечивания «не чаще одного раза в ночь» механически
/// НЕ проверяется (решение владельца 2026-10-17) — на совести игрока
/// и мастера; в отчёте кнопки он напоминается текстом.
/// </summary>
public sealed class VampireHealthHealingTests
{
    [Fact]
    public void HealNonLethalCell_RemovesBottomSlash()
    {
        // [A][✕][/][/][S][S][S]: правая «/» — низ лёгкого блока, правее
        // только пустые — снимается без сдвига.
        var h = new HealthState(7);
        h.ApplyAggravated(1);
        h.ApplyLethal(1);
        h.ApplyNonLethal(2);
        Assert.Equal("AX//SSS", h.Render());

        Assert.True(h.HealNonLethalCell());
        Assert.Equal("AX/SSSS", h.Render());

        // Второй уровень тоже снимается; на третьем — нечего лечить.
        Assert.True(h.HealNonLethalCell());
        Assert.False(h.HealNonLethalCell());
        Assert.Equal("AXSSSSS", h.Render());
    }

    [Fact]
    public void HealLethalCell_MirrorsInsertionShift()
    {
        // [A][✕][✕][/][S…]: правая «✕» снимается, блок «/» поднимается
        // на строчку вверх (зеркало книжной вставки, печатная 304).
        var h = new HealthState(7);
        h.ApplyAggravated(1);
        h.ApplyLethal(2);
        h.ApplyNonLethal(1);
        Assert.Equal("AXX/SSS", h.Render());

        Assert.True(h.HealLethalCell());
        Assert.Equal("AX/SSSS", h.Render());

        // Инвариант сохраняется: A сверху, ниже ✕, ниже «/», ниже пустые.
        h.ApplyNonLethal(1);
        Assert.Equal("AX//SSS", h.Render());
    }

    [Fact]
    public void HealAggravatedCell_MovesLowerWoundsUp()
    {
        // [■][■][✕][/][S…]: правая «■» снимается, «✕» и «/» поднимаются
        // на строчку (зеркало книжной вставки губительного, печатная 305).
        var h = new HealthState(7);
        h.ApplyAggravated(2);
        h.ApplyLethal(1);
        h.ApplyNonLethal(1);
        Assert.Equal("AAX/SSS", h.Render());

        Assert.True(h.HealAggravatedCell());
        Assert.Equal("AX/SSSS", h.Render());
    }

    [Fact]
    public void TargetedHeal_NoTarget_ReturnsFalseAndKeepsState()
    {
        var h = new HealthState(3);
        Assert.False(h.HealNonLethalCell());
        Assert.False(h.HealLethalCell());
        Assert.False(h.HealAggravatedCell());
        Assert.Equal("SSS", h.Render());
    }

    [Fact]
    public void TargetedHeal_BlockedWhenDeadOrTorpor()
    {
        var torpor = new HealthState(3, new[] { CellState.NonLethal, CellState.Empty, CellState.Empty },
            isTorpor: true);
        Assert.False(torpor.HealNonLethalCell());
        Assert.Equal("/SS", torpor.Render());

        var dead = new HealthState(3, new[] { CellState.Lethal, CellState.Lethal, CellState.Lethal },
            isDead: true);
        Assert.True(dead.IsDead);
        Assert.False(dead.HealLethalCell());
        Assert.Equal("XXX", dead.Render());
    }

    [Fact]
    public void RollRouseCheck_DieInRange_AndSuccessMatchesThreshold()
    {
        var rng = new SeededRandom(42);
        for (int i = 0; i < 400; i++)
        {
            var (die, success) = VampireDicePool.RollRouseCheck(rng);
            Assert.InRange(die, 1, 10);
            Assert.Equal(die >= 6, success);
        }
    }
}