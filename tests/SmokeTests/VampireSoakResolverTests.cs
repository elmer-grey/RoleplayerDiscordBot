using System;
using System.Collections.Generic;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты поглощения по книжному эталону files/v20-damage-soak-rules-v1.md:
/// пул-матрица (лёгкие/тяжёлые = Вын+Стойк, губительные = только Стойк),
/// броня как опция броска, башинг-халвинг, гибридный бросок, голодные кубы.
/// </summary>
public class VampireSoakResolverTests
{
    private static VampireCharacter NewCharacter(int stamina, int fortitude, int hunger = 1) => new()
    {
        CharacterId = Guid.NewGuid(),
        PlayerId = 42,
        PlayerName = "SoakUser",
        Clan = "Бруха",
        Generation = 13,
        Hunger = hunger,
        // Базовое значение — в AttributesStruct (минимумы по умолчанию не важны:
        // книжный лист хранит ПОЛНОЕ значение характеристики, включая базовую 1).
        AttributesStruct = new VampireAttributes { Stamina = stamina },
        Disciplines = new() { ["Стойкость"] = fortitude },
    };

    /// <summary>Фиксированные броски кубов (значения в [1..10]).</summary>
    private sealed class FixedDiceRandom : RPBot.VtM.IRandom
    {
        private readonly Queue<int> _values;
        public FixedDiceRandom(params int[] values) => _values = new Queue<int>(values);
        public int Next(int minValue, int maxValue) => _values.Count > 0 ? _values.Dequeue() : minValue;
    }

    // ── Пул-матрица (V20 стр. 292) ─────────────────────────────────────

    [Fact]
    public void Pool_Bashing_IsStaminaPlusFortitude()
    {
        var c = NewCharacter(stamina: 3, fortitude: 2);
        Assert.Equal(5, VampireSoakResolver.ComputePoolSize(c, DamageType.Bashing, null));
    }

    [Fact]
    public void Pool_Lethal_IsStaminaPlusFortitude()
    {
        var c = NewCharacter(stamina: 3, fortitude: 2);
        Assert.Equal(5, VampireSoakResolver.ComputePoolSize(c, DamageType.Lethal, null));
    }

    [Fact]
    public void Pool_Aggravated_IsOnlyFortitude()
    {
        var c = NewCharacter(stamina: 4, fortitude: 2);
        // Выносливость против губительных не применяется — только Стойкость.
        Assert.Equal(2, VampireSoakResolver.ComputePoolSize(c, DamageType.Aggravated, null));
    }

    [Fact]
    public void Armor_AddsProtectionToPool()
    {
        var c = NewCharacter(stamina: 2, fortitude: 2);
        var armor = new ArmorClass("Кевлар", "Кевлар", Protection: 4, ComfortModifier: 0);

        Assert.Equal(8, VampireSoakResolver.ComputePoolSize(c, DamageType.Bashing, armor));
        Assert.Equal(8, VampireSoakResolver.ComputePoolSize(c, DamageType.Lethal, armor));
        // Губительные: Стойкость + броня (когти/клыки), Выносливость не добавляется.
        Assert.Equal(6, VampireSoakResolver.ComputePoolSize(c, DamageType.Aggravated, armor));
    }

    // ── Пустой пул → поглощение невозможно ───────────────────────────────────

    [Fact]
    public void PoolZero_Bashing_NotSoakable()
    {
        var c = NewCharacter(stamina: 0, fortitude: 0);
        var r = VampireSoakResolver.Resolve(c, 3, DamageType.Bashing, null, new FixedDiceRandom());
        Assert.False(r.Soakable);
        Assert.NotNull(r.NotSoakableReason);
        Assert.Null(r.Roll);
        Assert.Equal(3, r.Remaining); // урон проходит целиком
    }

    [Fact]
    public void PoolZero_Aggravated_NotSoakable_EvenWithStamina()
    {
        var c = NewCharacter(stamina: 5, fortitude: 0);
        var r = VampireSoakResolver.Resolve(c, 3, DamageType.Aggravated, null, new FixedDiceRandom());
        Assert.False(r.Soakable);
        Assert.Null(r.Roll);
        Assert.Equal(3, r.Remaining);
    }

    // ── Бросок и нейтрализация ────────────────────────────────────────

    [Fact]
    public void NeutralizesOneSuccessPerLevel()
    {
        // Пул 3 (3+0), голод 1 → 2 regular + 1 hunger? Нет: hungerCubes=1,
        // но кубы идут подряд: [8, 2, 5] → regular [8,2], hunger [5].
        // regRaw=1, hunRaw=0, голодных «1» в hunger нет (5) → Total=1.
        var c = NewCharacter(stamina: 3, fortitude: 0, hunger: 1);
        var r = VampireSoakResolver.Resolve(c, 4, DamageType.Lethal, null,
            new FixedDiceRandom(8, 2, 5));
        Assert.True(r.Soakable);
        Assert.Equal(1, r.Neutralized);
        Assert.Equal(3, r.Remaining);
        Assert.False(r.Halved);
    }

    [Fact]
    public void Bashing_RemainderIsHalvedDown()
    {
        // Классический пример из эталона: raw 5, нейтрализован 1,
        // остаток 4 → башинг-халвинг → 2.
        var c = NewCharacter(stamina: 3, fortitude: 0, hunger: 0);
        var r = VampireSoakResolver.Resolve(c, 5, DamageType.Bashing, null,
            new FixedDiceRandom(6, 2, 2));
        Assert.True(r.Soakable);
        Assert.Equal(1, r.Neutralized);
        Assert.True(r.Halved);
        Assert.Equal(2, r.Remaining);
    }

