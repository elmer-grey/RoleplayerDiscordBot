using Xunit;
using Xunit.Abstractions;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Проверяем связь Merits/Flaws с freebie-пулом Шага 5.
/// V20 стр. 86, 92, 485+, 523+: Пул = 15 + sum(Flaws) − sum(Merits) − sum(Allocate).
/// </summary>
public class MeritsFlawsFreebieImpactTests
{
    private readonly ITestOutputHelper _out;
    public MeritsFlawsFreebieImpactTests(ITestOutputHelper o) { _out = o; }

    [Fact]
    public void RemoveFlaw_BlockedWhenSpendingsExceedShrunkPool()
    {
        // V20 стр. 92: пул считается ПОСЛЕ перерасчёта. Если траты шага 5.2
        // уже «съели» пункты от недостатка, удаление недостатка должно
        // отказать: иначе consumed > effective — перерасход.
        var d = new VampireCharacter { Clan = "Носферату" };
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство"); // +2 → пул 17

        // Факты биографии: +1 уровень = 1 freebie. 17 разрядов по 5 уровней
        // в пределах 4 фактов (лимит на факт — 5).
        var bgs = new[] { "Ресурсы", "Контакты", "Связи", "Эрудиция" };
        for (int i = 0; i < 17; i++)
        {
            var dec = VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Background, bgs[i / 5], out _);
            Assert.True(dec.IsSuccess, $"Аллокация #{i + 1} неожиданно отклонена: {dec.Message}");
        }
        Assert.Equal(0, VampireFinishingResolver.RemainingFreebies(d));

        var remove = VampireMeritsFlawsResolver.RemoveFlaw(d, "Уродство");
        Assert.False(remove.IsSuccess);
        Assert.Contains("Сначала верните потраченные", remove.Message);
        Assert.True(d.Flaws.ContainsKey("Уродство"), "Недостаток не должен был удалиться.");

        // Возвращаем одну трату (consumed=16 против пула после удаления 15)
        // — снова отказ.
        Assert.True(VampireFinishingResolver.DeallocateFreebie(d, VampireFinishingResolver.FreebieTarget.Background, bgs[0]).IsSuccess);
        Assert.False(VampireMeritsFlawsResolver.RemoveFlaw(d, "Уродство").IsSuccess);

