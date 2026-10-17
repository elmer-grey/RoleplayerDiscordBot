using System;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты <see cref="VampireExperienceSpendResolver"/>: формулы цен по таблице
/// V20 стр. 141, валидации ввода и применимость через публичный API.
/// </summary>
public class VampireExperienceSpendResolverTests
{
    // ── Чистый расчёт цены ────────────────────────────────────────────

    // Вторичный путь: книга — current ×4 (V20 стр. 141); «новый» (current=0) = фикс 7.
    [Theory]
    [InlineData(ExperienceSpendKind.NewAbility,         0,  3)]
    [InlineData(ExperienceSpendKind.NewDiscipline,      0, 10)]
    [InlineData(ExperienceSpendKind.NewThaumaturgyPath, 0,  7)]
    [InlineData(ExperienceSpendKind.AttributeIncrease,  1,  4)]
    [InlineData(ExperienceSpendKind.AttributeIncrease,  3, 12)]
    [InlineData(ExperienceSpendKind.AbilityIncrease,    2,  4)]
    [InlineData(ExperienceSpendKind.VirtueIncrease,      3,  6)]
    [InlineData(ExperienceSpendKind.HumanityOrPath,     7, 14)]
    [InlineData(ExperienceSpendKind.WillpowerIncrease,   5,  5)]
    [InlineData(ExperienceSpendKind.SecondaryThaumaturgyPath, 0, 7)]
    [InlineData(ExperienceSpendKind.SecondaryThaumaturgyPath, 1, 4)]
    [InlineData(ExperienceSpendKind.SecondaryThaumaturgyPath, 2, 8)]
        public void CalculateCost_MatchesV20Table(ExperienceSpendKind kind,
            int currentValue, int expectedCost)
        {
            var actual = VampireExperienceSpendResolver.CalculateCost(
                kind, currentValue, DisciplineSpendOrigin.Clan);
            Assert.Equal(expectedCost, actual);
        }

        [Theory]
        [InlineData(DisciplineSpendOrigin.Clan,     1, 5)]
        [InlineData(DisciplineSpendOrigin.Outsider, 1, 7)]
        [InlineData(DisciplineSpendOrigin.Caitiff,  1, 6)]
        [InlineData(DisciplineSpendOrigin.Caitiff,  3, 18)]
        public void DisciplineIncrease_DependsOnOrigin(DisciplineSpendOrigin origin,
            int currentValue, int expected)
        {
            var actual = VampireExperienceSpendResolver.CalculateCost(
                ExperienceSpendKind.DisciplineIncrease, currentValue, origin);
            Assert.Equal(expected, actual);
        }

    // ── Парсеры ввода ──────────────────────────────────────────────────

