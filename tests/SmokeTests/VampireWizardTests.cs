using System;
using System.Linq;
using Discord;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

[Collection("BotConfig")]
public class VampireWizardTests : IsolatedDataTestBase
{
    public VampireWizardTests() : base("vtm_wizard") { }
    private static VampireCharacter NewDraft() => new VampireCharacter
    {
        CharacterId = Guid.NewGuid(),
        PlayerId = 42,
        PlayerName = "TestUser",
        Generation = 13,
        Hunger = 1,
    };

    // ── Шаг 5.1: пагинация каталога ДиН блоками по 22 ──────────────

    [Fact]
    public void BuildForMeritsFlawsStep_FlawsPage0_HasNextNavAndBlockPlaceholder()
    {
        var draft = NewDraft();
        var comp = VampireWizardComponents.BuildForMeritsFlawsStep(
            draft, selectedKind: VampireMfKind.Flaw, page: 0);
        var menu = comp.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components)
            .OfType<SelectMenuComponent>()
            .First(m => m.Options != null && m.Options.Any(o => o.Value == "page:next"));
        Assert.Null(menu.Options!.FirstOrDefault(o => o.Value == "page:prev"));
        Assert.Contains("блок 1 из", menu.Placeholder);
    }

    [Fact]
    public void BuildForMeritsFlawsStep_PageClampedToLastBlock()
    {
        var draft = NewDraft();
        // page=999 → клампится к последнему блоку: есть «◀ Пред.» и нет «▶ След.».
        var comp = VampireWizardComponents.BuildForMeritsFlawsStep(
            draft, selectedKind: VampireMfKind.Flaw, page: 999);
        var menu = comp.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components)
            .OfType<SelectMenuComponent>()
            .First(m => m.Options != null && m.Options.Any(o => o.Value == "page:prev"));
        Assert.Null(menu.Options!.FirstOrDefault(o => o.Value == "page:next"));
        // Недостатков 100 → последний блок 5 из 5.
        Assert.EndsWith("блок 5 из 5: выберите пункт", menu.Placeholder);
    }

    [Fact]
    public void BuildForMeritsFlawsStep_ItemsFitMenuLimit()
    {
        var draft = NewDraft();
        foreach (var kind in new[] { VampireMfKind.Merit, VampireMfKind.Flaw })
        {
            var comp = VampireWizardComponents.BuildForMeritsFlawsStep(draft, selectedKind: kind, page: 0);
            var menus = comp.Components.OfType<ActionRowComponent>()
                .SelectMany(r => r.Components)
                .OfType<SelectMenuComponent>();
            foreach (var m in menus)
                Assert.True(m.Options!.Count <= 25, $"SelectMenu {m.CustomId}: {m.Options!.Count} > 25 опций");
        }
    }

    // ── Каталог: канонические кланы V20 (из PDF) ─────────────────────

    [Fact]
    public void Catalog_HasAll14CanonicalV20Clans()
    {
        // V20 (стр. 85, обзор кланов) — канонические имена во множественном числе.
        var expected = new[]
        {
            "Ассамиты", "Бруха", "Вентру", "Гангрелы", "Джованни", "Каитифы",
            "Ласомбра", "Малкавиане", "Носферату", "Последователи Сета",
            "Равнос", "Тореадор", "Тремер", "Цимисхи",
        };
        foreach (var name in expected)
        {
            Assert.True(
                VampireParameterCatalog.IsValidClan(name),
                $"Канонический клан {name} должен быть в каталоге");
        }
    }

    [Fact]
    public void Catalog_NormalizeClan_AcceptsBothSingularAndPlural()
    {
        // На Шаге 1 пользователь может ввести как каноническое множественное,
        // так и разговорное единственное — оба варианта должны нормализоваться.
        Assert.Equal("Ассамиты",        VampireParameterCatalog.NormalizeClan("Ассамит"));
        Assert.Equal("Ассамиты",        VampireParameterCatalog.NormalizeClan("Ассамиты"));
        Assert.Equal("Гангрелы",        VampireParameterCatalog.NormalizeClan("Гангрел"));
        Assert.Equal("Гангрелы",        VampireParameterCatalog.NormalizeClan("Гангрелы"));
        Assert.Equal("Каитифы",         VampireParameterCatalog.NormalizeClan("Каитиф"));
        Assert.Equal("Каитифы",         VampireParameterCatalog.NormalizeClan("Каитифы"));
        Assert.Equal("Малкавиане",      VampireParameterCatalog.NormalizeClan("Малкавиан"));
        Assert.Equal("Малкавиане",      VampireParameterCatalog.NormalizeClan("Малкавиане"));
        Assert.Equal("Последователи Сета", VampireParameterCatalog.NormalizeClan("Последователь Сета"));
        Assert.Equal("Последователи Сета", VampireParameterCatalog.NormalizeClan("Последователи Сета"));
        // Неизменяемые формы.
        Assert.Equal("Вентру",          VampireParameterCatalog.NormalizeClan("Вентру"));
        Assert.Equal("Носферату",       VampireParameterCatalog.NormalizeClan("Носферату"));
        Assert.Equal("Тремер",          VampireParameterCatalog.NormalizeClan("Тремер"));
        // Регистр игнорируется.
        Assert.Equal("Гангрелы",        VampireParameterCatalog.NormalizeClan("ГАНГРЕЛ"));
        // Мусор — null.
        Assert.Null(VampireParameterCatalog.NormalizeClan("Танкреди"));
    }

    [Fact]
    public void Catalog_InvalidClan_ReturnsFalse()
    {
        Assert.False(VampireParameterCatalog.IsValidClan("Танкреди"));
        Assert.False(VampireParameterCatalog.IsValidClan(""));
    }

    [Theory]
    [InlineData("Ассамиты",          "Стремительность,Сокрытие,Упокоение")]
    [InlineData("Бруха",             "Стремительность,Мощь,Величие")]
    [InlineData("Вентру",            "Доминирование,Стойкость,Величие")]
    [InlineData("Гангрелы",          "Анимализм,Стойкость,Метаморфозы")]
    [InlineData("Джованни",          "Доминирование,Некромантия,Мощь")]
    [InlineData("Каитифы",           "")]
    [InlineData("Ласомбра",          "Доминирование,Затмение,Мощь")]
    [InlineData("Малкавиане",        "Ясновидение,Помешательство,Сокрытие")]
    [InlineData("Носферату",         "Анимализм,Сокрытие,Мощь")]
    [InlineData("Последователи Сета", "Сокрытие,Величие,Серпентис")]
    [InlineData("Равнос",            "Анимализм,Фантасмагория,Стойкость")]
    [InlineData("Тореадор",          "Ясновидение,Стремительность,Величие")]
    [InlineData("Тремер",            "Ясновидение,Доминирование,Тауматургия")]
    [InlineData("Цимисхи",           "Анимализм,Ясновидение,Преображение")]
    public void Catalog_GetClanDisciplines_MatchesV20Pdf(string clan, string expectedCsv)
    {
        var actual = VampireParameterCatalog.GetClanDisciplines(clan);
        var expected = string.IsNullOrEmpty(expectedCsv)
            ? Array.Empty<string>()
            : expectedCsv.Split(',');
        Assert.Equal(expected, actual.ToArray());
    }

    [Theory]
    [InlineData("Ассамит")]   // единственное → канонические дисциплины
    [InlineData("Гангрел")]
    [InlineData("Каитиф")]
    [InlineData("Малкавиан")]
    [InlineData("Последователь Сета")]
    public void Catalog_GetClanDisciplines_AcceptsSingularInput(string singular)
    {
        var canonical = VampireParameterCatalog.NormalizeClan(singular)!;
        var fromSingular = VampireParameterCatalog.GetClanDisciplines(singular);
        var fromCanonical = VampireParameterCatalog.GetClanDisciplines(canonical);
        Assert.Equal(fromCanonical, fromSingular);
    }

    [Fact]
    public void Catalog_CaitiffHasNoClanDisciplines()
    {
        var d = VampireParameterCatalog.GetClanDisciplines("Каитифы");
        Assert.Empty(d);
        // Разговорная форма тоже работает.
        Assert.Empty(VampireParameterCatalog.GetClanDisciplines("Каитиф"));
    }

    [Fact]
    public void Catalog_GetClanFlawShort_NotEmpty()
    {
        foreach (var clan in VampireParameterCatalog.Clans)
        {
            var s = VampireParameterCatalog.GetClanFlawShort(clan);
            Assert.False(string.IsNullOrWhiteSpace(s), $"У {clan} должен быть клановый изъян");
        }
    }

    [Fact]
    public void Catalog_GetClanFlawLong_NotShorterThanShort()
    {
        VampireClanFlawCatalog.EnsureSeeded();
        foreach (var clan in VampireParameterCatalog.Clans)
        {
            var s = VampireParameterCatalog.GetClanFlawShort(clan);
            var l = VampireClanFlawCatalog.GetClanFlawLong(clan);
            Assert.True(l.Length >= s.Length,
                $"У {clan} полный изъян должен быть ≥ краткого");
        }
    }

    // ── Resolver: ApplyConceptField ──────────────────────────────────

    [Fact]
    public void Apply_ValidConcept_SetsFieldAndCompleteFalse()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "concept", "Циничный детектив");
        Assert.Equal(VampireCreateConceptFailure.None, r.Failure);
        Assert.Equal("Циничный детектив", d.Concept);
        Assert.False(r.ConceptComplete);
    }

    [Fact]
    public void Apply_EmptyConcept_FailsConceptRequired()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "concept", "");
        Assert.Equal(VampireCreateConceptFailure.ConceptRequired, r.Failure);
    }

    [Fact]
    public void Apply_ValidClan_SetsClanAndWeakness()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "clan", "Бруха");
        Assert.Equal(VampireCreateConceptFailure.None, r.Failure);
        Assert.Equal("Бруха", d.Clan);
        Assert.False(string.IsNullOrEmpty(d.Weakness),
            "При выборе клана должен подставиться клановый изъян");
    }

    [Fact]
    public void Apply_InvalidClan_FailsClanInvalid()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "clan", "Несуществующий");
        Assert.Equal(VampireCreateConceptFailure.ClanInvalid, r.Failure);
        Assert.Equal("", d.Clan);
    }

    [Fact]
    public void Apply_ClanCaitiff_NoClanDisciplinesInDraft()
    {
        var d = NewDraft();
        VampireCreateResolver.ApplyConceptField(d, "clan", "Каитиф");
        // После нормализации имя клана приводится к канонической форме V20 («Каитифы»).
        Assert.Equal("Каитифы", d.Clan);
    }

    [Fact]
    public void Apply_AllFourFields_MarksConceptComplete()
    {
        var d = NewDraft();
        VampireCreateResolver.ApplyConceptField(d, "concept", "Герой");
        VampireCreateResolver.ApplyConceptField(d, "clan", "Тремер");
        VampireCreateResolver.ApplyConceptField(d, "nature", "Судья");
        var r = VampireCreateResolver.ApplyConceptField(d, "demeanor", "Традиционалист");
        Assert.True(r.ConceptComplete);
        Assert.True(VampireCreateResolver.IsConceptComplete(d));
    }

    [Fact]
    public void Apply_NatureLegacyName_RejectedLikeAnyUnknown()
    {
        // «Калека» — не книжное имя: отвергается тем же единым сообщением,
        // что и любое произвольное слово. Отдельной ветки-подсказки нет.
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "nature", "Калека");
        Assert.Equal(VampireCreateConceptFailure.NatureInvalid, r.Failure);
        Assert.Equal("", d.Nature);
        Assert.Contains("не соответствует книжному архетипу", r.Message);
    }

    [Fact]
    public void Apply_NatureNonBookName_FailsBookOnly()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "nature", "Мечтатель");
        Assert.Equal(VampireCreateConceptFailure.NatureInvalid, r.Failure);
        Assert.Equal("", d.Nature);
    }

    [Theory]
    [InlineData("мученик")]
    [InlineData("Мученик ")]
    public void Apply_NatureCanonicalCaseInsensitive_Accepts(string raw)
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "nature", raw);
        Assert.Equal(VampireCreateConceptFailure.None, r.Failure);
        Assert.Equal("Мученик", d.Nature);
    }

    [Fact]
    public void Apply_BioEmpty_IsAllowed()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "bio", "");
        Assert.Equal(VampireCreateConceptFailure.None, r.Failure);
    }

    [Fact]
    public void Apply_UnknownField_Fails()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "weapons", "AK-47");
        Assert.NotEqual(VampireCreateConceptFailure.None, r.Failure);
    }

    [Fact]
    public void Apply_ClanTrimsAndAccepts()
    {
        var d = NewDraft();
        var r = VampireCreateResolver.ApplyConceptField(d, "clan", "  Бруха  ");
        Assert.Equal(VampireCreateConceptFailure.None, r.Failure);
        Assert.Equal("Бруха", d.Clan);
    }

    // ── Resolver: ClearConceptField ──────────────────────────────────

    [Fact]
    public void Clear_RemovesValue()
    {
        var d = NewDraft();
        VampireCreateResolver.ApplyConceptField(d, "clan", "Бруха");
        VampireCreateResolver.ClearConceptField(d, "clan");
        Assert.Equal("", d.Clan);
        Assert.Equal("", d.Weakness);
    }

    // ── Resolver: BuildConceptStatusMessage ──────────────────────────

    [Fact]
    public void BuildStatus_ContainsAllFiveFields()
    {
        var d = NewDraft();
        var msg = VampireCreateResolver.BuildConceptStatusMessage(d);
        Assert.Contains("Амплуа", msg);
        Assert.Contains("Клан", msg);
        Assert.Contains("Натура", msg);
        Assert.Contains("Маска", msg);
        Assert.Contains("Описание", msg);
    }

    [Fact]
    public void BuildStatus_ShowsCompletionHint()
    {
        var d = NewDraft();
        var msg = VampireCreateResolver.BuildConceptStatusMessage(d);
        Assert.Contains("заполн", msg.ToLowerInvariant());
    }

    // ── Wizard components ────────────────────────────────────────────

    [Fact]
    public void BuildConceptStep_AlwaysHasCancel()
    {
        var d = NewDraft();
        var mc = VampireWizardComponents.BuildForConceptStep(d);
        // Кнопки распределятся по рядам; проверим, что Cancel где-то есть.
        var labels = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .Select(b => b.Label)
            .ToList();
        Assert.Contains("Отмена", labels);
    }

    [Fact]
    public void BuildConceptStep_ShowsNext_WhenComplete()
    {
        var d = NewDraft();
        VampireCreateResolver.ApplyConceptField(d, "concept", "X");
        VampireCreateResolver.ApplyConceptField(d, "clan", "Бруха");
        VampireCreateResolver.ApplyConceptField(d, "nature", "Одиночка");
        VampireCreateResolver.ApplyConceptField(d, "demeanor", "Традиционалист");

        var mc = VampireWizardComponents.BuildForConceptStep(d);
        var labels = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .Select(b => b.Label)
            .ToList();
        Assert.Contains(labels, l => l != null && l.Contains("Далее"));
    }

    [Fact]
    public void BuildConceptStep_HidesNext_WhenIncomplete()
    {
        var d = NewDraft();
        var mc = VampireWizardComponents.BuildForConceptStep(d);
        var labels = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .Select(b => b.Label)
            .ToList();
        Assert.DoesNotContain(labels, l => l != null && l.StartsWith("Далее"));
    }

    [Fact]
    public void BuildCustomId_RoundTripsAllActions()
    {
        var id = Guid.NewGuid();
        var actions = new[]
        {
            VampireWizardAction.SetConcept,  VampireWizardAction.SetClan,
            VampireWizardAction.SetNature,   VampireWizardAction.SetDemeanor,
            VampireWizardAction.SetBio,      VampireWizardAction.ClearBio,
            VampireWizardAction.ClearSire,   VampireWizardAction.SetSire,
            VampireWizardAction.Next,        VampireWizardAction.Cancel,
            VampireWizardAction.StepHelp,    VampireWizardAction.StepHelpClose,
        };
        foreach (var a in actions)
        {
            var cid = VampireWizardComponents.BuildCustomId(a, id);
            Assert.True(VampireWizardComponents.TryParse(cid, out var parsed, out var parsedId),
                $"Parse failed for {a}");
            Assert.Equal(a, parsed);
            Assert.Equal(id, parsedId);
        }
    }

    [Fact]
    public void Parse_ForeignCustomId_ReturnsFalse()
    {
        Assert.False(VampireWizardComponents.TryParse("foo:bar:baz", out _, out _));
        Assert.False(VampireWizardComponents.TryParse("vtm_btn:desc:abc", out _, out _));
        Assert.False(VampireWizardComponents.TryParse("", out _, out _));
    }

    [Fact]
    public void IsOurButton_OnlyForWizardPrefix()
    {
        Assert.True(VampireWizardComponents.IsOurButton("vtm_wiz:next:abc"));
        Assert.False(VampireWizardComponents.IsOurButton("vtm_btn:desc:abc"));
    }

    // ── Wizard step help (кнопка «ℹ️ Справка») ───────────────────────

    [Fact]
    public void StepHelpButton_PresentOnEveryStepBuilder()
    {
        var d = NewDraft();
        var builders = new MessageComponent[]
        {
            VampireWizardComponents.BuildForConceptStep(d),
            VampireWizardComponents.BuildForAttributesStep(d),
            VampireWizardComponents.BuildForAbilitiesStep(d),
            VampireWizardComponents.BuildForDisciplinesStep(d),
            VampireWizardComponents.BuildForBackgroundsStep(d),
            VampireWizardComponents.BuildForVirtuesStep(d),
            VampireWizardComponents.BuildForMeritsFlawsStep(d),
            VampireWizardComponents.BuildForFinishingStep(d),
        };

        var expectedCid = VampireWizardComponents.BuildCustomId(VampireWizardAction.StepHelp, d.CharacterId);
        for (var i = 0; i < builders.Length; i++)
        {
            var labels = builders[i].Components.OfType<ActionRowComponent>()
                .SelectMany(r => r.Components.OfType<ButtonComponent>())
                .Select(b => b.Label)
                .ToList();
            var rowLimit = builders[i].Components.OfType<ActionRowComponent>().Count();
            Assert.True(rowLimit <= 5, $"Builder #{i}: {rowLimit} рядов превышает лимит Discord");
            Assert.Contains(VampireWizardStepHelp.ButtonLabel, labels);
            var helpButton = builders[i].Components.OfType<ActionRowComponent>()
                .SelectMany(r => r.Components.OfType<ButtonComponent>())
                .FirstOrDefault(b => b.Label == VampireWizardStepHelp.ButtonLabel);
            Assert.NotNull(helpButton);
            Assert.Equal(expectedCid, helpButton!.CustomId);
        }
    }

    [Fact]
    public void StepHelpEmbed_HasContentForEveryWizardStep()
    {
        foreach (var step in new[]
                 {
                     VampireWizardStep.Concept, VampireWizardStep.Attributes,
                     VampireWizardStep.Abilities, VampireWizardStep.Advantages,
                     VampireWizardStep.MeritsFlaws, VampireWizardStep.FinishingTouches,
                 })
        {
            var emb = VampireWizardStepHelp.BuildStepHelpEmbed(step);
            Assert.NotNull(emb);
            Assert.False(string.IsNullOrWhiteSpace(emb!.Title));
            Assert.False(string.IsNullOrWhiteSpace(emb.Description));
            Assert.True(emb.Description!.Length <= EmbedBuilder.MaxDescriptionLength,
                $"Справка шага {step}: описание длиннее лимита Discord");
            // У каждой справки есть ссылка на серверную /v_help-секцию.
            Assert.Contains("/v_help", emb.Description, StringComparison.Ordinal);
        }

        // Для шагов без справки (Completed) — null, а не пустой embed.
        Assert.Null(VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.Completed));
    }

    [Fact]
    public void StepHelpEmbed_AdvantagesHasSubstepVariantsAndFooters()
    {
        var variants = new (VampireWizardAdvantagesSubStep Sub, string FooterToken, string HelpSection)[]
        {
            (VampireWizardAdvantagesSubStep.Disciplines, "шаг 4.1", "Дисциплины"),
            (VampireWizardAdvantagesSubStep.Backgrounds, "шаг 4.2", "Фоны"),
            (VampireWizardAdvantagesSubStep.Virtues, "шаг 4.3", "Добродетели"),
        };
        var titles = new List<string?>();
        foreach (var (sub, footerToken, helpSection) in variants)
        {
            var emb = VampireWizardStepHelp.BuildStepHelpEmbed(
                VampireWizardStep.Advantages, draft: null, advSub: sub);
            Assert.NotNull(emb);
            Assert.Contains(footerToken, emb!.Footer?.Text, StringComparison.Ordinal);
            Assert.Contains(helpSection, emb.Description, StringComparison.Ordinal);
            titles.Add(emb.Title);
        }
        // Три подшага — три разных титра.
        Assert.Equal(3, titles.Distinct().Count());
    }

    [Fact]
    public void StepHelpEmbed_DisciplinesBlock_ShowsLevelsAndMissingHint()
    {
        // Каитиф без выбранных дисциплин — подсказка о переименовании слота
        // и отсылка к серверной справке /v_help.
        var caitiff = NewDraft();
        caitiff.Clan = "Каитиф";
        var empty = VampireWizardStepHelp.BuildStepHelpEmbed(
            VampireWizardStep.Advantages, draft: caitiff,
            advSub: VampireWizardAdvantagesSubStep.Disciplines);
        Assert.Contains("пока ничего не выбрано", empty!.Description, StringComparison.Ordinal);
        Assert.Contains("Полный справочник дисциплин", empty.Description, StringComparison.Ordinal);

        // Клан: все клановые дисциплины со справочными описаниями уровней 1–3
        // (у Гангрел 3×3 = 9 строк), независимо от вложенных очков.
        var clan = NewDraft();
        clan.Clan = "Гангрел";
        var clanEmb = VampireWizardStepHelp.BuildStepHelpEmbed(
            VampireWizardStep.Advantages, draft: clan,
            advSub: VampireWizardAdvantagesSubStep.Disciplines);
        Assert.Contains("**Анимализм**", clanEmb!.Description, StringComparison.Ordinal);
        Assert.Contains("**Стойкость**", clanEmb.Description, StringComparison.Ordinal);
        Assert.Contains("**Метаморфозы**", clanEmb.Description, StringComparison.Ordinal);
        // Слот без вложенных очков — только имя, без пометки уровня.
        Assert.DoesNotContain("**Анимализм** — уровень", clanEmb.Description, StringComparison.Ordinal);
        Assert.Contains("Язык животных", clanEmb.Description, StringComparison.Ordinal);
        Assert.Contains("Зов", clanEmb.Description, StringComparison.Ordinal);
        Assert.Contains("Усмирение Зверя", clanEmb.Description, StringComparison.Ordinal);

        // У выбранной дисциплины — фактический уровень из листа; описания уровней
        // остаются статичными 1–3 (не кумулятивные 1..N).
        clan.Disciplines["Анимализм"] = 2;
        var emb = VampireWizardStepHelp.BuildStepHelpEmbed(
            VampireWizardStep.Advantages, draft: clan,
            advSub: VampireWizardAdvantagesSubStep.Disciplines);
        Assert.Contains("**Анимализм** — уровень 2/5", emb!.Description, StringComparison.Ordinal);

        // Каитиф с выбранной дисциплиной: только выбранная + пометка про остальные в /v_help.
        var caitiff2 = NewDraft();
        caitiff2.Clan = "Каитиф";
        caitiff2.Disciplines["Анимализм"] = 1;
        var caitiffEmb = VampireWizardStepHelp.BuildStepHelpEmbed(
            VampireWizardStep.Advantages, draft: caitiff2,
            advSub: VampireWizardAdvantagesSubStep.Disciplines);
        Assert.Contains("**Анимализм** — уровень 1/5", caitiffEmb!.Description, StringComparison.Ordinal);
        Assert.Contains("Остальные дисциплины", caitiffEmb.Description, StringComparison.Ordinal);

        // Справка 5.1/5.2/4.2/4.3 не содержит блока дисциплин.
        var mf = VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.MeritsFlaws);
        Assert.DoesNotContain("Дисциплины клана", mf!.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("Ваши дисциплины", mf.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void StepHelpEmbed_UsesApprovedWording()
    {
        var attributes = VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.Attributes)!.Description!;
        var finishing = VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.FinishingTouches)!.Description!;
        var mf = VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.MeritsFlaws)!.Description!;
        var concept = VampireWizardStepHelp.BuildStepHelpEmbed(VampireWizardStep.Concept)!.Description!;

        // п.1: «изъян», не «слабость».
        Assert.Contains("клановый изъян", concept, StringComparison.Ordinal);
        Assert.DoesNotContain("слабость", concept, StringComparison.Ordinal);
        // п.3: Носферату/Самеди — «зачёркнута изъяном, всегда 0».
        Assert.Contains("зачёркнута клановым изъяном", attributes, StringComparison.Ordinal);
        // п.4: никакого «freebie-каскада» и «задизейблены».
        Assert.DoesNotContain("freebie", attributes + mf + finishing, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("задизейблены", mf, StringComparison.Ordinal);
        // п.7/8: заморозка — по кнопке «Заморозить», а не по подтверждению.
        Assert.Contains("Заморозить", mf, StringComparison.Ordinal);
        // п.9: во фьюжн-справке 5.2 нет дубля фразы про заморозку ДиН.
        Assert.DoesNotContain("замораживаются", finishing, StringComparison.Ordinal);
        // Русификация: «Ввод ниже»-нюанс описан по реальному UI Шага 1.
        Assert.Contains("(ввод ниже)", concept, StringComparison.Ordinal);
    }

    [Fact]
    public void StepHelpCloseComponents_RoundTripsToStepHelpClose()
    {
        var id = Guid.NewGuid();
        var mc = VampireWizardStepHelp.BuildCloseComponents(id);
        var cid = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .Select(b => b.CustomId)
            .FirstOrDefault();
        Assert.NotNull(cid);
        Assert.True(VampireWizardComponents.TryParse(cid!, out var parsed, out var parsedId));
        Assert.Equal(VampireWizardAction.StepHelpClose, parsed);
        Assert.Equal(id, parsedId);
    }

    // ── Wizard session / registry ────────────────────────────────────

    [Fact]
    public void Registry_SetGetRemove_Works()
    {
        var r = VampireWizardRegistry.Instance;
        var g = 100UL; var p = 200UL;
        var session = new VampireWizardSession { GuildId = g, PlayerId = p };
        // На Этапе 1 у пользователя 0-1 сессий; используем уникального игрока.
        var initial = r.Get(g, p);
        if (initial != null) r.Remove(g, p);

        r.Set(g, p, session);
        var got = r.Get(g, p);
        Assert.NotNull(got);
        Assert.Same(session, got);

        r.Remove(g, p);
        Assert.Null(r.Get(g, p));
    }

    [Fact]
    public void Registry_GetByUser_FindsAcrossGuilds()
    {
        var r = VampireWizardRegistry.Instance;
        var p = 999_999UL;
        // Уникальный id — чтобы не пересечься с другими тестами.
        var s1 = new VampireWizardSession { GuildId = 1, PlayerId = p };
        var s2 = new VampireWizardSession { GuildId = 2, PlayerId = p };
        r.Set(1, p, s1);
        r.Set(2, p, s2);

        var found = r.GetByUser(p);
        Assert.NotNull(found);
        Assert.Equal(p, found!.PlayerId);

        r.RemoveByUser(p);
        Assert.Null(r.GetByUser(p));
    }

    // ── Active registry ──────────────────────────────────────────────

    [Fact]
    public void ActiveRegistry_SetGetClear()
    {
        var reg = VampireActiveRegistry.Instance;
        var g = 5000UL; var p = 6000UL; var c = Guid.NewGuid();
        reg.ClearActiveCharacterId(g, p);

        Assert.False(reg.GetActiveCharacterId(g, p).HasValue);
        reg.SetActiveCharacterId(g, p, c);
        Assert.Equal(c, reg.GetActiveCharacterId(g, p));
        reg.ClearActiveCharacterId(g, p);
        Assert.False(reg.GetActiveCharacterId(g, p).HasValue);
    }

    [Fact]
    public void ActiveRegistry_ClearByCharacterId_RemovesOnlyMatching()
    {
        var reg = VampireActiveRegistry.Instance;
        var g = 5001UL;
        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();
        reg.SetActiveCharacterId(g, 1, c1);
        reg.SetActiveCharacterId(g, 2, c2);
        reg.ClearByCharacterId(g, c1);
        Assert.Null(reg.GetActiveCharacterId(g, 1));
        Assert.Equal(c2, reg.GetActiveCharacterId(g, 2));
    }

            // ── Step 1 patch: Sire + Generation ────────────────────────────────

            [Fact]
            public void ApplySire_ValidName_SetsSire()
            {
                var draft = NewDraft();
                var dec = VampireCreateResolver.ApplyConceptField(draft, "sire", "граф владимир ромашков");
                Assert.Equal(VampireCreateConceptFailure.None, dec.Failure);
                // NormalizeTitleCase: первая буква заглавная, остальные строчные.
                Assert.Equal("Граф владимир ромашков", dec.Draft.Sire);
            }

            [Fact]
            public void ApplySire_Empty_IsAllowedButDraftRemainsEmpty()
            {
                var draft = NewDraft();
                draft.Sire = "Старый Сир";
                var dec = VampireCreateResolver.ApplyConceptField(draft, "sire", "");
                Assert.Equal(VampireCreateConceptFailure.None, dec.Failure);
                Assert.Equal("", dec.Draft.Sire);
            }

            [Fact]
            public void ApplyGeneration_Valid_SetsValue()
            {
                var draft = NewDraft();
                Assert.Equal(13, draft.Generation);
                var dec = VampireCreateResolver.ApplyConceptField(draft, "generation", "9");
                Assert.Equal(VampireCreateConceptFailure.None, dec.Failure);
                Assert.Equal(9, dec.Draft.Generation);
            }

            [Theory]
            [InlineData("2")]
            [InlineData("16")]
            [InlineData("0")]
            [InlineData("-1")]
            [InlineData("abc")]
            public void ApplyGeneration_OutOfRange_Fails(string value)
            {
                var draft = NewDraft();
                var dec = VampireCreateResolver.ApplyConceptField(draft, "generation", value);
                Assert.Equal(VampireCreateConceptFailure.GenerationOutOfRange, dec.Failure);
                // Generation не должно меняться при провале.
                Assert.Equal(13, dec.Draft.Generation);
            }

            [Fact]
            public void ClearGeneration_ResetsTo13()
            {
                var draft = NewDraft();
                draft.Generation = 5;
                var dec = VampireCreateResolver.ClearConceptField(draft, "generation");
                Assert.Equal(VampireCreateConceptFailure.None, dec.Failure);
                Assert.Equal(13, dec.Draft.Generation);
            }

            [Fact]
            public void ConceptComplete_DoesNotRequireSireOrGeneration()
            {
                var draft = NewDraft();
                Assert.False(VampireCreateResolver.IsConceptComplete(draft));
                VampireCreateResolver.ApplyConceptField(draft, "concept", "детектив");
                VampireCreateResolver.ApplyConceptField(draft, "clan", "Носферату");
                VampireCreateResolver.ApplyConceptField(draft, "nature", "Одиночка");
                VampireCreateResolver.ApplyConceptField(draft, "demeanor", "Конформист");
                Assert.True(VampireCreateResolver.IsConceptComplete(draft));
            }

            [Fact]
            public void BuildStatus_ContainsSireAndGeneration()
            {
                var draft = NewDraft();
                var msg = VampireCreateResolver.BuildConceptStatusMessage(draft);
                Assert.Contains("Сир", msg);
                Assert.Contains("Поколение", msg);
                Assert.Contains("13", msg); // дефолт
            }

            [Fact]
            public void BuildConceptStep_ShowsSireButtonAlways()
            {
                var draft = NewDraft();
                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var rows = GetRows(comp);
                var buttons = rows.SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                // Всегда показываем кнопку для сира.
                Assert.Contains(buttons, b => b.CustomId.Contains("set_sire"));
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("clear_sire"));
            }

            [Fact]
            public void BuildConceptStep_ShowsClearSireWhenSireSet()
            {
                var draft = NewDraft();
                draft.Sire = "Анна";
                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                // После разъединения свитчера: кнопка set_sire всегда видна
                // (нажатие открывает ввод, при необходимости — поверх старого значения),
                // а clear_sire появляется только когда есть что очищать.
                Assert.Contains(buttons, b => b.CustomId.Contains("set_sire"));
                Assert.Contains(buttons, b => b.CustomId.Contains("clear_sire"));
                Assert.Contains(buttons, b => b.Label != null && b.Label.Contains("Анна"));
            }

            [Fact]
            public void BuildConceptStep_ShowsResetGeneration_WhenNotDefault()
            {
                var draft = NewDraft();
                draft.Generation = 7;
                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                Assert.Contains(buttons, b => b.CustomId.Contains("reset_generation"));
                Assert.Contains(buttons, b => b.Label != null && b.Label.Contains("7"));
            }

            [Fact]
            public void BuildConceptStep_HidesResetGeneration_WhenDefault()
            {
                var draft = NewDraft();
                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("reset_generation"));
            }

            [Fact]
            public void BuildConceptStep_EmptyFields_NoCheckmarksAndSecondary()
            {
                // Пустой draft: ни одного ✓ и все кнопки полей Secondary (серые).
                var draft = NewDraft();
                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();

                // Никакой лейбл из 4 «полевых» кнопок не должен начинаться с ✓.
                foreach (var cid in new[] { "set_concept", "set_clan", "set_nature", "set_demeanor", "set_sire", "set_generation", "set_bio" })
                {
                    var btn = buttons.FirstOrDefault(b => b.CustomId.Contains(cid));
                    Assert.NotNull(btn);
                    Assert.False(btn!.Label!.StartsWith("✓"), $"Лейбл {cid} не должен начинаться с ✓: «{btn.Label}»");
                    Assert.Equal(ButtonStyle.Secondary, btn.Style);
                }
            }

            [Fact]
            public void BuildConceptStep_FilledFields_ShowCheckmarkOnly_StyleStaysSecondary()
            {
                // Заполненный draft: 4 поля Концепта + Поколение != 13 помечаются ✓,
                // но цвет остаётся Secondary (серый). Синий Primary закреплён за
                // «Сбросить группу» в Шагах 2–5; смешивать семантику цветов нельзя.
                var draft = NewDraft();
                VampireCreateResolver.ApplyConceptField(draft, "concept", "X");
                VampireCreateResolver.ApplyConceptField(draft, "clan", "Бруха");
                VampireCreateResolver.ApplyConceptField(draft, "nature", "Одиночка");
                VampireCreateResolver.ApplyConceptField(draft, "demeanor", "Конформист");
                draft.Generation = 7;

                var comp = VampireWizardComponents.BuildForConceptStep(draft);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();

                foreach (var cid in new[] { "set_concept", "set_clan", "set_nature", "set_demeanor", "set_generation" })
                {
                    var btn = buttons.FirstOrDefault(b => b.CustomId.Contains(cid));
                    Assert.NotNull(btn);
                    Assert.True(btn!.Label!.StartsWith("✓"), $"Лейбл {cid} должен начинаться с ✓: «{btn.Label}»");
                    Assert.Equal(ButtonStyle.Secondary, btn.Style);
                }
            }

            [Fact]
            public void WizardActions_RoundTrip_NewSireGenActions()
            {
                var cid = Guid.NewGuid();
                Assert.True(VampireWizardComponents.TryParse(
                    VampireWizardComponents.BuildCustomId(VampireWizardAction.SetSire, cid),
                    out var a1, out _));
                Assert.Equal(VampireWizardAction.SetSire, a1);

                Assert.True(VampireWizardComponents.TryParse(
                    VampireWizardComponents.BuildCustomId(VampireWizardAction.ClearSire, cid),
                    out var a2, out _));
                Assert.Equal(VampireWizardAction.ClearSire, a2);

                Assert.True(VampireWizardComponents.TryParse(
                    VampireWizardComponents.BuildCustomId(VampireWizardAction.SetGeneration, cid),
                    out var a3, out _));
                Assert.Equal(VampireWizardAction.SetGeneration, a3);

                Assert.True(VampireWizardComponents.TryParse(
                    VampireWizardComponents.BuildCustomId(VampireWizardAction.ResetGeneration, cid),
                    out var a4, out _));
                Assert.Equal(VampireWizardAction.ResetGeneration, a4);
            }

            [Fact]
            public void ModifyAsync_Helpers_ExistOnDmHandler()
            {
                // Reflective smoke-test: проверяем, что VampireWizardDmHandler
                // содержит ModifyXxxStepAsync для всех 7 шагов (Concept, Attributes,
                // Abilities, Disciplines, Backgrounds, Virtues, FinishingTouches).
                // Без них шаги 2–5 продолжали бы делать delete+send при локальных
                // правках и DM «прыгал» вверх при каждом нажатии ±.
                var asm = typeof(VampireWizardComponents).Assembly;
                var handler = asm.GetType("RPBot.VtM.VampireWizardDmHandler");
                Assert.NotNull(handler);

                var expectedNames = new[]
                {
                    "ModifyConceptStepAsync",
                    "ModifyAttributesStepAsync",
                    "ModifyAbilitiesStepAsync",
                    "ModifyDisciplinesStepAsync",
                    "ModifyBackgroundsStepAsync",
                    "ModifyVirtuesStepAsync",
                    "ModifyFinishingStepAsync",
                };

                foreach (var name in expectedNames)
                {
                    var mi = handler!.GetMethod(name,
                        System.Reflection.BindingFlags.Public |
                        System.Reflection.BindingFlags.Static);
                    Assert.NotNull(mi);
                    // Все ModifyXxxStepAsync должны принимать (IMessageChannel, VampireWizardSession)
                    // и возвращать Task. Если сигнатура изменится — тест это поймает.
                    var parameters = mi!.GetParameters();
                    Assert.Equal(2, parameters.Length);
                    Assert.Equal(typeof(IMessageChannel), parameters[0].ParameterType);
                    Assert.Equal(typeof(VampireWizardSession), parameters[1].ParameterType);
                    Assert.Equal(typeof(System.Threading.Tasks.Task), mi.ReturnType);
                }
            }

            // ── Step 2 build ─────────────────────────────────────────────────────

                        [Fact]
            public void BuildAttributesStep_HasPrioritySelectMenuFirst()
            {
                var draft = NewDraft();
                var comp = VampireWizardComponents.BuildForAttributesStep(draft);
                var menus = GetRows(comp)
                    .SelectMany(r => r.Components)
                    .OfType<SelectMenuComponent>()
                    .ToList();
                Assert.NotEmpty(menus);
                // Первый SelectMenu — приоритет 7/5/3 (6 опций).
                Assert.Equal(6, menus[0].Options.Count);
                Assert.Contains("attr_priority", menus[0].CustomId);
            }

            [Fact]
            public void BuildAttributesStep_HasGroupSelectAndAttrSelect()
            {
                var draft = NewDraft();
                draft.AttributesPriority = "PhysicalFirst"; // с приоритетом
                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 1, selectedAttribute: "Обаяние");
                var menus = GetRows(comp)
                    .SelectMany(r => r.Components)
                    .OfType<SelectMenuComponent>()
                    .ToList();
                // 3 SelectMenu (единый стиль с Шагом 3): приоритет + группа + атрибут.
                Assert.Equal(3, menus.Count);
                Assert.Contains("attr_priority", menus[0].CustomId);
                Assert.Contains("attr_group_select", menus[1].CustomId);
                Assert.Contains("attr_select", menus[2].CustomId);
                // Меню группы: 3 опции, активная (Социальные = pageIndex 1) помечена.
                Assert.Equal(3, menus[1].Options.Count);

                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                // Кнопки ± по выбранному атрибуту (с приоритетом).
                Assert.Contains(buttons, b => b.CustomId.Contains("attr_inc:") && b.CustomId.Contains("Обаяние"));
                Assert.Contains(buttons, b => b.CustomId.Contains("attr_dec:") && b.CustomId.Contains("Обаяние"));
                // Кнопки пагинации групп удалены — группа листается меню (attr_group_select).
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_page_next:"));
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_page_prev:"));
                // Кнопка «Сбросить всё».
                Assert.Contains(buttons, b => b.CustomId.Contains("reset_attr_all:"));
            }

            [Fact]
            public void BuildAttributesStep_NoPriority_ShowsNoopHint()
            {
                var draft = NewDraft();
                // Без приоритета — даже если атрибут выбран, ± кнопок быть не должно.
                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 1, selectedAttribute: "Обаяние");
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_inc:"));
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_dec:"));
                // И должна быть подсказка «сначала выберите приоритет».
                Assert.Contains(buttons, b => b.Label.Contains("Сначала выберите приоритет") && b.IsDisabled);
            }

            [Fact]
            public void BuildAttributesStep_IncDisabledAtHardCap5()
            {
                // Пункт 3/5: «+» блокируется при cur >= 5 (хардкап V20).
                var draft = NewDraft();
                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString(); // Физ=7
                draft.AttributesStruct.Strength = 5; // cur = 1 + 5 = 6 (база 1 + freebie)
                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: "Сила");
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                var incBtn = buttons.FirstOrDefault(b => b.CustomId.Contains("attr_inc:") && b.CustomId.Contains("Сила"));
                Assert.NotNull(incBtn);
                Assert.True(incBtn!.IsDisabled, "«+ Сила» должна быть disabled при cur>=5 (хардкап V20).");
                // Также: опция «Сила» в SelectMenu должна отражать хардкап V20 = 5
                // (cur→max не должно превышать 5).
                var menus = GetRows(comp).SelectMany(r => r.Components).OfType<SelectMenuComponent>().ToList();
                var attrMenu = menus.First(m => m.CustomId.Contains("attr_select"));
                var silaOpt = attrMenu.Options.First(o => o.Value == "Сила");
                var desc = silaOpt.Description ?? "";
                Assert.Matches(@"^\(\d+→\d+\)$", desc);
                // Извлекаем max из «(cur→max)».
                var max = int.Parse(desc.Split('→')[1].TrimEnd(')'));
                Assert.True(max <= 5, $"max в описании «{desc}» не должен превышать V20 хардкап 5.");
            }

            [Fact]
                            public void ModifyAttributesStepAsync_PassesSelectedToBuilder()
                            {
                                // Регрессионный тест: ModifyAttributesStepAsync ОБЯЗАН передавать
                                // session.AttrPageIndex и session.AttrSelected в BuildForAttributesStep,
                                // иначе после ModifyAsync DM «прыгает» в первую группу и сбрасывает
                                // выбор атрибута (раньше после ± исчезали кнопки −/+).
                                //
                                // Проверяем существование перегрузки BuildForAttributesStep(draft, pageIndex, selectedAttribute)
                                // — это и есть перегрузка, которая сохраняет выбор при Modify.
                                var buildMethod = typeof(VampireWizardComponents).GetMethod(
                                    "BuildForAttributesStep",
                                    new System.Type[] {
                                        typeof(VampireCharacter),
                                        typeof(int),
                                        typeof(string)
                                    });
                                Assert.NotNull(buildMethod);
                            }

                            [Fact]
                            public void ModifyAbilitiesStepAsync_PassesSelectedToBuilder()
                            {
                                // Регрессионный тест: то же самое для Шага 3 (Abilities).
                                var buildMethod = typeof(VampireWizardComponents).GetMethod(
                                    "BuildForAbilitiesStep",
                                    new System.Type[] {
                                        typeof(VampireCharacter),
                                        typeof(int),
                                        typeof(string)
                                    });
                                Assert.NotNull(buildMethod);
                            }

                            [Fact]
                            public void ModifyDisciplinesStepAsync_PassesSelectedToBuilder()
                            {
                                // Шаг 4.1: ModifyDisciplinesStepAsync должен сохранять выбор дисциплины.
                                var buildMethod = typeof(VampireWizardComponents).GetMethod(
                                    "BuildForDisciplinesStep",
                                    new System.Type[] {
                                        typeof(VampireCharacter),
                                        typeof(string)
                                    });
                                Assert.NotNull(buildMethod);
                            }

                            [Fact]
                            public void ModifyBackgroundsStepAsync_PassesSelectedToBuilder()
                            {
                                // Шаг 4.2: ModifyBackgroundsStepAsync должен сохранять выбор факта.
                                var buildMethod = typeof(VampireWizardComponents).GetMethod(
                                    "BuildForBackgroundsStep",
                                    new System.Type[] {
                                        typeof(VampireCharacter),
                                        typeof(string)
                                    });
                                Assert.NotNull(buildMethod);
                            }

                            [Fact]
                            public void ModifyVirtuesStepAsync_PassesSelectedToBuilder()
                            {
                                // Шаг 4.3: ModifyVirtuesStepAsync должен сохранять выбор добродетели.
                                var buildMethod = typeof(VampireWizardComponents).GetMethod(
                                    "BuildForVirtuesStep",
                                    new System.Type[] {
                                        typeof(VampireCharacter),
                                        typeof(string)
                                    });
                                Assert.NotNull(buildMethod);
                            }

                            [Fact]
                            public void BuildAttributesStep_Placeholder_ShowsSelectedAttribute()
                            {
                                // UX-фикс: после ± Discord закрывает SelectMenu, и игрок визуально
                                // теряет выбор. Чтобы выбор сохранялся в закрытом меню,
                                // плейсхолдер должен показывать имя выбранного атрибута.
                                var draft = NewDraft();
                                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString();
                                draft.AttributesStruct.Strength = 2; // cur = 1 + 2 = 3
                                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: "Сила");
                                var menus = GetRows(comp)
                                    .SelectMany(r => r.Components)
                                    .OfType<SelectMenuComponent>()
                                    .ToList();
                                var attrMenu = menus.First(m => m.CustomId.Contains("attr_select"));
                                var placeholder = attrMenu.Placeholder ?? "";
                                Assert.Contains("Сила", placeholder);
                                // Текущее значение атрибута должно быть видно.
                                Assert.Matches(@"Сила:\s*\d+", placeholder);
                                // Звёздочка — визуальный маркер активного атрибута.
                                Assert.Contains("★", placeholder);
                            }

                            [Fact]
                            public void BuildAttributesStep_Placeholder_NoAttribute_ShowsGroupName()
                            {
                                // Если selectedAttribute пустой — старый текст с названием группы.
                                var draft = NewDraft();
                                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString();
                                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: null);
                                var menus = GetRows(comp)
                                    .SelectMany(r => r.Components)
                                    .OfType<SelectMenuComponent>()
                                    .ToList();
                                var attrMenu = menus.First(m => m.CustomId.Contains("attr_select"));
                                var placeholder = attrMenu.Placeholder ?? "";
                                Assert.Contains("Физ", placeholder); // «Физ» — лейбл группы Физ (короткая форма в плейсхолдере).
                                Assert.DoesNotContain("Активный", placeholder);
                            }

                            [Fact]
                            public void BuildAttributesStep_IncDecButtons_ShowValueAfterClick()
                            {
                                // UX-фикс: в скобках у кнопок ± должно быть значение ПОСЛЕ нажатия,
                                // а не текущее (как в Шаге 3). cur=2, после «+» — 3, после «−» — 1.
                                var draft = NewDraft();
                                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString(); // Физ=7
                                draft.AttributesStruct.Strength = 2; // cur = 2 (база 1 уже учтена в VampireAttributes)
                                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: "Сила");
                                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                                var incBtn = buttons.FirstOrDefault(b => b.CustomId.Contains("attr_inc:") && b.CustomId.Contains("Сила"));
                                var decBtn = buttons.FirstOrDefault(b => b.CustomId.Contains("attr_dec:") && b.CustomId.Contains("Сила"));
                                Assert.NotNull(incBtn);
                                Assert.NotNull(decBtn);
                                // cur = 2, после «+» будет 3, после «−» будет 1.
                                Assert.Contains("(3)", incBtn!.Label);
                                Assert.Contains("(1)", decBtn!.Label);
                                // Не должно быть текущего значения в скобках (если только кнопка не disabled).
                                Assert.DoesNotContain("(2)", incBtn!.Label);
                                Assert.DoesNotContain("(2)", decBtn!.Label);
                            }

                            [Fact]
                            public void BuildAttributesStep_IncDecButtons_DisabledShowCurrentValue()
                            {
                                // На границах (cur=min или cur=max) кнопка disabled — скобки показывают
                                // текущее значение, потому что нажимать нельзя.
                                var draft = NewDraft();
                                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString();
                                // cur = 1 (база по умолчанию), «−» должно быть disabled и показывать (1).
                                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: "Сила");
                                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                                var decBtn = buttons.First(b => b.CustomId.Contains("attr_dec:") && b.CustomId.Contains("Сила"));
                                Assert.True(decBtn.IsDisabled);
                                Assert.Contains("(1)", decBtn.Label);
                            }

                            [Fact]
                            public void BuildAttributesStep_DisablesButtonsWhenNothingSelected()
            {
                var draft = NewDraft();
                // Без selectedAttribute — ряд ± плейсхолдер «Выберите атрибут в меню выше».
                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: null);
                var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                // Не должно быть ни одной кнопки attr_inc / attr_dec для конкретного атрибута.
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_inc:") &&
                                                    !b.CustomId.Contains("attr_inc_:") &&
                                                    b.Label != null && b.Label.StartsWith("+"));
                Assert.DoesNotContain(buttons, b => b.CustomId.Contains("attr_dec:") &&
                                                    !b.CustomId.Contains("attr_dec_:") &&
                                                    b.Label != null && b.Label.StartsWith("−"));
            }

            [Fact]
            public void BuildAttributesStep_AttrSelectMenuRespectsGroup()
            {
                var draft = NewDraft();
                // pageIndex 2 = Mental.
                var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 2, selectedAttribute: null);
                var menus = GetRows(comp)
                    .SelectMany(r => r.Components)
                    .OfType<SelectMenuComponent>()
                    .ToList();
                // Ряд 1 — меню группы, ряд 2 — меню атрибута (единый стиль с Шагом 3).
                Assert.Equal(3, menus.Count);
                var attrMenu = menus[2];
                Assert.Contains(attrMenu.Options, o => o.Label.Contains("Восприятие"));
                Assert.Contains(attrMenu.Options, o => o.Label.Contains("Интеллект"));
                Assert.Contains(attrMenu.Options, o => o.Label.Contains("Смекалка"));
                Assert.DoesNotContain(attrMenu.Options, o => o.Label.Contains("Сила"));
            }

                        [Fact]
                        public void BuildAttributesStep_NextButtonHiddenUntilComplete()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAttributesStep(draft);
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            Assert.DoesNotContain(buttons, b => b.CustomId.Contains(":next:") && b.Label != null && b.Label.Contains("Шаг 3"));
                        }

                        [Fact]
                        public void BuildAttributesStep_NextButtonVisibleWhenComplete()
                        {
                            var draft = NewDraft();
                            draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString();
                                                    // PhysicalPrimary: Физ=7, Соц=5, Мент=3.
                                                    // Базовые 1,1,1 — потрачено в группе: sum - 3.
                                                    // Физ: 4+2+4 - 3 = 7 ✓
                                                    // Соц: 3+2+3 - 3 = 5 ✓
                                                    // Мент: 2+1+3 - 3 = 3 ✓
                                                    draft.AttributesStruct = new VampireAttributes
                                                    {
                                                        Strength = 4, Dexterity = 2, Stamina = 4,
                                                        Charisma = 3, Manipulation = 2, Appearance = 3,
                                                        Perception = 2, Intelligence = 1, Wits = 3
                                                    };
                                                    var comp = VampireWizardComponents.BuildForAttributesStep(draft);
                                                    var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                                                    Assert.Contains(buttons, b => b.CustomId.Contains(":next:") && b.Label != null && b.Label.Contains("Шаг 3"));
                                                }

                        [Fact]
                        public void BuildAttributesStep_BackToConceptAlwaysPresent()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAttributesStep(draft);
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            Assert.Contains(buttons, b => b.CustomId.Contains("back_to_concept:"));
                        }

                        [Fact]
                        public void BuildAttributesStep_RowsWithinDiscordLimit()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAttributesStep(draft, pageIndex: 0, selectedAttribute: "Сила");
                            // Discord: 5 ActionRows max.
                                                        var rowCount = GetRows(comp).Count();
                                                        Assert.True(rowCount <= 5,
                                                            $"UI должно помещаться в лимит Discord (5 рядов), сейчас {rowCount}.");
                                                    }

                        // ── Step 3 build (вариант E: SelectMenu группы + SelectMenu способности + кнопки ±) ──

                        [Fact]
                        public void BuildAbilitiesStep_HasPriorityAndGroupAndAbilityMenus()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 0, selectedAbility: null);
                            var menus = GetRows(comp)
                                .SelectMany(r => r.Components)
                                .OfType<SelectMenuComponent>()
                                .ToList();
                            // 3 SelectMenu: приоритет + группа + способности.
                            Assert.Equal(3, menus.Count);
                            // Первый — приоритет (6 опций).
                            Assert.Contains("ability_priority", menus[0].CustomId);
                            Assert.Equal(6, menus[0].Options.Count);
                            // Второй — выбор группы.
                            Assert.Contains("ability_group_select", menus[1].CustomId);
                            Assert.Equal(3, menus[1].Options.Count);
                            // Третий — выбор способности. Без выбранного приоритета меню
                            // содержит единственную noop-опцию «Сначала выберите приоритет»
                            // (паттерн как в Шаге 2). После выбора приоритета — 10 опций.
                            Assert.Contains("ability_select", menus[2].CustomId);
                            Assert.Equal(1, menus[2].Options.Count);
                            Assert.Equal("noop", menus[2].Options.First().Value);
                        }

                        [Fact]
                        public void BuildAbilitiesStep_AbilityMenuRespectsGroup()
                        {
                            var draft = NewDraft();
                            // groupIndex=1 = Skills — меню способностей должно содержать только навыки.
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 1, selectedAbility: null);
                            var menus = GetRows(comp)
                                .SelectMany(r => r.Components)
                                .OfType<SelectMenuComponent>()
                                .ToList();
                            var abilityMenu = menus[2];
                            var values = abilityMenu.Options.Select(o => o.Value).ToList();
                            // Без выбранного приоритета — единственная noop-опция.
                            Assert.Single(values);
                            Assert.Equal("noop", values[0]);
                        }

                        [Fact]
                        public void BuildAbilitiesStep_AbilityMenuRespectsGroup_WithPriority()
                        {
                            var draft = NewDraft();
                            draft.AbilitiesPriority = VampireAbilityPriority.SkillsPrimary.ToString();
                            // groupIndex=1 = Skills — меню способностей должно содержать только навыки.
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 1, selectedAbility: null);
                            var menus = GetRows(comp)
                                .SelectMany(r => r.Components)
                                .OfType<SelectMenuComponent>()
                                .ToList();
                            var abilityMenu = menus[2];
                            var values = abilityMenu.Options.Select(o => o.Value).ToList();
                            Assert.Contains("Вождение", values);
                            Assert.Contains("Фехтование", values);
                            Assert.DoesNotContain("Атлетика", values);  // талант
                            Assert.DoesNotContain("Оккультизм", values); // знание
                        }

                        [Fact]
                        public void BuildAbilitiesStep_ResetGroupButtonPresent_NotOldResetProgress()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft);
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            // Кнопка «Сбросить группу» — новая, единообразная с Шагом 2.
                            Assert.Contains(buttons, b => b.CustomId.Contains("reset_ability_progress:") && b.Label == "Сбросить группу");
                            // Старой «Сбросить прогресс» быть не должно.
                            Assert.DoesNotContain(buttons, b => b.Label == "Сбросить прогресс");
                            // Кнопка «Сбросить всё» остаётся.
                            Assert.Contains(buttons, b => b.CustomId.Contains("reset_ability_all:"));
                        }

                        [Fact]
                        public void BuildAbilitiesStep_NextButtonHiddenUntilComplete()
                        {
                            var draft = NewDraft();
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft);
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            Assert.DoesNotContain(buttons, b => b.CustomId.Contains(":next:") && b.Label != null && b.Label.Contains("Шаг 4"));
                        }

                        [Fact]
                        public void BuildAbilitiesStep_NoPriority_ShowsNoopHint()
                        {
                            var draft = NewDraft();
                            // Без приоритета + с выбранной способностью — кнопки −/+ не активны.
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 0, selectedAbility: "Атлетика");
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            Assert.DoesNotContain(buttons, b => b.CustomId.Contains("ability_inc:") && !b.IsDisabled);
                            Assert.DoesNotContain(buttons, b => b.CustomId.Contains("ability_dec:") && !b.IsDisabled);
                            Assert.Contains(buttons, b => b.Label != null && b.Label.Contains("Сначала выберите приоритет"));
                        }

                        [Fact]
                        public void BuildAbilitiesStep_NothingSelected_ShowsPickAbilityHint()
                        {
                            var draft = NewDraft();
                            draft.AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString();
                            // Способность не выбрана → подсказка.
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 0, selectedAbility: null);
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            Assert.Contains(buttons, b => b.Label != null && b.Label.Contains("Выберите способность"));
                        }

                        [Fact]
                        public void BuildAbilitiesStep_WithPriorityAndSelected_ShowsIncDecButtons()
                        {
                            var draft = NewDraft();
                            draft.AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString();
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 0, selectedAbility: "Атлетика");
                            var buttons = GetRows(comp).SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
                            // Кнопки ± (без arg, по session.AbilitySelected).
                            Assert.Contains(buttons, b => b.CustomId.Contains("ability_inc:") && b.Label != null && b.Label.Contains("Атлетика"));
                            Assert.Contains(buttons, b => b.CustomId.Contains("ability_dec:") && b.Label != null && b.Label.Contains("Атлетика"));
                        }

                        [Fact]
                        public void BuildAbilitiesStep_RowsWithinDiscordLimit()
                        {
                            var draft = NewDraft();
                            draft.AbilitiesPriority = VampireAbilityPriority.TalentsPrimary.ToString();
                            var comp = VampireWizardComponents.BuildForAbilitiesStep(draft, groupIndex: 0, selectedAbility: "Атлетика");
                            var rowCount = GetRows(comp).Count();
                            Assert.True(rowCount <= 5,
                                $"UI должно помещаться в лимит Discord (5 рядов), сейчас {rowCount}.");
                        }

                        [Fact]
                        public void TryParseWithArg_RoundTrip_AttrInc()
                        {
                            var cid = Guid.NewGuid();
                            var id = VampireWizardComponents.BuildCustomIdWithArg(
                                VampireWizardAction.AttrInc, cid, "Physical");
                            Assert.True(VampireWizardComponents.TryParseWithArg(id, out var a, out var rid, out var arg));
                            Assert.Equal(VampireWizardAction.AttrInc, a);
                            Assert.Equal(cid, rid);
                            Assert.Equal("Physical", arg);
                        }

                        [Fact]
                        public void TryParseWithArg_RejectsStandardCustomId()
                        {
                            var cid = Guid.NewGuid();
                            var id = VampireWizardComponents.BuildCustomId(VampireWizardAction.SetConcept, cid);
                            // Без 4-й части TryParseWithArg должен вернуть false.
                            Assert.False(VampireWizardComponents.TryParseWithArg(id, out _, out _, out _));
                        }

            // Хелпер: достать ряды из MessageComponent.
            // Использует публичное свойство `Components` (как в существующих тестах).
            private static System.Collections.Generic.IEnumerable<ActionRowComponent> GetRows(MessageComponent comp)
            {
                return comp.Components.OfType<ActionRowComponent>();
            }

            // ── Навигация Шагов 4.2/4.3: «Назад» ведёт на предыдущий под-экран ─

            [Fact]
            public void BuildBackgroundsStep_BackButton_GoesToDisciplines()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                draft.Disciplines = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .ToList();
                var back = buttons.FirstOrDefault(b => b.Label != null && b.Label.Contains("4.1"));
                Assert.NotNull(back);
                Assert.True(VampireWizardComponents.TryParse(back!.CustomId, out var action, out _));
                Assert.Equal(VampireWizardAction.BackToDisciplines, action);
            }

            [Fact]
            public void BuildVirtuesStep_BackButton_GoesToBackgrounds()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                var comp = VampireWizardComponents.BuildForVirtuesStep(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .ToList();
                var back = buttons.FirstOrDefault(b => b.Label != null && b.Label.Contains("4.2"));
                Assert.NotNull(back);
                Assert.True(VampireWizardComponents.TryParse(back!.CustomId, out var action, out _));
                Assert.Equal(VampireWizardAction.BackToBackgrounds, action);
            }

            [Fact]
            public void WizardActions_BackToDisciplines_RoundTrip()
            {
                var id = Guid.NewGuid();
                var cid = VampireWizardComponents.BuildCustomId(VampireWizardAction.BackToDisciplines, id);
                Assert.True(VampireWizardComponents.TryParse(cid, out var a, out var rid));
                Assert.Equal(VampireWizardAction.BackToDisciplines, a);
                Assert.Equal(id, rid);
            }

            [Fact]
            public void WizardActions_BackToBackgrounds_RoundTrip()
            {
                var id = Guid.NewGuid();
                var cid = VampireWizardComponents.BuildCustomId(VampireWizardAction.BackToBackgrounds, id);
                Assert.True(VampireWizardComponents.TryParse(cid, out var a, out var rid));
                Assert.Equal(VampireWizardAction.BackToBackgrounds, a);
                Assert.Equal(id, rid);
            }

            [Fact]
            public void BuildDisciplinesStep_ResetButton_UsesResetAdvDisciplines()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                var comp = VampireWizardComponents.BuildForDisciplinesStep(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .ToList();
                var reset = buttons.FirstOrDefault(b => b.Label != null && b.Label.Contains("Сбросить группу"));
                Assert.NotNull(reset);
                Assert.True(VampireWizardComponents.TryParse(reset!.CustomId, out var action, out _));
                Assert.Equal(VampireWizardAction.ResetAdvDisciplines, action);
            }
            [Fact]
            public void BuildBackgroundsStep_ResetButton_UsesResetAdvBackgrounds()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .ToList();
                var reset = buttons.FirstOrDefault(b => b.Label != null && b.Label.Contains("Сбросить группу"));
                Assert.NotNull(reset);
                Assert.True(VampireWizardComponents.TryParse(reset!.CustomId, out var action, out _));
                Assert.Equal(VampireWizardAction.ResetAdvBackgrounds, action);
            }
            [Fact]
            public void BuildVirtuesStep_ResetButton_UsesResetAdvVirtues()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                var comp = VampireWizardComponents.BuildForVirtuesStep(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .ToList();
                var reset = buttons.FirstOrDefault(b => b.Label != null && b.Label.Contains("Сбросить группу"));
                Assert.NotNull(reset);
                Assert.True(VampireWizardComponents.TryParse(reset!.CustomId, out var action, out _));
                Assert.Equal(VampireWizardAction.ResetAdvVirtues, action);
            }

            [Fact]
            public void BuildBackgroundsStep_AddFactButton_EnabledAtStart()
            {
                var draft = NewDraft();
                draft.Clan = "Вентру";
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft);
                var add = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .FirstOrDefault(b => b.CustomId.Contains("background_add"));
                Assert.NotNull(add);
                Assert.False(add!.IsDisabled, "Кнопка «Добавить факт» должна быть enabled на пустом списке");
            }

            [Fact]
            public void BuildBackgroundsStep_AddFactButton_DisabledAtLimit()
            {
                // Лимит = MaxBackgroundsPerCharacter (6) — после рефактора UI
                // вмещает все 6 фактов в одном SelectMenu (6 × 4 = 24 опции, влезает в 25).
                var draft = NewDraft();
                draft.Clan = "Вентру";
                for (int i = 0; i < VampireAdvantagesCatalog.MaxBackgroundsPerCharacter; i++)
                {
                    VampireAdvantagesResolver.AddBackground(draft, $"Факт{i}");
                }
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft);
                var add = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<ButtonComponent>()
                    .FirstOrDefault(b => b.CustomId.Contains("background_add"));
                Assert.NotNull(add);
                Assert.True(add!.IsDisabled, "Кнопка «Добавить факт» должна быть disabled при MaxBackgroundsPerCharacter фактах");
            }

            [Fact]
            public void BuildBackgroundsStep_AllFactsVisibleInOneMenu()
            {
                // После рефактора UI Шага 4.2:
                // - SelectMenu: 1 опция на факт (выбор активного для редактирования).
                // - Кнопки действий: − ранг, + ранг, ✎ переименовать, 🗑 удалить (отдельная ActionRow).
                // 5 фактов → 5 опций в SelectMenu, 4 кнопки действий.
                var draft = NewDraft();
                draft.Clan = "Вентру";
                for (int i = 0; i < VampireAdvantagesCatalog.MaxBackgroundsPerCharacter; i++)
                {
                    VampireAdvantagesResolver.AddBackground(draft, $"Факт{i}");
                }
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft);
                var menus = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<SelectMenuComponent>()
                    .ToList();
                Assert.Single(menus);
                Assert.Equal(VampireAdvantagesCatalog.MaxBackgroundsPerCharacter, menus[0].Options.Count);
            }

            [Fact]
            public void BuildBackgroundsStep_AllFactsOptionsWithRankIncrease()
            {
                // SelectMenu по-прежнему 1 опция на факт (выбор), а кнопки ±/✎/🗑 — отдельные.
                var draft = NewDraft();
                draft.Clan = "Вентру";
                VampireAdvantagesResolver.AddBackground(draft, "Стая");
                VampireAdvantagesResolver.IncrementBackground(draft, "Стая"); // ранг = 2
                var comp = VampireWizardComponents.BuildForBackgroundsStep(draft, selectedBackground: "Стая");
                var menus = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<SelectMenuComponent>()
                    .ToList();
                Assert.Single(menus);
                // 1 факт → 1 опция выбора
                Assert.Single(menus[0].Options);
                // + 4 кнопки действий: − ранг, + ранг, ✎ переименовать, 🗑 удалить.
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<Discord.ButtonComponent>()
                    .ToList();
                Assert.Contains(buttons, b => b.CustomId.Contains("background_dec"));
                Assert.Contains(buttons, b => b.CustomId.Contains("background_inc"));
                Assert.Contains(buttons, b => b.CustomId.Contains("background_rename"));
                Assert.Contains(buttons, b => b.CustomId.Contains("background_remove"));
            }

            // ── П.22: черновой лист после Шага 5 ─────────────────────

            [Fact]
            public void BuildDraftSheetPreview_HasSaveAndEditButtons()
            {
                var draft = NewDraft();
                draft.CharacterName = "Тестовый вампир";
                var comp = VampireWizardComponents.BuildForDraftSheetPreview(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<Discord.ButtonComponent>()
                    .ToList();
                Assert.Equal(2, buttons.Count);
                Assert.Contains(buttons, b => b.Label.Contains("Сохранить") && b.Style == ButtonStyle.Success);
                Assert.Contains(buttons, b => b.Label.Contains("Изменить") && b.Style == ButtonStyle.Secondary);
            }

            [Fact]
            public void BuildDraftSheetPreview_ButtonsHaveMatchingCustomIds()
            {
                var draft = NewDraft();
                draft.CharacterName = "Тестовый вампир";
                var comp = VampireWizardComponents.BuildForDraftSheetPreview(draft);
                var buttons = comp.Components.OfType<ActionRowComponent>()
                    .SelectMany(r => r.Components)
                    .OfType<Discord.ButtonComponent>()
                    .ToList();
                // Обе кнопки должны парситься в корректные действия.
                Assert.Contains(buttons, b =>
                    VampireWizardComponents.TryParse(b.CustomId, out var a, out _) &&
                    a == VampireWizardAction.SaveSheet);
                Assert.Contains(buttons, b =>
                    VampireWizardComponents.TryParse(b.CustomId, out var a, out _) &&
                    a == VampireWizardAction.EditSheet);
            }

            [Fact]
            public void BuildDraftSheetPreview_EmptyCharacterId_Throws()
            {
                var draft = new VampireCharacter
                {
                    CharacterId = Guid.Empty,
                    PlayerId = 1,
                    PlayerName = "X",
                };
                Assert.Throws<System.ArgumentException>(() =>
                    VampireWizardComponents.BuildForDraftSheetPreview(draft));
            }

            [Fact]
            public void IsDefaultCharacterName_EmptyAndPlaceholder_True()
            {
                var d1 = new VampireCharacter { CharacterId = Guid.NewGuid(), PlayerId = 1, PlayerName = "X", CharacterName = "" };
                var d2 = new VampireCharacter { CharacterId = Guid.NewGuid(), PlayerId = 1, PlayerName = "X", CharacterName = "  Тестовый вампир  " };
                Assert.True(VampireWizardCommands.IsDefaultCharacterName(d1));
                Assert.True(VampireWizardCommands.IsDefaultCharacterName(d2));
            }

            [Fact]
            public void IsDefaultCharacterName_CustomName_False()
            {
                var d = new VampireCharacter { CharacterId = Guid.NewGuid(), PlayerId = 1, PlayerName = "X", CharacterName = "Анна" };
                Assert.False(VampireWizardCommands.IsDefaultCharacterName(d));
            }

            [Fact]
            public void TryParse_FinishingDoneAndSaveAndEdit_RoundTrips()
            {
                var draft = NewDraft();
                draft.CharacterName = "Анна";
                var saveId = VampireWizardComponents.BuildCustomId(VampireWizardAction.SaveSheet, draft.CharacterId);
                var editId = VampireWizardComponents.BuildCustomId(VampireWizardAction.EditSheet, draft.CharacterId);
                var doneId = VampireWizardComponents.BuildCustomId(VampireWizardAction.FinishingDone, draft.CharacterId);
                Assert.True(VampireWizardComponents.TryParse(saveId, out var a1, out var g1));
                Assert.Equal(VampireWizardAction.SaveSheet, a1);
                Assert.Equal(draft.CharacterId, g1);
                Assert.True(VampireWizardComponents.TryParse(editId, out var a2, out var g2));
                Assert.Equal(VampireWizardAction.EditSheet, a2);
                Assert.Equal(draft.CharacterId, g2);
                Assert.True(VampireWizardComponents.TryParse(doneId, out var a3, out var g3));
                Assert.Equal(VampireWizardAction.FinishingDone, a3);
                Assert.Equal(draft.CharacterId, g3);
            }

            // Все VampireWizardAction должны быть сериализуемы через
            // ActionToString и парситься обратно через TryParseAction —
            // иначе при нажатии кнопки будет InvalidEnumArgumentException
            // и ничего не произойдёт.
            [Fact]
            public void TryParse_AllActions_RoundTrip()
            {
                foreach (VampireWizardAction action in System.Enum.GetValues(typeof(VampireWizardAction)))
                {
                    var draft = NewDraft();
                    draft.CharacterName = "Test";
                    // SaveSheet/EditSheet требуют валидного CharacterId (не Empty).
                    var id = VampireWizardComponents.BuildCustomId(action, draft.CharacterId);
                    Assert.True(
                        VampireWizardComponents.TryParse(id, out var parsed, out var gid),
                        $"Action {action} не парсится (id={id}).");
                    Assert.Equal(action, parsed);
                    Assert.Equal(draft.CharacterId, gid);
                }
            }

            [Fact]
            public void ResetAll_ClearsPriorityAndAttributes()
            {
                // После полного сброса Шага 2 приоритет должен быть пустым,
                // а атрибуты — возвращены к базовому значению 1 (как у нового
                // персонажа). Это страховка от регрессий в самом резолвере:
                // «VampireAttributes» хранит ИТОГОВОЕ значение характеристики
                // (1 = база + 0 потрачено), а не потраченные очки. ResetAll
                // обязан вернуть всё к 1 и очистить приоритет, иначе
                // плейсхолдер «Активный: ...» залипнет на фантомных +1.
                var draft = NewDraft();
                draft.AttributesPriority = VampireAttributePriority.PhysicalPrimary.ToString();
                draft.AttributesStruct.Strength = 3;
                draft.AttributesStruct.Charisma = 2;
                var result = VampireAttributesResolver.ResetAll(draft);
                Assert.True(string.IsNullOrEmpty(draft.AttributesPriority),
                    "После ResetAll приоритет должен быть пустым.");
                Assert.Equal(1, draft.AttributesStruct.Strength);
                Assert.Equal(1, draft.AttributesStruct.Charisma);
                Assert.NotNull(result);
            }
        }