        // Полный возврат трат — удаление снова возможно.
        while (VampireFinishingResolver.RemainingFreebies(d) < 17)
        {
            bool refunded = bgs.Any(bg =>
                VampireFinishingResolver.DeallocateFreebie(d, VampireFinishingResolver.FreebieTarget.Background, bg).IsSuccess);
            Assert.True(refunded, "Не нашлось трат для возврата.");
        }
        var remove3 = VampireMeritsFlawsResolver.RemoveFlaw(d, "Уродство");
        Assert.True(remove3.IsSuccess, $"Удаление после возврата трат должно пройти: {remove3.Message}");
        Assert.False(d.Flaws.ContainsKey("Уродство"));
    }

    [Fact]
    public void FlawsEnlargeFreebiePool()
    {
        var d = new VampireCharacter { Clan = "Носферату" };

        var poolBefore = VampireFinishingResolver.RemainingFreebies(d);
        _out.WriteLine($"Пул до Flaw: {poolBefore}");

        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство");        // cost 2
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глубокий сон");     // cost 1

        var poolAfter = VampireFinishingResolver.RemainingFreebies(d);
        var flawsCost = VampireMeritsFlawsResolver.FlawsCost(d);
        _out.WriteLine($"Пул после 2 Flaw (cost {flawsCost}): {poolAfter}");

        Assert.Equal(15, poolBefore);
        Assert.Equal(3, flawsCost);
        Assert.Equal(18, poolAfter); // 15 + 3
    }

    [Fact]
    public void MeritsConsumeFreebiePool()
    {
        var d = new VampireCharacter { Clan = "Носферату" };

        Assert.Equal(15, VampireFinishingResolver.RemainingFreebies(d));
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));

        // Merit за 3: уменьшает EffectivePool до 12. ConsumedFreebies НЕ включает
        // стоимость Merit (она уже вычтена из EffectivePool — иначе двойной учёт).
        // Remaining = 15 − 3 = 12.
        VampireMeritsFlawsResolver.AddMerit(d, "Железная воля", cost: 3);

        Assert.Equal(3, VampireMeritsFlawsResolver.MeritsCost(d));
        Assert.Equal(12, VampireFinishingResolver.EffectiveFreebiePool(d)); // 15 − 3
        Assert.Equal(12, VampireFinishingResolver.RemainingFreebies(d));    // 12 − 0 consumed (Merit уже в потолке)

        _out.WriteLine($"EffectivePool={VampireFinishingResolver.EffectiveFreebiePool(d)}, " +
                       $"Remaining={VampireFinishingResolver.RemainingFreebies(d)}");
    }

    [Fact]
    public void MeritInsufficientFreebies_Rejected()
    {
        var d = new VampireCharacter { Clan = "Носферату" };

        // Берём Merit за 3: Effective = 15 − 3 = 12.
        Assert.True(VampireMeritsFlawsResolver.AddMerit(d, "Железная воля", cost: 3).IsSuccess);
        Assert.Equal(12, VampireFinishingResolver.EffectiveFreebiePool(d));
        Assert.Equal(12, VampireFinishingResolver.RemainingFreebies(d));

        // Тратим 10 пунктов на 2 атрибута (cost 5 × 2). consumed = 10.
        Assert.True(VampireFinishingResolver.AllocateFreebie(d,
            VampireFinishingResolver.FreebieTarget.Attribute, "Сила", out _).IsSuccess);
        Assert.True(VampireFinishingResolver.AllocateFreebie(d,
            VampireFinishingResolver.FreebieTarget.Attribute, "Ловкость", out _).IsSuccess);
        Assert.Equal(2, VampireFinishingResolver.RemainingFreebies(d));

        // Пытаемся купить ещё одну Merit за 3: 10 + 3 = 13 > Effective 12 → отказ.
        // Иначе игрок получает Merit, превышая EffectiveFreebiePool.
        var r = VampireMeritsFlawsResolver.AddMerit(d, "Гигант", cost: 3);
        Assert.False(r.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.InsufficientFreebies, r.Failure);

        _out.WriteLine($"После отказа пул остался: {VampireFinishingResolver.RemainingFreebies(d)}");
    }

    [Fact]
    public void MaxFlawsBonus_LimitIsSeven_NotTwo()
    {
        // V20 стр. 86: «количество недостатков ограничено семью свободными пунктами».
        // Это лимит на сумму (≤ 7), а не на количество. Можно взять 7 Flaw по 1
        // или 1 Flaw за 7.
        var d = new VampireCharacter { Clan = "Носферату" };

        // Берём 5 Flaw по 1 + 1 Flaw за 2 = 7 пунктов ровно (правило V20 стр. 86).
        string[] oneDotFlaws =
        {
            "Глубокий сон",
            "Нервный тик",
            "Мягкосердечность",
            "Дефект речи",
            "Кошмары",
        };
        foreach (var f in oneDotFlaws)
        {
            var r = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, f);
            Assert.True(r.IsSuccess, $"Flaw «{f}» не прошёл: {r.Message}");
        }
        // 5 + 2 = 7 ровно.
        Assert.True(VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Кровоточащая рана").IsSuccess);
        Assert.Equal(7, VampireMeritsFlawsResolver.FlawsCost(d));
        Assert.Equal(6, VampireMeritsFlawsResolver.FlawsCount(d));
        Assert.Equal(22, VampireFinishingResolver.EffectiveFreebiePool(d)); // 15 + 7

        // Любой следующий Flaw — отказ.
        var over = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Тугоухость");
        Assert.False(over.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.MaxFlawsReached, over.Failure);
        _out.WriteLine($"После отказа 7-го Flaw (дополнительного): {over.Message}");
    }

    [Fact]
    public void MaxFlawsBonus_OneFlawOfSeven()
    {
        // Один Flaw с ценой 7 — должен пройти.
        var d = new VampireCharacter { Clan = "Носферату" };
        var r = VampireMeritsFlawsResolver.AddFlaw(d, "Увечье", cost: 3);
        Assert.True(r.IsSuccess);

        var r2 = VampireMeritsFlawsResolver.AddFlaw(d, "Глухота", cost: 4);
        Assert.True(r2.IsSuccess);
        Assert.Equal(7, VampireMeritsFlawsResolver.FlawsCost(d));

        // Третий на 1 — перебор (7 + 1 > 7).
        var over = VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство");
        Assert.False(over.IsSuccess);
        Assert.Equal(VampireMeritsFlawsResolver.Failure.MaxFlawsReached, over.Failure);
    }

    [Fact]
    public void MaxFlawsBonus_MaxPoolIs22()
    {
        // V20: «при желании можно увеличить до 22».
        var d = new VampireCharacter { Clan = "Носферату" };
        string[] oneDotFlaws =
        {
            "Глубокий сон", "Нервный тик", "Мягкосердечность", "Дефект речи", "Кошмары",
        };
        foreach (var f in oneDotFlaws)
            VampireMeritsFlawsResolver.AddFlawFromCatalog(d, f);
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Кровоточащая рана"); // cost 2

        Assert.Equal(7, VampireMeritsFlawsResolver.FlawsCost(d));
        Assert.Equal(22, VampireFinishingResolver.EffectiveFreebiePool(d));
        _out.WriteLine($"Максимальный эффективный пул: {VampireFinishingResolver.EffectiveFreebiePool(d)}");
    }

    [Fact]
    public void RemovingFlawShrinksPool()
    {
        var d = new VampireCharacter { Clan = "Носферату" };
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство");
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Глубокий сон");
        Assert.Equal(18, VampireFinishingResolver.RemainingFreebies(d));

        VampireMeritsFlawsResolver.RemoveFlaw(d, "Уродство");
        Assert.Equal(16, VampireFinishingResolver.RemainingFreebies(d));
        _out.WriteLine($"После RemoveFlaw пул = {VampireFinishingResolver.RemainingFreebies(d)}");
    }

    [Fact]
    public void RemovingMeritRestoresPool()
    {
        var d = new VampireCharacter { Clan = "Носферату" };
        VampireMeritsFlawsResolver.AddMerit(d, "Железная воля", cost: 3);
        // Effective=12, Remaining=12 (Merit вычтен из потолка, Consumed=0).
        Assert.Equal(12, VampireFinishingResolver.EffectiveFreebiePool(d));
        Assert.Equal(12, VampireFinishingResolver.RemainingFreebies(d));

        VampireMeritsFlawsResolver.RemoveMerit(d, "Железная воля");
        // После удаления Merit: Effective=15, Consumed=0, Remaining=15.
        Assert.Equal(15, VampireFinishingResolver.EffectiveFreebiePool(d));
        Assert.Equal(15, VampireFinishingResolver.RemainingFreebies(d));
        _out.WriteLine($"После RemoveMerit: Effective={VampireFinishingResolver.EffectiveFreebiePool(d)}, " +
                       $"Remaining={VampireFinishingResolver.RemainingFreebies(d)}");
    }

    [Fact]
    public void EffectiveFreebiePool_IncludesAll()
    {
        var d = new VampireCharacter { Clan = "Носферату" };
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство");                // +2
        VampireMeritsFlawsResolver.AddMerit(d, "Чуткое восприятие", cost: 1);          // −1
        // Эффективный пул: 15 + 2 − 1 = 16.
        Assert.Equal(16, VampireFinishingResolver.EffectiveFreebiePool(d));
        // Consumed = 0 (Merit учтён в потолке, AllocateFreebie ещё не вызывался).
        // Remaining = 16 − 0 = 16.
        Assert.Equal(16, VampireFinishingResolver.RemainingFreebies(d));
    }

    [Fact]
    public void AllocateFreebie_AfterMeritsAndFlaws_UsesEffectivePool()
    {
        var d = new VampireCharacter { Clan = "Носферату" };
        // Берём 1 Flaw (+2) и 1 Merit (−1) → EffectivePool = 16.
        VampireMeritsFlawsResolver.AddFlawFromCatalog(d, "Уродство");
        VampireMeritsFlawsResolver.AddMerit(d, "Чуткое восприятие", cost: 1);

        // Тратим: Атрибут 5 + Способность 2 + Дисциплина 7 = 14.
        // Consumed = 14 (Merit учтён в потолке, не здесь).
        // Remaining = 16 − 14 = 2.
        Assert.True(VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Attribute, "Сила", out _).IsSuccess);
        Assert.True(VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Ability, "Атлетика", out _).IsSuccess);
        Assert.True(VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Discipline, "Мощь", out _).IsSuccess);
        Assert.Equal(2, VampireFinishingResolver.RemainingFreebies(d));

        // Тратим 1 пункт (Background = 1) → 1.
        Assert.True(VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Background, "Богатство", out _).IsSuccess);

        // Попытка взять ещё — отказ.
        var r = VampireFinishingResolver.AllocateFreebie(d, VampireFinishingResolver.FreebieTarget.Attribute, "Ловкость", out _);
        Assert.False(r.IsSuccess);
        Assert.Equal(VampireFinishingResolver.Failure.PoolExhausted, r.Failure);

        _out.WriteLine($"После всех spent: Effective={VampireFinishingResolver.EffectiveFreebiePool(d)}, " +
                       $"Remaining={VampireFinishingResolver.RemainingFreebies(d)}");
        // После Background=1 остаётся 16 − 15 = 1 пункт (Merit «Чуткое восприятие» −1,
        // Flaw «Уродство» +2 → потолок 16, потрачено 15).
        Assert.Equal(1, VampireFinishingResolver.RemainingFreebies(d));
        Assert.False(VampireFinishingResolver.FreebiesExhausted(d));
    }
}