    [Theory]
    [InlineData("new_ability",   ExperienceSpendKind.NewAbility)]
    [InlineData("new_disc",      ExperienceSpendKind.NewDiscipline)]
    [InlineData("new_thaum",     ExperienceSpendKind.NewThaumaturgyPath)]
    [InlineData("attr",          ExperienceSpendKind.AttributeIncrease)]
    [InlineData("attribute",     ExperienceSpendKind.AttributeIncrease)]
    [InlineData("ability",       ExperienceSpendKind.AbilityIncrease)]
    [InlineData("discipline",    ExperienceSpendKind.DisciplineIncrease)]
    [InlineData("disc",          ExperienceSpendKind.DisciplineIncrease)]
    [InlineData("virtue",        ExperienceSpendKind.VirtueIncrease)]
    [InlineData("virt",          ExperienceSpendKind.VirtueIncrease)]
    [InlineData("humanity",      ExperienceSpendKind.HumanityOrPath)]
    [InlineData("path",          ExperienceSpendKind.HumanityOrPath)]
    [InlineData("hum",           ExperienceSpendKind.HumanityOrPath)]
    [InlineData("wp",            ExperienceSpendKind.WillpowerIncrease)]
    [InlineData("willpower",     ExperienceSpendKind.WillpowerIncrease)]
    [InlineData("secondary_thaum", ExperienceSpendKind.SecondaryThaumaturgyPath)]
    [InlineData("Новая_способность", ExperienceSpendKind.NewAbility)]
    [InlineData("характеристика",    ExperienceSpendKind.AttributeIncrease)]
    [InlineData("способность",       ExperienceSpendKind.AbilityIncrease)]
    [InlineData("дисциплина",        ExperienceSpendKind.DisciplineIncrease)]
    [InlineData("добродетель",       ExperienceSpendKind.VirtueIncrease)]
    [InlineData("человечность",      ExperienceSpendKind.HumanityOrPath)]
    [InlineData("путь",              ExperienceSpendKind.HumanityOrPath)]
    [InlineData("воля",              ExperienceSpendKind.WillpowerIncrease)]
    public void TryParseKind_AcceptsAliases(string raw, ExperienceSpendKind expected)
    {
        Assert.True(VampireExperienceSpendResolver.TryParseKind(raw, out var kind));
        Assert.Equal(expected, kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("unknown")]
    [InlineData("do_stuff")]
    public void TryParseKind_RejectsInvalid(string? raw)
    {
        Assert.False(VampireExperienceSpendResolver.TryParseKind(raw, out _));
    }

    [Theory]
    [InlineData(null,         DisciplineSpendOrigin.Clan)]
    [InlineData("",           DisciplineSpendOrigin.Clan)]
    [InlineData("clan",       DisciplineSpendOrigin.Clan)]
    [InlineData("outsider",   DisciplineSpendOrigin.Outsider)]
    [InlineData("caitiff",    DisciplineSpendOrigin.Caitiff)]
    [InlineData("клан",       DisciplineSpendOrigin.Clan)]
    [InlineData("сторонняя",  DisciplineSpendOrigin.Outsider)]
    [InlineData("каитиф",     DisciplineSpendOrigin.Caitiff)]
    public void TryParseDisciplineOrigin_AcceptsAndDefaults(string? raw,
        DisciplineSpendOrigin expected)
    {
        Assert.True(VampireExperienceSpendResolver.TryParseDisciplineOrigin(raw, out var origin));
        Assert.Equal(expected, origin);
    }

    [Theory]
    [InlineData("outsider_clan_typo")]
    [InlineData("third_clan")]
    public void TryParseDisciplineOrigin_RejectsUnknown(string raw)
    {
        Assert.False(VampireExperienceSpendResolver.TryParseDisciplineOrigin(raw, out _));
    }

    // ── Apply — фактические покупки ────────────────────────────────────

    [Fact]
    public void Apply_NewAbility_PurchasesForThree()
    {
        // Способности повышаются напрямую за XP по таблице V20 (3 за новую).
        var c = MakeCharacter(xp: 10);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.NewAbility, "Атлетика",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(3, outcome.Cost);
        Assert.Equal(0, outcome.PreviousValue);
        Assert.Equal(1, outcome.NewValue);
        Assert.Equal(7, c.ExperienceCurrent); // 10 - 3
        Assert.Equal(1, c.GetAbilityValue("Атлетика"));
    }

    [Fact]
    public void Apply_NewDiscipline_PurchasesFor10()
    {
        var c = MakeCharacter(xp: 15);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.NewDiscipline, "Стойкость",
            DisciplineSpendOrigin.Outsider);
        Assert.True(outcome.Ok);
        Assert.Equal(10, outcome.Cost);
        Assert.Equal(0, outcome.PreviousValue);
        Assert.Equal(1, outcome.NewValue);
        Assert.Equal(5, c.ExperienceCurrent); // 15 - 10
        Assert.Equal(1, c.Disciplines["Стойкость"]);
    }

    [Fact]
    public void Apply_DisciplineIncrease_AddsOneWithCurrentTimes5()
    {
        var c = MakeCharacter(xp: 30);
            // «Стойкость» — клановое у Вентру.
            c.Disciplines["Стойкость"] = 2;
            var outcome = VampireExperienceSpendResolver.Apply(c,
                ExperienceSpendKind.DisciplineIncrease, "Стойкость",
                DisciplineSpendOrigin.Clan);
            Assert.True(outcome.Ok);
            Assert.Equal(10, outcome.Cost); // 2 × 5
            Assert.Equal(3, c.Disciplines["Стойкость"]);
            Assert.Equal(20, c.ExperienceCurrent);
        }

        [Fact]
        public void Apply_DisciplineIncrease_FromZero_ChargesNewDisciplineCost()
        {
            // current=0 + kind=DisciplineIncrease = «новая» дисциплина → 10 XP (V20 стр. 141).
            var c = MakeCharacter(xp: 30);
            var outcome = VampireExperienceSpendResolver.Apply(c,
                ExperienceSpendKind.DisciplineIncrease, "Стойкость",
                DisciplineSpendOrigin.Clan);
            Assert.True(outcome.Ok);
            Assert.Equal(10, outcome.Cost);
            Assert.Equal(1, c.Disciplines["Стойкость"]);
            Assert.Equal(20, c.ExperienceCurrent);
        }

