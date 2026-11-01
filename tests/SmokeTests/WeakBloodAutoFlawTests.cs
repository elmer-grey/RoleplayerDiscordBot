using Xunit;
using Xunit.Abstractions;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Поколенческий авто-недостаток при поколении 14–15 (решение владельца 2026-11-02):
/// gen 14 → «Четырнадцатое поколение» (2 пт), gen 15 → «Пятнадцатое поколение» (4 пт),
/// gen ≤ 13 — нет. «Слабая кровь» перестала быть авто-недостатком: она добровольная
/// для вампиров любого поколения. V20 стр. 31, Приложение; стр. 91 (лимит 7 пт —
/// только добровольный выбор).
/// </summary>
public class WeakBloodAutoFlawTests
{
    private const string Fourteenth = "Четырнадцатое поколение";
    private const string Fifteenth = "Пятнадцатое поколение";
    private const string WeakBlood = "Слабая кровь";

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
    public void ApplyGeneration14_AutoAddsGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");

        Assert.True(d.Flaws.ContainsKey(Fourteenth), "Авто-флаа «Четырнадцатое поколение» должен появиться при gen 14.");
        Assert.Equal(2, d.Flaws[Fourteenth]);
        Assert.Equal(2, VampireMeritsFlawsResolver.FlawsCost(d));
        Assert.False(d.Flaws.ContainsKey(WeakBlood), "«Слабая кровь» больше не назначается автоматически.");

        // Пул Шага 5.2: 15 базовых + 2 за флаа.
        Assert.Equal(17, VampireFinishingResolver.EffectiveFreebiePool(d));
        Assert.Equal(17, VampireFinishingResolver.RemainingFreebies(d));

