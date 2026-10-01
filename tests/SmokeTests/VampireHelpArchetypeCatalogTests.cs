using System.Linq;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Регрессионные тесты для раздела справки «Архетипы / Натура / Маска».
/// </summary>
[Collection("BotConfig")]
public class VampireHelpArchetypeCatalogTests : IsolatedDataTestBase
{
    public VampireHelpArchetypeCatalogTests() : base("vtm_help_archetype") { }

    /// <summary>В каталоге должны быть все 42 канонических архетипа V20 (стр. 85-91).</summary>
    [Fact]
    public void AllArchetypes_HasAll42V20Archetypes()
    {
        var expected = new[]
        {
            "Автократ", "Бонвиван", "Борец", "Брюзга", "Бунтарь",
            "Визионер", "Головорез", "Гуру", "Девиант", "Загадка",
            "Идеалист", "Исследователь", "Капиталист", "Кающийся грешник", "Конформист",
            "Мазохист", "Махинатор", "Мученик", "Нарцисс", "Наставник",
            "Непоседа", "Одиночка", "Око бури", "Опекун", "Организатор",
            "Перфекционист", "Победитель", "Подвижник", "Ребёнок", "Садист",
            "Солдат", "Сорвиголова", "Социопат", "Судья", "Творец",
            "Традиционалист", "Трикстер", "Фанатик", "Фрик", "Хамелеон",
            "Чудовище", "Эгоцентрист",
        };
        var actual = VampireHelpArchetypeCatalog.AllArchetypes().Select(a => a.Name).ToHashSet();
        foreach (var name in expected)
        {
            Assert.Contains(name, actual);
        }
        Assert.Equal(42, actual.Count);
    }

    /// <summary>Формулировки восстановления воли совпадают с VampireParameterCatalog.GetArchetypeRestoreCondition.</summary>
    [Theory]
    [InlineData("Автократ",         "вы стремитесь властвовать")]
    [InlineData("Бонвиван",         "вечная жизнь — вечное наслаждение")]
    [InlineData("Борец",            "ничто не в силах вас одолеть")]
    [InlineData("Брюзга",           "у всех определённо есть свои недостатки")]
    [InlineData("Бунтарь",          "вы не следуете чужим правилам")]
    [InlineData("Визионер",         "есть что-то помимо этого")]
    [InlineData("Головорез",        "сила даёт право")]
    [InlineData("Гуру",             "окружающие ищут у вас духовных наставлений")]
    [InlineData("Девиант",          "статус-кво — для овец")]
    [InlineData("Загадка",          "как только окружающие думают, что начинают вас понимать, вы меняете правила игры")]
    [InlineData("Идеалист",         "вы верите в нечто великое")]
    [InlineData("Исследователь",    "окружающий мир есть загадка, которую надлежит разгадать")]
    [InlineData("Капиталист",       "зачем отдавать, если можно продать?")]
    [InlineData("Кающийся грешник", "вы прокляты, и это проклятие надлежит искупить")]
    [InlineData("Конформист",       "отличный последователь и помощник")]
    [InlineData("Мазохист",         "боль напоминает о том, что вы ещё существуете")]
    [InlineData("Махинатор",        "окружающие нужны для того, чтобы извлекать из них выгоду")]
    [InlineData("Мученик",          "вы страдаете во имя высшей цели")]
    [InlineData("Нарцисс",          "о нет, вы не звезда шоу, вы и есть шоу!")]
    [InlineData("Наставник",        "ваши знания спасают жизни окружающих")]
    [InlineData("Непоседа",         "всегда есть что-то ещё")]
    [InlineData("Одиночка",         "у вас свой собственный путь")]
    [InlineData("Око бури",         "никому не связать вас с хаосом, что бушует вокруг")]
    [InlineData("Опекун",           "всем нужна забота")]
    [InlineData("Организатор",      "необходимо убедиться, что всё идёт как задумано")]
    [InlineData("Перфекционист",    "вы стремитесь к недостижимому идеалу")]
    [InlineData("Победитель",       "вы должны быть первым во всём")]
    [InlineData("Подвижник",        "вы готовы трудиться ради высшей цели")]
    [InlineData("Ребёнок",          "тот, кому нужна забота")]
    [InlineData("Садист",           "вы живёте ради того, чтобы причинять боль другим")]
    [InlineData("Солдат",           "приказ должен быть выполнен, но только вы решаете, как именно")]
    [InlineData("Сорвиголова",      "риск придаёт вечности смысл")]
    [InlineData("Социопат",         "низшие существа должны быть уничтожены")]
    [InlineData("Судья",            "ваше справедливое суждение сделает мир лучше")]
    [InlineData("Творец",           "вы создаёте нечто непреходящее")]
    [InlineData("Традиционалист",   "как было прежде, так и должно быть впредь")]
    [InlineData("Трикстер",         "смех приглушает боль")]
    [InlineData("Фанатик",          "цель превыше всего")]
    [InlineData("Фрик",             "отвращение на лицах окружающих есть лучший повод для веселья")]
    [InlineData("Хамелеон",         "вы способны слиться с любым окружением")]
    [InlineData("Чудовище",         "вы прокляты, и с этим проклятием надлежит смириться!")]
    [InlineData("Эгоцентрист",      "никто и ничто кроме вас не имеет значения")]
    public void RestoreCondition_MatchesParameterCatalog(string archetype, string expectedRestore)
    {
        var entry = VampireHelpArchetypeCatalog.FindByName(archetype);
        Assert.NotNull(entry);
        Assert.Equal(expectedRestore, entry!.Restore);

        // Дублирующая проверка: тот же текст приходит из GetArchetypeRestoreCondition.
        Assert.Equal(expectedRestore, VampireParameterCatalog.GetArchetypeRestoreCondition(archetype));
    }

