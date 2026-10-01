using System;
using System.IO;
using System.Linq;
using Xunit;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Тесты полного JSON-каталога ДиН V20 (Vampire: The Masquerade 20th Anniversary).
/// Источник: rules-source/v20_din_525-545.txt.
/// </summary>
public class VampireHelpMeritsFlawsCatalogFromJsonTests
{
    /// <summary>
    /// Канонический состав V20:
    /// Физические 42 (12+30), Ментальные 36 (15+21),
    /// Социальные 56 (22+34), Сверхъестественные 29 (14+15).
    /// Итого: 163 записи.
    /// </summary>
    [Fact]
    public void Catalog_HasAll163Entries()
    {
        var doc = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
        var total = doc.Categories.Sum(c => c.Items.Count);
        Assert.Equal(163, total);
    }

    [Fact]
    public void Catalog_CategoriesCorrect()
    {
        var doc = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
        Assert.Equal(4, doc.Categories.Count);

        var physical = doc.Categories.First(c => c.Id == "physical");
        Assert.Equal("Физические", physical.Name);
        Assert.Equal(42, physical.Items.Count);
        Assert.Equal(12, physical.Items.Count(i => i.Type == "merit"));
        Assert.Equal(30, physical.Items.Count(i => i.Type == "flaw"));

        var mental = doc.Categories.First(c => c.Id == "mental");
        Assert.Equal("Ментальные", mental.Name);
        Assert.Equal(36, mental.Items.Count);
        Assert.Equal(15, mental.Items.Count(i => i.Type == "merit"));
        Assert.Equal(21, mental.Items.Count(i => i.Type == "flaw"));

        var social = doc.Categories.First(c => c.Id == "social");
        Assert.Equal("Социальные", social.Name);
        Assert.Equal(56, social.Items.Count);
        Assert.Equal(22, social.Items.Count(i => i.Type == "merit"));
        Assert.Equal(34, social.Items.Count(i => i.Type == "flaw"));

        var sup = doc.Categories.First(c => c.Id == "supernatural");
        Assert.Equal("Сверхъестественные", sup.Name);
        Assert.Equal(29, sup.Items.Count);
        Assert.Equal(14, sup.Items.Count(i => i.Type == "merit"));
        Assert.Equal(15, sup.Items.Count(i => i.Type == "flaw"));
    }

