using Xunit;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Тесты на сброс дисциплин при смене клана (баг 5: после смены клана
/// UI показывал «3/3 распределено», хотя выбранные дисциплины уже не
/// входили в список клановых).
/// </summary>
public class VampireClanChangeResetsDisciplinesTests
{
    [Fact]
    public void ChangeClan_ClearsPreviouslyChosenDisciplines()
    {
        var draft = new VampireCharacter
        {
            // Concept/Nature/Demeanor задаём, чтобы IsSuccess прошёл
            // (ApplyConceptField требует ConceptComplete).
            Concept = "Хиппи",
            Clan = "Каитиф",
            Nature = "Бонвиван",
            Demeanor = "Борец",
            Disciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Стремительность"] = 1,
                ["Затемнение"] = 1,
                ["Стойкость"] = 1,
            },
            FreebieDisciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Стремительность"] = 1,
            },
        };

        // Меняем клан на Вентру — клановые дисциплины совсем другие.
        var dec = VampireCreateResolver.ApplyConceptField(draft, "clan", "вентру");
        Assert.True(dec.IsSuccess, "ApplyConceptField вернул ошибку: " + dec.Message);
        Assert.Equal("Вентру", draft.Clan);
        // Дисциплины должны быть очищены.
        Assert.Empty(draft.Disciplines);
        Assert.Empty(draft.FreebieDisciplines);
    }

    [Fact]
    public void ChangeClan_NoOpWhenSameClan()
    {
        var draft = new VampireCharacter
        {
            Concept = "Хиппи",
            Clan = "Вентру",
            Nature = "Бонвиван",
            Demeanor = "Борец",
            Disciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Стремительность"] = 1,
            },
        };

        // Повторно ставим тот же клан — дисциплины трогать не должны.
        var dec = VampireCreateResolver.ApplyConceptField(draft, "clan", "вентру");
        Assert.True(dec.IsSuccess, "ApplyConceptField вернул ошибку: " + dec.Message);
        Assert.Single(draft.Disciplines);
        Assert.Equal(1, draft.Disciplines["Стремительность"]);
        // Тот же клан — ClanChanged должен быть false, чтобы вызывающий код
        // не сбрасывал session.DisciplineSelected зря (bug 2026-10-01).
        Assert.False(dec.ClanChanged);
    }

    [Fact]
    public void ChangeClan_SetsClanChangedFlag()
    {
        // Bug 2026-10-01 (clan-change-discipline-name): при смене клана Wizard
        // должен сбросить session.DisciplineSelected, иначе на Шаге 4.1 кнопки
        // −/+ продолжают показывать имя дисциплины от старого клана.
        var draft = new VampireCharacter
        {
            Concept = "Хиппи",
            Clan = "Тремер",
            Nature = "Бонвиван",
            Demeanor = "Борец",
            Disciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Тауматургия"] = 3,
            },
        };

        // Тремер → Малкавиан: дисциплины разные, выбранная Тауматургия должна
        // исчезнуть и флаг ClanChanged=true должен сигнализировать вызывающему
        // коду сбросить DisciplineSelected.
        var dec = VampireCreateResolver.ApplyConceptField(draft, "clan", "Малкавиан");
        Assert.True(dec.IsSuccess, "ApplyConceptField вернул ошибку: " + dec.Message);
        Assert.True(dec.ClanChanged, "ClanChanged должен быть true при реальной смене клана");
        Assert.Empty(draft.Disciplines);
    }
}
