using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Регрессия для итерации 4.3 — справка по V20. Проверяет, что подсказки
/// идут под своим параметром (баг 38), а не вперемешку после сортировки.
/// </summary>
[Collection("BotConfig")]
public class VampireHelpGroupingTests : IsolatedDataTestBase
{
    public VampireHelpGroupingTests() : base("vtm_help_grouping") { }

    /// <summary>
    /// Атрибуты группируются по категориям Физические → Социальные → Ментальные,
    /// внутри категории — по убыванию. Заголовки категорий появляются только
    /// если в них есть хотя бы один параметр (поскольку база = 1, у нового
    /// персонажа все категории непустые — проверяем порядок и заголовки).
    /// </summary>
    [Fact]
    public void Attributes_GroupedByCategory_HeadersPresentAndInOrder()
    {
        var c = new VampireCharacter
        {
            AttributesStruct = new VampireAttributes
            {
                Perception = 4,    // Ментальные
                Wits = 2,          // Ментальные
                Strength = 3,      // Физические (база 1, +2)
                Charisma = 2,      // Социальные (база 1, +1)
            },
        };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("attributes", out var txt));
        Assert.NotNull(txt);

        // Все три заголовка должны быть на месте.
        Assert.Contains("**Физические:**", txt);
        Assert.Contains("**Социальные:**", txt);
        Assert.Contains("**Ментальные:**", txt);

        // Порядок: Физические → Социальные → Ментальные.
        int idxPhys = txt!.IndexOf("**Физические:**");
        int idxSoc  = txt.IndexOf("**Социальные:**");
        int idxMent = txt.IndexOf("**Ментальные:**");
        Assert.True(idxPhys < idxSoc && idxSoc < idxMent,
            $"Заголовки должны идти в порядке Физ → Соц → Мент. " +
            $"phys={idxPhys}, soc={idxSoc}, ment={idxMent}");

        // Внутри Ментальных: Восприятие=4 должно идти раньше Хитрости=2.
        int subIdxMent = txt.IndexOf("**Ментальные:**");
        string afterMent = txt.Substring(subIdxMent);
        Assert.True(afterMent.IndexOf("Восприятие") < afterMent.IndexOf("Хитрость"),
            "Внутри категории Ментальные Восприятие=4 должно идти раньше Хитрости=2.");
    }

    /// <summary>
    /// Подсказка уровня идёт **сразу под** своим параметром, а не вперемешку.
    /// </summary>
    [Fact]
    public void AttributeHint_AppearsImmediatelyBelowItsAttribute()
    {
        var c = new VampireCharacter
        {
            AttributesStruct = new VampireAttributes
            {
                Strength = 3,         // Хорошо: поднимает до 100 кг.
                Charisma = 4,         // Отлично: огромный личный магнетизм.
                Intelligence = 2,     // Средне: достаточно умён, чтобы это понимать.
            },
        };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("attributes", out var txt));
        Assert.NotNull(txt);

        var lines = txt!.Split('\n');

        int idxStrength = -1, idxStrengthHint = -1;
        int idxCharisma = -1, idxCharismaHint = -1;
        int idxInt = -1, idxIntHint = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("**Сила**"))         idxStrength = i;
            if (lines[i].Contains("100 кг"))           idxStrengthHint = i;
            if (lines[i].Contains("**Обаяние**"))     idxCharisma = i;
            if (lines[i].Contains("магнетизм"))        idxCharismaHint = i;
            if (lines[i].Contains("**Интеллект**"))   idxInt = i;
            if (lines[i].Contains("достаточно умён")) idxIntHint = i;
        }

        // Подсказка идёт **сразу после** своего параметра.
        Assert.True(idxStrength >= 0 && idxStrengthHint == idxStrength + 1,
            $"Подсказка Силы должна быть сразу после. idxStrength={idxStrength}, idxStrengthHint={idxStrengthHint}");
        Assert.True(idxCharisma >= 0 && idxCharismaHint == idxCharisma + 1,
            $"Подсказка Обаяния должна быть сразу после. idxCharisma={idxCharisma}, idxCharismaHint={idxCharismaHint}");
        Assert.True(idxInt >= 0 && idxIntHint == idxInt + 1,
            $"Подсказка Интеллекта должна быть сразу после. idxInt={idxInt}, idxIntHint={idxIntHint}");
    }

    /// <summary>
    /// Способности группируются по категориям Таланты → Навыки → Знания.
    /// </summary>
    [Fact]
    public void Abilities_GroupedByCategory_HeadersPresentAndInOrder()
    {
        var c = new VampireCharacter
        {
            AbilitiesStruct = new VampireAbilities { Медицина = 2, Оккультизм = 1, Бдительность = 3 },
        };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("abilities", out var txt));
        Assert.NotNull(txt);

        // Должны быть заголовки Таланты и Знания.
        int idxTal = txt!.IndexOf("**Таланты:**");
        int idxKno = txt.IndexOf("**Знания:**");
        Assert.True(idxTal >= 0, "Заголовок 'Таланты:' должен присутствовать");
        Assert.True(idxKno >= 0, "Заголовок 'Знания:' должен присутствовать");
        Assert.True(idxTal < idxKno,
            $"Заголовки должны идти в порядке Таланты → Знания. tal={idxTal}, kno={idxKno}");

        // Медицина=2 идёт раньше Оккультизма=1 внутри Знаний.
        string afterKno = txt.Substring(idxKno);
        Assert.True(afterKno.IndexOf("Медицина") < afterKno.IndexOf("Оккультизм"));
    }

    /// <summary>
    /// «Доминирование — клановое, не взято» в справке — название жирное (баг 39).
    /// </summary>
    [Fact]
    public void Discipline_ClanDiscBold()
    {
        var c = new VampireCharacter
        {
            Clan = "Вентру",
            Disciplines = null,
        };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("disciplines", out var txt));
        Assert.NotNull(txt);
        // Клановые Вентру — Доминирование, Стойкость, Величие. Имена должны быть жирными.
        Assert.Contains("**Доминирование**", txt);
        Assert.Contains("**Стойкость**", txt);
        Assert.Contains("**Величие**", txt);
        Assert.Contains("клановое, не взято", txt);
    }
}
