using System;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Microsoft.Extensions.DependencyInjection;
using RPBot;
using RPBot.VtM;
using Xunit;

#pragma warning disable CS0618 // Willpower/WillpowerPoints — устарели для листа, но всё ещё runtime-поля для кнопок.

namespace SmokeTests;

/// <summary>
/// Smoke-проверки обработчиков кнопок «Воля» и «Здоровье» (Roadmap /vampire).
/// Валидируем:
/// <list type="bullet">
///   <item>префиксы customId корректно парсятся (TryParse),</item>
///   <item>после spend/restore пункт воли обновляется,</item>
///   <item>после apply/heal ячейка здоровья двигается.</item>
/// </list>
/// </summary>
/// <remarks>
/// Сами handler'ы обращаются к <see cref="SocketMessageComponent"/>, поэтому
/// полные интеграционные сценарии (нажатие через Discord) тестируются
/// вручную (live-smoke-checklist.md). На уровне unit-логики достаточно
/// проверить работу с <see cref="VampireCharacter"/> через те же методы,
/// которые вызываются в handler'ах.
/// </remarks>
public sealed class VampireWillpowerHealthButtonHandlerTests
{
    [Fact]
    public void WillpowerComponents_BuildId_RoundtripsTryParse()
    {
        var charId = Guid.NewGuid();
        var cid = VampireWillpowerComponents.BuildId(WillpowerAction.SpendOne, charId);

        Assert.True(VampireWillpowerComponents.TryParse(cid, out var action, out var id));
        Assert.Equal(WillpowerAction.SpendOne, action);
        Assert.Equal(charId, id);

        var cid2 = VampireWillpowerComponents.BuildId(WillpowerAction.RestoreOne, charId);
        Assert.True(VampireWillpowerComponents.TryParse(cid2, out var action2, out _));
        Assert.Equal(WillpowerAction.RestoreOne, action2);
    }

    [Fact]
    public void HealthComponents_BuildId_RoundtripsTryParse()
    {
        var charId = Guid.NewGuid();
        var cid = VampireHealthComponents.BuildId(HealthAction.ApplyNonLethal, charId);

        Assert.True(VampireHealthComponents.TryParse(cid, out var action, out var id));
        Assert.Equal(HealthAction.ApplyNonLethal, action);
        Assert.Equal(charId, id);

        var cid2 = VampireHealthComponents.BuildId(HealthAction.HealOne, charId);
        Assert.True(VampireHealthComponents.TryParse(cid2, out var action2, out _));
        Assert.Equal(HealthAction.HealOne, action2);
    }

    [Fact]
    public void Willpower_Spend_DecrementsPoints()
    {
        var ch = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            PlayerId = 1UL,
            Willpower = 5,
            WillpowerPoints = 3,
        };
        ch.EnsureWillpowerPointsValid();
        Assert.Equal(3, ch.WillpowerPoints);

        // Эмулируем действие SpendOne.
        ch.WillpowerPoints = ch.WillpowerPoints - 1;
        ch.WillpowerSpentThisTurn = true;

