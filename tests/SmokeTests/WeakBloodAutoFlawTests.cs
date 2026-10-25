using Xunit;
using Xunit.Abstractions;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Авто-недостаток «Слабая кровь» при поколении 14–15 (слабокровные).
/// V20 стр. 31 (14–15-е поколения), Приложение (флаа 4 пт Физ), стр. 91
/// (лимит 7 пт за недостатки — только добровольный выбор); V5 стр. 140–141.
/// Решение владельца 2026-10-28: auto_flaw (авто-запись при gen 14–15).
/// </summary>
public class WeakBloodAutoFlawTests
{
    private readonly ITestOutputHelper _out;
    public WeakBloodAutoFlawTests(ITestOutputHelper o) { _out = o; }

    private static VampireCharacter Draft() => new() { Clan = "Носферату" };

    // Черновик в тестах неполный (ConceptComplete = false), поэтому проверяем
    // Failure == None, а не IsSuccess.
    private static void ApplyOk(VampireCharacter d, string generation)
    {
        var dec = VampireCreateResolver.ApplyConceptField(d, "generation", generation);
        Assert.Equal(VampireCreateConceptFailure.None, dec.Failure);
    }

    [Fact]
    public void ApplyGeneration14_AutoAddsWeakBloodFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");

        Assert.True(d.Flaws.ContainsKey("Слабая кровь"), "Авто-флаа «Слабая кровь» должен появиться при gen 14.");
        Assert.Equal(4, d.Flaws["Слабая кровь"]);
        Assert.Equal(4, VampireMeritsFlawsResolver.FlawsCost(d));

        // Пул Шага 5.2: 15 базовых + 4 за флаа.
        Assert.Equal(19, VampireFinishingResolver.EffectiveFreebiePool(d));
        Assert.Equal(19, VampireFinishingResolver.RemainingFreebies(d));

