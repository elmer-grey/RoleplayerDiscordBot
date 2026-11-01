using System;
using System.Collections.Generic;
using System.Linq;
using RPBot.SlashModules;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты для <see cref="RollContext.BuildPool"/> — чистая логика сборки пула
/// по правилам VtM V20, без Discord-обвязки.
/// </summary>
public class VampireRollSlashModuleTests
{
    // ─── Базовый пул: характеристика + навык ────────────────────────────────

    [Fact]
    public void BuildPool_CharacteristicAndAbility_SumsBoth()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2, ["Драка"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", null, 0, 6);

        Assert.Equal(5, r.PoolSize);                       // 2 + 3
        Assert.Equal(1, r.Hunger);
        Assert.Equal(6, r.Difficulty);                     // с навыком +1 НЕ добавляется
        Assert.Equal("Сила", r.CharacteristicName);
        Assert.Equal(2, r.CharacteristicValue);
        Assert.Equal("Драка", r.AbilityName);
        Assert.Equal(3, r.AbilityValue);
        Assert.False(r.AbilityMissingPenalty);
        Assert.Null(r.Specialization);
    }

    [Fact]
    public void BuildPool_NoAbility_UsesCharacteristicOnly_AndIncreasesDifficultyByOne()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 4 },
            hunger: 2);

        var r = RollContext.BuildPool(c, "Ловкость", null, null, 0, 6);

        Assert.Equal(4, r.PoolSize);                       // только характеристика
        Assert.Equal(7, r.Difficulty);                     // +1 за отсутствие навыка
        Assert.Null(r.AbilityName);
        Assert.True(r.AbilityMissingPenalty);
    }

    [Fact]
    public void BuildPool_NoAbility_DifficultyCappedAt10()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3 },
            hunger: 0);

        var r = RollContext.BuildPool(c, "Ловкость", null, null, 0, 10);

        Assert.Equal(10, r.Difficulty);                    // 10 + 1, но clamp на 10
    }

    // ─── Дисциплины: книжно прописанные пассивные кубики ───────────────────

    [Fact]
    public void BuildPool_Discipline_AddsLevelToPool()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Стремительность"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Драка", "Стремительность", 0, 6);

        Assert.Equal(7, r.PoolSize);                       // 2 + 2 + 3
        Assert.Equal(3, r.DisciplineValue);
        Assert.Equal("Стремительность", r.DisciplineName);
        Assert.Null(r.DisciplineNote);                     // пара подходит — пояснение не нужно
    }

    [Fact]
    public void BuildPool_Discipline_LevelSuffix_LimitsPoolDice()
    {
        // value автокомплита «Стремительность (ур. 2)» при изученном 3-м:
        // в пул идут только 2 кубика дисциплины (K ≤ изученного).
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Стремительность"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Драка", "Стремительность (ур. 2)", 0, 6);

        Assert.Equal(6, r.PoolSize);                       // 2 + 2 + 2 (K, а не 3)
        Assert.Equal("Стремительность", r.DisciplineName); // суффикс снят
        Assert.Equal(2, r.DisciplineValue);
        Assert.Null(r.DisciplineNote);
    }

    [Fact]
    public void BuildPool_Discipline_LevelSuffix_AboveSheetLevel_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Стремительность"] = 2 },
            hunger: 1);

        var ex = Assert.Throws<ArgumentException>(() =>
            RollContext.BuildPool(c, "Ловкость", "Драка", "Стремительность (ур. 3)", 0, 6));
        Assert.Contains("изучена до уровня 2", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPool_Discipline_PureNames_Unaffected()
    {
        // Ручной ввод без суффикса «(ур. …)» — прежнее поведение (полный уровень).
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Стремительность"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Драка", "Стремительность", 0, 6);

        Assert.Equal(7, r.PoolSize);                       // 2 + 2 + 3
        Assert.Equal(3, r.DisciplineValue);
    }

    [Fact]
    public void BuildPool_Discipline_Potence_AddsToStrengthPools()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Мощь"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", "Мощь", 0, 6);

        Assert.Equal(6, r.PoolSize);                       // 2 + 2 + 2
        Assert.Null(r.DisciplineNote);
    }

    [Fact]
    public void BuildPool_Discipline_WrongPair_DoesNotAddDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2, ["Драка"] = 2 },
            disciplines: new() { ["Стремительность"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", "Стремительность", 0, 6);

        Assert.Equal(4, r.PoolSize);                       // 2 + 2, без +3
        Assert.Equal(3, r.DisciplineValue);
        Assert.NotNull(r.DisciplineNote);
    }

    [Fact]
    public void BuildPool_Discipline_Fortitude_NeverAddsDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Выносливость"] = 3 },
            disciplines: new() { ["Стойкость"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Выносливость", null, "Стойкость", 0, 6);

        Assert.Equal(3, r.PoolSize);                       // без +2
        Assert.Contains("поглощени", r.DisciplineNote, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPool_Discipline_NamedDiscipline_DoesNotAddDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Восприятие"] = 3, ["Бдительность"] = 2 },
            disciplines: new() { ["Анимализм"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Восприятие", "Бдительность", "Анимализм", 0, 6);

        Assert.Equal(5, r.PoolSize);                       // без +3
        Assert.Contains("по своим правилам", r.DisciplineNote, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPool_Discipline_FreebieOnlyValue_IsUsed()
    {
        // Дисциплина куплена только на freebie (Шаг 5): значение должно
        // браться через VampireAdvantagesResolver.GetDisciplineValue.
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 2 },
            disciplines: new() { ["Стремительность"] = 0 },
            hunger: 1);
        c.FreebieDisciplines = new() { ["Стремительность"] = 2 };

        var r = RollContext.BuildPool(c, "Ловкость", null, "Стремительность", 0, 6);

        Assert.Equal(4, r.PoolSize);                       // 2 + 2 (freebie)
        Assert.Equal(2, r.DisciplineValue);
    }

    // ─── Бонусные / штрафные кубы ──────────────────────────────────────────

    [Theory]
    [InlineData( 2, 8)]   // Сила 3 + Драка 3 + 2
    [InlineData(-2, 4)]   // Сила 3 + Драка 3 - 2
    [InlineData( 0, 6)]
    public void BuildPool_BonusDice_Sums(int bonus, int expected)
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 3, ["Драка"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", null, bonus, 6);

        Assert.Equal(expected, r.PoolSize);
        Assert.Equal(bonus, r.BonusDice);
    }

    // ─── Специализация извлекается ─────────────────────────────────────────

    [Fact]
    public void BuildPool_Specialization_ExtractedFromCharacter()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Скрытность"] = 2 },
            specializations: new() { ["Скрытность"] = "тени" },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Скрытность", null, 0, 6);

        Assert.Equal("тени", r.Specialization);
    }

    [Fact]
    public void BuildPool_NoSpecialization_Null()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Скрытность"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Скрытность", null, 0, 6);

        Assert.Null(r.Specialization);
    }

    [Fact]
    public void BuildPool_AdHocSpecialization_OverridesCharacterSpec()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Скрытность"] = 2 },
            specializations: new() { ["Скрытность"] = "тени" },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Скрытность", null, 0, 6,
            adHocSpecialization: "снег");

        Assert.Equal("снег", r.Specialization);
    }

    [Fact]
    public void BuildPool_AdHocSpec_UsedEvenWhenNoCharacterSpec()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Скрытность"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Скрытность", null, 0, 6,
            adHocSpecialization: "ad-hoc");

        Assert.Equal("ad-hoc", r.Specialization);
    }

    // ─── Голод clamp 0..5 ──────────────────────────────────────────────────

    [Fact]
    public void BuildPool_Hunger_ClampedTo5()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 1 },
            hunger: 99);

        var r = RollContext.BuildPool(c, "Ловкость", null, null, 0, 6);

        Assert.Equal(5, r.Hunger);
    }

    [Fact]
    public void BuildPool_Hunger_NegativeClampedTo0()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 1 },
            hunger: -3);

        var r = RollContext.BuildPool(c, "Ловкость", null, null, 0, 6);

        Assert.Equal(0, r.Hunger);
    }

    // ─── Ошибки валидации ──────────────────────────────────────────────────

    [Fact]
    public void BuildPool_NullCharacter_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => RollContext.BuildPool(null!, "Сила", null, null, 0, 6));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildPool_EmptyCharacteristic_Throws(string? input)
    {
        var c = MakeCharacter(attributes: new() { ["Сила"] = 1 });
        Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, input!, null, null, 0, 6));
    }

    [Fact]
    public void BuildPool_UnknownCharacteristic_Throws()
    {
        var c = MakeCharacter(attributes: new() { ["Сила"] = 3 });
        var ex = Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "НетТакого", null, null, 0, 6));
        Assert.Contains("НетТакого", ex.Message);
    }

    [Fact]
    public void BuildPool_UnknownAbility_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2, ["ЧтоТо"] = 3 });
        var ex = Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Сила", "НетТакого", null, 0, 6));
        Assert.Contains("НетТакого", ex.Message);
    }

    [Fact]
    public void BuildPool_AbilityIsActuallyCharacteristic_Throws()
    {
        // Попытка передать характеристику как «навык» — это логическая ошибка.
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2, ["Ловкость"] = 3 });
        var ex = Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Сила", "Ловкость", null, 0, 6));
        Assert.Contains("Ловкость", ex.Message);
    }

    [Fact]
    public void BuildPool_UnknownDiscipline_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 2 },
            disciplines: new() { ["Стремительность"] = 2 });
        var ex = Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Сила", null, "НетТакой", 0, 6));
        Assert.Contains("НетТакой", ex.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(11)]
    public void BuildPool_InvalidDifficulty_Throws(int diff)
    {
        var c = MakeCharacter(attributes: new() { ["Сила"] = 2 });
        Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Сила", null, null, 0, diff));
    }

    [Fact]
    public void BuildPool_PoolLessThanOne_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 1, ["Драка"] = 1 });
        // 1 + 1 + бонус -5 = -3 → ошибка
        var ex = Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Сила", "Драка", null, -5, 6));
        Assert.Contains("пул", ex.Message.ToLower());
    }

    // ─── Авто-модификаторы достоинств/недостатков ──────────────────────────

    [Fact]
    public void BuildPool_NaturalLeader_Leadership_GainsTwoDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Обаяние"] = 3, ["Лидерство"] = 2 },
            merits: new() { ["Прирождённый лидер"] = 5 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Обаяние", "Лидерство", null, 0, 6);

        Assert.Equal(7, r.PoolSize);                       // 3 + 2 + 2
        Assert.Contains(r.Modifiers, m => m.Source == "Прирождённый лидер" && m.PoolDelta == 2);
    }

    [Fact]
    public void BuildPool_NaturalLeader_OtherAbility_NoDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Обаяние"] = 3, ["Красноречие"] = 2 },
            merits: new() { ["Прирождённый лидер"] = 5 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Обаяние", "Красноречие", null, 0, 6);

        Assert.Equal(5, r.PoolSize);
        Assert.Empty(r.Modifiers);
    }

    [Fact]
    public void BuildPool_ComputerExpert_Informatics_DifficultyDown()
    {
        var c = MakeCharacter(
            attributes: new() { ["Интеллект"] = 3, ["Информатика"] = 2 },
            merits: new() { ["Компьютерщик"] = 1 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Интеллект", "Информатика", null, 0, 6);

        Assert.Equal(5, r.PoolSize);
        Assert.Equal(4, r.Difficulty);                     // 6 − 2
        Assert.Contains(r.Modifiers, m => m.Source == "Компьютерщик" && m.DifficultyDelta == -2);
    }

    [Fact]
    public void BuildPool_IntimidatingLook_Intimidation_DifficultyDown()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 3, ["Запугивание"] = 2 },
            merits: new() { ["Мордоворот"] = 1 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Запугивание", null, 0, 6);

        Assert.Equal(5, r.Difficulty);                     // 6 − 1
    }

    [Fact]
    public void BuildPool_Ugliness_SocialRolls_DifficultyUp()
    {
        var c = MakeCharacter(
            attributes: new() { ["Привлекательность"] = 3, ["Этикет"] = 2 },
            flaws: new() { ["Уродство"] = 4 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Привлекательность", "Этикет", null, 0, 6);

        Assert.Equal(8, r.Difficulty);                     // 6 + 2
        Assert.Contains(r.Modifiers, m => m.Source == "Уродство" && m.DifficultyDelta == +2);
    }

    [Fact]
    public void BuildPool_Ugliness_PhysicalRolls_NoPenalty()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 3, ["Драка"] = 2 },
            flaws: new() { ["Уродство"] = 4 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", null, 0, 6);

        Assert.Equal(6, r.Difficulty);
        Assert.Empty(r.Modifiers);
    }

    [Theory]
    [InlineData("Одноглазый", 1)]
    [InlineData("Светящиеся глаза", 1)]
    public void BuildPool_EyeFlaws_Shooting_DifficultyUp(string flaw, int delta)
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Стрельба"] = 2 },
            flaws: new() { [flaw] = 1 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Стрельба", null, 0, 6);

        Assert.Equal(5, r.PoolSize);
        Assert.Equal(6 + delta, r.Difficulty);
    }

    [Fact]
    public void BuildPool_ConditionalHints_ListedForScene()
    {
        var c = MakeCharacter(
            attributes: new() { ["Привлекательность"] = 3, ["Этикет"] = 2 },
            flaws: new() { ["Могильный запах"] = 1, ["Посмешище"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Привлекательность", "Этикет", null, 0, 6);

        Assert.Contains(r.ConditionalHints, h => h.StartsWith("«Могильный запах»", StringComparison.Ordinal));
        Assert.Contains(r.ConditionalHints, h => h.StartsWith("«Посмешище»", StringComparison.Ordinal));
        Assert.DoesNotContain(r.ConditionalHints, h => h.StartsWith("«Одноглазый»", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPool_PerceptionHints_ReferenceOnlyOwnedFlaws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Восприятие"] = 3, ["Бдительность"] = 2 },
            flaws: new() { ["Тугоухость"] = 1 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Восприятие", "Бдительность", null, 0, 6);

        Assert.Contains(r.ConditionalHints, h => h.StartsWith("«Тугоухость»", StringComparison.Ordinal));
        Assert.DoesNotContain(r.ConditionalHints, h => h.StartsWith("«Плохое зрение»", StringComparison.Ordinal));
    }

    // ─── Боевой модификатор и броня ────────────────────────────────────────

    [Fact]
    public void BuildPool_CombatModifier_BackAttack_AddsTwoDice()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Стрельба"] = 2 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Стрельба", null, 0, 6,
            combatModifierKey: "атака_с_тыла");

        Assert.Equal(7, r.PoolSize);                       // 3 + 2 + 2
        Assert.Contains(r.Modifiers, m => m.Source == "Атака с тыла" && m.PoolDelta == 2);
    }

    [Fact]
    public void BuildPool_UnknownCombatModifier_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3 },
            hunger: 1);

        Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Ловкость", null, null, 0, 6,
                combatModifierKey: "прицеливание"));
    }

    [Fact]
    public void BuildPool_Armor_ComfortAppliesToDexterityPools()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3, ["Скрытность"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Ловкость", "Скрытность", null, 0, 6,
            armorKey: "класс_4");

        Assert.Equal(4, r.PoolSize);                       // 3 + 3 − 2
        Assert.Contains(r.Modifiers, m => m.Source.Contains("Класс IV", StringComparison.Ordinal) && m.PoolDelta == -2);
    }

    [Fact]
    public void BuildPool_Armor_ComfortIgnoredForNonDexterity()
    {
        var c = MakeCharacter(
            attributes: new() { ["Сила"] = 5, ["Драка"] = 3 },
            hunger: 1);

        var r = RollContext.BuildPool(c, "Сила", "Драка", null, 0, 6,
            armorKey: "класс_4");

        Assert.Equal(8, r.PoolSize);                       // без штрафа
        Assert.Contains(r.Modifiers, m => m.PoolDelta == 0); // note-only модификатор
    }

    [Fact]
    public void BuildPool_UnknownArmor_Throws()
    {
        var c = MakeCharacter(
            attributes: new() { ["Ловкость"] = 3 },
            hunger: 1);

        Assert.Throws<ArgumentException>(
            () => RollContext.BuildPool(c, "Ловкость", null, null, 0, 6,
                armorKey: "нет_такого"));
    }

    // ─── Клампы ────────────────────────────────────────────────────────────

    [Fact]
    public void BuildPool_ModifierDifficulty_ClampedToValidRange()
    {
        var c = MakeCharacter(
            attributes: new() { ["Обаяние"] = 3, ["Лидерство"] = 2 },
            merits: new() { ["Прирождённый лидер"] = 5 },
            hunger: 1);

        // 2 - 2 = 0 → кламп до 2
        var low = RollContext.BuildPool(c, "Обаяние", "Лидерство", null, 0, 2);
        Assert.Equal(2, low.Difficulty);

        // 6 + 2 (Компьютерщик не при Лидерстве) — проверим верх: 10 без навыка + штрафов нет.
        var c2 = MakeCharacter(
            attributes: new() { ["Привлекательность"] = 3 },
            flaws: new() { ["Уродство"] = 4 },
            hunger: 1);
        var high = RollContext.BuildPool(c2, "Привлекательность", null, null, 0, 10);
        Assert.Equal(10, high.Difficulty);                 // кламп сверху
    }

    // ─── Хелпер ────────────────────────────────────────────────────────────

    private static VampireCharacter MakeCharacter(
        Dictionary<string, int>? attributes = null,
        Dictionary<string, int>? disciplines = null,
        Dictionary<string, string>? specializations = null,
        int hunger = 0,
        Dictionary<string, int>? merits = null,
        Dictionary<string, int>? flaws = null)
    {
        // Разделяем входной словарь на характеристики (Шаг 2) и навыки (Шаг 3),
        // раскладывая по реальным структурам персонажа: AttributesStruct и AbilitiesStruct.
        // Словарь Attributes хранит ТОЛЬКО freebie-бонусы (Шаг 5), и в фабрике он
        // остаётся пустым, чтобы тесты моделировали «до freebie».
        var attrsStruct = new VampireAttributes();
        var abilitiesStruct = new VampireAbilities();
        if (attributes != null)
        {
            foreach (var kv in attributes)
            {
                if (VampireParameterCatalog.IsCharacteristic(kv.Key))
                    ApplyAttributeValue(attrsStruct, kv.Key, kv.Value);
                else if (VampireParameterCatalog.IsValid(kv.Key))
                    ApplyAbilityValue(abilitiesStruct, kv.Key, kv.Value);
            }
        }

        var c = new VampireCharacter
        {
            Hunger = hunger,
            AttributesStruct = attrsStruct,
            AbilitiesStruct = abilitiesStruct,
            Attributes = new(),
            Disciplines = disciplines ?? new(),
            Specializations = specializations ?? new(),
            Merits = merits ?? new(),
            Flaws = flaws ?? new(),
        };
        return c;
    }

    private static void ApplyAttributeValue(VampireAttributes s, string name, int value)
    {
        switch (name)
        {
            case "Сила": s.Strength = value; break;
            case "Ловкость": s.Dexterity = value; break;
            case "Выносливость": s.Stamina = value; break;
            case "Обаяние": s.Charisma = value; break;
            case "Манипулирование": s.Manipulation = value; break;
            case "Привлекательность": s.Appearance = value; break;
            case "Восприятие": s.Perception = value; break;
            case "Интеллект": s.Intelligence = value; break;
            case "Сообразительность": s.Wits = value; break;
        }
    }

    private static void ApplyAbilityValue(VampireAbilities s, string name, int value)
    {
        // Имена свойств VampireAbilities совпадают с русскими названиями из
        // каталога (Атлетика, Драка, ...). Сопоставление через switch ниже.
        switch (name)
        {
            case "Атлетика": s.Атлетика = value; break;
            case "Бдительность": s.Бдительность = value; break;
            case "Драка": s.Драка = value; break;
            case "Запугивание": s.Запугивание = value; break;
            case "Красноречие": s.Красноречие = value; break;
            case "Лидерство": s.Лидерство = value; break;
            case "Уличное чутьё": s.УличноеЧутьё = value; break;
            case "Хитрость": s.Хитрость = value; break;
            case "Шестое чувство": s.ШестоеЧувство = value; break;
            case "Эмпатия": s.Эмпатия = value; break;
            case "Вождение": s.Вождение = value; break;
            case "Воровство": s.Воровство = value; break;
            case "Выживание": s.Выживание = value; break;
            case "Исполнение": s.Исполнение = value; break;
            case "Обращение с животными": s.ОбращениеСЖивотными = value; break;
            case "Ремесло": s.Ремесло = value; break;
            case "Скрытность": s.Скрытность = value; break;
            case "Стрельба": s.Стрельба = value; break;
            case "Фехтование": s.Фехтование = value; break;
            case "Этикет": s.Этикет = value; break;
            case "Гуманитарные науки": s.ГуманитарныеНауки = value; break;
            case "Естественные науки": s.ЕстественныеНауки = value; break;
            case "Информатика": s.Информатика = value; break;
            case "Медицина": s.Медицина = value; break;
            case "Оккультизм": s.Оккультизм = value; break;
            case "Политика": s.Политика = value; break;
            case "Расследование": s.Расследование = value; break;
            case "Финансы": s.Финансы = value; break;
            case "Электроника": s.Электроника = value; break;
            case "Юриспруденция": s.Юриспруденция = value; break;
        }
    }
}
