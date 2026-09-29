using Xunit;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Тесты на автоматическую обрезку значений при смене приоритета
/// (Шаг 2 «Характеристики 7/5/3» и Шаг 3 «Способности 13/9/5»).
/// </summary>
/// <remarks>
/// <para>Баг 4: при уменьшении приоритета группы (например, было
/// Физические=7, стало Физические=3) уже поднятые значения
/// атрибутов/способностей оставались выше нового бюджета. В
/// дальнейшем это давало ошибки «требуется -N, осталось -M»
/// при попытке уменьшить. Фикс: при SetPriority лишние очки
/// списываются с самой накрученной позиции в группе.</para>
/// </remarks>
public class VampirePriorityTrimTests
{
    // ─── Характеристики (Шаг 2) ────────────────────────────────────

    [Fact]
    public void Attributes_SetPriority_Decrease_TrimsOverspentGroup()
    {
        // PhysicalPrimary: Физ 7, Соц 5, Мент 3 → Физ бюджет 7.
        var draft = new VampireCharacter
        {
            AttributesStruct = new VampireAttributes
            {
                Strength   = 5, // +4
                Dexterity  = 2, // +1
                Stamina    = 2, // +1
                Charisma   = 1,
                Manipulation = 1,
                Appearance = 1,
                Perception = 1,
                Intelligence = 1,
                Wits = 1,
            },
            AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString(),
        };
        // Физ потрачено 4+1+1 = 6 (бюджет 7, ок).

        // MentalSecondary: Мент 7, Соц 5, Физ 3 → Физ бюджет 3,
        // excess 3 → списать с самой высокой позиции (Сила=5 → 2).
        var dec = VampireAttributesResolver.SetPriority(draft, VampireAttributePriority.MentalSecondary);

        Assert.True(dec.IsSuccess);
        int physSpent =
            (draft.AttributesStruct.Strength - 1) +
            (draft.AttributesStruct.Dexterity - 1) +
            (draft.AttributesStruct.Stamina - 1);
        Assert.Equal(3, physSpent);
        // Сила=5 → срезалась на 3 → 2. Лов и Вын не тронуты.
        Assert.Equal(2, draft.AttributesStruct.Strength);
        Assert.Equal(2, draft.AttributesStruct.Dexterity);
        Assert.Equal(2, draft.AttributesStruct.Stamina);
    }

    [Fact]
    public void Attributes_SetPriority_Increase_NoTrimNeeded()
    {
        // Если приоритет только увеличивает бюджет, ничего не трогаем.
        var draft = new VampireCharacter
        {
            AttributesStruct = new VampireAttributes
            {
                Strength = 4, Dexterity = 2, Stamina = 2,
            },
            AttributesPriority = VampireAttributePriority.PhysicalSecondary.ToString(),
        };
        // PhysicalSecondary = Физ 7, Мент 5, Соц 3 → Физ уже 7.
        int beforeStrength = draft.AttributesStruct.Strength;

        var dec = VampireAttributesResolver.SetPriority(draft, VampireAttributePriority.PhysicalPrimary);

        Assert.True(dec.IsSuccess);
        // Бюджет Физ не уменьшился — значения на месте.
        Assert.Equal(beforeStrength, draft.AttributesStruct.Strength);
    }

    [Fact]
    public void Attributes_SetPriority_Decrease_PreservesWithinBudgetValues()
    {
        // MentalPrimary: Мент 7, Физ 5, Соц 3 → Физ бюджет 5.
        // В draft Физ: Сила=4, Лов=2, Вын=1 → spent=3+1+0=4 (в пределах бюджета 5).
        var draft = new VampireCharacter
        {
            AttributesStruct = new VampireAttributes
            {
                Strength = 4, Dexterity = 2, Stamina = 1,
                Charisma = 2, Manipulation = 2, Appearance = 1,
                Perception = 1, Intelligence = 1, Wits = 1,
            },
            AttributesPriority = VampireAttributePriority.MentalPrimary.ToString(),
        };

        // MentalSecondary: Мент 7, Соц 5, Физ 3 → Физ бюджет 3,
        // потрачено 4 → excess 1 → списать с самой высокой позиции (Сила=4 → 3).
        var dec = VampireAttributesResolver.SetPriority(draft, VampireAttributePriority.MentalSecondary);

        Assert.True(dec.IsSuccess);
        int physSpent =
            (draft.AttributesStruct.Strength - 1) +
            (draft.AttributesStruct.Dexterity - 1) +
            (draft.AttributesStruct.Stamina - 1);
        Assert.Equal(3, physSpent);
        // Сила была самой высокой (4) → именно с неё списалось.
        Assert.Equal(3, draft.AttributesStruct.Strength);
        Assert.Equal(2, draft.AttributesStruct.Dexterity);
        Assert.Equal(1, draft.AttributesStruct.Stamina);
    }

