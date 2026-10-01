using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты Шага 4 «Преимущества» визарда VtM V20.
/// Покрывает Дисциплины (пул 3), Факты биографии (пул 5), Добродетели (1/1/1 + пул 7).
/// </summary>
public class VampireAdvantagesTests
{
    private static VampireCharacter NewDraft(string clan = "Вентру") => new()
    {
        CharacterId = Guid.NewGuid(),
        PlayerId = 42,
        PlayerName = "TestUser",
        Generation = 13,
        Hunger = 1,
        Clan = clan,
    };

    // ── Каталог: 3 слота дисциплин по клану ─────────────────────────────

    [Fact]
    public void Catalog_GetDisciplineSlots_Ventrue()
    {
        var slots = VampireAdvantagesCatalog.GetDisciplineSlots("Вентру");
        Assert.Equal(3, slots.Count);
        Assert.Contains("Доминирование", slots);
        Assert.Contains("Стойкость", slots);
        Assert.Contains("Величие", slots);
    }

    [Fact]
    public void Catalog_GetDisciplineSlots_Caitiff_ReturnsThreePlaceholders()
    {
        var slots = VampireAdvantagesCatalog.GetDisciplineSlots("Каитиф");
        Assert.Equal(3, slots.Count);
        Assert.True(VampireAdvantagesCatalog.IsCaitiff("Каитиф"));
    }

    [Fact]
    public void Catalog_GetDisciplineSlots_UnknownClan_ReturnsCaitiffFallback()
    {
        var slots = VampireAdvantagesCatalog.GetDisciplineSlots("НеКлан");
        Assert.Equal(3, slots.Count);
        Assert.False(VampireAdvantagesCatalog.IsCaitiff("НеКлан"));
    }

    [Fact]
    public void Catalog_HasDisciplineSlots_TrueForKnownAndUnknown()
    {
        Assert.True(VampireAdvantagesCatalog.HasDisciplineSlots("Вентру"));
        Assert.True(VampireAdvantagesCatalog.HasDisciplineSlots("Каитиф"));
        Assert.True(VampireAdvantagesCatalog.HasDisciplineSlots("Гангрел"));
        Assert.False(VampireAdvantagesCatalog.HasDisciplineSlots(""));
        Assert.False(VampireAdvantagesCatalog.HasDisciplineSlots(null));
    }

    [Fact]
    public void Catalog_Pools_AreCorrect()
    {
        Assert.Equal(3, VampireAdvantagesCatalog.DisciplinePool);
        Assert.Equal(5, VampireAdvantagesCatalog.BackgroundPool);
        Assert.Equal(7, VampireAdvantagesCatalog.VirtuePool);
        Assert.Equal(5, VampireAdvantagesCatalog.PerFieldCap);
    }

    [Fact]
    public void Catalog_VirtueBase_Is111()
    {
        Assert.Equal(1, VampireAdvantagesCatalog.VirtueBaseConscience);
        Assert.Equal(1, VampireAdvantagesCatalog.VirtueBaseSelfControl);
        Assert.Equal(1, VampireAdvantagesCatalog.VirtueBaseCourage);
    }

    // ── Дисциплины: increment/decrement ──────────────────────────────────

    [Fact]
    public void Discipline_StartAtZero()
    {
        var d = NewDraft();
        Assert.Equal(0, VampireAdvantagesResolver.GetDisciplineValue(d, "Доминирование"));
        Assert.Equal(0, VampireAdvantagesResolver.TotalDisciplineSpent(d));
        Assert.Equal(3, VampireAdvantagesResolver.RemainingDisciplinePool(d));
        Assert.False(VampireAdvantagesResolver.IsDisciplinesComplete(d));
    }

    [Fact]
    public void Discipline_Increment_UpToThreeOfPool()
    {
        var d = NewDraft();
        Assert.True(VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование").IsSuccess);
        Assert.True(VampireAdvantagesResolver.IncrementDiscipline(d, "Величие").IsSuccess);
        Assert.True(VampireAdvantagesResolver.IncrementDiscipline(d, "Величие").IsSuccess);

        Assert.Equal(1, VampireAdvantagesResolver.GetDisciplineValue(d, "Доминирование"));
        Assert.Equal(2, VampireAdvantagesResolver.GetDisciplineValue(d, "Величие"));
        Assert.Equal(3, VampireAdvantagesResolver.TotalDisciplineSpent(d));
        Assert.True(VampireAdvantagesResolver.IsDisciplinesComplete(d));
    }

    [Fact]
    public void Discipline_PoolExhausted_RejectsFourth()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Стойкость");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Величие");

