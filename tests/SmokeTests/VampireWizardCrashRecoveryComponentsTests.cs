using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Smoke-тесты для <see cref="VampireWizardCrashRecoveryComponents"/> —
/// чистые функции построения/разбора кнопок prompt'а восстановления
/// после рестарта бота.
/// </summary>
/// <remarks>
/// <see cref="VampireWizardCrashRecoveryService.RunStartupAsync"/> и
/// <see cref="VampireWizardCrashRecoveryService.HandleButtonAsync"/>
/// требуют реального Discord-клиента и зарегистрированной сессии —
/// покрываются ручным тестом на сервере, не smoke-тестами.
/// </remarks>
public class VampireWizardCrashRecoveryComponentsTests
{
    // ───── TryParse ─────────────────────────────────────────────────────────

    [Fact]
    public void TryParse_YesGuild0Player123_Parsed()
    {
        var cid = VampireWizardCrashRecoveryComponents.BuildCustomId(
            VampireWizardCrashRecoveryComponents.ActionYes, 0UL, 123UL);

        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            cid, out var action, out var guildId, out var playerId);

        Assert.True(ok);
        Assert.Equal(VampireWizardCrashRecoveryComponents.ActionYes, action);
        Assert.Equal(0UL, guildId);
        Assert.Equal(123UL, playerId);
    }

    [Fact]
    public void TryParse_NoAction_Parsed()
    {
        var cid = VampireWizardCrashRecoveryComponents.BuildCustomId(
            VampireWizardCrashRecoveryComponents.ActionNo, 777UL, 888UL);

        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            cid, out var action, out var guildId, out var playerId);

        Assert.True(ok);
        Assert.Equal(VampireWizardCrashRecoveryComponents.ActionNo, action);
        Assert.Equal(777UL, guildId);
        Assert.Equal(888UL, playerId);
    }

    [Fact]
    public void TryParse_NullOrEmpty_ReturnsFalse()
    {
        Assert.False(VampireWizardCrashRecoveryComponents.TryParse(
            null!, out _, out _, out _));
        Assert.False(VampireWizardCrashRecoveryComponents.TryParse(
            "", out _, out _, out _));
    }

    [Fact]
    public void TryParse_WrongPrefix_ReturnsFalse()
    {
        // Префикс должен быть ровно "vtz_rec:".
        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            "vtm_wiz:yes:1:2", out _, out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void TryParse_WrongAction_ReturnsFalse()
    {
        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            "vtz_rec:cancel:1:2", out _, out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void TryParse_BadNumberFormat_ReturnsFalse()
    {
        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            "vtz_rec:yes:notANumber:2", out _, out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void TryParse_MissingParts_ReturnsFalse()
    {
        var ok = VampireWizardCrashRecoveryComponents.TryParse(
            "vtz_rec:yes", out _, out _, out _);
        Assert.False(ok);
    }

    [Fact]
    public void BuildCustomId_AndParse_RoundTrip()
    {
        var cid = VampireWizardCrashRecoveryComponents.BuildCustomId(
            VampireWizardCrashRecoveryComponents.ActionYes, 42UL, 100500UL);

        Assert.StartsWith(VampireWizardCrashRecoveryComponents.Prefix + ":", cid);
        Assert.True(VampireWizardCrashRecoveryComponents.TryParse(
            cid, out var action, out var guildId, out var playerId));
        Assert.Equal(VampireWizardCrashRecoveryComponents.ActionYes, action);
        Assert.Equal(42UL, guildId);
        Assert.Equal(100500UL, playerId);
    }

    // ───── BuildDeclinedMessage / BuildRestoredMessage ──────────────────────

    [Fact]
    public void BuildDeclinedMessage_ContainsRecoveryHint()
    {
        var text = VampireWizardCrashRecoveryComponents.BuildDeclinedMessage();
        Assert.Contains("/vampire_create", text);
        Assert.Contains("Резервная копия", text);
    }

    [Fact]
    public void BuildRestoredMessage_ContainsStepName()
    {
        var text = VampireWizardCrashRecoveryComponents.BuildRestoredMessage("Шаг 4.1 — Дисциплины");
        Assert.Contains("Шаг 4.1 — Дисциплины", text);
        Assert.Contains("Сессия восстановлена", text);
    }

    // ───── GetStepDisplayName ───────────────────────────────────────────────

    [Theory]
    [InlineData(VampireWizardStep.Concept, VampireWizardAdvantagesSubStep.None, "Шаг 1")]
    [InlineData(VampireWizardStep.Attributes, VampireWizardAdvantagesSubStep.None, "Шаг 2")]
    [InlineData(VampireWizardStep.Abilities, VampireWizardAdvantagesSubStep.None, "Шаг 3")]
    [InlineData(VampireWizardStep.MeritsFlaws, VampireWizardAdvantagesSubStep.None, "Шаг 5.1")]
    [InlineData(VampireWizardStep.FinishingTouches, VampireWizardAdvantagesSubStep.None, "Шаг 5.2")]
    [InlineData(VampireWizardStep.Completed, VampireWizardAdvantagesSubStep.None, "Завершён")]
    public void GetStepDisplayName_TopLevelSteps_HaveHumanReadableName(
        VampireWizardStep step, VampireWizardAdvantagesSubStep sub, string expectedFragment)
    {
        var name = VampireWizardCrashRecoveryComponents.GetStepDisplayName(step, sub);
        Assert.Contains(expectedFragment, name);
    }

    [Theory]
    [InlineData(VampireWizardAdvantagesSubStep.Disciplines, "Шаг 4.1")]
    [InlineData(VampireWizardAdvantagesSubStep.Backgrounds, "Шаг 4.2")]
    [InlineData(VampireWizardAdvantagesSubStep.Virtues, "Шаг 4.3")]
    public void GetStepDisplayName_Advantages_HasCorrectSubStep(
        VampireWizardAdvantagesSubStep sub, string expectedFragment)
    {
        var name = VampireWizardCrashRecoveryComponents.GetStepDisplayName(
            VampireWizardStep.Advantages, sub);
        Assert.Contains(expectedFragment, name);
    }

    // ───── TTL константа ────────────────────────────────────────────────────

    [Fact]
    public void DeclinedTtl_IsSevenDays()
    {
        Assert.Equal(TimeSpan.FromDays(7), VampireWizardCrashRecoveryService.DeclinedTtl);
    }
}
