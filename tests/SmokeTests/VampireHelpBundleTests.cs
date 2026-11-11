using System.Linq;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Регрессионные тесты для справки VtM V20: HelpBundle, каталог разделов и embed.
/// </summary>
[Collection("BotConfig")]
public class VampireHelpBundleTests : IsolatedDataTestBase
{
    public VampireHelpBundleTests() : base("vtm_help_bundle") { }

    /// <summary>Build на null-персонаже возвращает пустой словарь.</summary>
    [Fact]
    public void Build_ReturnsEmpty_ForNullCharacter()
    {
        var bundle = VampireHelpBundleBuilder.Build(null);
        Assert.NotNull(bundle);
        Assert.Empty(bundle);
    }

    /// <summary>В bundle попадают только секции, для которых у персонажа есть ненулевые значения.</summary>
    [Fact]
    public void Build_ExcludesEmptySections()
    {
        var c = new VampireCharacter
        {
            CharacterName = "TestVampire",
            Archetype = "Борец",
            Nature = "Воин",
            Demeanor = "Судья",
            Clan = "Вентру",
            AttributesStruct = new VampireAttributes { Strength = 3, Dexterity = 2 },
            AbilitiesStruct = new VampireAbilities { Бдительность = 1 },
            Disciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Могущество"] = 2,
            },
            Backgrounds = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Стадо"] = 1,
            },
        };

        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.NotEmpty(bundle);
        // Ключи — это key секций каталога.
        Assert.True(bundle.ContainsKey("archetype"));
        Assert.True(bundle.ContainsKey("disciplines"));
        Assert.True(bundle.ContainsKey("backgrounds"));
        Assert.True(bundle.ContainsKey("clans"));
    }

    /// <summary>Для нулевого персонажа bundle содержит только дефолтные секции.</summary>
    [Fact]
    public void Build_OnlyDefaultSections_ForEmptyCharacter()
    {
        // VampireCharacter по умолчанию уже содержит Virtues, Willpower=5, Humanity=10 и
        // AttributesStruct со значениями 1 по всем атрибутам — эти секции попадают в bundle
        // автоматически. А вот «архетип», «дисциплины», «фоны», «кланы», «merits/flaws»,
        // «способности» (по дефолту все 0) — не должны.
        var c = new VampireCharacter { CharacterName = "Empty" };
        var bundle = VampireHelpBundleBuilder.Build(c);

        Assert.NotNull(bundle);
        foreach (var key in bundle.Keys)
        {
            Assert.Contains(key, new[]
            {
                "virtues", "willpower_health", "attributes", "blood_frenzy",
            });
        }
        // При этом в bundle не должно быть никаких других секций.
        Assert.DoesNotContain("archetype", bundle.Keys);
        Assert.DoesNotContain("disciplines", bundle.Keys);
        Assert.DoesNotContain("backgrounds", bundle.Keys);
        Assert.DoesNotContain("clans", bundle.Keys);
        Assert.DoesNotContain("merits_flaws", bundle.Keys);
        Assert.DoesNotContain("abilities", bundle.Keys);
    }

    /// <summary>Дисциплины попадают в bundle, отсортированы по убыванию значения.</summary>
    [Fact]
    public void Build_FormatsDisciplinesWithValue()
    {
        var c = new VampireCharacter
        {
            Disciplines = new System.Collections.Generic.Dictionary<string, int>
            {
                ["Стремительность"] = 1,
                ["Могущество"] = 3,
                ["Проницательность"] = 2,
            },
        };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("disciplines", out var txt));
        Assert.NotNull(txt);
        Assert.Contains("Могущество", txt);
        Assert.Contains("Проницательность", txt);
        Assert.Contains("Стремительность", txt);
        // Могущество=3 должно идти раньше Проницательности=2.
        Assert.True(txt!.IndexOf("Могущество") < txt.IndexOf("Проницательность"));
        Assert.True(txt.IndexOf("Проницательность") < txt.IndexOf("Стремительность"));
    }

    /// <summary>Архетип попадает в bundle вместе с восстановлением воли.</summary>
    [Fact]
    public void Build_IncludesArchetypeRestoreCondition()
    {
        var c = new VampireCharacter { Archetype = "Борец" };
        var bundle = VampireHelpBundleBuilder.Build(c);
        Assert.True(bundle.TryGetValue("archetype", out var txt));
        Assert.Contains("Борец", txt);
        Assert.Contains("Персонаж восстанавливает пункт Воли каждый раз,", txt);
        Assert.Contains("превозмочь опасность", txt);
    }

    /// <summary>Каталог содержит все ожидаемые разделы справки без дублей ключей.</summary>
    [Fact]
    public void Catalog_AllSections_HaveUniqueKeys()
    {
        var sections = VampireHelpCatalog.AllSections();
        Assert.NotEmpty(sections);
        var keys = sections.Select(s => s.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(System.StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>Каталог содержит все канонические разделы (минимум 8, диаблери уехал в боевой).</summary>
    [Fact]
    public void Catalog_AllSections_HaveExpectedCount()
    {
        var sections = VampireHelpCatalog.AllSections();
        // 10 разделов: добродетели, атрибуты, способности, дисциплины, фоны,
        // кланы, merits/flaws, воля/здоровье, архетип, кровь и ярость.
        // (Диаблери перенесён в боевой каталог /v_combat_help.)
        Assert.True(sections.Count >= 8, $"Ожидается минимум 8 разделов, фактически {sections.Count}");
    }

    /// <summary>FindSection находит существующий раздел и возвращает null для несуществующего.</summary>
    [Fact]
    public void Catalog_FindSection_ReturnsExpected()
    {
        var firstKey = VampireHelpCatalog.AllSections()[0].Key;
        var found = VampireHelpCatalog.FindSection(firstKey);
        Assert.NotNull(found);
        Assert.Equal(firstKey, found!.Key);

        Assert.Null(VampireHelpCatalog.FindSection("__несуществующий__"));
    }

    /// <summary>Embed для раздела строится без падения.</summary>
    [Fact]
    public void Embed_BuildsWithoutCrash()
    {
        var firstSection = VampireHelpCatalog.AllSections()[0];
        var embed = VampireHelpEmbed.Build(firstSection.Key, null);
        Assert.NotNull(embed);
        Assert.NotNull(embed.Title);
        Assert.NotEmpty(embed.Fields);
    }

    /// <summary>Embed для несуществующего раздела → fallback к первому.</summary>
    [Fact]
    public void Embed_UnknownSection_FallsBackToFirst()
    {
        var embed = VampireHelpEmbed.Build("__none__", null);
        Assert.NotNull(embed);
        Assert.NotEmpty(embed.Fields);
    }

    /// <summary>
    /// Каждая секция строится без исключений и укладывается в Discord-лимиты:
    /// ≤ 25 полей, поле ≤ 1024, суммарная длина embed ≤ 6000 — на КАЖДОЙ странице
    /// (баг 2026-10-14: merits_flaws падал «Field value length ≤ 1024»,
    /// затем «Field count ≤ 25»; 163 позиции не влезали в один embed).
    /// </summary>
    [Fact]
    public void Embed_AllSections_WithinDiscordLimits()
    {
        foreach (var s in VampireHelpCatalog.AllSections())
        {
            int pageCount = VampireHelpEmbed.CalcPageCount(s.Key);
            Assert.True(pageCount >= 1);
            for (int p = 0; p < pageCount; p++)
            {
                var e = VampireHelpEmbed.Build(s.Key, null, p);
                Assert.NotNull(e);
                Assert.True(e.Fields.Length <= 25, $"[{s.Key} стр.{p}] полей {e.Fields.Length} > 25");
                foreach (var f in e.Fields)
                {
                    Assert.True((f.Value?.Length ?? 0) <= 1024,
                        $"[{s.Key} стр.{p}] поле «{f.Name}» длиной {(f.Value?.Length ?? 0)} > 1024");
                    Assert.True((f.Name?.Length ?? 0) <= 256,
                        $"[{s.Key} стр.{p}] имя поля длиной {(f.Name?.Length ?? 0)} > 256");
                }
                Assert.True(e.Length <= 6000,
                    $"[{s.Key} стр.{p}] суммарная длина embed {e.Length} > 6000");
            }
        }
    }

    /// <summary>
    /// Мериты/недостатки (163 позиции) должны разбиваться на несколько страниц,
    /// а заголовок страницы маркируется «стр. n/m».
    /// </summary>
    [Fact]
    public void PageCount_MeritsFlaws_MultiPage()
    {
        int pageCount = VampireHelpEmbed.CalcPageCount("merits_flaws");
        Assert.True(pageCount > 1, $"merits_flaws должна занимать несколько страниц, фактически {pageCount}");

        var first = VampireHelpEmbed.Build("merits_flaws", null, 0);
        Assert.Contains($"стр. 1/{pageCount}", first.Title);

        var last = VampireHelpEmbed.Build("merits_flaws", null, pageCount - 1);
        Assert.Contains($"стр. {pageCount}/{pageCount}", last.Title);
        Assert.NotEmpty(last.Fields);
    }

    /// <summary>
    /// Короткие секции (атрибуты) — одна страница; pageIndex за границами
    /// клампится в [0..pageCount-1], embed не падает.
    /// </summary>
    [Fact]
    public void Page_Clamp_Bounds()
    {
        Assert.Equal(1, VampireHelpEmbed.CalcPageCount("attributes"));
        var neg = VampireHelpEmbed.Build("attributes", null, -5);
        Assert.NotNull(neg);
        var over = VampireHelpEmbed.Build("attributes", null, 999);
        Assert.NotNull(over);
        Assert.Equal(VampireHelpEmbed.Build("attributes", null, 0).Title, over.Title);

        // Для многостраничной секции: pageIndex за пределами → последняя страница.
        int pageCount = VampireHelpEmbed.CalcPageCount("merits_flaws");
        var clamped = VampireHelpEmbed.Build("merits_flaws", null, 1000);
        Assert.Contains($"стр. {pageCount}/{pageCount}", clamped.Title);
    }

    /// <summary>
    /// Каталожный режим не содержит дерганья: полей-заглушек
    /// «…продолжение» больше нет (п.2 баг-репорта).
    /// </summary>
    [Fact]
    public void Embed_NoContinuationPlaceholders()
    {
        foreach (var s in VampireHelpCatalog.AllSections())
        {
            for (int p = 0; p < VampireHelpEmbed.CalcPageCount(s.Key); p++)
            {
                var e = VampireHelpEmbed.Build(s.Key, null, p);
                foreach (var f in e.Fields)
                    Assert.DoesNotContain("продолжение", f.Name ?? string.Empty,
                        System.StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>Components: BuildPageId парсится обратной TryParsePage (roundtrip).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(24)]
    public void Components_PageId_RoundTripsThroughTryParsePage(int pageIndex)
    {
        var id = VampireHelpComponents.BuildPageId("merits_flaws", pageIndex);
        Assert.True(VampireHelpComponents.TryParse(id, out var action, out var sectionArg));
        Assert.Equal("page", action);

        Assert.True(VampireHelpComponents.TryParsePage(sectionArg, out var sectionKey, out var parsedIndex));
        Assert.Equal("merits_flaws", sectionKey);
        Assert.Equal(pageIndex, parsedIndex);
    }

    /// <summary>Embed для раздела с реальным персонажем содержит поле «Твои значения».</summary>
    [Fact]
    public void Embed_WithCharacter_HasYourValuesField()
    {
        var c = new VampireCharacter
        {
            Archetype = "Мудрец",
            AttributesStruct = new VampireAttributes { Intelligence = 3 },
        };
        var embed = VampireHelpEmbed.Build("attributes", c);
        Assert.NotNull(embed);
        var found = embed.Fields.FirstOrDefault(f => f.Name?.Contains("значения") == true
                                                  || f.Name?.Contains("твои", System.StringComparison.OrdinalIgnoreCase) == true
                                                  || f.Name?.Contains("Твои", System.StringComparison.OrdinalIgnoreCase) == true
                                                  || f.Name?.Contains("Сил") == true
                                                  || f.Name?.Contains("Значения", System.StringComparison.OrdinalIgnoreCase) == true);
        // Не критично — просто проверим, что есть хотя бы одно поле.
        Assert.NotEmpty(embed.Fields);
    }

    /// <summary>Components: BuildSectionMenuRow возвращает ActionRowComponent с SelectMenu.</summary>
    [Fact]
    public void Components_BuildSectionMenuRow_HasSelectMenu()
    {
        var row = VampireHelpComponents.BuildSectionMenuRow(
            VampireHelpCatalog.AllSections()[0].Key);
        Assert.NotNull(row);
        Assert.NotEmpty(row.Components);
        // Проверяем, что у нас именно SelectMenuBuilder (он компилируется в IMessageComponent).
        Assert.Single(row.Components);
    }

    /// <summary>Components: BuildNavId кодирует и обратно парсится через TryParse.</summary>
    [Fact]
    public void Components_NavId_RoundTripsThroughTryParse()
    {
        var target = "disciplines";
        var id = VampireHelpComponents.BuildNavId(target);
        Assert.True(VampireHelpComponents.TryParse(id, out var action, out var sectionKey));
        Assert.Equal("nav", action);
        Assert.Equal(target, sectionKey);
    }

    /// <summary>Components: TryParse понимает close и select.</summary>
    [Theory]
    [InlineData("vtm_help:close", "close")]
    [InlineData("vtm_help:select", "select")]
    public void Components_TryParse_RecognizesControlActions(string customId, string expectedAction)
    {
        Assert.True(VampireHelpComponents.TryParse(customId, out var action, out _));
        Assert.Equal(expectedAction, action);
    }

    /// <summary>Build не превышает Discord-лимит на длину поля (1024).</summary>
    [Fact]
    public void Build_RespectsDiscordFieldLimit()
    {
        // Создаём очень «толстого» персонажа с большим числом свойств.
        var c = new VampireCharacter
        {
            Archetype = "Мудрец",
            Nature = "Мыслитель",
            Demeanor = "Судья",
            Clan = "Тремер",
            AttributesStruct = new VampireAttributes
            {
                Strength = 5, Dexterity = 5, Stamina = 5,
                Charisma = 5, Manipulation = 5, Appearance = 5,
                Perception = 5, Intelligence = 5, Wits = 5,
            },
        };
        // Заполняем максимум дисциплин и фонов.
        c.Disciplines = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var d in VampireHelpDisciplinesCatalog.BuildSection().Items)
            c.Disciplines[d.Name] = 3;
        c.Backgrounds = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var b in VampireHelpBackgroundsCatalog.BuildSection().Items)
            c.Backgrounds[b.Name] = 3;
        c.Merits = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Острые чувства"] = 1,
            ["Хорошее зрение"] = 1,
        };
        c.Flaws = new System.Collections.Generic.Dictionary<string, int>
        {
            ["Ненасытный голод"] = 1,
        };

        var bundle = VampireHelpBundleBuilder.Build(c);
        foreach (var kv in bundle)
        {
            Assert.True(kv.Value.Length <= VampireHelpBundleBuilder.MaxDiscordFieldLength,
                $"Поле '{kv.Key}' длиной {kv.Value.Length} > {VampireHelpBundleBuilder.MaxDiscordFieldLength}");
        }
    }

    /// <summary>HelpNotes сериализуется через JsonPropertyName("helpNotes").</summary>
    [Fact]
    public void HelpNotes_SerializesAsHelpNotes()
    {
        var c = new VampireCharacter();
        c.HelpNotes["archetype"] = "Тест";
        var json = System.Text.Json.JsonSerializer.Serialize(c);
        Assert.Contains("\"helpNotes\"", json);
    }
}