        var reject = VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        Assert.False(reject.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, reject.Failure);
    }

    [Fact]
    public void Discipline_RejectsUnknownForKnownClan()
    {
        var d = NewDraft("Вентру");
        var reject = VampireAdvantagesResolver.IncrementDiscipline(d, "Тауматургия");
        Assert.False(reject.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.UnknownField, reject.Failure);
    }

    [Fact]
    public void Discipline_CapIsFive_NotReachedWithPool()
    {
        // Пул = 3, кэп = 5 — пул кончится раньше кэпа, поэтому отдельная проверка
        // через SetDisciplineValue (для тестовых сценариев).
        var d = NewDraft();
        var set = VampireAdvantagesResolver.SetDisciplineValue(d, "Доминирование", 5);
        Assert.False(set.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, set.Failure);
    }

    [Fact]
    public void Discipline_Decrement_WorksAndRemoves()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        Assert.True(VampireAdvantagesResolver.DecrementDiscipline(d, "Доминирование").IsSuccess);
        Assert.Equal(1, VampireAdvantagesResolver.GetDisciplineValue(d, "Доминирование"));
        VampireAdvantagesResolver.DecrementDiscipline(d, "Доминирование");
        Assert.Equal(0, VampireAdvantagesResolver.GetDisciplineValue(d, "Доминирование"));
        Assert.False(d.Disciplines.ContainsKey("Доминирование"));
    }

    [Fact]
    public void Discipline_Decrement_BelowZeroRejected()
    {
        var d = NewDraft();
        var rej = VampireAdvantagesResolver.DecrementDiscipline(d, "Доминирование");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BelowMin, rej.Failure);
    }

    [Fact]
    public void Discipline_SetValue_RoundsTrip()
    {
        var d = NewDraft();
        var ok = VampireAdvantagesResolver.SetDisciplineValue(d, "Стойкость", 2);
        Assert.True(ok.IsSuccess);
        Assert.Equal(2, VampireAdvantagesResolver.GetDisciplineValue(d, "Стойкость"));

        // Пул уже 2/3, можно ещё 1.
        Assert.True(VampireAdvantagesResolver.SetDisciplineValue(d, "Стойкость", 3).IsSuccess);

        // А дальше — пул исчерпан.
        Assert.False(VampireAdvantagesResolver.SetDisciplineValue(d, "Величие", 1).IsSuccess);
    }

    [Fact]
    public void Discipline_Caitiff_RenameWorks()
    {
        var d = NewDraft("Каитиф");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 1");
        Assert.True(VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм").IsSuccess);
        Assert.Equal(1, VampireAdvantagesResolver.GetDisciplineValue(d, "Анимализм"));
        Assert.False(d.Disciplines.ContainsKey("Дисциплина 1"));
    }

    [Fact]
    public void Discipline_Caitiff_RenameEmptySlot_CreatatesWithOne()
    {
        // Контракт UX-выбора для Каитифа: rename пустого слота = авто-+1.
        // Так «Дисциплина 2/3» не пропадают из SelectMenu, и игрок может сразу
        // продолжать распределение остатка пула. Источник:
        // VampireAdvantagesResolver.RenameCaitiffDiscipline.
        var d = NewDraft("Каитиф");
        var r = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(1, VampireAdvantagesResolver.GetDisciplineValue(d, "Анимализм"));
        Assert.False(d.Disciplines.ContainsKey("Дисциплина 1"));
        // Пул стал 2 (1 очко потрачено на создание записи).
        Assert.Equal(2, VampireAdvantagesResolver.RemainingDisciplinePool(d));
    }

    [Fact]
    public void Discipline_Caitiff_RenameEmptySlot_AllowsLaterIncrement()
    {
        var d = NewDraft("Каитиф");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        // После переименования значение = 1, +1 даёт 2.
        Assert.True(VampireAdvantagesResolver.IncrementDiscipline(d, "Анимализм").IsSuccess);
        Assert.Equal(2, VampireAdvantagesResolver.GetDisciplineValue(d, "Анимализм"));
        // Пул: 3 − 1 (rename) − 1 (increment) = 1.
        Assert.Equal(1, VampireAdvantagesResolver.RemainingDisciplinePool(d));
    }

    [Fact]
    public void Discipline_Caitiff_RenameWhenPoolEmpty_Rejected()
    {
        // Регрессионный тест: если все 3 очка потрачены, переименование ещё
        // одного пустого слота Каитифа должно быть отклонено — иначе резолвер
        // списывает «невидимое» очко и создаёт залипший Pending. До фикса это
        // позволяло открыть текстовый ввод, юзер вводил имя — получал «❌ Пул
        // исчерпан», а PendingDisciplineRename оставался заполненным, и Шаг 4.1
        // блокировался до полного сброса.
        var d = NewDraft("Каитиф");
        // Тратим 3 очка: 2 на Дисциплину 1, 1 на Дисциплину 2.
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 1");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 1");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 2");
        Assert.Equal(0, VampireAdvantagesResolver.RemainingDisciplinePool(d));
        // Слот «Дисциплина 3» пуст (значение 0) — попытка переименовать
        // его должна провалиться с PoolExhausted.
        var r = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 3", "Стойкость");
        Assert.False(r.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, r.Failure);
        Assert.False(d.Disciplines.ContainsKey("Стойкость"));
    }

    [Fact]
    public void Discipline_Caitiff_RenameFilled_PreservesValue()
    {
        var d = NewDraft("Каитиф");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 2");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Дисциплина 2");
        var r = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 2", "Прорицание");
        Assert.True(r.IsSuccess);
        Assert.Equal(2, VampireAdvantagesResolver.GetDisciplineValue(d, "Прорицание"));
        Assert.False(d.Disciplines.ContainsKey("Дисциплина 2"));
        Assert.Equal(1, VampireAdvantagesResolver.RemainingDisciplinePool(d));
    }

    [Fact]
    public void Discipline_Caitiff_EffectiveSlots_AfterRename_HasThreeEntries()
    {
        // После rename catalog-слот «Дисциплина 1» должен пропасть из SelectMenu,
        // иначе меню разрастается до 4 строк. Каитифу всегда 3 строки в UI.
        var d = NewDraft("Каитиф");
        Assert.Equal(3, VampireAdvantagesResolver.EffectiveDisciplineSlots(d).Count);

        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        var slots = VampireAdvantagesResolver.EffectiveDisciplineSlots(d);
        Assert.Equal(3, slots.Count);
        Assert.DoesNotContain("Дисциплина 1", slots);
        Assert.Contains("Дисциплина 2", slots);
        Assert.Contains("Дисциплина 3", slots);
        Assert.Contains("Анимализм", slots);
        Assert.Contains("Дисциплина 1", d.CaitiffHiddenCatalogSlots);
    }

    [Fact]
    public void Discipline_Caitiff_EffectiveSlots_AfterAllRenames_StillThree()
    {
        // Переименовываем все 3 catalog-слота — должно остаться 3 строки в UI.
        var d = NewDraft("Каитиф");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 2", "Прорицание");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 3", "Стойкость");
        var slots = VampireAdvantagesResolver.EffectiveDisciplineSlots(d);
        Assert.Equal(3, slots.Count);
        Assert.DoesNotContain("Дисциплина 1", slots);
        Assert.DoesNotContain("Дисциплина 2", slots);
        Assert.DoesNotContain("Дисциплина 3", slots);
        Assert.Contains("Анимализм", slots);
        Assert.Contains("Прорицание", slots);
        Assert.Contains("Стойкость", slots);
    }

    [Fact]
    public void Discipline_NonCaitiff_EffectiveSlots_NoHiddenSlotsApplied()
    {
        // Для не-Каитифа CaitiffHiddenCatalogSlots игнорируется — catalog возвращается как есть.
        var d = NewDraft("Вентру");
        d.CaitiffHiddenCatalogSlots.Add("Доминирование");
        var slots = VampireAdvantagesResolver.EffectiveDisciplineSlots(d);
        Assert.Contains("Доминирование", slots);
    }

    [Fact]
    public void Discipline_Caitiff_RenameToExistingName_Rejected()
    {
        var d = NewDraft("Каитиф");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 2", "Прорицание");
        var r = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 3", "Анимализм");
        Assert.False(r.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BackgroundAlreadyExists, r.Failure);
    }

    [Fact]
    public void Discipline_Caitiff_RenameUnknownSlot_Rejected()
    {
        // Имя не в списке клановых слотов и не в draft.Disciplines.
        var d = NewDraft("Каитиф");
        var r = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "ЧужаяДисциплина", "Чтото");
        Assert.False(r.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.UnknownField, r.Failure);
    }

    [Fact]
    public void Discipline_Rename_RejectsForNonCaitiff()
    {
        var d = NewDraft("Вентру");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        var rej = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Доминирование", "X");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.CannotRename, rej.Failure);
    }

    // ── Факты биографии: add/remove/increment/decrement ──────────────────

    [Fact]
    public void Background_StartEmpty()
    {
        var d = NewDraft();
        Assert.Empty(d.Backgrounds);
        Assert.Equal(0, VampireAdvantagesResolver.TotalBackgroundSpent(d));
        Assert.Equal(5, VampireAdvantagesResolver.RemainingBackgroundPool(d));
        Assert.False(VampireAdvantagesResolver.IsBackgroundsComplete(d));
    }

    [Fact]
    public void Background_Add_BeginsAtRank1()
    {
        var d = NewDraft();
        var ok = VampireAdvantagesResolver.AddBackground(d, "Стая");
        Assert.True(ok.IsSuccess);
        Assert.Equal(1, VampireAdvantagesResolver.GetBackgroundRank(d, "Стая"));
        Assert.Equal(1, VampireAdvantagesResolver.TotalBackgroundSpent(d));
        Assert.Equal(4, VampireAdvantagesResolver.RemainingBackgroundPool(d));
    }

    [Fact]
    public void Background_AddTwiceSameName_Rejected()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "Стадо");
        var dup = VampireAdvantagesResolver.AddBackground(d, "Стадо");
        Assert.False(dup.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BackgroundAlreadyExists, dup.Failure);
    }

    [Fact]
    public void Background_Remove_FreesPool()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "Стадо");
        VampireAdvantagesResolver.AddBackground(d, "Богатство");
        Assert.True(VampireAdvantagesResolver.RemoveBackground(d, "Стадо").IsSuccess);
        Assert.Equal(1, VampireAdvantagesResolver.TotalBackgroundSpent(d));
    }

    [Fact]
    public void Background_Remove_UnknownRejected()
    {
        var d = NewDraft();
        var rej = VampireAdvantagesResolver.RemoveBackground(d, "Несуществующее");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BackgroundNotFound, rej.Failure);
    }

    [Fact]
    public void Background_Increment_PoolCap5_BumpsToRank5()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "Союзники");
        VampireAdvantagesResolver.IncrementBackground(d, "Союзники"); // 2
        VampireAdvantagesResolver.IncrementBackground(d, "Союзники"); // 3
        VampireAdvantagesResolver.IncrementBackground(d, "Союзники"); // 4
        Assert.True(VampireAdvantagesResolver.IncrementBackground(d, "Союзники").IsSuccess); // 5
        Assert.Equal(5, VampireAdvantagesResolver.GetBackgroundRank(d, "Союзники"));
        Assert.Equal(5, VampireAdvantagesResolver.TotalBackgroundSpent(d));
        Assert.True(VampireAdvantagesResolver.IsBackgroundsComplete(d));
    }

    [Fact]
    public void Background_Increment_AboveCap5Rejected()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "X");
        // форсируем прямой записью — Add начинает с ранга 1.
        d.Backgrounds["X"] = 5;
        var rej = VampireAdvantagesResolver.IncrementBackground(d, "X");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.AboveCap, rej.Failure);
    }

    [Fact]
    public void Background_Increment_PoolExhausted()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "A"); // 1
        VampireAdvantagesResolver.AddBackground(d, "B"); // 2
        // Ранги по 1.
        d.Backgrounds["A"] = 3; // A=3
        d.Backgrounds["B"] = 2; // B=2 → итого 5
        var rej = VampireAdvantagesResolver.IncrementBackground(d, "A");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, rej.Failure);
    }

    [Fact]
    public void Background_Decrement_BelowRank1Rejected()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "X");
        var rej = VampireAdvantagesResolver.DecrementBackground(d, "X");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BelowMin, rej.Failure);
    }

    [Fact]
    public void Background_Rename_UpdatesDictKey()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "Стадо");
        Assert.True(VampireAdvantagesResolver.RenameBackground(d, "Стадо", "Богатство").IsSuccess);
        Assert.Equal(1, VampireAdvantagesResolver.GetBackgroundRank(d, "Богатство"));
        Assert.False(d.Backgrounds.ContainsKey("Стадо"));
    }

    [Fact]
    public void Background_Rename_ToExistingRejected()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "A");
        VampireAdvantagesResolver.AddBackground(d, "B");
        var rej = VampireAdvantagesResolver.RenameBackground(d, "A", "B");
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BackgroundAlreadyExists, rej.Failure);
    }

    // ── Добродетели: base 1/1/1, pool 7, cap 5 ──────────────────────────

    [Fact]
    public void Virtue_GetSeedsBase111()
    {
        var d = NewDraft();
        // Без явного вызова SeedVirtues — GetVirtueValue всё равно вернёт 1.
        Assert.Equal(1, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueConscience));
        Assert.Equal(1, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueSelfControl));
        Assert.Equal(1, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueCourage));
    }

    [Fact]
    public void Virtue_SeedVirtues_Populates111()
    {
        var d = NewDraft();
        d.Virtues.Clear();
        VampireAdvantagesResolver.SeedVirtues(d);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueConscience]);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueSelfControl]);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueCourage]);
    }

    [Fact]
    public void Virtue_StartSpentZero()
    {
        var d = NewDraft();
        Assert.Equal(0, VampireAdvantagesResolver.TotalVirtueSpent(d));
        Assert.Equal(7, VampireAdvantagesResolver.RemainingVirtuePool(d));
    }

    [Fact]
    public void Virtue_Increment_AddsOnTopOfBase()
    {
        var d = NewDraft();
        Assert.True(VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess);
        Assert.True(VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess);
        Assert.Equal(3, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueCourage));
        Assert.Equal(2, VampireAdvantagesResolver.TotalVirtueSpent(d));
    }

    [Fact]
    public void Virtue_Cap5_BumpsBaseToFive()
    {
        var d = NewDraft();
        // старт 1, можно +4 → 5.
        Assert.True(VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess); // 2
        Assert.True(VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess); // 3
        Assert.True(VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess); // 4
        var fifth = VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);
        Assert.True(fifth.IsSuccess);
        Assert.Equal(5, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueCourage));

        var rej = VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.AboveCap, rej.Failure);
    }

    [Fact]
    public void Virtue_PoolOf7_AllocatedAcrossAll()
    {
        var d = NewDraft();
        // Совесть+1, Самок+2, Смелость+4 → итого 7 сверху, все на кэпе или близко.
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueConscience);   // 2 (+1)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueSelfControl);  // 2 (+1)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueSelfControl);  // 3 (+2 всего)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);      // 2 (+1)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);      // 3 (+2)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);      // 4 (+3)
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);      // 5 (+4)
        Assert.Equal(7, VampireAdvantagesResolver.TotalVirtueSpent(d));
        Assert.Equal(0, VampireAdvantagesResolver.RemainingVirtuePool(d));
        Assert.True(VampireAdvantagesResolver.IsVirtuesComplete(d));

        // попытка добавить ещё — отказ.
        var rej = VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueConscience);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, rej.Failure);
    }

    [Fact]
    public void Virtue_PoolExhaustedWhenPoolUsedUp()
    {
        var d = NewDraft();
        // Совесть → 5 (4 сверху, потрачено 4).
        for (int i = 0; i < 4; i++)
            VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueConscience);
        // Самоконтроль → 3 (2 сверху, итого потрачено 6).
        for (int i = 0; i < 2; i++)
            VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueSelfControl);
        // Смелость → 2 (1 сверху, итого потрачено 7) — пул исчерпан.
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);
        Assert.Equal(7, VampireAdvantagesResolver.TotalVirtueSpent(d));
        Assert.True(VampireAdvantagesResolver.IsVirtuesComplete(d));

        // Любая следующая попытка — PoolExhausted.
        var rej = VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);
        Assert.Equal(VampireAdvantagesResolver.Failure.PoolExhausted, rej.Failure);
    }

    [Fact]
    public void Virtue_Decrement_NotBelow1()
    {
        var d = NewDraft();
        var rej = VampireAdvantagesResolver.DecrementVirtue(d, VampireParameterCatalog.VirtueConscience);
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.BelowMin, rej.Failure);
    }

    [Fact]
    public void Virtue_Decrement_WorksAboveBase()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage); // 2
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage); // 3
        Assert.True(VampireAdvantagesResolver.DecrementVirtue(d, VampireParameterCatalog.VirtueCourage).IsSuccess);
        Assert.Equal(2, VampireAdvantagesResolver.GetVirtueValue(d, VampireParameterCatalog.VirtueCourage));
    }

    [Fact]
    public void Virtue_Increment_UnknownRejected()
    {
        var d = NewDraft();
        var rej = VampireAdvantagesResolver.IncrementVirtue(d, "Решимость"); // Шабашитская замена, у нас не применяется
        Assert.False(rej.IsSuccess);
        Assert.Equal(VampireAdvantagesResolver.Failure.UnknownField, rej.Failure);
    }

    // ── Сброс ────────────────────────────────────────────────────────────

    [Fact]
    public void ResetProgress_PreservesClanAndClearsStep4()
    {
        var d = NewDraft("Вентру");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.AddBackground(d, "Стая");
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);

        VampireAdvantagesResolver.ResetProgress(d);

        Assert.Equal("Вентру", d.Clan);
        Assert.Equal(13, d.Generation);
        Assert.Empty(d.Disciplines);
        Assert.Empty(d.Backgrounds);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueConscience]);
    }

    [Fact]
    public void ResetAll_DoesSame()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.IncrementDiscipline(d, "Скорость");
        VampireAdvantagesResolver.ResetAll(d);
        Assert.Empty(d.Disciplines);
    }

    [Fact]
    public void ResetDisciplines_OnlyZeroesDisciplineValues()
    {
        var d = NewDraft("Вентру");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.AddBackground(d, "Стая");
        // После AddBackground ранг уже = 1, дополнительных инкрементов не делаем.
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);

        VampireAdvantagesResolver.ResetDisciplines(d);

        // Все дисциплины = 0 (ключи могут сохраниться для не-Каитиф)
        Assert.All(d.Disciplines.Values, v => Assert.Equal(0, v));
        // Факты и добродетели не тронуты
        Assert.Equal(1, d.Backgrounds["Стая"]);
        Assert.Equal(2, d.Virtues[VampireParameterCatalog.VirtueCourage]);
    }

    [Fact]
    public void ResetBackgrounds_OnlyClearsBackgrounds()
    {
        var d = NewDraft("Вентру");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.AddBackground(d, "Стая");
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);

        VampireAdvantagesResolver.ResetBackgrounds(d);

        Assert.Empty(d.Backgrounds);
        // Дисциплины и добродетели не тронуты
        Assert.Equal(1, d.Disciplines["Доминирование"]);
        Assert.Equal(2, d.Virtues[VampireParameterCatalog.VirtueCourage]);
    }

    [Fact]
    public void ResetVirtues_OnlyResetsVirtuesToBase()
    {
        var d = NewDraft("Вентру");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Доминирование");
        VampireAdvantagesResolver.AddBackground(d, "Стая");
        // Два инкремента добродетели = 3 (1 база + 2).
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);
        VampireAdvantagesResolver.IncrementVirtue(d, VampireParameterCatalog.VirtueCourage);

        VampireAdvantagesResolver.ResetVirtues(d);

        // Все добродетели = 1
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueConscience]);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueSelfControl]);
        Assert.Equal(1, d.Virtues[VampireParameterCatalog.VirtueCourage]);
        // Дисциплины и факты не тронуты
        Assert.Equal(1, d.Disciplines["Доминирование"]);
        Assert.Equal(1, d.Backgrounds["Стая"]);
    }

    [Fact]
    public void ResetDisciplines_PreservesCaitiffRenamedSlots()
    {
        var d = NewDraft("Каитиф");
        // Каитифу разрешено переименовывать слоты.
        VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 1", "Анимализм");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Анимализм");
        VampireAdvantagesResolver.IncrementDiscipline(d, "Анимализм");

        VampireAdvantagesResolver.ResetDisciplines(d);

        // Ключ переименованного слота сохранён, значение = 0.
        Assert.True(d.Disciplines.ContainsKey("Анимализм"));
        Assert.Equal(0, d.Disciplines["Анимализм"]);
        // Слоты с дефолтным именем тоже обнулены.
        Assert.All(d.Disciplines.Values, v => Assert.Equal(0, v));
    }

    // ── Статус-сообщения ────────────────────────────────────────────────

    [Fact]
    public void Status_Disciplines_ShowsPool()
    {
        var d = NewDraft("Вентру");
        var msg = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(d);
        Assert.Contains("Шаг 4.1", msg);
        Assert.Contains("Вентру", msg);
        Assert.Contains("Доминирование", msg);
        Assert.Contains("**0** / **3**", msg);
    }

    [Fact]
    public void Status_Backgrounds_ReflectsListAndPool()
    {
        var d = NewDraft();
        VampireAdvantagesResolver.AddBackground(d, "Стая");
        var msg = VampireAdvantagesResolver.BuildBackgroundsStatusMessage(d);
        Assert.Contains("Стая", msg);
        Assert.Contains("**1** / **5**", msg);
    }

    [Fact]
    public void Status_Virtues_ShowsHumanityAndWillpower()
    {
        var d = NewDraft();
        var msg = VampireAdvantagesResolver.BuildVirtuesStatusMessage(d);
        Assert.Contains("Человечность", msg);
        Assert.Contains("Воля", msg);
        Assert.Contains("**0** / **7**", msg);
        Assert.Contains("Совесть", msg);
        Assert.Contains("Самоконтроль", msg);
        Assert.Contains("Смелость", msg);
    }

    [Fact]
    public void Status_Caitiff_ShowsRenamingHint()
    {
        var d = NewDraft("Каитиф");
        var msg = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(d);
        Assert.Contains("Каитиф", msg);
        Assert.Contains("свободный ввод", msg);
    }

    [Fact]
    public void Status_EmptyClan_HintsAtStep1()
    {
        var d = NewDraft("");
        d.Clan = "";
        var msg = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(d);
        Assert.Contains("Шаге 1", msg);
    }

        [Fact]
        public void Status_Caitiff_RenamedDiscipline_ReflectsFreebieBonus()
        {
            // Регрессия: при переименовании «Дисциплина 3» → «Затмение» через
            // RenameCaitiffDiscipline в Disciplines["Затмение"] = 1. Затем в
            // Шаге 5 игрок добавил freebie-очко — FreebieDisciplines["Затмение"] = 1.
            // Дот-строка в статусе Шага 4.1 должна показывать объединённое
            // значение (●●), как и SelectMenu. Раньше читалось напрямую из
            // Disciplines, и точка от freebie не отображалась.
            var d = NewDraft("Каитиф");
            var ren = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 3", "Затмение");
            Assert.True(ren.IsSuccess, ren.Message);

            // Симулируем freebie-добавку (Шаг 5).
            if (d.FreebieDisciplines == null) d.FreebieDisciplines = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
            d.FreebieDisciplines["Затмение"] = 1;

            var msg = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(d);
            var dotRow = msg.Split('\n')
                .FirstOrDefault(l => l.Contains("Затмение"));
            Assert.NotNull(dotRow);
            // 2 закрашенных точки из 5 (● = U+25CF, ○ = U+25CB).
            Assert.Contains("●●○○○", dotRow!);
        }

        [Fact]
        public void Status_Caitiff_RenamedTwice_StillShowsDots()
        {
            // Регрессия: реальный сценарий — игрок сначала переименовал
            // «Дисциплина 3» → «Затмени» (опечатка), увидел точку, потом
            // решил исправить → ещё раз переименовал в «Затмение».
            // CaitiffDisciplineRenames[oldName] обновлялся с ключом
            // «Затмени», поэтому в статусе Шага 4.1 слот «Затмение»
            // не находился и показывался как пустая заглушка «○○○○○»
            // вместо «●○○○○». Фикс: при повторном переименовании
            // резолвим каталожный слот через обратную ссылку в renames
            // и обновляем маппинг под новое имя.
            var d = NewDraft("Каитиф");
            var r1 = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Дисциплина 3", "Затмени");
            Assert.True(r1.IsSuccess, r1.Message);
            var r2 = VampireAdvantagesResolver.RenameCaitiffDiscipline(d, "Затмени", "Затмение");
            Assert.True(r2.IsSuccess, r2.Message);

            // В SelectMenu «Затмени» больше нет — только «Затмение».
            var selectable = VampireAdvantagesResolver.SelectableDisciplineSlots(d);
            Assert.DoesNotContain("Затмени", selectable);
            Assert.Contains("Затмение", selectable);

            // В статус-сообщении Шага 4.1 строка «Затмение» должна иметь
            // одну закрашенную точку (●○○○○), а не пустую заглушку.
            var msg = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(d);
            var dotRow = msg.Split('\n')
                .FirstOrDefault(l => l.Contains("Затмение"));
            Assert.NotNull(dotRow);
            Assert.Contains("●○○○○", dotRow!);

            // CaitiffDisciplineRenames должна указывать напрямую
            // от каталожного слота к финальному имени.
            Assert.Equal("Затмение", d.CaitiffDisciplineRenames["Дисциплина 3"]);
        }

    // ── Каталог: стандартные фоны VtM V20 (14 шт.) ────────────────────

    [Fact]
    public void Catalog_Backgrounds_HasAllFourteenStandardV20Backgrounds()
    {
        // VtM V20 стр. 116-124: 14 стандартных фонов (12 общих + 2 шабашитских).
        var bgs = VampireParameterCatalog.Backgrounds;
        Assert.Equal(14, bgs.Count);
    }

    [Fact]
    public void Catalog_Backgrounds_ContainsExpectedNames()
    {
        var bgs = VampireParameterCatalog.Backgrounds;
        // Канонические имена V20 (см. rules-source/v20_pages110-138.txt, «Факты биографии»).
        Assert.Contains("Альтер эго", bgs);
        Assert.Contains("Богатство", bgs);
        Assert.Contains("Влияние", bgs);
        Assert.Contains("Домен", bgs);
        Assert.Contains("Информаторы", bgs);
        Assert.Contains("Ментор", bgs);
        Assert.Contains("Обряды", bgs);
        Assert.Contains("Подручные", bgs);
        Assert.Contains("Поколение", bgs);
        Assert.Contains("Слава", bgs);
        Assert.Contains("Союзники", bgs);
        Assert.Contains("Стадо", bgs);
        Assert.Contains("Статус", bgs);
        Assert.Contains("Членство в Чёрной Руке", bgs);
    }

    [Fact]
    public void Catalog_Backgrounds_AreUnique()
    {
        var bgs = VampireParameterCatalog.Backgrounds;
        var set = new System.Collections.Generic.HashSet<string>(bgs);
        Assert.Equal(bgs.Count, set.Count);
    }

    [Fact]
    public void Catalog_IsValidBackground_AcceptsCanonicalNames()
    {
        Assert.True(VampireParameterCatalog.IsValidBackground("Информаторы"));
        Assert.True(VampireParameterCatalog.IsValidBackground("информаторы"));   // регистронезависимо
        Assert.True(VampireParameterCatalog.IsValidBackground("Членство в Чёрной Руке"));
    }

    [Fact]
    public void Catalog_IsValidBackground_RejectsUnknownAndEmpty()
    {
        Assert.False(VampireParameterCatalog.IsValidBackground(null));
        Assert.False(VampireParameterCatalog.IsValidBackground(""));
        Assert.False(VampireParameterCatalog.IsValidBackground("   "));
        Assert.False(VampireParameterCatalog.IsValidBackground("Несуществующий"));
    }

    [Fact]
    public void Catalog_AdvantagesAlias_MirrorsParameterCatalog()
    {
        Assert.Equal(
            VampireParameterCatalog.Backgrounds,
            VampireAdvantagesCatalog.StandardBackgrounds);
        Assert.True(VampireAdvantagesCatalog.IsStandardBackground("Информаторы"));
        Assert.False(VampireAdvantagesCatalog.IsStandardBackground(""));
    }
}
