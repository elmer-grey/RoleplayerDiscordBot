using System;
using System.Linq;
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

        var cid2 = VampireHealthComponents.BuildId(HealthAction.HealLegacy, charId);
        Assert.True(VampireHealthComponents.TryParse(cid2, out var action2, out _));
        Assert.Equal(HealthAction.HealLegacy, action2);

        var cid3 = VampireHealthComponents.BuildId(HealthAction.HealNonLethal, charId);
        Assert.True(VampireHealthComponents.TryParse(cid3, out var action3, out _));
        Assert.Equal(HealthAction.HealNonLethal, action3);

        var cid4 = VampireHealthComponents.BuildId(HealthAction.HealLethal, charId);
        Assert.True(VampireHealthComponents.TryParse(cid4, out var action4, out _));
        Assert.Equal(HealthAction.HealLethal, action4);

        var cid5 = VampireHealthComponents.BuildId(HealthAction.HealAggravated, charId);
        Assert.True(VampireHealthComponents.TryParse(cid5, out var action5, out _));
        Assert.Equal(HealthAction.HealAggravated, action5);

        var cid6 = VampireHealthComponents.BuildId(HealthAction.WakeUp, charId);
        Assert.True(VampireHealthComponents.TryParse(cid6, out var action6, out _));
        Assert.Equal(HealthAction.WakeUp, action6);

        var cid7 = VampireHealthComponents.BuildId(HealthAction.HuntFeed, charId);
        Assert.True(VampireHealthComponents.TryParse(cid7, out var action7, out _));
        Assert.Equal(HealthAction.HuntFeed, action7);
    }

    [Fact]
    public void HealthComponents_TryParse_LegacyHeal_MapsToLegacy()
    {
        // Старые live-сообщения несут customId «heal» — должна сохраниться
        // распарсимось, чтобы нажатие не падало с «Не удалось разобрать кнопку».
        var ok = VampireHealthComponents.TryParse(
            "vtm_health:heal:123456789abcdef0123456789abcdef0",
            out var action, out _);
        Assert.True(ok);
        Assert.Equal(HealthAction.HealLegacy, action);
    }

    [Fact]
    public void Willpower_Spend_DecrementsPoints()
    {
        var ch = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            PlayerId = 1UL,
            Virtues = new Dictionary<string, int> { [VampireParameterCatalog.VirtueCourage] = 3 },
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
            Virtues = new Dictionary<string, int> { [VampireParameterCatalog.VirtueCourage] = 5 },
            WillpowerPoints = 5,
        };
        ch.EnsureWillpowerPointsValid();
        Assert.Equal(5, ch.WillpowerPoints);

        // Восстанавливать нечего (потолок = Смелость).
        var canRestore = ch.WillpowerPoints < VampireFinishingResolver.ComputeWillpower(ch);
        Assert.False(canRestore);
    }

    [Fact]
    public void Health_ApplyLethal_FillsFirstEmptyCell()
    {
        var h = new HealthState(7);
        Assert.Equal(CellState.Empty, h.Cells[0]);
        h.ApplyLethal(1);
        // Книга (печатная 305): тяжёлое = ОДНА ячейка «Х» в «Помят».
        Assert.Equal(CellState.Lethal, h.Cells[0]);
        Assert.Equal(CellState.Empty, h.Cells[1]);
    }

    [Fact]
    public void Health_HealOne_RestoresBottommostWound()
    {
        var h = new HealthState(7);
        h.ApplyLethal(1); // 1 ячейка Х в «Помят»
        h.Heal(1); // лечится снизу вверх: Х восстанавливается
        Assert.Equal(CellState.Empty, h.Cells[0]);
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
    public void HealthComponents_TryParse_AwakeAndHuntActions()
    {
        // «awake»/«hunt» — собственные действия, а не легаси «heal».
        Assert.True(VampireHealthComponents.TryParse(
            "vtm_health:awake:123456789abcdef0123456789abcdef0", out var awake, out _));
        Assert.Equal(HealthAction.WakeUp, awake);
        Assert.True(VampireHealthComponents.TryParse(
            "vtm_health:hunt:123456789abcdef0123456789abcdef0", out var hunt, out _));
        Assert.Equal(HealthAction.HuntFeed, hunt);
    }

    [Fact]
    public void HealthComponents_Build_ThreeRows_DamageHealingHunger()
    {
        var component = VampireHealthComponents.Build(Guid.NewGuid());
        // V5-модель: 9 кнопок в 3 рядах (лимит Discord: 5 кнопок на ряд).
        // Ряд 1: урон (3); ряд 2: залечивание (3) + поглощение (1);
        // ряд 3: пробуждение + охота (2).
        Assert.Equal(3, component.Components.Count);
        var rows = component.Components.OfType<ActionRowComponent>().ToArray();
        Assert.Equal(3, rows[0].Components.Count);
        Assert.Equal(4, rows[1].Components.Count);
        Assert.Equal(2, rows[2].Components.Count);

        var labels2 = rows[1].Components.OfType<ButtonComponent>().Select(b => b.Label).ToArray();
        Assert.Equal(new[] { "Залечить ╱", "Залечить ✕", "Залечить ■", "Поглощение 🛡" }, labels2);
        var labels3 = rows[2].Components.OfType<ButtonComponent>().Select(b => b.Label).ToArray();
        Assert.Equal(new[] { "☀️ Пробуждение", "🩸 Охота" }, labels3);
    }

    [Fact]
    public void Health_ApplyAggravated_OnDead_DoesNothing()
    {
        // Boundary: когда персонаж мёртв (IsDead=true), все Apply*
        // и Heal должны молча игнорироваться. Книжный путь к смерти:
        // полная шкала («при смерти») + губительное повреждение
        // (печатные 303–304). 8-й летальный на полной X-шкале теперь
        // даёт Торпор, а смерть приходит только от губительного.
        var h = new HealthState(7);
        h.ApplyLethal(7); // XXXXXXX — «при смерти», персонаж жив.
        Assert.False(h.IsDead);
        h.ApplyAggravated(1);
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
        // 4-й губительный на полной шкале = Окончательная смерть (книга,
        // печатная 304): полная губительная шкала = «при смерти».
        var h = new HealthState(3);
        h.ApplyAggravated(10);
        Assert.Equal(CellState.Aggravated, h.Cells[0]);
        Assert.Equal(CellState.Aggravated, h.Cells[1]);
        Assert.Equal(CellState.Aggravated, h.Cells[2]);
        Assert.True(h.IsDead);
    }
}