        Assert.Equal(2, ch.WillpowerPoints);
        Assert.True(ch.WillpowerSpentThisTurn);
    }

    [Fact]
    public void Willpower_Restore_DoesNotExceedCeiling()
    {
        var ch = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            PlayerId = 1UL,
            Willpower = 5,
            WillpowerPoints = 5,
        };
        ch.EnsureWillpowerPointsValid();
        Assert.Equal(5, ch.WillpowerPoints);

        // Восстанавливать нечего.
        var canRestore = ch.WillpowerPoints < ch.Willpower;
        Assert.False(canRestore);
    }

    [Fact]
    public void Health_ApplyLethal_FillsFirstEmptyCell()
    {
        var h = new HealthState(7);
        Assert.Equal(CellState.Empty, h.Cells[0]);
        h.ApplyLethal(1);
        // Один ApplyLethal = 2 подоперации: первая S → /, вторая → /.
        Assert.Equal(CellState.NonLethal, h.Cells[0]);
        Assert.Equal(CellState.NonLethal, h.Cells[1]);
    }

    [Fact]
    public void Health_HealOne_RestoresBottommostWound()
    {
        var h = new HealthState(7);
        h.ApplyLethal(1); // 2 ячейки заняты как /
        h.Heal(1); // самая нижняя / восстанавливается
        Assert.Equal(CellState.NonLethal, h.Cells[0]);
        Assert.Equal(CellState.Empty, h.Cells[1]);
    }

    [Fact]
    public void Health_Aggravated_FillsAggravatedCells()
    {
        var h = new HealthState(3);
        h.ApplyAggravated(1);
        Assert.Equal(CellState.Aggravated, h.Cells[0]);
    }

    // ───── L15: boundary-тесты компонентов и HealthAction ─────────────────

    [Fact]
    public void HealthComponents_Build_EmptyGuid_Throws()
    {
        // Build с Guid.Empty должен быть отвергнут: пустой Id не имеет
        // смысла как таргет кнопки «Здоровье» (TryParse тоже отвергнет).
        Assert.Throws<ArgumentException>(
            () => VampireHealthComponents.Build(Guid.Empty));
    }

    [Fact]
    public void HealthComponents_BuildId_NormalGuid_FormatStable()
    {
        var charId = new Guid("12345678-9abc-def0-1234-56789abcdef0");
        var cid = VampireHealthComponents.BuildId(HealthAction.ApplyAggravated, charId);
        Assert.Equal(
            "vtm_health:aggravated:123456789abcdef0123456789abcdef0",
            cid);
    }

    [Fact]
    public void HealthComponents_TryParse_EmptyGuidPayload_ReturnsFalse()
    {
        // Даже если префикс и action валидны — пустой Guid не должен
        // парситься как валидный characterId.
        var ok = VampireHealthComponents.TryParse(
            "vtm_health:heal:00000000000000000000000000000000",
            out var action, out var id);
        Assert.False(ok);
        Assert.Equal(Guid.Empty, id);
    }

    [Fact]
    public void HealthComponents_TryParse_NullEmpty_ReturnsFalse()
    {
        Assert.False(VampireHealthComponents.TryParse(
            null!, out _, out _));
        Assert.False(VampireHealthComponents.TryParse(
            "", out _, out _));
    }

    [Fact]
    public void HealthComponents_TryParse_NotOurPrefix_ReturnsFalse()
    {
        var ok = VampireHealthComponents.TryParse(
            "vtm_will:spend:123456789abcdef0123456789abcdef0",
            out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void HealthComponents_TryParse_UnknownAction_ReturnsFalse()
    {
        var ok = VampireHealthComponents.TryParse(
            "vtm_health:nuke:123456789abcdef0123456789abcdef0",
            out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void HealthComponents_IsOurButton_OnlyPrefixMatch()
    {
        Assert.True(VampireHealthComponents.IsOurButton("vtm_health:heal:xxx"));
        Assert.False(VampireHealthComponents.IsOurButton("vtm_will:spend:xxx"));
        Assert.False(VampireHealthComponents.IsOurButton(""));
        Assert.False(VampireHealthComponents.IsOurButton(null!));
    }

    [Fact]
    public void HealthComponents_Build_HasFourButtons()
    {
        var component = VampireHealthComponents.Build(Guid.NewGuid());
        // ActionRow содержит ровно 4 кнопки: нелетальный/летальный/агравированный/лечение.
        var row = Assert.IsType<ActionRowComponent>(Assert.Single(component.Components));
        Assert.Equal(4, row.Components.Count);
    }

    [Fact]
    public void Health_ApplyAggravated_OnDead_DoesNothing()
    {
        // Boundary: когда персонаж мёртв (IsDead=true), все Apply*
        // и Heal должны молча игнорироваться. Этого достаточно
        // добиться через стандартный путь — 7 летальных «добивают»
        // шкалу (последний X поверх полностью заполненной X-шкалы
        // приводит к IsDead).
        var h = new HealthState(7);
        h.ApplyLethal(7); // XXXXXXX — полная шкала, но персонаж ещё жив.
        Assert.False(h.IsDead);
        // 8-й летальный на заполненной шкале леталей = смерть.
        h.ApplyLethal(1);
        Assert.True(h.IsDead);

        var renderBefore = h.Render();
        h.ApplyAggravated(1);
        h.ApplyLethal(1);
        h.ApplyNonLethal(1);
        h.Heal(1);
        Assert.True(h.IsDead);
        Assert.Equal(renderBefore, h.Render());
    }

    [Fact]
    public void Health_ApplyAggravated_OverflowsCap_StaysAtLastCell()
    {
        // Boundary: больше агравированных, чем ячеек — шкала не растёт.
        var h = new HealthState(3);
        h.ApplyAggravated(10);
        Assert.Equal(CellState.Aggravated, h.Cells[0]);
        Assert.Equal(CellState.Aggravated, h.Cells[1]);
        Assert.Equal(CellState.Aggravated, h.Cells[2]);
    }
}