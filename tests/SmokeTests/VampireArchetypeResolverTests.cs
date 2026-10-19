using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты для <see cref="VampireArchetypeResolver"/> (Roadmap #35) и каталога архетипов.
/// </summary>
public class VampireArchetypeResolverTests
{
    private static VampireCharacter MakeChar(string archetype) => new()
    {
        Archetype = archetype,
    };

    // ─── Каталог архетипов ──────────────────────────────────────────────

    [Fact]
    public void Archetypes_ContainsFortyTwoItems()
    {
        Assert.Equal(42, VampireParameterCatalog.Archetypes.Count);
    }

    [Theory]
    [InlineData("Автократ")]
    [InlineData("Бонвиван")]
    [InlineData("Борец")]
    [InlineData("Брюзга")]
    [InlineData("Бунтарь")]
    [InlineData("Визионер")]
    [InlineData("Головорез")]
    [InlineData("Гуру")]
    [InlineData("Девиант")]
    [InlineData("Загадка")]
    [InlineData("Идеалист")]
    [InlineData("Исследователь")]
    [InlineData("Капиталист")]
    [InlineData("Кающийся грешник")]
    [InlineData("Конформист")]
    [InlineData("Мазохист")]
    [InlineData("Махинатор")]
    [InlineData("Мученик")]
    [InlineData("Нарцисс")]
    [InlineData("Наставник")]
    [InlineData("Непоседа")]
    [InlineData("Одиночка")]
    [InlineData("Око бури")]
    [InlineData("Опекун")]
    [InlineData("Организатор")]
    [InlineData("Перфекционист")]
    [InlineData("Победитель")]
    [InlineData("Подвижник")]
    [InlineData("Ребёнок")]
    [InlineData("Садист")]
    [InlineData("Солдат")]
    [InlineData("Сорвиголова")]
    [InlineData("Социопат")]
    [InlineData("Судья")]
    [InlineData("Творец")]
    [InlineData("Традиционалист")]
    [InlineData("Трикстер")]
    [InlineData("Фанатик")]
    [InlineData("Фрик")]
    [InlineData("Хамелеон")]
    [InlineData("Чудовище")]
    [InlineData("Эгоцентрист")]
    public void IsValidArchetype_AcceptsAll(string name)
    {
        Assert.True(VampireParameterCatalog.IsValidArchetype(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Воин")]
    // Устаревшие имена в книжный список V20 не входят — отвергаются, как любые прочие.
    [InlineData("Консерватор")]
    [InlineData("Преступник")]
    [InlineData("Мудрец")]
    [InlineData("Калека")]
    [InlineData("Реформатор")]
    public void IsValidArchetype_RejectsOthers(string name)
    {
        Assert.False(VampireParameterCatalog.IsValidArchetype(name));
    }

    /// <summary>
    /// Проверка отказоустойчивости: «автократ» (другой регистр) и «Автократ » (лишний пробел)
    /// теперь СЧИТАЮТСЯ валидным архетипом, потому что валидация идёт через
    /// <see cref="VampireParameterCatalog.NormalizeArchetype"/>. Это сознательное UX-решение:
    /// пользователь не должен видеть ошибки из-за случайного регистра или пробела.
    /// </summary>
    [Theory]
    [InlineData("автократ")]
    [InlineData("Автократ ")]
    [InlineData("АВТОКРАТ")]
    [InlineData(" исследователь")]
    public void IsValidArchetype_NormalizesCaseAndWhitespace(string name)
    {
        Assert.True(VampireParameterCatalog.IsValidArchetype(name));
        Assert.NotNull(VampireParameterCatalog.NormalizeArchetype(name));
    }

    [Theory]
    [InlineData("Автократ",         "власти")]
    [InlineData("Бонвиван",         "насладиться")]
    [InlineData("Борец",            "превозмочь")]
    [InlineData("Исследователь",    "проблему")]
    [InlineData("Традиционалист",   "старые пути")]
    public void GetArchetypeRestoreCondition_ReturnsDescription(string name, string expectedContains)
    {
        var desc = VampireParameterCatalog.GetArchetypeRestoreCondition(name);
        Assert.Contains(expectedContains, desc);
    }

    [Fact]
    public void GetArchetypeRestoreCondition_Unknown_Empty()
    {
        Assert.Equal("", VampireParameterCatalog.GetArchetypeRestoreCondition("Неизвестный"));
    }

    // ─── CanRestore (без программного лимита) ───────────────────────────

    [Fact]
    public void CanRestore_NoArchetype()
    {
        var c = MakeChar("");
        var result = VampireArchetypeResolver.CanRestore(c, maxWillpower: 5, currentWillpower: 3);
        Assert.Equal(VampireArchetypeResolver.CanRestoreResult.NoArchetype, result);
    }

    [Fact]
    public void CanRestore_NullCharacter_NoArchetype()
    {
        var result = VampireArchetypeResolver.CanRestore(null, maxWillpower: 5, currentWillpower: 3);
        Assert.Equal(VampireArchetypeResolver.CanRestoreResult.NoArchetype, result);
    }

    [Fact]
    public void CanRestore_NoWillpower()
    {
        var c = MakeChar("Исследователь");
        var result = VampireArchetypeResolver.CanRestore(c, maxWillpower: 0, currentWillpower: 0);
        Assert.Equal(VampireArchetypeResolver.CanRestoreResult.NoWillpower, result);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(5, 6)]   // больше максимума — никогда не должно случиться, но на всякий
    [InlineData(10, 10)]
    public void CanRestore_AlreadyFull(int max, int current)
    {
        var c = MakeChar("Исследователь");
        var result = VampireArchetypeResolver.CanRestore(c, max, current);
        Assert.Equal(VampireArchetypeResolver.CanRestoreResult.AlreadyFull, result);
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(5, 3)]
    [InlineData(10, 9)]
    [InlineData(1, 0)]
    public void CanRestore_Allowed_BelowMax(int max, int current)
    {
        var c = MakeChar("Исследователь");
        var result = VampireArchetypeResolver.CanRestore(c, max, current);
        Assert.Equal(VampireArchetypeResolver.CanRestoreResult.Allowed, result);
    }

    [Fact]
        public void CanRestore_AllArchetypes_AreAllowed()
        {
            // Без программного лимита: любой заданный архетип даёт Allowed при незаполненной Воле.
            foreach (var name in VampireParameterCatalog.Archetypes)
            {
                var c = MakeChar(name);
                var result = VampireArchetypeResolver.CanRestore(c, maxWillpower: 5, currentWillpower: 3);
                Assert.Equal(VampireArchetypeResolver.CanRestoreResult.Allowed, result);
            }
        }

        // ─── Describe ───────────────────────────────────────────────────────

    [Fact]
    public void Describe_ReturnsNonEmptyForEachResult()
    {
        foreach (VampireArchetypeResolver.CanRestoreResult r in Enum.GetValues(typeof(VampireArchetypeResolver.CanRestoreResult)))
        {
            Assert.False(string.IsNullOrEmpty(VampireArchetypeResolver.Describe(r)),
                $"Describe пуст для {r}");
        }
    }

    [Theory]
    [InlineData(VampireArchetypeResolver.CanRestoreResult.NoArchetype, "архетип")]
    [InlineData(VampireArchetypeResolver.CanRestoreResult.AlreadyFull, "максимум")]
    [InlineData(VampireArchetypeResolver.CanRestoreResult.NoWillpower, "не определена")]
    public void Describe_ContainsMeaningfulWord(VampireArchetypeResolver.CanRestoreResult result, string expectedContains)
    {
        var desc = VampireArchetypeResolver.Describe(result);
        Assert.Contains(expectedContains, desc, StringComparison.OrdinalIgnoreCase);
    }
}
