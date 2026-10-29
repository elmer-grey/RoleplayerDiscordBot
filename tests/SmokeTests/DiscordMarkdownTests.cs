using RPBot.Util;
using Xunit;

namespace SmokeTests;

public class DiscordMarkdownTests
{
    [Theory]
    [InlineData("ke_kew", "ke\\_kew")]
    [InlineData("болд*ик", "болд\\*ик")]
    [InlineData("~тильда~", "\\~тильда\\~")]
    [InlineData("ко`д", "ко\\`д")]
    [InlineData("a>b", "a\\>b")]
    public void EscapeText_ScreensSpecialCharacters(string raw, string expected)
    {
        Assert.Equal(expected, DiscordMarkdown.EscapeText(raw));
    }

    [Theory]
    [InlineData("Обычный ник", "Обычный ник")]
    [InlineData("", "")]
    public void EscapeText_KeepsPlainText(string raw, string expected)
    {
        Assert.Equal(expected, DiscordMarkdown.EscapeText(raw));
    }

    [Fact]
    public void EscapeText_HandlesNull()
    {
        Assert.Equal("", DiscordMarkdown.EscapeText(null));
    }
}