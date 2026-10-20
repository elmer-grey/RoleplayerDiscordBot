using RPBot.SlashModules;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Автокомплит поля «навык» в /vampire_roll: только навыки с хотя бы одной
/// точкой на листе активного чарника (требование владельца 2026-10-20).
/// </summary>
public class VampireRollAutocompleteAbilityTests
{
    [Fact]
    public void Suggest_Ability_NoChoices_EmptySuggestions()
    {
        // Активного чарника нет → null: предлагать ненакачанное нельзя.
        var results = VampireRollAutocompleteHandler.Suggest("vampire_roll", "навык", "");
        Assert.Empty(results);
    }

    [Fact]
    public void Suggest_Ability_OnlySheetAbilities_Shown()
    {
        var results = VampireRollAutocompleteHandler.Suggest(
            "vampire_roll", "навык", "",
            null, new[] { "Скрытность", "Оккультизм", "Стрельба" });

        Assert.Equal(3, results.Count);
        Assert.Contains(results, r => (string?)r.Value == "Скрытность");
        Assert.Contains(results, r => (string?)r.Value == "Оккультизм");
        Assert.Contains(results, r => (string?)r.Value == "Стрельба");
        // Каталог не подмешивается: навык без точек не предлагается.
        Assert.DoesNotContain(results, r => (string?)r.Value == "Фехтование");
    }

    [Fact]
    public void Suggest_Ability_InputFiltersByPrefix()
    {
        var results = VampireRollAutocompleteHandler.Suggest(
            "vampire_roll", "навык", "скры",
            null, new[] { "Скрытность", "Оккультизм", "Стрельба" });

        Assert.Single(results);
        Assert.Equal("Скрытность", results[0].Name);
    }
}