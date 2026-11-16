using System;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

public class VampireExperienceComponentsTests
{
    [Fact]
    public void BuildMainMenu_HasCategoryMenuAndPlusOne()
    {
        var id = Guid.NewGuid();
        var mc = VampireExperienceComponents.BuildMainMenu(id);
        var selectMenus = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components).OfType<SelectMenuComponent>().ToList();
        var buttons = mc.Components.OfType<ActionRowComponent>()
            .SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();
        var menu = Assert.Single(selectMenus);
        Assert.Equal(VampireExperienceComponents.CatCustomId(id), menu.CustomId);
        Assert.Equal(6, menu.Options.Count());
        Assert.Contains(buttons, b => b.CustomId == VampireExperienceComponents.Plus1CustomId(id));
    }

    [Fact]
    public void TryParse_CategoryMenu_SetsShowCategory()
    {
        var id = Guid.NewGuid();
        Assert.True(VampireExperienceComponents.TryParse(
            VampireExperienceComponents.CatCustomId(id),
            out var action, out var parsedId, out var catIdx, out var target));
        Assert.Equal(ExperienceAction.ShowCategory, action);
        Assert.Equal(id, parsedId);
        Assert.Equal(-1, catIdx);
        Assert.Equal(string.Empty, target);
    }

    [Fact]
    public void TryParse_TargetMenu_KeepsCategoryIndex()
    {
        var id = Guid.NewGuid();
        Assert.True(VampireExperienceComponents.TryParse(
            VampireExperienceComponents.PickCustomId(id, 2),
            out var action, out var parsedId, out var catIdx, out var target));
        Assert.Equal(ExperienceAction.ShowCategory, action);
        Assert.Equal(id, parsedId);
        Assert.Equal(2, catIdx);
    }

    [Fact]
    public void TryParse_Buy_DecodesTargetName()
    {
        var id = Guid.NewGuid();
        var cid = VampireExperienceComponents.BuyCustomId(id, 1, "Обращение с животными");
        Assert.True(cid.Length <= 100, $"customId {cid.Length} > 100");
        Assert.True(VampireExperienceComponents.TryParse(
            cid, out var action, out var parsedId, out var catIdx, out var target));
        Assert.Equal(ExperienceAction.Buy, action);
        Assert.Equal(id, parsedId);
        Assert.Equal(1, catIdx);
        Assert.Equal("Обращение с животными", target);
    }

    [Theory]
    [InlineData("vtm_xp:grant:abc")]
    [InlineData("vtm_xp:plus1:notaguid")]
    [InlineData("vtm_xp:buy:abc123:1:")]
    [InlineData("")]
    [InlineData("vtm_xp:notanaction:abc123")]
    public void TryParse_ReturnsFalse_ForInvalid(string cid)
    {
        Assert.False(VampireExperienceComponents.TryParse(cid, out _, out _, out _, out _));
    }

    [Fact]
    public void EncodeDecode_RoundtripsSpaces()
    {
        var raw = "Обращение с животными";
        Assert.Equal("Обращение_с_животными", VampireExperienceComponents.Encode(raw));
        Assert.Equal(raw, VampireExperienceComponents.Decode(VampireExperienceComponents.Encode(raw)));
    }

    [Fact]
    public void IsOurs_OnlyOurPrefix()
    {
        Assert.True(VampireExperienceComponents.IsOurs("vtm_xp:plus1:abc123"));
        Assert.False(VampireExperienceComponents.IsOurs("vtm_btn:close:abc"));
        Assert.False(VampireExperienceComponents.IsOurs(""));
    }
}
