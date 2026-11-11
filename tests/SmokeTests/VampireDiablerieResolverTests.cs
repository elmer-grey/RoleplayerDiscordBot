using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

public class VampireDiablerieResolverTests
{
    // ─── Базовые успешные случаи ────────────────────────────────────────

    [Fact]
    public void Resolve_Success_GapOne_DropsByOne()
    {
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 13,
            victimGeneration: 12,
            attackerHumanity: 7,
            success: true);

        Assert.True(r.Success);
        Assert.Equal(13, r.AttackerGenerationBefore);
        Assert.Equal(12, r.AttackerGenerationAfter);
        Assert.Equal(1, r.GenerationDrop);
    }

    [Fact]
    public void Resolve_Success_GapFive_DropsByTwo()
    {
        // V20 стр. 311: «может понизить поколение персонажа более чем на одну ступень»
        // при разнице поколений ≥ 5. Минимум = 2 ступени (бонус за возраст 2000+ лет
        // остаётся на усмотрение рассказчика).
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 12,
            victimGeneration: 7,
            attackerHumanity: 7,
            success: true);

        Assert.Equal(2, r.GenerationDrop);
        Assert.Equal(10, r.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_Success_GapFour_DropsByOne()
    {
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 12,
            victimGeneration: 8,
            attackerHumanity: 7,
            success: true);

        Assert.Equal(1, r.GenerationDrop);
        Assert.Equal(11, r.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_Success_VictimOlder_DropsGeneration()
    {
        // жертва старше (меньше число), атакующий — неофициальный новообращённый
        // Разница = 5 → дроп = 2 (V20 стр. 311)
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 13,
            victimGeneration: 8,
            attackerHumanity: 5,
            success: true);

        Assert.Equal(2, r.GenerationDrop);
        Assert.Equal(11, r.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_Success_AttackerYoungerThanVictim_NoDrop()
    {
        // жертва моложе (число больше) — по правилам диаблери не снижает поколение
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 8,
            victimGeneration: 11,
            attackerHumanity: 7,
            success: true);

        Assert.Equal(0, r.GenerationDrop);
        Assert.Equal(8, r.AttackerGenerationAfter);
    }

    [Fact]
    public void Resolve_Success_GenerationFloorAt3()
    {
        // Атакующий и так на нижнем кэпе поколений — не должно уйти ниже 3
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 3,
            victimGeneration: 8,
            attackerHumanity: 7,
            success: true);

        Assert.Equal(3, r.AttackerGenerationAfter);
    }

    // ─── Эйфория и Человечность ─────────────────────────────────────────

    [Fact]
    public void Resolve_EuphoriaDifficulty_10MinusHumanity_ClampedAt2()
    {
        var r = VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 8, success: true);
        Assert.Equal(2, r.EuphoriaDifficulty); // max(2, 10-8)

        var r2 = VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 7, success: true);
        Assert.Equal(3, r2.EuphoriaDifficulty);

        var r3 = VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 10, success: true);
        Assert.Equal(2, r3.EuphoriaDifficulty); // max(2, 0) = 2
    }

    [Fact]
    public void Resolve_HumanityLossFlat_AlwaysOne_OnSuccess()
    {
        var r = VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 7, success: true);
        Assert.Equal(1, r.HumanityLossFlat);
    }

    // ─── Чёрные полосы в ауре ───────────────────────────────────────────

    [Fact]
    public void Resolve_AuraStainsYears_FloorAtOne()
    {
        // атакующий старше жертвы (gen меньше) — разница может быть отрицательной
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 8,
            victimGeneration: 12,
            attackerHumanity: 7,
            success: true);

        Assert.Equal(1, r.AuraStainsYears); // Math.Max(1, ...)
    }

    [Fact]
    public void Resolve_AuraStainsYears_EqualsGenerationGap()
    {
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 13,
            victimGeneration: 12,
            attackerHumanity: 7,
            success: true);

        // newGen = 12, victimGen = 12 → разница 0 → кэп 1
        Assert.Equal(1, r.AuraStainsYears);

        var r2 = VampireDiablerieResolver.Resolve(
            attackerGeneration: 12,
            victimGeneration: 7,
            attackerHumanity: 7,
            success: true);

        // V20 печ. 311: срок = поколение диаблериста НА МОМЕНТ акта − поколение
        // жертвы → 12 − 7 = 5 (даже после понижения до 10-го).
        Assert.Equal(5, r2.AuraStainsYears);
    }

    // ─── Провал ─────────────────────────────────────────────────────────

    [Fact]
    public void Resolve_Failure_NoEffects()
    {
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 13,
            victimGeneration: 12,
            attackerHumanity: 7,
            success: false);

        Assert.False(r.Success);
        Assert.Equal(0, r.GenerationDrop);
        Assert.Equal(0, r.HumanityLossFlat);
        Assert.Equal(0, r.EuphoriaDifficulty);
        Assert.Equal(0, r.AuraStainsYears);
        Assert.Equal(13, r.AttackerGenerationAfter);
        Assert.NotEmpty(r.Notes);
    }

    [Fact]
    public void Resolve_Success_NotesContainKeyPoints()
    {
        var r = VampireDiablerieResolver.Resolve(
            attackerGeneration: 12,
            victimGeneration: 8,
            attackerHumanity: 7,
            success: true);

        Assert.Contains(r.Notes, n => n.Contains("сложность любых атак", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(r.Notes, n => n.Contains("Понижение поколения", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(r.Notes, n => n.Contains("Чёрные полосы", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(r.Notes, n => n.Contains("эйфория", StringComparison.OrdinalIgnoreCase));
    }

    // ─── Валидация ──────────────────────────────────────────────────────

    [Fact]
    public void Resolve_RejectsOutOfRangeGeneration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VampireDiablerieResolver.Resolve(
                attackerGeneration: 2,
                victimGeneration: 12,
                attackerHumanity: 7,
                success: true));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VampireDiablerieResolver.Resolve(
                attackerGeneration: 13,
                victimGeneration: 16,
                attackerHumanity: 7,
                success: true));
    }

    [Fact]
    public void Resolve_RejectsOutOfRangeHumanity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 0, success: true));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VampireDiablerieResolver.Resolve(13, 12, attackerHumanity: 11, success: true));
    }

    // ─── ApplySuccessToAttacker ─────────────────────────────────────────

    private static VampireCharacter MakeAttacker(int generation, int conscience, int selfControl, int humanityBonus)
    {
        var c = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Атакующий",
            Generation = generation,
        };
        c.Virtues[VampireParameterCatalog.VirtueConscience] = conscience;
        c.Virtues[VampireParameterCatalog.VirtueSelfControl] = selfControl;
        c.HumanityBonus = humanityBonus;
        return c;
    }

    // ─── EuphoriaPool (авто-проверка эйфории) ───────────────────────────

    [Fact]
    public void EuphoriaPool_SelfControlNoHunger_FullVirtue()
    {
        // Голод 0 — урезки нет, пул = добродетель Самоконтроль.
        var c = MakeAttacker(12, conscience: 3, selfControl: 4, humanityBonus: 1);
        c.Hunger = 0;

        var p = VampireDiablerieResolver.EuphoriaPool(c);

        Assert.False(p.InstinctDriven);
        Assert.Equal(VampireParameterCatalog.VirtueSelfControl, p.VirtueName);
        Assert.Equal(4, p.Pool);
    }

    [Fact]
    public void EuphoriaPool_HungerTrimsPool()
    {
        // Адаптация владельца 17.10.2026: пул = Добродетель − (Голод − 1).
        var c = MakeAttacker(12, conscience: 3, selfControl: 4, humanityBonus: 1);
        c.Hunger = 3;

        var p = VampireDiablerieResolver.EuphoriaPool(c);

        Assert.Equal(2, p.Pool); // 4 − (3 − 1)
    }

    [Fact]
    public void EuphoriaPool_HungerFive_EmptiesPool()
    {
        var c = MakeAttacker(12, conscience: 3, selfControl: 2, humanityBonus: 1);
        c.Hunger = 5;

        var p = VampireDiablerieResolver.EuphoriaPool(c);

        Assert.Equal(0, p.Pool); // 2 − 4 → не ниже 0
    }

    [Fact]
    public void EuphoriaPool_InstinctDriven_UsesInstinctsVirtue()
    {
        var c = MakeAttacker(12, conscience: 3, selfControl: 0, humanityBonus: 1);
        c.Virtues["Инстинкты"] = 3;
        c.Hunger = 0;

        var p = VampireDiablerieResolver.EuphoriaPool(c);

        Assert.True(p.InstinctDriven);
        Assert.Equal("Инстинкты", p.VirtueName);
        Assert.Equal(3, p.Pool);
    }

    [Fact]
    public void ApplyAttacker_GapOne_LowersGenerationAndHumanity()
    {
        // con 3 + scl 3 + bonus 3 = Чел. 9
        var c = MakeAttacker(13, conscience: 3, selfControl: 3, humanityBonus: 3);
        var r = VampireDiablerieResolver.Resolve(13, 12, 9, success: true);

        var lines = VampireDiablerieResolver.ApplySuccessToAttacker(c, r);

        Assert.Equal(12, c.Generation);
        Assert.Equal(2, c.HumanityBonus);
        Assert.Equal(8, VampireFinishingResolver.ComputeHumanity(c));
        Assert.Contains(lines, l => l.Contains("Поколение: 13 → 12"));
        Assert.Contains(lines, l => l.Contains("Человечность: 9 → 8"));
    }

    [Fact]
    public void ApplyAttacker_VictimYounger_NoGenerationDrop()
    {
        var c = MakeAttacker(8, conscience: 3, selfControl: 3, humanityBonus: 3);
        var r = VampireDiablerieResolver.Resolve(8, 11, 9, success: true);

        var lines = VampireDiablerieResolver.ApplySuccessToAttacker(c, r);

        Assert.Equal(8, c.Generation);
        Assert.Equal(2, c.HumanityBonus); // Чел. всё равно −1
        Assert.Contains(lines, l => l.Contains("Поколение не изменилось"));
    }

    [Fact]
    public void ApplyAttacker_HumanityFloor_ClampsBonus()
    {
        // con 2 + scl 2 + bonus −3 = Чел. 1 — на минимуме
        var c = MakeAttacker(13, conscience: 2, selfControl: 2, humanityBonus: -3);
        var r = VampireDiablerieResolver.Resolve(13, 12, 1, success: true);

        var lines = VampireDiablerieResolver.ApplySuccessToAttacker(c, r);

        Assert.Equal(-3, c.HumanityBonus); // ниже полки не уходим
        Assert.Equal(1, VampireFinishingResolver.ComputeHumanity(c));
        Assert.Contains(lines, l => l.Contains("уже на минимуме"));
    }

    [Fact]
    public void ApplyAttacker_Failure_ReturnsEmptyLines()
    {
        var c = MakeAttacker(13, conscience: 3, selfControl: 3, humanityBonus: 3);
        var r = VampireDiablerieResolver.Resolve(13, 12, 9, success: false);

        var lines = VampireDiablerieResolver.ApplySuccessToAttacker(c, r);

        Assert.Empty(lines);
        Assert.Equal(13, c.Generation);
        Assert.Equal(3, c.HumanityBonus);
    }

    // ─── ApplyVictimDeath ───────────────────────────────────────────────

    [Fact]
    public void ApplyVictimDeath_FillsTrackWithAggravated_AndSetsIsDead()
    {
        var victim = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Жертва",
            Generation = 12,
        };
        victim.Health = new HealthState(7);
        // Предварительный урон вытесняется сдвигом вниз — как при книжной
        // вставке «более опасное рисуется выше менее опасного».
        victim.Health.ApplyLethal(2);

        var line = VampireDiablerieResolver.ApplyVictimDeath(victim);

        Assert.True(victim.Health!.IsDead);
        Assert.All(victim.Health.Cells, cell => Assert.NotEqual(CellState.Empty, cell));
        Assert.True(victim.Health.Cells.Count(c => c == CellState.Aggravated) >= 5);
        Assert.Contains("Жертва", line);
        Assert.Contains("Окончательная смерть", line);
    }

    [Fact]
    public void ApplyVictimDeath_CreatesHealthWhenMissing()
    {
        var victim = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Жертва",
            Generation = 12,
        };
        Assert.Null(victim.Health);

        var line = VampireDiablerieResolver.ApplyVictimDeath(victim);

        Assert.NotNull(victim.Health);
        Assert.True(victim.Health!.IsDead);
        Assert.Equal(7, victim.Health.Size); // дефолтный размер V20 (7 ячеек)
        Assert.All(victim.Health.Cells, cell => Assert.Equal(CellState.Aggravated, cell));
    }
}