    [Fact]
    public void Attributes_SetPriority_RespectsAppearanceZeroForNosferatu()
    {
        // У Носферату база Внешности = 0. При обрезке не должны трогать
        // Appearance=0 (это валидное значение для них).
        var draft = new VampireCharacter
        {
            Clan = "Носферату",
            AttributesStruct = new VampireAttributes
            {
                // Физические: Сила=5, Лов=2, Вын=2 → spent=4+1+1=6
                Strength = 5, Dexterity = 2, Stamina = 2,
                // Соц: Charisma=3, Manipulation=2, Appearance=0 → spent=2+1+0=3
                Charisma = 3, Manipulation = 2, Appearance = 0,
                Perception = 1, Intelligence = 1, Wits = 1,
            },
            AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString(),
        };

        // MentalPrimary: Мент 7, Физ 5, Соц 3 → Физ бюджет 5,
        // excess 1 → Сила=5 → 4.
        var dec = VampireAttributesResolver.SetPriority(draft, VampireAttributePriority.MentalPrimary);
        Assert.True(dec.IsSuccess);

        // Сила срезалась с 5 до 4.
        Assert.Equal(4, draft.AttributesStruct.Strength);
        // Соц не трогали (потрачено 3 = бюджету).
        Assert.Equal(3, draft.AttributesStruct.Charisma);
        Assert.Equal(2, draft.AttributesStruct.Manipulation);
        // Внешность = 0 не пострадала (appearanceZero база 0).
        Assert.Equal(0, draft.AttributesStruct.Appearance);
    }

    // ─── Способности (Шаг 3) ───────────────────────────────────────

    [Fact]
    public void Abilities_SetPriority_Decrease_TrimsOverspentGroup()
    {
        var draft = new VampireCharacter
        {
            AbilitiesStruct = new VampireAbilities(),
            AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString(),
        };
        // Подняли несколько талантов до упора (Шаг 3 макс = 3).
        draft.AbilitiesStruct.Атлетика    = 3; // +3
        draft.AbilitiesStruct.Бдительность = 3; // +3
        draft.AbilitiesStruct.Драка       = 3; // +3
        draft.AbilitiesStruct.Запугивание = 2; // +2
        draft.AbilitiesStruct.Красноречие  = 2; // +2
        // Итого 13 (бюджет TalentsPrimary = 13).

        // SkillsPrimary: Нав=13, Тал=9, Знан=5 → Тал бюджет 9,
        // было потрачено 13 → excess 4 → с самой высокой позиции.
        var dec = VampireAbilitiesResolver.SetPriority(draft, VampireAbilityPriority.SkillsPrimary);

        Assert.True(dec.IsSuccess);
        int talentsSpent =
            draft.AbilitiesStruct.Атлетика +
            draft.AbilitiesStruct.Бдительность +
            draft.AbilitiesStruct.Драка +
            draft.AbilitiesStruct.Запугивание +
            draft.AbilitiesStruct.Красноречие;
        Assert.Equal(9, talentsSpent);
    }

    [Fact]
    public void Abilities_SetPriority_Increase_NoTrim()
    {
        var draft = new VampireCharacter
        {
            AbilitiesStruct = new VampireAbilities(),
            AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString(),
        };
        draft.AbilitiesStruct.Атлетика = 3;
        draft.AbilitiesStruct.Бдительность = 2;

        int before = draft.AbilitiesStruct.Атлетика;

        // SkillsPrimary = Навыки 13, Таланты 9, Знания 5 — Таланты бюджет 9,
        // потрачено 5 — лишних нет.
        var dec = VampireAbilitiesResolver.SetPriority(draft, VampireAbilityPriority.SkillsPrimary);

        Assert.True(dec.IsSuccess);
        Assert.Equal(before, draft.AbilitiesStruct.Атлетика);
    }
}
