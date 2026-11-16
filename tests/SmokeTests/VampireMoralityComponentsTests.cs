using System;
using System.Linq;
using Discord;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

public class VampireMoralityComponentsTests
{
    [Fact]
    public void Build_HasConscienceCheckButtonOnly()
    {
        // Редизайн 2026-11-17: расстройствами управляет мастер (/v_derangements),
        // под листом осталась одна кнопка — «Проверка совести».
        var c = new VampireCharacter { CharacterId = Guid.NewGuid() };
        var mc = VampireMoralityComponents.Build(c.CharacterId);
        var row = Assert.IsType<ActionRowComponent>(Assert.Single(mc.Components));
        var buttons = row.Components.OfType<ButtonComponent>().ToList();
        Assert.Single(buttons);
        Assert.Equal("Проверка совести", buttons[0].Label);
        Assert.Equal(ButtonStyle.Success, buttons[0].Style);
    }

    [Fact]
    public void Build_EmptyGuid_Throws()
    {
        Assert.Throws<ArgumentException>(() => VampireMoralityComponents.Build(Guid.Empty));
    }

    [Theory]
    [InlineData(MoralityAction.ConscienceCheck)]
    public void BuildId_Roundtrips(MoralityAction action)
    {
        var id = Guid.NewGuid();
        var cid = VampireMoralityComponents.BuildId(action, id);
        Assert.True(VampireMoralityComponents.TryParse(cid, out var parsedAction, out var parsedId));
        Assert.Equal(action, parsedAction);
        Assert.Equal(id, parsedId);
    }

    [Fact]
    public void TryParse_LegacySelectMenu_RejectedByButtonParser()
    {
        // Старые live-сообщения: SelectMenu расстройств перенесён в /v_derangements.
        var id = Guid.NewGuid();
        Assert.False(VampireMoralityComponents.TryParse($"vtm_moral:sel:{id:N}", out _, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("vtm_btn:close:abc")]
    [InlineData("vtm_moral:notanaction:abc123")]
    [InlineData("vtm_moral:add:")]
    [InlineData("vtm_moral:add:notaguid")]
    [InlineData("vtm_moral:sel:notaguid")]
    public void TryParse_ReturnsFalse_ForForeignInputs(string cid)
    {
        Assert.False(VampireMoralityComponents.TryParse(cid, out _, out _));
    }

    [Fact]
    public void IsOurs_OnlyOurPrefix()
    {
        Assert.True(VampireMoralityComponents.IsOurs("vtm_moral:conscience:abc"));
        Assert.False(VampireMoralityComponents.IsOurs("vtm_btn:close:abc"));
        Assert.False(VampireMoralityComponents.IsOurs(""));
    }
}
