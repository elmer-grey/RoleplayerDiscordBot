using RPBot.VtM;
using Xunit;

namespace SmokeTests;

public class VampireAvatarValidatorTests
{
    [Fact]
    public void LooksLikeImage_Png_True()
    {
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
        Assert.True(VampireAvatarValidator.LooksLikeImage(png, png.Length));
    }

    [Fact]
    public void LooksLikeImage_Jpeg_True()
    {
        byte[] jpg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        Assert.True(VampireAvatarValidator.LooksLikeImage(jpg, jpg.Length));
    }

    [Fact]
    public void LooksLikeImage_Webp_True()
    {
        // "RIFF????WEBP"
        byte[] webp =
        {
            (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x00, 0x00, 0x00, 0x00,
            (byte)'W', (byte)'E', (byte)'B', (byte)'P'
        };
        Assert.True(VampireAvatarValidator.LooksLikeImage(webp, webp.Length));
    }

    [Fact]
    public void LooksLikeImage_Gif_False() // GIF не входит в whitelist расширений
    {
        byte[] gif = { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' };
        Assert.False(VampireAvatarValidator.LooksLikeImage(gif, gif.Length));
    }

    [Fact]
    public void LooksLikeImage_Html_False()
    {
        byte[] html = { (byte)'<', (byte)'h', (byte)'t', (byte)'m', (byte)'l', (byte)'>' };
        Assert.False(VampireAvatarValidator.LooksLikeImage(html, html.Length));
    }

    [Fact]
    public void LooksLikeImage_TooShort_False()
    {
        byte[] tiny = { 0xFF, 0xD8 };
        Assert.False(VampireAvatarValidator.LooksLikeImage(tiny, tiny.Length));
    }
}
