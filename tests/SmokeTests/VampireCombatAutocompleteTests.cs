using System.Collections.Generic;
using System.Linq;
using RPBot.SlashModules;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты для <see cref="VampireRollAutocompleteHandler"/> и поисковых хелперов
/// <see cref="VampireManeuverCatalog"/>, которые питают автокомплит опций
/// <c>/v_damage</c> и <c>/v_soak</c>. Справочные команды <c>/v_maneuver</c>,
/// <c>/v_weapon</c>, <c>/v_armor</c> удалены (контент — в секциях
/// <c>/v_combat_help</c>).
/// </summary>
public class VampireCombatAutocompleteTests
{
    // ─── удалённые справочные команды ───────────────────────────────

    [Fact]
    public void Suggest_RemovedReferenceCommands_ReturnEmpty()
    {
        // /v_maneuver, /v_weapon, /v_armor больше не имеют полей с
        // автокомплитом (команды удалены) — handler обязан отдавать
        // пустой список, а не подсказки.
        Assert.Empty(VampireRollAutocompleteHandler.Suggest("v_maneuver", "name", ""));
        Assert.Empty(VampireRollAutocompleteHandler.Suggest("v_weapon", "name", ""));
        Assert.Empty(VampireRollAutocompleteHandler.Suggest("v_armor", "name", ""));
    }

    // ─── /v_damage (регрессия — поведение не сломалось) ──────────────

    [Fact]
    public void Suggest_DamageManeuver_StillReturnsManeuvers()
    {
        // /v_damage опция «манёвр» работала и до этого фикса — теперь
        // её подсказки приведены к (label, value) модели, проверим, что
        // возврат непустой и значения — те же slug'и.
        var results = VampireRollAutocompleteHandler.Suggest(
            "v_damage", "манёвр", "");
        Assert.NotEmpty(results);
        Assert.Contains(results, r => (string?)r.Value == "укус");
    }

    [Fact]
    public void Suggest_DamageWeapon_StillReturnsWeapons()
    {
        var results = VampireRollAutocompleteHandler.Suggest(
            "v_damage", "оружие", "");
        Assert.NotEmpty(results);
        Assert.Contains(results, r => (string?)r.Value == "нож");
    }

    // ─── /v_roll · дисциплина: уровень на каждый пункт (2026-11-02) ──

    [Fact]
    public void Suggest_RollDiscipline_LevelPointPerLevel_WithHints()
    {
        // На каждый изученный уровень — отдельный пункт «Имя (ур. K)» с коротким
        // описанием силы; дисциплины с 0 пт не предлагаются.
        var results = VampireRollAutocompleteHandler.Suggest(
            "v_roll", "дисциплина", "",
            disciplineChoices: new List<KeyValuePair<string, int>>
            {
                new("Анимализм", 2),
                new("Вне каталога", 0),
            });

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r =>
            (string?)r.Value == "Анимализм (ур. 1)" && r.Name.Contains("Язык животных"));
        Assert.Contains(results, r =>
            (string?)r.Value == "Анимализм (ур. 2)" && r.Name.Contains("Зов"));
    }

    [Fact]
    public void Suggest_RollDiscipline_BonusLevelHint_TakenBeforeDot()
    {
        // «Бонусные» формулировки («+2 кубика к проверкам Ловкости.») —
        // короткое описание берётся до первой точки.
        var results = VampireRollAutocompleteHandler.Suggest(
            "v_roll", "дисциплина", "Стремительность",
            disciplineChoices: new List<KeyValuePair<string, int>>
            {
                new("Стремительность", 2),
            });

        Assert.Contains(results, r =>
            (string?)r.Value == "Стремительность (ур. 2)"
            && r.Name.Contains("+2 кубика к проверкам Ловкости"));
    }

    // ─── Find* в каталоге (фоллбэк по русскому имени) ────────────────────

    [Fact]
    public void FindMelee_AcceptsBothKeyAndRussianName()
    {
        // И по slug'у…
        Assert.NotNull(VampireManeuverCatalog.FindMelee("укус"));
        // …и по русскому названию из автокомплита.
        var byName = VampireManeuverCatalog.FindMelee("Укус");
        Assert.NotNull(byName);
        Assert.Equal("укус", byName!.Key);
    }

    [Fact]
    public void FindWeapon_AcceptsBothKeyAndRussianName()
    {
        Assert.NotNull(VampireManeuverCatalog.FindWeapon("нож"));
        var byName = VampireManeuverCatalog.FindWeapon("Нож");
        Assert.NotNull(byName);
        Assert.Equal("нож", byName!.Key);
    }

    [Fact]
    public void FindArmor_AcceptsBothKeyAndRussianName()
    {
        Assert.NotNull(VampireManeuverCatalog.FindArmor("класс_3"));
        var byName = VampireManeuverCatalog.FindArmor("Класс III — лёгкий бронежилет");
        Assert.NotNull(byName);
        Assert.Equal("класс_3", byName!.Key);
    }

    [Fact]
    public void FindMelee_UnknownInput_ReturnsNull()
    {
        Assert.Null(VampireManeuverCatalog.FindMelee("мегаукус"));
        Assert.Null(VampireManeuverCatalog.FindMelee(""));
        Assert.Null(VampireManeuverCatalog.FindMelee(null!));
    }

    [Fact]
    public void FindWeapon_UnknownInput_ReturnsNull()
    {
        Assert.Null(VampireManeuverCatalog.FindWeapon("бластер"));
        Assert.Null(VampireManeuverCatalog.FindWeapon(""));
    }

    [Fact]
    public void FindArmor_UnknownInput_ReturnsNull()
    {
        Assert.Null(VampireManeuverCatalog.FindArmor("класс_99"));
        Assert.Null(VampireManeuverCatalog.FindArmor(""));
    }

    // ─── Сохранена семантика существующих вызовов ─────────────────────────

    [Fact]
    public void FindMelee_KeyExact_StillReturns()
    {
        // Регрессия: после добавления фоллбэка старый путь по точному Key
        // продолжает работать.
        var m = VampireManeuverCatalog.FindMelee("клинч");
        Assert.NotNull(m);
        Assert.Equal("Клинч", m!.Name);
    }
}
