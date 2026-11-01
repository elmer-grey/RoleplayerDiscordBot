using System;
using System.Linq;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Голодная ярость (V5, стр. 208/220/222): триггер = провал испытания Крови
/// при Голоде 5; сдерживание = проверка воли со сложностью 4 (кубик d10 ≥ 6,
/// пул = текущие пункты Воли, голодные кости не участвуют); провал сдерживания
/// → флаг InFrenzy, автоснятие при Голоде ≤ 1.
/// </summary>
public class VampireHungerFrenzyTests
{
    // ─── Триггер ─────────────────────────────────────────────────────────

    [Fact]
    public void ShouldTriggerRage_FailureAtHungerFive_True()
    {
        var outcome = VampireRouseCheck.Resolve(3, 5);
        Assert.False(outcome.Success);
        Assert.Equal(5, outcome.HungerAfter);
        Assert.True(VampireHungerFrenzy.ShouldTriggerRage(outcome));
    }

    [Fact]
    public void ShouldTriggerRage_FailureAtHungerFour_False()
    {
        var outcome = VampireRouseCheck.Resolve(3, 4);
        Assert.False(outcome.Success);
        Assert.False(VampireHungerFrenzy.ShouldTriggerRage(outcome));
    }

    [Fact]
    public void ShouldTriggerRage_SuccessAtHungerFive_False()
    {
        var outcome = VampireRouseCheck.Resolve(8, 5);
        Assert.True(outcome.Success);
        Assert.False(VampireHungerFrenzy.ShouldTriggerRage(outcome));
    }

    // ─── Пул и бросок сдерживания ────────────────────────────────────────

    [Theory]
    [InlineData(3, 3)]
    [InlineData(0, 0)]
    public void RollResistance_UsesPoolSize(int pool, int expectedDice)
    {
        var rng = new FixedDie(7);
        var dice = VampireHungerFrenzy.RollResistance(pool, rng);
        Assert.Equal(expectedDice, dice.Length);
        Assert.All(dice, d => Assert.InRange(d, 1, 10));
    }

    [Fact]
    public void RollResistance_HugePool_ClampsToMaxTotalDice()
    {
        var dice = VampireHungerFrenzy.RollResistance(500, new FixedDie(5));
        Assert.Equal(VampireDicePool.MaxTotalDice, dice.Length);
    }

    [Fact]
    public void ResistancePoolSize_ClampsToWillpowerCeiling()
    {
        var character = MakeCharacter(willpowerPoints: 7);
        Assert.Equal(7, VampireHungerFrenzy.ResistancePoolSize(character));
    }

    // ─── Итог сдерживания ────────────────────────────────────────────────

    [Fact]
    public void Resolve_FourSuccesses_Held()
    {
        // 4 кубика по 6 → ровно 4 успеха = сложность 4 выполнена.
        var result = VampireHungerFrenzy.Resolve(new[] { 6, 6, 6, 6 });
        Assert.True(result.Held);
        Assert.Equal(VampireHungerFrenzy.SustainDifficulty, result.Successes);
    }

    [Fact]
    public void Resolve_LessThanFourSuccesses_NotHeld()
    {
        var result = VampireHungerFrenzy.Resolve(new[] { 9, 8, 7, 5, 2 });
        Assert.False(result.Held);
        Assert.Equal(3, result.Successes);
    }

    [Fact]
    public void Resolve_EmptyPool_NotHeldWithNote()
    {
        var result = VampireHungerFrenzy.Resolve(Array.Empty<int>());
        Assert.False(result.Held);
        Assert.Equal(0, result.Successes);
        Assert.False(string.IsNullOrEmpty(result.Note),
            "Пустой пул воли должен объясняться (воля исчерпана).");
    }

    [Fact]
    public void Resolve_OnesInPool_EatSuccessesPerHybridCanon()
    {
        // Гибридная отмена «1»: единица гасит один успех (эталон
        // files/hybrid-roll-v20v5-v2.md). Голодных костей нет, поэтому
        // это обычная отмена «своего пула»: 6,6,6,6,1 → 3 успеха < 4.
        var result = VampireHungerFrenzy.Resolve(new[] { 6, 6, 6, 6, 1 });
        Assert.Equal(3, result.Successes);
        Assert.False(result.Held);
        Assert.Null(result.Note);
    }

    // ─── Флаг ярости: автоснятие ─────────────────────────────────────────

    [Fact]
    public void SweepFrenzyState_HungerDropsToOne_ClearsFlag()
    {
        var character = MakeCharacter(willpowerPoints: 5);
        character.InFrenzy = true;
        character.Hunger = 2;
        VampireHungerFrenzy.SweepFrenzyState(character);
        Assert.True(character.InFrenzy, "При Голоде 2 ярость ещё держится.");

        character.Hunger = 1;
        VampireHungerFrenzy.SweepFrenzyState(character);
        Assert.False(character.InFrenzy, "Голод ≤ 1 — ярость уходит (насытился).");
    }

    [Fact]
    public void SweepFrenzyState_NoFlag_Noop()
    {
        var character = MakeCharacter(willpowerPoints: 5);
        character.Hunger = 1;
        VampireHungerFrenzy.SweepFrenzyState(character);
        Assert.False(character.InFrenzy);
    }

    // ─── Embed не падает и отражает исход ────────────────────────────────

    [Fact]
    public void BuildEmbed_HeldAndLost_ProduceTitles()
    {
        var held = VampireHungerFrenzy.BuildEmbed(4, VampireHungerFrenzy.Resolve(new[] { 6, 6, 6, 6 }));
        Assert.Contains("Зверь сдержан", held.Title);

        var lost = VampireHungerFrenzy.BuildEmbed(0, VampireHungerFrenzy.Resolve(Array.Empty<int>()));
        Assert.Contains("Голодная ярость", lost.Title);
        Assert.Contains("Голод опустится до 1", string.Join("\n", lost.Fields.Select(f => f.Value.ToString())));
    }

    private static VampireCharacter MakeCharacter(int willpowerPoints)
    {
#pragma warning disable CS0618 // WillpowerPoints устарели для листа, но хранят фактический запас.
        return new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Тест",
            WillpowerPointsInitialized = true,
            WillpowerPoints = willpowerPoints,
        };
#pragma warning restore CS0618
    }

    private sealed class FixedDie : IRandom
    {
        private readonly int _value;
        public FixedDie(int value) => _value = value;
        public int Next(int min, int max) => _value;
    }
}