    [Fact]
    public void Catalog_NoDuplicateNames()
    {
        var doc = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
        var allNames = doc.Categories.SelectMany(c => c.Items).Select(i => i.Name).ToList();
        var dupes = allNames.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Catalog_AllItemsHaveDescription()
    {
        var doc = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
        foreach (var cat in doc.Categories)
        {
            foreach (var item in cat.Items)
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Description),
                    $"[{cat.Name}] {item.Name}: пустое описание");
                Assert.False(string.IsNullOrWhiteSpace(item.Name),
                    $"[{cat.Name}] пустое имя");
                Assert.False(string.IsNullOrWhiteSpace(item.Cost),
                    $"[{cat.Name}] {item.Name}: пустая стоимость");
            }
        }
    }

    [Theory]
    [InlineData("physical", "Чуткое восприятие", "Физические")]
    [InlineData("mental", "Железная воля", "Ментальные")]
    [InlineData("social", "Бывший гуль", "Социальные")]
    [InlineData("supernatural", "Истинная Вера", "Сверхъестественные")]
    public void Catalog_FindByCategory(string categoryId, string russianName, string expectedCategoryName)
    {
        var items = VampireHelpMeritsFlawsCatalogFromJson.ItemsByCategory(categoryId);
        var found = items.FirstOrDefault(i => i.Name == russianName);
        Assert.NotNull(found);
        Assert.Equal(russianName, found!.Name);

        // Перекрёстная проверка через Document: категория существует с правильным именем.
        var doc = VampireHelpMeritsFlawsCatalogFromJson.LoadDocument();
        var cat = doc.Categories.First(c => c.Id == categoryId);
        Assert.Equal(expectedCategoryName, cat.Name);
    }

    [Fact]
    public void BuildSection_Returns163Items()
    {
        // Сбрасываем кэш, чтобы убедиться, что источник — JSON.
        VampireHelpMeritsFlawsCatalogFromJson.ResetForTests();

        var section = VampireHelpMeritsFlawsCatalogFromJson.BuildSection();
        Assert.Equal("merits_flaws", section.Key);
        Assert.Equal(163, section.Items.Count);
    }

    [Fact]
    public void BuildSection_ItemsCarryTypeAndCategory()
    {
        VampireHelpMeritsFlawsCatalogFromJson.ResetForTests();
        var section = VampireHelpMeritsFlawsCatalogFromJson.BuildSection();
        foreach (var item in section.Items)
        {
            Assert.NotNull(item.Extra);
            Assert.Contains("|", item.Extra); // формат: "<typeRu>|<categoryId>|<type>"
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.Description));
        }
    }

    // ─── Тесты интеграции с VampireMeritsFlawsCatalog (Wizard UI) ─────

    [Fact]
    public void VampireMeritsFlawsCatalog_LoadsFromJson()
    {
        // Если JSON не посеян — посеем для теста.
        VampireHelpMeritsFlawsCatalogFromJson.EnsureSeeded();

        Assert.NotEmpty(VampireMeritsFlawsCatalog.Merits);
        Assert.NotEmpty(VampireMeritsFlawsCatalog.Flaws);

        // Проверяем, что дошли новые позиции (в т.ч. сверхъестественные).
        Assert.Contains(VampireMeritsFlawsCatalog.Merits, m => m.Name == "Истинная Вера");
        Assert.Contains(VampireMeritsFlawsCatalog.Merits, m => m.Name == "Таинство диаблери");
        Assert.Contains(VampireMeritsFlawsCatalog.Flaws, f => f.Name == "Рок");
        Assert.Contains(VampireMeritsFlawsCatalog.Flaws, f => f.Name == "Светобоязнь");
    }

    [Fact]
    public void VampireMeritsFlawsCatalog_CategoriesAreFour()
    {
        VampireHelpMeritsFlawsCatalogFromJson.EnsureSeeded();

        var categories = VampireMeritsFlawsCatalog.Merits
            .Select(m => m.Category)
            .Concat(VampireMeritsFlawsCatalog.Flaws.Select(f => f.Category))
            .Distinct()
            .ToList();

        Assert.Contains("Физические", categories);
        Assert.Contains("Ментальные", categories);
        Assert.Contains("Социальные", categories);
        Assert.Contains("Сверхъестественные", categories);
    }

    [Fact]
    public void VampireMeritsFlawsCatalog_ParseCost_Basic()
    {
        Assert.Equal(1, VampireMeritsFlawsCatalog.ParseCost("1 пункт"));
        Assert.Equal(3, VampireMeritsFlawsCatalog.ParseCost("3 пункта"));
        Assert.Equal(4, VampireMeritsFlawsCatalog.ParseCost("4 пункта"));
        Assert.Equal(7, VampireMeritsFlawsCatalog.ParseCost("7 пунктов"));
        Assert.Equal(1, VampireMeritsFlawsCatalog.ParseCost("1-3 пункта"));
    }

    [Fact]
    public void IsValidCost_AcceptsRange1to7()
    {
        Assert.True(VampireMeritsFlawsCatalog.IsValidCost(1));
        Assert.True(VampireMeritsFlawsCatalog.IsValidCost(7));
        Assert.False(VampireMeritsFlawsCatalog.IsValidCost(0));
        Assert.False(VampireMeritsFlawsCatalog.IsValidCost(8));
        Assert.False(VampireMeritsFlawsCatalog.IsValidCost(-1));
    }
}
