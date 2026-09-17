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

    /// <summary>В каталоге должны быть все 10 канонических архетипов V20.</summary>
    [Fact]
    public void AllArchetypes_HasAll10V20Archetypes()
    {
        var expected = new[]
        {
            "Автократ", "Бонвиван", "Борец", "Конформист", "Консерватор",
            "Преступник", "Мудрец", "Калека", "Реформатор", "Традиционалист",
        };
        var actual = VampireHelpArchetypeCatalog.AllArchetypes().Select(a => a.Name).ToHashSet();
        foreach (var name in expected)
        {
            Assert.Contains(name, actual);
        }
        Assert.Equal(10, actual.Count);
    }

    /// <summary>Формулировки восстановления воли совпадают с VampireParameterCatalog.GetArchetypeRestoreCondition.</summary>
    [Theory]
    [InlineData("Автократ",       "добившись власти")]
    [InlineData("Бонвиван",       "«отрываясь по полной»")]
    [InlineData("Борец",          "победив в честном поединке")]
    [InlineData("Конформист",     "следуя правилам")]
    [InlineData("Консерватор",    "привычно действуя по укладу")]
    [InlineData("Преступник",     "пойдя на преступление ради выгоды")]
    [InlineData("Мудрец",         "узнав новое")]
    [InlineData("Калека",         "выжив в трудной ситуации")]
    [InlineData("Реформатор",     "изменив систему")]
    [InlineData("Традиционалист", "придерживаясь традиций")]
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
        Assert.Contains("победив в честном поединке", line);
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