        // Хинт Шага 1 упоминает автопостановку.
        var hint = VampireCreateResolver.FormatGenerationPoolHint(14);
        Assert.Contains(Fourteenth, hint);
        Assert.Contains("автоматически", hint);
        _out.WriteLine(hint);
    }

    [Fact]
    public void ApplyGeneration15_AutoAddsGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "15");
        Assert.Equal(4, d.Flaws[Fifteenth]);
        Assert.True(VampireMeritsFlawsResolver.AutoWeakBloodActive(d));
        Assert.Equal(VampireMeritsFlawsResolver.FifteenthGenerationFlawName,
            VampireMeritsFlawsResolver.AutoWeakBloodFlawName(d));
        Assert.Equal(19, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ApplyGeneration13_NoAutoFlaw()
    {
        var d = Draft();
        ApplyOk(d, "13");
        Assert.False(d.Flaws.ContainsKey(Fourteenth));
        Assert.False(d.Flaws.ContainsKey(Fifteenth));
        Assert.Null(VampireMeritsFlawsResolver.AutoWeakBloodFlawName(d));
        Assert.False(VampireMeritsFlawsResolver.AutoWeakBloodActive(d));
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));

        // Хинт Шага 1 при gen 13 — без упоминания авто-недостатка.
        var hint = VampireCreateResolver.FormatGenerationPoolHint(13);
        Assert.DoesNotContain(Fourteenth, hint);
        Assert.DoesNotContain(Fifteenth, hint);
    }

    [Fact]
    public void ChangeGeneration14To12_RemovesGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");
        Assert.True(d.Flaws.ContainsKey(Fourteenth));

        ApplyOk(d, "12");
        Assert.False(d.Flaws.ContainsKey(Fourteenth), "После смены на gen 12 флаа должен сниматься.");
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ChangeGeneration15To14_SwapsGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "15");
        Assert.Equal(4, d.Flaws[Fifteenth]);

        ApplyOk(d, "14");
        Assert.False(d.Flaws.ContainsKey(Fifteenth), "Флаа 15-го поколения заменяется при смене на 14-е.");
        Assert.Equal(2, d.Flaws[Fourteenth]);
        Assert.Equal(17, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ChangeGeneration14To13_WhenFreebiesSpent_FailsWithoutMutation()
    {
        var d = Draft();
        ApplyOk(d, "14");

        // Тратим весь пул 17 (лимит фактов: 4 факта по 5 уровней = 20 слотов).
        var bgs = new[] { "Ресурсы", "Контакты", "Связи", "Эрудиция" };
        for (int i = 0; i < 17; i++)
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
        Assert.True(d.Flaws.ContainsKey(Fourteenth));
    }

    [Fact]
    public void ClearGenerationField_RestoresDefault13AndRemovesFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var clear = VampireCreateResolver.ClearConceptField(d, "generation");
        Assert.Equal(VampireCreateConceptFailure.None, clear.Failure);
        Assert.Equal(13, d.Generation);
        Assert.False(d.Flaws.ContainsKey(Fourteenth));
    }

    [Fact]
    public void RemoveFlaw_BlockedForAutoGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var dec = VampireMeritsFlawsResolver.RemoveFlaw(d, Fourteenth);
        Assert.False(dec.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.AutoManaged, dec.Failure);
        Assert.Contains("управляется автоматически", dec.Message);
        Assert.True(d.Flaws.ContainsKey(Fourteenth));
    }

    [Fact]
    public void RemoveWeakBlood_AllowedEvenAtGen14()
    {
        var d = Draft();
        ApplyOk(d, "14");
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, WeakBlood).IsSuccess);
        Assert.True(VampireMeritsFlawsResolver.RemoveFlaw(d, WeakBlood).IsSuccess,
            "«Слабая кровь» с 2026-11-02 добровольная — удаление разрешено при любом поколении.");
    }

    [Fact]
    public void RemoveFlaw_AllowedForVoluntaryWeakBloodAtGen13()
    {
        var d = Draft(); // gen 13 по умолчанию
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, WeakBlood).IsSuccess);
        Assert.True(VampireMeritsFlawsResolver.RemoveFlaw(d, WeakBlood).IsSuccess,
            "При gen ≤ 13 флаа добровольный — удаление разрешено.");
    }

    [Fact]
    public void AddWeakBloodManually_AllowedWhenGenerationFlawActive()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var dec = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, WeakBlood);
        Assert.True(dec.IsSuccess, dec.Message);
        Assert.Equal(4, d.Flaws[WeakBlood]);
        Assert.Equal(2, d.Flaws[Fourteenth]);
    }

    [Fact]
    public void AddGenerationFlawManually_BlockedWhenAutoActive()
    {
        var d = Draft();
        ApplyOk(d, "14");
        var dec = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, Fourteenth);
        Assert.False(dec.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.AutoManaged, dec.Failure);
    }

    [Fact]
    public void AddFlawLimit_ExcludesAutoGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");

        // Auto-флаа (+2) лежит в Flaws, но лимит 7 пт считается без него:
        // можно добавить 7 пт добровольных недостатков поверх авто.
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство").IsSuccess);      // 2
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глухота").IsSuccess);       // 4
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глубокий сон").IsSuccess);  // 1
        Assert.Equal(7, VampireMeritsFlawsResolver.FlawsCostWithoutAutoFlaw(d));

        // Ещё +1 поверх лимита добровольных — отказ. «Слабая кровь» (4) тоже не влезет.
        var over = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Хромота"); // 3 — 7+3 > 7
        Assert.False(over.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.MaxFlawsReached, over.Failure);
        var overWeakBlood = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, WeakBlood); // 4 — 7+4 > 7
        Assert.False(overWeakBlood.IsSuccess);

        // Реальный вклад в пул: 2 (авто) + 7 (добровольные) = 9 → пул 24.
        Assert.Equal(9, VampireMeritsFlawsResolver.FlawsCost(d));
        Assert.Equal(24, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ResetAllFlaws_ThenSync_RestoresAutoGenerationFlaw()
    {
        var d = Draft();
        ApplyOk(d, "14");

        VampireMeritsFlawsResolver.RemoveAllFlaws(d);
        Assert.Empty(d.Flaws);

        var sync = VampireMeritsFlawsResolver.SyncAutoGenerationFlaw(d);
        Assert.True(sync.IsSuccess, sync.Message);
        Assert.True(d.Flaws.ContainsKey(Fourteenth));
        Assert.Equal(17, VampireFinishingResolver.EffectiveFreebiePool(d));
    }

    [Fact]
    public void ResetFreebies_DoesNotRemoveFlaws()
    {
        // ResetFreebies (полный сброс трат Шага 5) не трогает Flaws — авто-флаа переживает сброс трат.
        var d = Draft();
        ApplyOk(d, "14");
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство").IsSuccess);
        VampireFinishingResolver.ResetFreebies(d);
        Assert.True(d.Flaws.ContainsKey(Fourteenth));
        Assert.True(d.Flaws.ContainsKey("Уродство"));
    }

    [Fact]
    public void LegacyWeakBlood_PersistsAsVoluntaryWhenGenerationChanges()
    {
        // Персонажи до 2026-11-02: авто-«Слабая кровь» в Flaws. После смены правила она
        // становится добровольной и синхронизацией не трогается; при смене поколения
        // добавляется новы поколенческий флаа, «Слабая кровь» остаётся.
        var d = Draft();
        ApplyOk(d, "14");
        d.Flaws = new Dictionary<string, int>(StringComparer.Ordinal) { [WeakBlood] = 4 }; // legacy

        ApplyOk(d, "15");
        Assert.True(d.Flaws.ContainsKey(WeakBlood), "Legacy-«Слабая кровь» не удаляется синхронизацией.");
        Assert.Equal(4, d.Flaws[Fifteenth]);
        Assert.Equal(23, VampireFinishingResolver.EffectiveFreebiePool(d)); // 15 + 4 (legacy) + 4 (авто)
    }

    [Fact]
    public void ValidateAutoGenerationFlawChange_NullCases()
    {
        // Блокировка только при падении пула: gen 14→15 (2→4 пт, пул растёт), 14→14, 14→8 без трат — можно.
        var d = Draft();
        ApplyOk(d, "14");
        Assert.Null(VampireMeritsFlawsResolver.ValidateAutoGenerationFlawChange(d, 15));
        Assert.Null(VampireMeritsFlawsResolver.ValidateAutoGenerationFlawChange(d, 14));
        Assert.Null(VampireMeritsFlawsResolver.ValidateAutoGenerationFlawChange(d, 8));
    }
}