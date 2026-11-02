using System;
using System.Collections.Generic;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты блока G: NPC-визард (текстовый разбор <see cref="VampireNpcWizardParser"/>,
/// дефолты <see cref="VampireNpcWizardSession"/>, реестр сессий).
/// Упрощённый визард БЕЗ капов/порогов (решение владельца) — значения выше
/// книжных 5 принимаются до sanity-потолка 10.
/// </summary>
public class VampireNpcWizardTests
{
    private static VampireNpcWizardSession NewSession() => new();

    // ── Шаг 1: имя / клан / био ──────────────────────────────────────

    [Fact]
    public void Concept_NameClanBio_Parsed()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Маркус\nБруха\nСтарый вор из трактов.", out var name, out var clan, out var bio);
        Assert.Null(err);
        Assert.Equal("Маркус", name);
        Assert.Equal("Бруха", clan);
        Assert.Equal("Старый вор из трактов.", bio);
    }

    [Fact]
    public void Concept_NameOnly_NoClanNoBio()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Себастьян", out var name, out var clan, out var bio);
        Assert.Null(err);
        Assert.Equal("Себастьян", name);
        Assert.Null(clan);
        Assert.Null(bio);
    }

    [Fact]
    public void Concept_UnknownSecondLine_GoesToBio()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Илона\nСмотрительница доков", out var name, out var clan, out var bio);
        Assert.Null(err);
        Assert.Equal("Илона", name);
        Assert.Equal("", clan);
        Assert.Equal("Смотрительница доков", bio);
    }

    [Fact]
    public void Concept_NoClanMarker_EmptyClan()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Прах\nбез клана", out var name, out var clan, out var bio);
        Assert.Null(err);
        Assert.Equal("", clan);
        Assert.Null(bio);
    }

    [Fact]
    public void Concept_EmptyText_ReturnsError()
    {
        var err = VampireNpcWizardParser.ParseConcept("\n\n", out _, out _, out _);
        Assert.NotNull(err);
        Assert.Contains("имя", err!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Concept_TooLongName_ReturnsError()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            new string('Ж', VampireNpcWizardParser.MaxNameLength + 1), out _, out _, out _);
        Assert.NotNull(err);
        Assert.Contains("100", err!);
    }

    [Fact]
    public void Concept_ClanCaseInsensitive_Canon()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Тень\nбруха", out _, out var clan, out _);
        Assert.Null(err);
        Assert.Equal("Бруха", clan);
    }

    // ── Характеристики / способности / дисциплины ────────────────────

    [Fact]
    public void List_ThreeDelimiters_AllParsed()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Сила 4\nЛовкость: 2, Выносливость=3",
            VampireParameterCatalog.Physical, false, parsed);
        Assert.False(parsed.HasErrors,
            $"ERRORS=[{string.Join(" | ", parsed.Errors)}] ITEMS=[{string.Join(" | ", parsed.Items)}]");
        Assert.Equal(
            new[] { ("Сила", 4), ("Ловкость", 2), ("Выносливость", 3) },
            parsed.Items);
    }

    [Fact]
    public void List_UnknownName_RejectedAgainstCatalog()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Могущество 3", VampireParameterCatalog.Physical, false, parsed);
        Assert.True(parsed.HasErrors);
        Assert.Empty(parsed.Items);
        Assert.Contains("не из каталога", parsed.Errors[0]);
    }

    [Fact]
    public void List_NoCapTenAllowed_ElevenRejected()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Сила 10", VampireParameterCatalog.Physical, false, parsed);
        Assert.False(parsed.HasErrors);

        var over = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Сила 11", VampireParameterCatalog.Physical, false, over);
        Assert.True(over.HasErrors);
        Assert.Contains("от 0 до 10", over.Errors[0]);
    }

    [Fact]
    public void List_AllowUnknownNames_KeepsRawName()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Тьма 2", VampireParameterCatalog.AllDisciplines, true, parsed);
        Assert.False(parsed.HasErrors);
        Assert.Equal(new[] { ("Тьма", 2) }, parsed.Items);
    }

    [Fact]
    public void List_UnknownDisciplineRejected_WhenStrict()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Сумрак 2", VampireParameterCatalog.AllDisciplines, false, parsed);
        Assert.True(parsed.HasErrors);
    }

    [Fact]
    public void List_TokenWithoutValue_GoesToErrors()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseIntoList(
            "Сила", VampireParameterCatalog.Physical, false, parsed);
        Assert.True(parsed.HasErrors);
        Assert.Contains("не понял", parsed.Errors[0]);
    }

    // ── Достоинства / изъяны ─────────────────────────────────────────

    [Fact]
    public void MeritsFlaws_ArbitraryNames_Range0to10()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseMeritsFlaws("Хороший слух 1\nУжасная репутация=2", parsed);
        Assert.False(parsed.HasErrors);
        Assert.Equal(
            new[] { ("Хороший слух", 1), ("Ужасная репутация", 2) },
            parsed.Items);

        var over = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseMeritsFlaws("Легендарное 11", over);
        Assert.True(over.HasErrors);
        Assert.Contains("от 0 до 10", over.Errors[0]);
    }

    [Fact]
    public void MeritsFlaws_TooLongName_Rejected()
    {
        var parsed = new VampireNpcParsedList();
        VampireNpcWizardParser.ParseMeritsFlaws(
            new string('Д', VampireNpcWizardParser.MaxNameLength + 1) + " 1", parsed);
        Assert.True(parsed.HasErrors);
        Assert.Empty(parsed.Items);
    }

    // ── Состояние ────────────────────────────────────────────────────

    [Fact]
    public void State_AllFields_Parsed()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState(
            "воля 6\nточки воли 3\nголод 2\nчеловечность 5\nопыт 12\n" +
            "совесть 2\nсамоконтроль 4\nсмелость 3", parsed);
        Assert.False(parsed.HasErrors);
        Assert.Equal(6, parsed.Willpower);
        Assert.Equal(3, parsed.WillpowerPoints);
        Assert.Equal(2, parsed.Hunger);
        Assert.Equal(5, parsed.Humanity);
        Assert.Equal(12, parsed.Experience);
        Assert.Equal(2, parsed.Conscience);
        Assert.Equal(4, parsed.SelfControl);
        Assert.Equal(3, parsed.Courage);
    }

    [Fact]
    public void State_SamokontrolAlias_MapsToSelfControl()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("самоконтроль 5", parsed);
        Assert.False(parsed.HasErrors);
        Assert.Equal(5, parsed.SelfControl);
    }

    [Fact]
    public void State_HealthKinds_Parsed()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState(
            "здоровье лёгкий 2\nздоровье: губительный 1", parsed);
        Assert.False(parsed.HasErrors);
        Assert.Equal(2, parsed.HealthNonLethal);
        Assert.Equal(1, parsed.HealthAggravated);
        Assert.Null(parsed.HealthLethal);
    }

    [Fact]
    public void State_HungerRange_ZeroAllowedForVampire()
    {
        // 0 допустим у вампиров в особых ситуациях (решение владельца) —
        // столько же кровавых пометок, как в /v_stroll с hunger:0.
        var zero = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("голод 0", zero);
        Assert.False(zero.HasErrors);
        Assert.Equal(0, zero.Hunger);

        var five = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("голод 5", five);
        Assert.False(five.HasErrors);
        Assert.Equal(5, five.Hunger);

        var six = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("голод 6", six);
        Assert.True(six.HasErrors);
        Assert.Null(six.Hunger);
    }

    [Fact]
    public void State_Hunger_RejectedForHuman()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("голод 3", parsed, isHuman: true);
        Assert.True(parsed.HasErrors);
        Assert.Null(parsed.Hunger);
    }

    [Fact]
    public void State_UnknownField_Rejected()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState("аура 3", parsed);
        Assert.True(parsed.HasErrors);
        Assert.Contains("не поле состояния", parsed.Errors[0]);
    }

    [Fact]
    public void State_ExplicitKeys_Listed()
    {
        var parsed = new VampireNpcParsedState();
        VampireNpcWizardParser.ParseState(
            "воля 6\nголод 3\nздоровье тяжёлый 2", parsed);
        var keys = VampireNpcWizardParser.ExplicitStateKeys(parsed);
        Assert.Equal(new[] { "воля", "голод", "здоровье" }, keys);
    }

    // ── Применение состояния ─────────────────────────────────────────

    [Fact]
    public void ApplyState_WillpowerAsCourageBonus()
    {
        var draft = new VampireCharacter();
        var parsed = new VampireNpcParsedState { Courage = 4, Willpower = 6 };
        VampireNpcWizardParser.ApplyState(parsed, draft);
        Assert.Equal(2, draft.WillpowerBonus);
#pragma warning disable CS0618
        Assert.Equal(6, VampireFinishingResolver.ComputeWillpower(draft));
#pragma warning restore CS0618
    }

    [Fact]
    public void ApplyState_HumanityAsVirtuesBonus()
    {
        var draft = new VampireCharacter();
        var parsed = new VampireNpcParsedState
        {
            Conscience = 2,
            SelfControl = 3,
            Humanity = 5,
        };
        VampireNpcWizardParser.ApplyState(parsed, draft);
        Assert.Equal(0, draft.HumanityBonus);
        Assert.Equal(5, VampireFinishingResolver.ComputeHumanity(draft));
    }

    [Fact]
    public void ApplyState_Experience_SetsBothCounters()
    {
        var draft = new VampireCharacter();
        VampireNpcWizardParser.ApplyState(
            new VampireNpcParsedState { Experience = 12 }, draft);
        Assert.Equal(12, draft.ExperienceCurrent);
        Assert.Equal(12, draft.ExperienceTotal);
    }

    [Fact]
    public void ApplyState_DirectWillpowerPoints()
    {
        var draft = new VampireCharacter();
#pragma warning disable CS0618
        VampireNpcWizardParser.ApplyState(
            new VampireNpcParsedState { WillpowerPoints = 3 }, draft);
        Assert.Equal(3, draft.WillpowerPoints);
#pragma warning restore CS0618
    }

    [Fact]
    public void ApplyState_HealthOrder_AggravatedAboveOthers()
    {
        var draft = new VampireCharacter();
        VampireNpcWizardParser.ApplyState(new VampireNpcParsedState
        {
            HealthAggravated = 1,
            HealthLethal = 1,
            HealthNonLethal = 2,
        }, draft);
        // Книжная запись: более опасное рисуется выше, остальные сдвигаются вниз.
        // Render: S=пусто, /=лёгкое, X=тяжёлое, A=губительное.
        var line = draft.Health!.Render();
        Assert.Equal(1, line.Count(c => c == 'A'));
        Assert.Equal(1, line.Count(c => c == 'X'));
        Assert.Equal(2, line.Count(c => c == '/'));
        Assert.True(line.IndexOf('A') < line.IndexOf('/'));
    }

    [Fact]
    public void ApplyState_LethalOverflow_EntersTorporNotDeath()
    {
        var draft = new VampireCharacter();
        VampireNpcWizardParser.ApplyState(
            new VampireNpcParsedState { HealthLethal = VampireNpcWizardParser.MaxHealthMarks },
            draft);
        Assert.True(draft.Health!.IsTorpor);
        Assert.False(draft.Health.IsDead);
        Assert.False(draft.Health.IsDestroyed);
    }

    [Fact]
    public void ApplyState_AggravatedOverflow_FinalDeath()
    {
        var draft = new VampireCharacter();
        VampireNpcWizardParser.ApplyState(
            new VampireNpcParsedState { HealthAggravated = VampireNpcWizardParser.MaxHealthMarks },
            draft);
        Assert.True(draft.Health!.IsDead);
    }

    // ── Применение списков ───────────────────────────────────────────

    [Fact]
    public void ApplyDisciplines_ZeroRemoves()
    {
        var draft = new VampireCharacter();
        draft.Disciplines["Сокрытие"] = 3;
        var parsed = new VampireNpcParsedList();
        parsed.Items.Add(("Сокрытие", 0));
        VampireNpcWizardParser.ApplyDisciplines(parsed, draft);
        Assert.False(draft.Disciplines.ContainsKey("Сокрытие"));
    }

    [Fact]
    public void ApplyMeritsFlaws_ZeroRemoves()
    {
        var draft = new VampireCharacter();
        draft.Flaws["Долг"] = 2;
        var parsed = new VampireNpcParsedList();
        parsed.Items.Add(("Долг", 0));
        VampireNpcWizardParser.ApplyMeritsFlaws(parsed, draft, isMerit: false);
        Assert.False(draft.Flaws.ContainsKey("Долг"));

        draft.Merits["Хороший слух"] = 1;
        parsed.Items.Clear();
        parsed.Items.Add(("Хороший слух", 0));
        VampireNpcWizardParser.ApplyMeritsFlaws(parsed, draft, isMerit: true);
        Assert.False(draft.Merits.ContainsKey("Хороший слух"));
    }

    [Fact]
    public void ApplyNameValueList_WritesFullValues()
    {
        var draft = new VampireCharacter();
        var parsed = new VampireNpcParsedList();
        parsed.Items.Add(("Сила", 7));
        VampireNpcWizardParser.ApplyNameValueList(parsed, draft);
        Assert.Equal(7, draft.GetAttributeValue("Сила"));
    }

    // ── Дефолты при сохранении ───────────────────────────────────────

    [Fact]
    public void Finalize_FreshSession_BookDefaults()
    {
        var session = NewSession();
        VampireNpcWizardParser.FinalizeStateDefaults(session);
        var draft = session.Draft;
        Assert.True(draft.Step5Finalized);
        Assert.Equal(5, VampireFinishingResolver.ComputeWillpower(draft));
        Assert.Equal(7, VampireFinishingResolver.ComputeHumanity(draft));
        Assert.Equal(1, draft.Hunger);
#pragma warning disable CS0618
        Assert.Equal(5, draft.WillpowerPoints);
#pragma warning restore CS0618
        Assert.Equal("SSSSSSS", draft.Health!.Render());
    }

    [Fact]
    public void Finalize_ExplicitValues_NotOverridden()
    {
        var session = NewSession();
        var parsed = new VampireNpcParsedState { Willpower = 8, Humanity = 3 };
        VampireNpcWizardParser.ApplyState(parsed, session.Draft);
        foreach (var key in VampireNpcWizardParser.ExplicitStateKeys(parsed))
            session.StateSet.Add(key);
        VampireNpcWizardParser.FinalizeStateDefaults(session);
        Assert.Equal(8, VampireFinishingResolver.ComputeWillpower(session.Draft));
        Assert.Equal(3, VampireFinishingResolver.ComputeHumanity(session.Draft));
    }

    [Fact]
    public void Finalize_PointsClampedToWillpower()
    {
        var session = NewSession();
        var parsed = new VampireNpcParsedState { Willpower = 2, WillpowerPoints = 9 };
        VampireNpcWizardParser.ApplyState(parsed, session.Draft);
        foreach (var key in VampireNpcWizardParser.ExplicitStateKeys(parsed))
            session.StateSet.Add(key);
        VampireNpcWizardParser.FinalizeStateDefaults(session);
#pragma warning disable CS0618
        Assert.Equal(2, session.Draft.WillpowerPoints);
#pragma warning restore CS0618
    }

    [Fact]
    public void Finalize_ExplicitPointsNotRaised()
    {
        var session = NewSession();
        var parsed = new VampireNpcParsedState { WillpowerPoints = 3 };
        VampireNpcWizardParser.ApplyState(parsed, session.Draft);
        foreach (var key in VampireNpcWizardParser.ExplicitStateKeys(parsed))
            session.StateSet.Add(key);
        VampireNpcWizardParser.FinalizeStateDefaults(session);
#pragma warning disable CS0618
        Assert.Equal(3, session.Draft.WillpowerPoints);
#pragma warning restore CS0618
    }

    [Fact]
    public void Finalize_HumanityTouched_WhenVirtuesSetAlone()
    {
        // Совесть задана явно, Человечность — нет → дефолт 7 не подставляется
        // (иначе он пересчитал бы бонус поверх изменённых добродетелей).
        var session = NewSession();
        var parsed = new VampireNpcParsedState { Conscience = 1 };
        VampireNpcWizardParser.ApplyState(parsed, session.Draft);
        foreach (var key in VampireNpcWizardParser.ExplicitStateKeys(parsed))
            session.StateSet.Add(key);
        VampireNpcWizardParser.FinalizeStateDefaults(session);
        Assert.NotEqual(7, VampireFinishingResolver.ComputeHumanity(session.Draft));
    }

    [Fact]
    public void Finalize_HumanDefaults_NoHungerNoClanNoDisciplines()
    {
        var session = NewSession();
        session.IsHuman = true;
        session.Draft.Disciplines["Доминирование"] = 1;
        VampireNpcWizardParser.FinalizeStateDefaults(session);
        var draft = session.Draft;
        Assert.True(draft.IsHuman);
        Assert.True(draft.IsNpc);
        Assert.Equal(0, draft.Hunger);
        Assert.Equal("", draft.Clan);
        Assert.Empty(draft.Disciplines);
        Assert.Equal(5, VampireFinishingResolver.ComputeWillpower(draft));
    }

    [Fact]
    public void Concept_HumanMode_SingleLine_AllIsName()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Мария Ковач",
            out var name, out var clan, out var bio, isHuman: true);
        Assert.Null(err);
        Assert.Equal("Мария Ковач", name);
        Assert.Equal("", clan);
        Assert.Null(bio);
    }

    [Fact]
    public void Concept_HumanMode_TwoLines_WholeTextIsBio()
    {
        var err = VampireNpcWizardParser.ParseConcept(
            "Мария Ковач\nСтарший врач. Выхода из города ищет не ради страха — ради долга.",
            out var name, out var clan, out var bio, isHuman: true);
        Assert.Null(err);
        Assert.Equal("Мария Ковач", name);
        Assert.Equal("", clan);
        Assert.Equal("Старший врач. Выхода из города ищет не ради страха — ради долга.", bio);
    }

    // ── Компоненты меню ──────────────────────────────────────────────

    [Fact]
    public void Components_KindId_RoundTrips()
    {
        var cid = VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Kind);
        Assert.Equal("vtm_npc:kind", cid);
        Assert.True(VampireNpcWizardComponents.IsOurButton(cid));
        Assert.True(VampireNpcWizardComponents.TryParse(cid, out var parsed));
        Assert.Equal(VampireNpcWizardAction.Kind, parsed);
    }

    [Fact]
    public void Menu_VampireMode_ShowsDisciplines()
    {
        var menu = VampireNpcWizardComponents.Menu(isHuman: false);
        var labels = menu.Components
            .OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .ToList();

        var allIds = labels.Select(b => b.CustomId).ToList();
        Assert.Contains(VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Disciplines), allIds);
        Assert.Equal("🧛 Вампир", labels.First(b =>
            b.CustomId == VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Kind)).Label);
    }

    [Fact]
    public void Menu_HumanMode_HidesDisciplines()
    {
        var menu = VampireNpcWizardComponents.Menu(isHuman: true);
        var buttons = menu.Components
            .OfType<ActionRowComponent>()
            .SelectMany(r => r.Components.OfType<ButtonComponent>())
            .ToList();

        var allIds = buttons.Select(b => b.CustomId).ToList();
        Assert.DoesNotContain(VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Disciplines), allIds);
        Assert.Equal("🚶 Человек", buttons.First(b =>
            b.CustomId == VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Kind)).Label);
        // Все остальные шаги (кроме дисциплин) остаются доступны при человеке.
        Assert.Contains(VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Concept), allIds);
        Assert.Contains(VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.State), allIds);
        Assert.Contains(VampireNpcWizardComponents.BuildId(VampireNpcWizardAction.Save), allIds);
    }

    // ── Реестр сессий ────────────────────────────────────────────────

    [Fact]
    public void Registry_RoundtripAndRemove()
    {
        var registry = VampireNpcWizardRegistry.Instance;
        var guild = 900UL;
        var user = 42UL;

        var session = NewSession();
        session.UserId = user;
        registry.Set(guild, user, session);
        Assert.Same(session, registry.Get(guild, user));
        Assert.Same(session, registry.GetByUser(user));

        registry.Remove(guild, user);
        Assert.Null(registry.Get(guild, user));
        Assert.Null(registry.GetByUser(user));
    }

    [Fact]
    public void Registry_GetByUser_ReturnsLatestSession()
    {
        var registry = VampireNpcWizardRegistry.Instance;
        var user = 77UL;

        var older = new VampireNpcWizardSession { CreatedAt = DateTime.UtcNow.AddMinutes(-10), UserId = user };
        var newer = new VampireNpcWizardSession { CreatedAt = DateTime.UtcNow, UserId = user };
        registry.Set(1UL, user, older);
        registry.Set(2UL, user, newer);

        Assert.Same(newer, registry.GetByUser(user));

        registry.Remove(1UL, user);
        registry.Remove(2UL, user);
    }

    [Fact]
    public void Session_NewDraft_NpcDefaults()
    {
        var session = NewSession();
        var draft = session.Draft;
        Assert.Equal(0UL, draft.PlayerId);
        Assert.Equal("", draft.PlayerName);
        Assert.Equal(13, draft.Generation);
        Assert.Equal(1, draft.Hunger);
        Assert.True(draft.IsNpc);
        Assert.False(draft.IsHuman);
        Assert.NotEqual(Guid.Empty, draft.CharacterId);
    }
}