    [Fact]
    public void Bashing_ZeroRemaining_NoHalving()
    {
        // Поглощение сняло весь урон → халвинг не нужен.
        var c = NewCharacter(stamina: 3, fortitude: 0, hunger: 0);
        var r = VampireSoakResolver.Resolve(c, 2, DamageType.Bashing, null,
            new FixedDiceRandom(7, 7, 7));
        Assert.True(r.Soakable);
        Assert.Equal(2, r.Neutralized);
        Assert.False(r.Halved);
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void ExcessSuccessesBurnOut()
    {
        // Успехов больше, чем уровней урона: нейтрализуем всё, излишек сгорает.
        var c = NewCharacter(stamina: 3, fortitude: 0, hunger: 0);
        var r = VampireSoakResolver.Resolve(c, 1, DamageType.Lethal, null,
            new FixedDiceRandom(7, 6, 2));
        Assert.True(r.Soakable);
        Assert.Equal(1, r.Neutralized); // Min(Total=2, raw=1)
        Assert.Equal(0, r.Remaining);
        Assert.Equal(2, r.Evaluation!.Total); // сырой Total виден как есть
    }

    // ── Голодные кубы ─────────────────────────────────────────────────

    [Fact]
    public void HungerCubes_AreMinOfHungerAndPool()
    {
        var c = NewCharacter(stamina: 1, fortitude: 1, hunger: 4);
        var r = VampireSoakResolver.Resolve(c, 3, DamageType.Lethal, null,
            new FixedDiceRandom(6, 6));
        Assert.True(r.Soakable);
        Assert.Equal(2, r.PoolSize);
        Assert.Equal(2, r.HungerCubes);
        Assert.True(r.Roll!.RegularDice.Length == 0);
    }

    [Fact]
    public void LowHunger_SingleHungerDice()
    {
        var c = NewCharacter(stamina: 3, fortitude: 0, hunger: 1);
        var r = VampireSoakResolver.Resolve(c, 3, DamageType.Lethal, null,
            new FixedDiceRandom(8, 2, 5));
        Assert.True(r.Soakable);
        Assert.Equal(3, r.PoolSize);
        Assert.Equal(1, r.HungerCubes);
        Assert.Equal(2, r.Roll!.RegularDice.Length);
        Assert.Equal(1, r.Roll!.HungerDice.Length);
    }

    [Fact]
    public void MessyFailure_NeutralizesNothing()
    {
        // В голодных кубах «1», в regular ноль успехов → Кровавый провал (Total=0),
        // весь урон проходит. Башинг: остаток 3 → халвинг → 1.
        var c = NewCharacter(stamina: 1, fortitude: 1, hunger: 1);
        var r = VampireSoakResolver.Resolve(c, 3, DamageType.Bashing, null,
            new FixedDiceRandom(2, 1));
        Assert.True(r.Soakable);
        Assert.Equal(HybridOutcome.MessyFailure, r.Evaluation!.Outcome);
        Assert.Equal(0, r.Neutralized);
        Assert.True(r.Halved);
        Assert.Equal(1, r.Remaining);
    }

    [Fact]
    public void MessyTriumph_CountsAllRawSuccesses()
    {
        // regRaw>0 + десятка в голодных → Кровавый триумф: все сырые успехи.
        // regular [9], hunger [10] → Total=2.
        var c = NewCharacter(stamina: 1, fortitude: 1, hunger: 1);
        var r = VampireSoakResolver.Resolve(c, 4, DamageType.Lethal, null,
            new FixedDiceRandom(9, 10));
        Assert.True(r.Soakable);
        Assert.Equal(HybridOutcome.MessyTriumph, r.Evaluation!.Outcome);
        Assert.Equal(2, r.Neutralized);
        Assert.Equal(2, r.Remaining);
    }

    // ── Прочее ────────────────────────────────────────────────────────

    [Fact]
    public void Difficulty_IsAlwaysSix()
    {
        var c = NewCharacter(stamina: 2, fortitude: 1);
        var r = VampireSoakResolver.Resolve(c, 2, DamageType.Lethal, null,
            new FixedDiceRandom(6, 6, 6));
        Assert.True(r.Soakable);
        Assert.Equal(6, r.Difficulty);
        Assert.Equal(VampireSoakResolver.SoakDifficulty, r.Difficulty);
    }

    [Fact]
    public void Aggravated_NoteWarnsAboutFireAndSunlight()
    {
        var c = NewCharacter(stamina: 2, fortitude: 2, hunger: 0);
        var r = VampireSoakResolver.Resolve(c, 2, DamageType.Aggravated, null,
            new FixedDiceRandom(6, 6));
        Assert.True(r.Soakable);
        Assert.NotNull(r.Note);
        Assert.Contains("огня", r.Note!, StringComparison.Ordinal);
        Assert.Contains("солнца", r.Note!, StringComparison.Ordinal);
    }

    [Fact]
    public void NegativeDamage_IsClampedToZero()
    {
        var c = NewCharacter(stamina: 2, fortitude: 1, hunger: 0);
        var r = VampireSoakResolver.Resolve(c, -7, DamageType.Lethal, null,
            new FixedDiceRandom(6, 6, 6));
        Assert.True(r.Soakable);
        Assert.Equal(0, r.RawDamage);
        Assert.Equal(0, r.Remaining);
    }
}