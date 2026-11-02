using System;
using System.Linq;
using System.Threading.Tasks;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Ядро ST-редактора листа (/v_stedit, блок D): сборка заявки,
/// план правки (диапазоны, freebie-математика, здоровье/торпор, опыт),
/// кнопки и pending-хранилище заявок. Всё чистое — без I/O, кроме pending.
/// </summary>
[Collection("BotConfig")]
public class VampireStEditServiceTests
{
    // ─── TryBuildRequest ─────────────────────────────────────────────

    private static (string? Error, StEditRequest? Request) Build(
        string field, string action, string? targetName = null,
        int? amount = null, string? damageType = null,
        int hunger = 3, int humanityBonus = 0,
        (string Name, int Val)? virtue = null)
    {
        var character = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Тест",
            Hunger = hunger,
            HumanityBonus = humanityBonus,
            WillpowerBonus = 0,
        };
        if (virtue != null)
            character.Virtues[virtue.Value.Name] = virtue.Value.Val;
        var err = VampireStEditService.TryBuildRequest(
            42, character.CharacterId, character.CharacterName,
            field, action, targetName, amount, damageType, out var request);
        return (err, request);
    }

    [Fact]
    public void TryBuildRequest_UnknownField_Rejected()
    {
        var (err, req) = Build("кошка", "установить", amount: 1);
        Assert.NotNull(err);
        Assert.Null(req);
    }

    [Fact]
    public void TryBuildRequest_UnknownAction_Rejected()
    {
        var (err, req) = Build("голод", "съесть", amount: 1);
        Assert.NotNull(err);
        Assert.Null(req);
    }

    [Fact]
    public void TryBuildRequest_AttributeWithoutName_Rejected()
    {
        var (err, _) = Build("атрибут", "установить", amount: 3);
        Assert.NotNull(err);
    }

    [Fact]
    public void TryBuildRequest_HealthDamageLimit()
    {
        var (err1, _) = Build("здоровье", "прибавить", amount: 0, damageType: "лёгкий");
        var (err2, _) = Build("здоровье", "прибавить", amount: 8, damageType: "лёгкий");
        var (ok3, req3) = Build("здоровье", "прибавить", amount: 7, damageType: "губительный");
        Assert.NotNull(err1);
        Assert.NotNull(err2);
        Assert.Null(ok3);
        Assert.Equal(StEditDamageType.Aggravated, req3!.DamageType);
    }

    [Fact]
    public void TryBuildRequest_HealthWithoutDamageType_Rejected()
    {
        var (err, _) = Build("здоровье", "прибавить", amount: 2);
        Assert.NotNull(err);
    }

    // ─── Скалярные клэмпы ────────────────────────────────────────────

    [Fact]
    public void Plan_Hunger_SetOutOfRange_Rejected()
    {
        // 6 выходит за диапазон 0..5 (0 = без голода, добавлено для NPC-людей).
        var (err, req) = Build("голод", "установить", amount: 99);
        Assert.Null(err);
        var character = new VampireCharacter();
        var planOk = VampireStEditService.Plan(req!, character, out _);
        Assert.NotNull(planOk);
        Assert.Contains("от 0 до 5", planOk!);
    }

    [Fact]
    public async Task Plan_Hunger_Set_ThenApplied()
    {
        var (err, req) = Build("голод", "установить", amount: 2, hunger: 4);
        Assert.Null(err);
        var character = new VampireCharacter { Hunger = 4 };
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("Голод: **4** → **2**", plan!.Lines.First());
        plan.Apply(character);
        Assert.Equal(2, character.Hunger);
    }

    [Fact]
    public void Plan_WillpowerMax_UsesCourageAndBonus()
    {
        // Смелость 3, WillpowerBonus 0 → Воля 3; установить 7 → бонус 4.
        var (err, req) = Build(
            "воля", "установить", amount: 7,
            virtue: (VampireParameterCatalog.VirtueCourage, 3));
        Assert.Null(err);
        var character = new VampireCharacter();
        character.Virtues[VampireParameterCatalog.VirtueCourage] = 3;
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("**3** → **7**", plan!.Lines.First());
        Assert.Contains("бонус: **0** → **4**", plan!.Lines.First());
        plan.Apply(character);
        Assert.Equal(4, character.WillpowerBonus);
        Assert.Equal(7, VampireFinishingResolver.ComputeWillpower(character));
        // Потолок точек воли подтянуться не обязан вниз, но клэмпится Ensure-ом.
        character.WillpowerPoints = 99;
        character.EnsureWillpowerPointsValid();
        Assert.Equal(7, character.WillpowerPoints);
    }

    [Fact]
    public void Plan_WillpowerPoints_Set_DoesNotTriggerLegacyInitialization()
    {
        // Репорт 2026-10-28: «/v_stedit … точки воли → 6» при потолке 7 на
        // старом персонаже (WillpowerPointsInitialized=false, легаси-запас 5)
        // перезаписывал осознанную установку через одноразовую
        // легаси-инициализацию из EnsureWillpowerPointsValid → в /v_table
        // после этого болтались «7/7» вместо «6/7».
        var (err, req) = Build(
            "точки воли", "установить", amount: 6,
            virtue: (VampireParameterCatalog.VirtueCourage, 5));
        Assert.Null(err);
        var character = new VampireCharacter();
        character.Virtues[VampireParameterCatalog.VirtueCourage] = 5;
        character.WillpowerBonus = 2; // потолок ComputeWillpower = 7
        // Легаси-дефолты: points=5, Initialized=false — как у старого чарника.
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("Точки воли: **5** → **6** (потолок **7**)", plan!.Lines.First());
        plan.Apply(character);
        Assert.Equal(6, character.WillpowerPoints);
        // Инициализация подавлена: повторный Ensure ничего не поднимает.
        character.EnsureWillpowerPointsValid();
        Assert.Equal(6, character.WillpowerPoints);
        Assert.True(character.WillpowerPointsInitialized);
    }

    [Fact]
    public void Plan_Humanity_UsesBonus()
    {
        // Совесть 3, Самоконтроль 2 → Чел. 5; установить 8 → бонус 8−5 = 3.
        var (err, req) = Build(
            "человечность", "установить", amount: 8,
            humanityBonus: 0,
            virtue: (VampireParameterCatalog.VirtueConscience, 3));
        Assert.Null(err);
        var character = new VampireCharacter();
        character.Virtues[VampireParameterCatalog.VirtueConscience] = 3;
        character.Virtues[VampireParameterCatalog.VirtueSelfControl] = 2;
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("**5** → **8**", plan!.Lines.First());
        plan.Apply(character);
        Assert.Equal(3, character.HumanityBonus);
        Assert.Equal(8, VampireFinishingResolver.ComputeHumanity(character));
    }

    // ─── Атрибуты / навыки: freebie-математика ──────────────────────

    [Fact]
    public void Plan_Attribute_Set_FreebieWritten()
    {
        var (err, req) = Build(
            "атрибут", "установить", targetName: "Ловкость", amount: 4);
        Assert.Null(err);
        Assert.Equal("Ловкость", req!.TargetName);
        var character = new VampireCharacter();
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        plan.Apply(character);
        // База Ловкости = 1 (VampireAttributes по умолчанию) → freebie = 4 − 1 = 3.
        Assert.Equal(3, character.Attributes["Ловкость"]);
        Assert.Equal(4, character.GetAttributeValue("Ловкость"));
    }

    [Fact]
    public void Plan_Attribute_AddOverCap_Clamped()
    {
        var (err, req) = Build(
            "атрибут", "прибавить", targetName: "Сила", amount: 99);
        Assert.Null(err);
        var planOk = VampireStEditService.Plan(
            req!, new VampireCharacter(), out _);
        Assert.NotNull(planOk);
        Assert.Contains("от 0 до 5", planOk!);
    }

    [Fact]
    public void Plan_Ability_Set_FreebieWritten()
    {
        var ability = VampireParameterCatalog.Talents[0];
        var (err, req) = Build(
            "навык", "установить", targetName: ability, amount: 2);
        Assert.Null(err);
        // CanonName — регистро-независимо по каталогу.
        var lower = new VampireCharacter();
        var planOk = VampireStEditService.Plan(req!, lower, out var plan);
        Assert.Null(planOk);
        plan.Apply(lower);
        Assert.Equal(2, lower.GetAbilityValue(ability));
    }

    // ─── Дисциплины / Д·И ────────────────────────────────────────────

    [Fact]
    public void Plan_Discipline_SetZero_Removes()
    {
        var disc = VampireParameterCatalog.AllDisciplines[0];
        var (err, req) = Build("дисциплина", "установить", targetName: disc, amount: 0);
        Assert.Null(err);
        var character = new VampireCharacter();
        character.Disciplines[disc] = 2;
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("удалена", plan!.Lines.First());
        plan.Apply(character);
        Assert.False(character.Disciplines.ContainsKey(disc));
    }

    [Fact]
    public void Plan_Merit_UpDown()
    {
        var (err, req) = Build("достоинство", "установить", targetName: "Красноречивый", amount: 2);
        Assert.Null(err);
        var character = new VampireCharacter();
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        plan.Apply(character);
        Assert.Equal(2, character.Merits["Красноречивый"]);

        var (err2, req2) = Build("достоинство", "установить", targetName: "Красноречивый", amount: 0);
        Assert.Null(err2);
        var planOk2 = VampireStEditService.Plan(req2!, character, out var plan2);
        Assert.Null(planOk2);
        plan2.Apply(character);
        Assert.False(character.Merits.ContainsKey("Красноречивый"));
    }

    // ─── Здоровье ────────────────────────────────────────────────────

    [Fact]
    public void Plan_Health_FullTrack_Incapacitated()
    {
        // 7 лёгких на пустой шкале: трек заполнен до конца = «При смерти»
        // (книжная модель: торпор — только перелив на 8-й отметке).
        var (err, req) = Build("здоровье", "прибавить", amount: 7, damageType: "лёгкий");
        Assert.Null(err);
        var character = new VampireCharacter();
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("⚠️ При смерти.", plan!.Lines);
        Assert.Contains("S", plan!.Lines.First(l => l.StartsWith("~ ")));
        plan.Apply(character);
        Assert.NotNull(character.Health);
        Assert.False(character.Health!.IsTorpor);
        Assert.False(character.Health.IsDead);
        Assert.All(character.Health.Cells, c => Assert.Equal(CellState.NonLethal, c));
    }

    [Fact]
    public void Plan_Health_DamageInTorpor_Rejected()
    {
        var character = new VampireCharacter();
        character.Health = new HealthState(7);
        character.Health.ApplyNonLethal(8); // перелив → полный трек + ещё лёгкое = торпор
        Assert.True(character.Health.IsTorpor);

        var (err, req) = Build("здоровье", "прибавить", amount: 1, damageType: "тяжёлый");
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.NotNull(planOk);
        Assert.Contains("торпоре", planOk!);
        // Шкала не изменилась.
        Assert.True(character.Health.IsTorpor);
        Assert.Equal(7, character.Health.Cells.Count(c => c == CellState.NonLethal));
    }

    [Fact]
    public void Plan_Health_Reset_ClearsEverything()
    {
        var character = new VampireCharacter();
        character.Health = new HealthState(7);
        character.Health.ApplyAggravated(8); // перелив → окончательная смерть
        Assert.True(character.Health.IsDead);

        var (err, req) = Build("здоровье", "сбросить");
        Assert.Null(err);
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        plan.Apply(character);
        Assert.False(character.Health!.IsDead);
        Assert.False(character.Health.IsTorpor);
        Assert.All(character.Health.Cells, c => Assert.Equal(CellState.Empty, c));
    }

    [Fact]
    public void Plan_Health_Heal_PartialNoted()
    {
        var character = new VampireCharacter();
        character.Health = new HealthState(7);
        character.Health.ApplyNonLethal(2);

        var (err, req) = Build("здоровье", "залечить", amount: 5, damageType: "лёгкий");
        Assert.Null(err);
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.Null(planOk);
        Assert.Contains("Залечено 2 из 5", plan!.Lines.Last());
        plan.Apply(character);
        Assert.All(character.Health!.Cells, c => Assert.Equal(CellState.Empty, c));
    }

    [Fact]
    public void Plan_Health_Heal_NothingToHeal_Rejected()
    {
        var character = new VampireCharacter();
        character.Health = new HealthState(7);
        character.Health.ApplyLethal(1);

        var (err, req) = Build("здоровье", "залечить", amount: 1, damageType: "лёгкий");
        var planOk = VampireStEditService.Plan(req!, character, out var plan);
        Assert.NotNull(planOk);
        Assert.Contains("лечить нечего", planOk!);
    }

    // ─── Опыт ────────────────────────────────────────────────────────

    [Fact]
    public void Plan_Experience_AddSubSet()
    {
        void RunOne(string action, int amount, int expCur,
            int expectedTotal, string mustContain)
        {
            var (err, req) = Build("опыт", action, amount: amount);
            Assert.Null(err);
            var character = new VampireCharacter
            {
                ExperienceCurrent = expCur,
                ExperienceTotal = 30,
            };
            var planOk = VampireStEditService.Plan(req!, character, out var plan);
            Assert.Null(planOk);
            Assert.Contains(mustContain, plan!.Lines.First());
            plan.Apply(character);
            Assert.Equal(expectedTotal, character.ExperienceTotal);
        }

        // Начисление растит и текущий, и общий опыт (V20 стр. 141).
        RunOne("прибавить", 5, 10, 35, "+5");
        // Списание ST'ом — только текущий запас, «всего» не трогается.
        RunOne("вычесть", 99, 10, 30, "списан");
        RunOne("установить", 3, 0, 30, "**0** → **3**");
    }

    // ─── Кнопки и pending ────────────────────────────────────────────

    [Fact]
    public void Components_RoundTrip()
    {
        var userId = 123456789012345678UL;
        var charId = Guid.NewGuid();
        var id = VampireStEditComponents.BuildId("confirm", userId, charId);

        Assert.True(VampireStEditComponents.IsOurButton(id));
        Assert.True(VampireStEditComponents.TryParse(id, out var action, out var parsedUser, out var parsedChar));
        Assert.Equal("confirm", action);
        Assert.Equal(userId, parsedUser);
        Assert.Equal(charId, parsedChar);

        var foreign = VampireStEditComponents.BuildId("confirm", userId + 1, charId);
        Assert.False(foreign == id);
    }

    [Fact]
    public void PendingStore_Take_TtlAndCharGuard()
    {
        var userId = 111UL;
        var charId = Guid.NewGuid();

        var fresh = new StEditRequest
        {
            GuildId = 42,
            CharacterId = charId,
            CharacterName = "Тест",
            Kind = StEditKind.Hunger,
            Action = StEditAction.Set,
            Amount = 2,
        };
        var stale = new StEditRequest
        {
            GuildId = 42,
            CharacterId = charId,
            CharacterName = "Тест",
            Kind = StEditKind.Hunger,
            Action = StEditAction.Set,
            Amount = 2,
            CreatedAt = DateTime.UtcNow - TimeSpan.FromMinutes(20),
        };

        // Протухшая заявка → null.
        VampireStEditPendingStore.Put(userId, stale);
        Assert.Null(VampireStEditPendingStore.Take(userId, charId));

        // Свежая — берётся, повторный Take пуст.
        VampireStEditPendingStore.Put(userId, fresh);
        var taken = VampireStEditPendingStore.Take(userId, charId);
        Assert.NotNull(taken);
        Assert.Equal(StEditKind.Hunger, taken!.Kind);
        Assert.Null(VampireStEditPendingStore.Take(userId, charId));

        // Чужой персонаж → не выдаётся.
        VampireStEditPendingStore.Put(userId, fresh);
        Assert.Null(VampireStEditPendingStore.Take(userId, Guid.NewGuid()));

        // Повторный Put перезаписывает заявку.
        var second = new StEditRequest
        {
            GuildId = 42,
            CharacterId = charId,
            Kind = StEditKind.Experience,
            Action = StEditAction.Add,
            Amount = 3,
        };
        VampireStEditPendingStore.Put(userId, fresh);
        VampireStEditPendingStore.Put(userId, second);
        var latest = VampireStEditPendingStore.Take(userId, charId);
        Assert.Equal(StEditKind.Experience, latest!.Kind);

        VampireStEditPendingStore.Clear(userId);
    }

    [Fact]
    public void PendingStore_CancelledByOverwrite()
    {
        var userId = 222UL;
        var r1 = new StEditRequest { GuildId = 42, CharacterId = Guid.NewGuid(), Kind = StEditKind.Hunger, Action = StEditAction.Set, Amount = 2 };
        var r2 = new StEditRequest { GuildId = 42, CharacterId = Guid.NewGuid(), Kind = StEditKind.Hunger, Action = StEditAction.Set, Amount = 4 };
        VampireStEditPendingStore.Put(userId, r1);
        VampireStEditPendingStore.Put(userId, r2);
        Assert.Null(VampireStEditPendingStore.Take(userId, r1.CharacterId));
        Assert.NotNull(VampireStEditPendingStore.Take(userId, r2.CharacterId));
        VampireStEditPendingStore.Clear(userId);
    }
}