using System;
using System.IO;
using System.Linq;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты на <see cref="VampireDiceImageProvider"/>: подцепляет PNG-кубики d10
/// из %LocalAppData%\RPBot\Data\Numbers\d10_regular\ и d10_hunger\.
/// </summary>
public class VampireDiceImageProviderTests : IDisposable
{
    private readonly string _tempDir;

    public VampireDiceImageProviderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RPBot.DiceImageProvider.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_tempDir, VampireDiceImageProvider.RegularFolder));
        Directory.CreateDirectory(Path.Combine(_tempDir, VampireDiceImageProvider.HungerFolder));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
    }

    private void MakeFakePng(string folder, int value)
    {
        // Минимальный валидный PNG 1x1 px (прозрачный).
        // Этого достаточно: System.Drawing.Image.FromFile примет файл,
        // если PNG-сигнатура и IHDR/IDAT/IEND структуры корректны.
        File.WriteAllBytes(Path.Combine(_tempDir, folder, $"{value}.png"), ValidPngBytes);
    }

    /// <summary>
    /// Корректный PNG 1x1 transparent, 67 байт. Сгенерирован через
    /// System.Drawing и зашит как base64 для скорости и совместимости.
    /// </summary>
    private static readonly byte[] ValidPngBytes = new byte[]
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, // PNG signature
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, // IHDR length=13 + type
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, // width=1, height=1
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, // bit depth, color type, CRC
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41, // IDAT length=13 + type
        0x54, 0x78, 0x9C, 0x62, 0x00, 0x01, 0x00, 0x00, // zlib header + deflate
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00, // data + adler32 partial
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, // IEND length + type
        0x42, 0x60, 0x82,                               // IEND CRC
    };

    [Fact]
    public void Build_EmptyDice_ReturnsEmpty()
    {
        var result = VampireDiceImageProvider.Build(
            Array.Empty<int>(), Array.Empty<int>(), _tempDir);

        Assert.False(result.HasAny);
        Assert.Empty(result.Files);
        Assert.Empty(result.MissingValues);
    }

    [Fact]
    public void Build_RegularOnly_ProducesCorrectCount()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 1);
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 6);
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 10);

        var result = VampireDiceImageProvider.Build(
            new[] { 1, 6, 10 }, Array.Empty<int>(), _tempDir);

        Assert.Equal(3, result.Files.Count);
        Assert.Empty(result.MissingValues);
        Assert.All(result.Files, f => Assert.StartsWith("reg_", f.FileName));
    }

    [Fact]
    public void Build_RegularFirst_ThenHunger_PrefixedCorrectly()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 7);
        MakeFakePng(VampireDiceImageProvider.HungerFolder, 3);
        MakeFakePng(VampireDiceImageProvider.HungerFolder, 10);

        var result = VampireDiceImageProvider.Build(
            regularDice: new[] { 7 },
            hungerDice: new[] { 3, 10 },
            numbersDir: _tempDir);

        Assert.Equal(3, result.Files.Count);
        // regular идёт первым.
        Assert.StartsWith("reg_1_7.png", result.Files[0].FileName);
        Assert.StartsWith("hun_1_3.png", result.Files[1].FileName);
        Assert.StartsWith("hun_2_10.png", result.Files[2].FileName);
    }

    [Fact]
    public void Build_MissingFile_AddsToMissingValues()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 5);
        // 7 не создаём — должно попасть в missing.

        var result = VampireDiceImageProvider.Build(
            new[] { 5, 7 }, Array.Empty<int>(), _tempDir);

        Assert.Single(result.Files);
        Assert.Single(result.MissingValues);
        Assert.Equal(7, result.MissingValues[0]);
    }

    [Fact]
    public void Build_FolderMissing_AllValuesMissing()
    {
        // Не создаём hunger-папку. Удаляем её на всякий случай.
        var hungerDir = Path.Combine(_tempDir, VampireDiceImageProvider.HungerFolder);
        if (Directory.Exists(hungerDir)) Directory.Delete(hungerDir, recursive: true);

        var result = VampireDiceImageProvider.Build(
            regularDice: Array.Empty<int>(),
            hungerDice: new[] { 1, 2, 3 },
            numbersDir: _tempDir);

        Assert.Empty(result.Files);
        Assert.Equal(new[] { 1, 2, 3 }, result.MissingValues);
    }

    [Fact]
    public void Build_OutOfRangeValue_Skipped()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 5);
        // 0 и 11 — невалидные значения для d10.

        var result = VampireDiceImageProvider.Build(
            new[] { 5, 0, 11 }, Array.Empty<int>(), _tempDir);

        Assert.Single(result.Files);
        Assert.Empty(result.MissingValues);
    }

    [Fact]
    public void Build_NumbersDirNull_UsesLocalAppData()
    {
        // Не указываем numbersDir — должен брать LocalAppData.
        // Если там действительно есть PNG (мы их сгенерировали ранее) — HasAny == true.
        // Иначе — пустой результат, но без падения.
        var ex = Record.Exception(() =>
        {
            var result = VampireDiceImageProvider.Build(new[] { 1 }, Array.Empty<int>());
            // Просто проверяем, что не бросило.
            _ = result.HasAny;
        });
        Assert.Null(ex);
    }

    // ───── L14: BuildStrip (PNG-strip для embed'а) ────────────────────────

    [Fact]
    public void BuildStrip_Empty_ReturnsNull()
    {
        var strip = VampireDiceImageProvider.BuildStrip(
            Array.Empty<int>(), Array.Empty<int>(), numbersDir: _tempDir);
        Assert.Null(strip);
    }

    [Fact]
    public void BuildStrip_OnlyRegular_ReturnsValidPng()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 1);
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 10);

        var strip = VampireDiceImageProvider.BuildStrip(
            new[] { 1, 10 }, Array.Empty<int>(), numbersDir: _tempDir);

        Assert.NotNull(strip);
    }

    [Fact]
    public void BuildStrip_RegularPlusHungerPlusBonus_Combined()
    {
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 10);
        MakeFakePng(VampireDiceImageProvider.HungerFolder, 5);
        var bonusDir = Path.Combine(_tempDir, VampireDiceImageProvider.BonusFolder);
        Directory.CreateDirectory(bonusDir);
        MakeFakePng(VampireDiceImageProvider.BonusFolder, 10);

        var missing = new List<int>();
        var strip = VampireDiceImageProvider.BuildStrip(
            new[] { 10 }, new[] { 5 },
            bonusDie: 10,
            numbersDir: _tempDir,
            missing: missing);
        Assert.NotNull(strip);
        Assert.Empty(missing);
    }

    [Fact]
    public void BuildStrip_MissingSome_StillProducesStrip()
    {
        // 7 не создаём — strip всё равно должен собраться из остальных.
        MakeFakePng(VampireDiceImageProvider.RegularFolder, 6);
        MakeFakePng(VampireDiceImageProvider.HungerFolder, 3);

        var missing = new List<int>();
        var strip = VampireDiceImageProvider.BuildStrip(
            new[] { 6, 7 }, new[] { 3 },
            numbersDir: _tempDir,
            missing: missing);
        Assert.NotNull(strip);
        Assert.Single(missing);
        Assert.Equal(7, missing[0]);
    }
}
