using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Испытание Крови (Rouse Check, V5) перед броском с дисциплиной
/// (решение владельца 2026-11-02): d10 ≥ 6 — успех, Голод не растёт;
/// 1–5 — провал, Голод +1 (кламп по максимуму 5).
/// </summary>
public class VampireRouseCheckTests
{
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(10)]
    public void Resolve_DieAtOrAboveThreshold_SuccessAndHungerStays(int die)
    {
        var outcome = VampireRouseCheck.Resolve(die, 3);
        Assert.True(outcome.Success);
        Assert.False(outcome.HungerChanged);
        Assert.Equal(3, outcome.HungerAfter);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Resolve_DieBelowThreshold_FailureRaisesHunger(int die)
    {
        var outcome = VampireRouseCheck.Resolve(die, 3);
        Assert.False(outcome.Success);
        Assert.True(outcome.HungerChanged);
        Assert.Equal(4, outcome.HungerAfter);
    }

    [Fact]
    public void Resolve_HungerAtMax_FailureKeepsHungerAtFive()
    {
        var outcome = VampireRouseCheck.Resolve(2, 5);
        Assert.False(outcome.Success);
        Assert.False(outcome.HungerChanged, "При Голоде 5 рост невозможен (максимум).");
        Assert.Equal(5, outcome.HungerAfter);
    }

    [Fact]
    public void Resolve_HungerIsClamped()
    {
        // Листовая правда голода может выйти за диапазон (легаси): кламп 0..5.
        Assert.Equal(5, VampireRouseCheck.Resolve(9, 12).HungerBefore);
        Assert.Equal(0, VampireRouseCheck.Resolve(1, -3).HungerBefore);
    }

    [Fact]
    public void Roll_UsesInjectedRandom()
    {
        var outcome = VampireRouseCheck.Roll(2, new FixedDie(5));
        Assert.Equal(5, outcome.Die);
        Assert.False(outcome.Success);
        Assert.Equal(3, outcome.HungerAfter);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void Resolve_DieOutOfRange_Throws(int die)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VampireRouseCheck.Resolve(die, 3));
    }

    private sealed class FixedDie : IRandom
    {
        private readonly int _value;
        public FixedDie(int value) => _value = value;
        public int Next(int min, int max) => _value;
    }
}