    /// <summary>Поиск регистронезависим.</summary>
    [Theory]
    [InlineData("автократ")]
    [InlineData("АВТОКРАТ")]
    [InlineData("  Автократ  ")]
    public void FindByName_IsCaseInsensitive_AndTrims(string name)
    {
        var entry = VampireHelpArchetypeCatalog.FindByName(name);
        Assert.NotNull(entry);
        Assert.Equal("Автократ", entry!.Name);
    }

    /// <summary>Неизвестное имя → null.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Супергерой")]
    [InlineData(null)]
    public void FindByName_Unknown_ReturnsNull(string? name)
    {
        Assert.Null(VampireHelpArchetypeCatalog.FindByName(name));
    }

    /// <summary>FormatForArchetype собирает «Архетип X — восстановление воли за Y».</summary>
    [Fact]
    public void FormatForArchetype_ProducesExpectedLine()
    {
        var line = VampireHelpArchetypeCatalog.FormatForArchetype("Борец");
        Assert.Contains("Борец", line);
        Assert.Contains("ничто не в силах вас одолеть", line);
    }

    /// <summary>Topic заполнен и не пустой.</summary>
    [Fact]
    public void Topic_IsNotEmpty()
    {
        var topic = VampireHelpArchetypeCatalog.GetTopic();
        Assert.False(string.IsNullOrWhiteSpace(topic));
        // Должно упоминать либо «Архетип», либо «Натура», либо «Маска».
        Assert.True(
            topic.Contains("Архетип") || topic.Contains("Натура") || topic.Contains("Маска"),
            $"Topic '{topic}' не содержит ожидаемых терминов.");
    }

    /// <summary>Lead (вводный текст) объясняет, что восстановление воли идёт от Натуры, а не Маски.</summary>
    [Fact]
    public void Lead_ExplainsConsonanceFromNature()
    {
        var lead = VampireHelpArchetypeCatalog.GetLead();
        Assert.False(string.IsNullOrWhiteSpace(lead));
        // Должно содержать ключевые слова V20: «восстановление воли» + «Натура».
        // Сравнение регистронезависимо: в lead слово «Восстановление» с заглавной буквы.
        Assert.Contains("Натура", lead, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("восстановление", lead, StringComparison.OrdinalIgnoreCase);
    }
}