    [Fact]
    public void Apply_NotEnoughXp_FailsWithoutCharging()
    {
        var c = MakeCharacter(xp: 5);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.NewDiscipline, "Стойкость",
            DisciplineSpendOrigin.Outsider);
        Assert.False(outcome.Ok);
        Assert.Equal("not_enough_xp", outcome.ErrorKey);
        Assert.Equal(5, c.ExperienceCurrent); // не списано
    }

    [Fact]
    public void Apply_VirtueIncrease_RaisesTargetedVirtue()
    {
        var c = MakeCharacter(xp: 10);
        c.Virtues[VampireParameterCatalog.VirtueConscience] = 3;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.VirtueIncrease, "Совесть",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(6, outcome.Cost); // 3 × 2
        Assert.Equal(4, c.Virtues[VampireParameterCatalog.VirtueConscience]);
        Assert.Equal(4, c.ExperienceCurrent);
    }

    [Fact]
    public void Apply_Humanity_RaisesHumanityBonus()
    {
        var c = MakeCharacter(xp: 20);
        c.HumanityBonus = 0;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.HumanityOrPath, "Человечность",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
            Assert.Equal(1, c.HumanityBonus);
    }

    [Fact]
    public void Apply_Willpower_RaisesWillpowerBonus()
    {
        var c = MakeCharacter(xp: 10);
        c.WillpowerBonus = 0;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.WillpowerIncrease, "Воля",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(1, c.WillpowerBonus);
    }

    [Fact]
    public void Apply_EmptyTarget_ReturnsTargetRequired()
    {
        var c = MakeCharacter(xp: 100);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.DisciplineIncrease, "  ",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("target_required", outcome.ErrorKey);
    }

    [Fact]
    public void Apply_UnknownAttribute_ReturnsAttributeUnknown()
    {
        var c = MakeCharacter(xp: 100);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AttributeIncrease, "Суперсила",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("attribute_unknown", outcome.ErrorKey);
    }

    [Fact]
    public void Apply_AttributeIncrease_ChargesCurrentTimesFour()
    {
        // Характеристики повышаются напрямую за XP по формуле V20 (current × 4).
        var c = MakeCharacter(xp: 100);
        // Стартовое значение «Сила» у нового персонажа = 1.
        Assert.Equal(1, c.GetAttributeValue("Сила"));
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AttributeIncrease, "Сила",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(4, outcome.Cost);
        Assert.Equal(1, outcome.PreviousValue);
        Assert.Equal(2, outcome.NewValue);
        Assert.Equal(96, c.ExperienceCurrent); // 100 - 4
        Assert.Equal(2, c.GetAttributeValue("Сила"));
    }

    // ── Книжные кэпы (V20 стр. 131, 141, 289) ──────────────────────────

    [Fact]
    public void Apply_VirtueIncrease_AtFive_ReturnsAboveMax()
    {
        var c = MakeCharacter(xp: 100);
        c.Virtues[VampireParameterCatalog.VirtueConscience] = 5;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.VirtueIncrease, "Совесть",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
        Assert.Contains("5", outcome.ErrorParams!);
        Assert.Equal(100, c.ExperienceCurrent); // XP не списаны
    }

    [Fact]
    public void Apply_VirtueIncrease_DoesNotRaiseHumanityOrPath()
    {
        // Сноска ‡ стр. 131: развитие добродетели за опыт не влияет на
        // привязанные Человечность/Путь/Волю — бот компенсирует бонусом.
        var c = MakeCharacter(xp: 100);
        c.Virtues[VampireParameterCatalog.VirtueConscience] = 2;
        c.Virtues[VampireParameterCatalog.VirtueSelfControl] = 2;
        c.HumanityBonus = 2;
        var before = VampireFinishingResolver.ComputeHumanity(c);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.VirtueIncrease, "Совесть",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(before, VampireFinishingResolver.ComputeHumanity(c));
        // Воля тоже не растёт от Совести/Самоконтроля (Воля = Смелость).
    }

    [Fact]
    public void Apply_VirtueIncrease_Courage_DoesNotRaiseWillpower()
    {
        var c = MakeCharacter(xp: 100);
        c.Virtues[VampireParameterCatalog.VirtueCourage] = 3;
        c.WillpowerBonus = 3;
        var before = VampireFinishingResolver.ComputeWillpower(c);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.VirtueIncrease, "Смелость",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(before, VampireFinishingResolver.ComputeWillpower(c));
    }

    [Fact]
    public void Apply_WillpowerIncrease_AtTen_ReturnsAboveMax()
    {
        var c = MakeCharacter(xp: 100);
        c.Virtues[VampireParameterCatalog.VirtueCourage] = 5;
        c.WillpowerBonus = 5; // Воля = 10
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.WillpowerIncrease, "Воля",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
        Assert.Equal(100, c.ExperienceCurrent);
    }

    [Fact]
    public void Apply_Humanity_AtTen_ReturnsAboveMax()
    {
        var c = MakeCharacter(xp: 100);
        c.Virtues[VampireParameterCatalog.VirtueConscience] = 5;
        c.Virtues[VampireParameterCatalog.VirtueSelfControl] = 5;
        c.HumanityBonus = 0; // Человечность = 10
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.HumanityOrPath, "Человечность",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
        Assert.Equal(100, c.ExperienceCurrent);
    }

    [Fact]
    public void Apply_Path_AtTen_ReturnsAboveMax()
    {
        var c = MakeCharacter(xp: 100);
        c.PathRating = 10;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.HumanityOrPath, "Путь: Свет",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
    }

    [Fact]
    public void Apply_AttributeIncrease_GenerationThirteen_CappedAtFive()
    {
        var c = MakeCharacter(xp: 100);
        c.AttributesStruct = CreateAttributesWith("Сила", 5);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AttributeIncrease, "Сила",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
        Assert.Contains("5", outcome.ErrorParams!);
    }

    [Fact]
    public void Apply_AttributeIncrease_GenerationSix_CappedAtSeven()
    {
        var c = MakeCharacter(xp: 100);
        c.Generation = 6;
        c.AttributesStruct = CreateAttributesWith("Сила", 5);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AttributeIncrease, "Сила",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok); // 6 ≤ 7
        Assert.Equal(6, c.GetAttributeValue("Сила"));
    }

    [Fact]
    public void Apply_AttributeIncrease_CountsFreebieBonusTowardCap()
    {
        // Итог = Шаг 2 (struct) + Шаг 5 (freebie): 4 + 2 = 6 > 5 → отказ.
        var c = MakeCharacter(xp: 100);
        c.AttributesStruct = CreateAttributesWith("Сила", 4);
        c.Attributes["Сила"] = 2;
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AttributeIncrease, "Сила",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
    }

    [Fact]
    public void Apply_AbilityIncrease_AboveCap_UsesGenerationCap()
    {
        // Предел параметра по поколению (V20 стр. 289) касается и способностей.
        // 6-е поколение → кэп 6: способность 5 → 6 допустима.
        var c = MakeCharacter(xp: 100);
        c.Generation = 6;
        c.AbilitiesStruct = CreateAbilityWith("Юриспруденция", 5);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AbilityIncrease, "Юриспруденция",
            DisciplineSpendOrigin.Clan);
        Assert.True(outcome.Ok);
        Assert.Equal(6, c.GetAbilityValue("Юриспруденция"));
        Assert.Equal(90, c.ExperienceCurrent); // 5 × 2 = 10
    }

    [Fact]
    public void Apply_AbilityIncrease_AtCap_StandardGeneration_Rejected()
    {
        // 13-е поколение → кэп 5: способность 5 → 6 отклоняется.
        var c = MakeCharacter(xp: 100);
        c.AbilitiesStruct = CreateAbilityWith("Юриспруденция", 5);
        var outcome = VampireExperienceSpendResolver.Apply(c,
            ExperienceSpendKind.AbilityIncrease, "Юриспруденция",
            DisciplineSpendOrigin.Clan);
        Assert.False(outcome.Ok);
        Assert.Equal("above_max", outcome.ErrorKey);
        Assert.Equal(100, c.ExperienceCurrent); // XP не списаны
    }

    // ── Helpers ────────────────────────────────────────────────────────

    private static VampireAttributes CreateAttributesWith(string name, int value)
    {
        var s = new VampireAttributes();
        VampireAttributesResolver.SetAttributeValue(s, name, value);
        return s;
    }

    private static VampireAbilities CreateAbilityWith(string name, int value)
    {
        var s = new VampireAbilities();
        VampireAbilitiesResolver.SetAbilityValue(s, name, value);
        return s;
    }

    private static VampireCharacter MakeCharacter(int xp)
    {
        var c = new VampireCharacter
        {
                CharacterId = Guid.NewGuid(),
            PlayerId = 1,
            PlayerName = "Test",
                CharacterName = "Test",
            Clan = "Вентру",
            ExperienceCurrent = xp,
        };
        return c;
    }
}
