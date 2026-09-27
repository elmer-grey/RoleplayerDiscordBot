using System;
using System.Collections.Generic;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

[Collection("BotConfig")]
public class VampireExperienceEmbedTests : IsolatedDataTestBase
{
    public VampireExperienceEmbedTests() : base("vtm_xp_embed") { }

    private static VampireCharacter MakeCharacter(int current, int total)
    {
        var c = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "TestMerge",
            ExperienceCurrent = current,
            ExperienceTotal = total,
        };
        return c;
    }

    private static List<string> FieldNames(IEmbed embed)
        => embed.Fields.Select(f => f.Name).ToList();

    [Fact]
    public void Build_WithValues_ShowsAvailableSpentTotal()
    {
        var c = MakeCharacter(current: 12, total: 30);

        var embed = VampireExperienceEmbed.Build(c);

        Assert.Equal("Опыт (V20 стр. 116)", embed.Description);
        var names = FieldNames(embed);
        Assert.Contains("Доступно", names);
        Assert.Contains("Потрачено", names);
        Assert.Contains("Всего за карьеру", names);
    }

    [Fact]
    public void Build_WithZeroTotal_HidesSpentAndTotal()
    {
        var c = MakeCharacter(current: 0, total: 0);

        var embed = VampireExperienceEmbed.Build(c);

        var names = FieldNames(embed);
        Assert.Contains("Доступно", names);
        Assert.Contains("Потрачено", names);
        Assert.Contains("Всего за карьеру", names);
        // При total == 0 поля «Потрачено» и «Всего за карьеру» показывают «—»
        var spent = embed.Fields.First(f => f.Name == "Потрачено");
        var total = embed.Fields.First(f => f.Name == "Всего за карьеру");
        Assert.Equal("—", spent.Value);
        Assert.Equal("—", total.Value);
    }

    [Fact]
    public void Build_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => VampireExperienceEmbed.Build(null!));
    }
}