        // Хинт Шага 1 упоминает автопостановку.
        var hint = VampireCreateResolver.FormatGenerationPoolHint(14);
        Assert.Contains("Слабая кровь", hint);
        Assert.Contains("автоматически", hint);
        _out.WriteLine(hint);
    }

    [Fact]
    public void ApplyGeneration15_AutoAddsWeakBloodFlaw()
    {
        var d = Draft();
        ApplyOk(d, "15");
        Assert.Equal(4, d.Flaws["Слабая кровь"]);
        Assert.True(VampireMeritsFlawsResolver.AutoWeakBloodActive(d));
    }

    [Fact]
    public void ApplyGeneration13_NoWeakBloodFlaw()
    {
        var d = Draft();
        ApplyOk(d, "13");
        Assert.False(d.Flaws.ContainsKey("Слабая кровь"));
        Assert.False(VampireMeritsFlawsResolver.AutoWeakBloodActive(d));
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));

        // Хинт Шага 1 при gen 13 — без упоминания слабокровия.
        Assert.DoesNotContain("Слабая кровь", VampireCreateResolver.FormatGenerationPoolHint(13));
    }

    [Fact]
    public void ChangeGeneration14To12_RemovesWeakBloodFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");
        Assert.True(d.Flaws.ContainsKey("Слабая кровь"));

        ApplyOk(d, "12");
        Assert.False(d.Flaws.ContainsKey("Слабая кровь"), "После смены на gen 12 флаа должен сниматься.");
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ChangeGeneration14To13_WhenFreebiesSpent_FailsWithoutMutation()
    {
        var d = Draft();
        ApplyOk(d, "14");

        // Тратим весь пул 19 (лимит фактов: 4 факта по 5 уровней = 20 слотов).
        var bgs = new[] { "Ресурсы", "Контакты", "Связи", "Эрудиция" };
        for (int i = 0; i < 19; i++)
        {
            var alloc = VampireFinishingResolver.AllocateFreebie(
                d, VampireFinishingResolver.FreebieTarget.Background, bgs[i / 5], out _);
            Assert.True(alloc.IsSuccess, $"Аллокация #{i + 1} неожиданно отклонена: {alloc.Message}");
        }
        Assert.Equal(0, VampireFinishingResolver.RemainingFreebies(d));

        var dec = VampireCreateResolver.ApplyConceptField(d, "generation", "13");
        Assert.Equal(VampireCreateConceptFailure.GenerationOutOfRange, dec.Failure);
        Assert.Contains("Нельзя сменить поколение", dec.Message);

        // Черновик не мутирован: gen 14 и флаа на месте.
        Assert.Equal(14, d.Generation);
        Assert.True(d.Flaws.ContainsKey("Слабая кровь"));
    }

    [Fact]
    public void ClearGenerationField_RestoresDefault13AndRemovesFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var clear = VampireCreateResolver.ClearConceptField(d, "generation");
        Assert.Equal(VampireCreateConceptFailure.None, clear.Failure);
        Assert.Equal(13, d.Generation);
        Assert.False(d.Flaws.ContainsKey("Слабая кровь"));
    }

    [Fact]
    public void RemoveFlaw_BlockedForAutoWeakBlood()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var dec = VampireMeritsFlawsResolver.RemoveFlaw(d, "Слабая кровь");
        Assert.False(dec.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.AutoManaged, dec.Failure);
        Assert.Contains("управляется автоматически", dec.Message);
        Assert.True(d.Flaws.ContainsKey("Слабая кровь"));
    }

    [Fact]
    public void RemoveFlaw_AllowedForVoluntaryWeakBloodAtGen13()
    {
        var d = Draft(); // gen 13 по умолчанию
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Слабая кровь").IsSuccess);
        Assert.True(VampireMeritsFlawsResolver.RemoveFlaw(d, "Слабая кровь").IsSuccess,
            "При gen ≤ 13 флаа добровольный — удаление разрешено.");
    }

    [Fact]
    public void AddWeakBloodManually_BlockedWhenAutoActive()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var dec = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Слабая кровь");
        Assert.False(dec.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.AutoManaged, dec.Failure);
    }

    [Fact]
    public void AddFlawLimit_ExcludesAutoWeakBlood()
    {
        var d = Draft();
        ApplyOk(d, "14");

        // Auto-флаа (+4) лежит в Flaws, но лимит 7 пт считается без него:
        // можно добавить 7 пт добровольных недостатков поверх авто.
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство").IsSuccess);      // 2
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глухота").IsSuccess);       // 4
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глубокий сон").IsSuccess);  // 1
        Assert.Equal(7, VampireMeritsFlawsResolver.FlawsCostWithoutAutoWeakBlood(d));

        // Ещ+1 поверх лимита добровольных — отказ.
        var over = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Хромота"); // 3 — 7+3 > 7
        Assert.False(over.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.MaxFlawsReached, over.Failure);

        // Реальный вклад в пул: 4 (авто) + 7 (добровольные) = 11 → пул 26.
        Assert.Equal(11, VampireMeritsFlawsResolver.FlawsCost(d));
        Assert.Equal(26, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ResetAllFlaws_ThenSync_RestoresAutoWeakBlood()
    {
        var d = Draft();
        ApplyOk(d, "14");

        VampireMeritsFlawsResolver.RemoveAllFlaws(d);
        Assert.Empty(d.Flaws);

        var sync = VampireMeritsFlawsResolver.SyncWeakBloodFlaw(d);
        Assert.True(sync.IsSuccess, sync.Message);
        Assert.True(d.Flaws.ContainsKey("Слабая кровь"));
        Assert.Equal(19, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ResetFreebies_DoesNotRemoveFlaws()
    {
        // ResetFreebies (полный сброс трат Шага 5) не трогает Flaws — авто-флаа переживает сброс трат.
        var d = Draft();
        ApplyOk(d, "14");
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство").IsSuccess);
        VampireFinishingResolver.ResetFreebies(d);
        Assert.True(d.Flaws.ContainsKey("Слабая кровь"));
        Assert.True(d.Flaws.ContainsKey("Уродство"));
    }

    [Fact]
    public void ValidateWeakBloodFlawChange_NullCases()
    {
        // Блокировка только при снятии: gen 14→15, 14→14, 14→8 — можно всегда.
        var d = Draft();
        ApplyOk(d, "14");
        Assert.Null(VampireMeritsFlawsResolver.ValidateWeakBloodFlawChange(d, 15));
        Assert.Null(VampireMeritsFlawsResolver.ValidateWeakBloodFlawChange(d, 14));
        Assert.Null(VampireMeritsFlawsResolver.ValidateWeakBloodFlawChange(d, 8));
    }
}