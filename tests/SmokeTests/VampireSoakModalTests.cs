using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Разбор полей модалки поглощения: число урона, тип урона, класс брони
/// (включая короткие алиасы «1..5» и римские «I..V»).
/// </summary>
public class VampireSoakModalTests
{
    // --- TryParseDamage ---

    [Theory]
    [InlineData("3", 3)]
    [InlineData(" 12 ", 12)]
    [InlineData("0", 0)]
    [InlineData("30", 30)]
    public void TryParseDamage_AcceptsRange(string raw, int expected)
    {
        Assert.True(VampireSoakModal.TryParseDamage(raw, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("31")]
    public void TryParseDamage_RejectsInvalid(string raw)
    {
        Assert.False(VampireSoakModal.TryParseDamage(raw, out _));
    }

    // --- TryParseDamageType ---

    [Theory]
    [InlineData("лёгкие", DamageType.Bashing)]
    [InlineData("Легкое", DamageType.Bashing)]
    [InlineData("Л", DamageType.Bashing)]
    [InlineData("bashing", DamageType.Bashing)]
    [InlineData("B", DamageType.Bashing)]
    [InlineData("тяжёлые", DamageType.Lethal)]
    [InlineData("т", DamageType.Lethal)]
    [InlineData("Lethal", DamageType.Lethal)]
    [InlineData("губительные", DamageType.Aggravated)]
    [InlineData("Г", DamageType.Aggravated)]
    [InlineData("Agg", DamageType.Aggravated)]
    public void TryParseDamageType_AcceptsAliases(string raw, DamageType expected)
    {
        Assert.True(VampireSoakModal.TryParseDamageType(raw, out var type));
        Assert.Equal(expected, type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("калека")]
    [InlineData("урон")]
    public void TryParseDamageType_RejectsUnknown(string raw)
    {
        Assert.False(VampireSoakModal.TryParseDamageType(raw, out _));
    }

    // --- ResolveArmor: короткие алиасы ---

    [Theory]
    [InlineData("1", "класс_1", 1)]
    [InlineData("2", "класс_2", 2)]
    [InlineData("3", "класс_3", 3)]
    [InlineData("4", "класс_4", 4)]
    [InlineData("5", "класс_5", 5)]
    public void ResolveArmor_Digits(string raw, string expectedKey, int expectedProtection)
    {
        var armor = VampireSoakModal.ResolveArmor(raw);
        Assert.NotNull(armor);
        Assert.Equal(expectedKey, armor!.Key);
        Assert.Equal(expectedProtection, armor.Protection);
    }

    [Theory]
    [InlineData("I", "класс_1")]
    [InlineData("ii", "класс_2")]
    [InlineData("III", "класс_3")]
    [InlineData("iv", "класс_4")]
    [InlineData("V", "класс_5")]
    public void ResolveArmor_RomanNumerals(string raw, string expectedKey)
    {
        var armor = VampireSoakModal.ResolveArmor(raw);
        Assert.NotNull(armor);
        Assert.Equal(expectedKey, armor!.Key);
    }

    // --- ResolveArmor: ключи и названия из каталога ---

    [Theory]
    [InlineData("класс_1")]
    [InlineData("класс_5")]
    public void ResolveArmor_CatalogKeys(string raw)
    {
        var armor = VampireSoakModal.ResolveArmor(raw);
        Assert.Equal(raw, armor!.Key);
    }

    [Theory]
    [InlineData("Класс III — лёгкий бронежилет")]
    [InlineData("класс iii — ЛЁГКИЙ БРОНЕЖИЛЕТ")]
    public void ResolveArmor_ExactNameCaseInsensitive(string raw)
    {
        var armor = VampireSoakModal.ResolveArmor(raw);
        Assert.NotNull(armor);
        Assert.Equal("класс_3", armor!.Key);
    }

    // --- ResolveArmor: отсутствие/отказ ---

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ResolveArmor_EmptyMeansNoArmor(string? raw)
    {
        Assert.Null(VampireSoakModal.ResolveArmor(raw));
    }

    [Theory]
    [InlineData("кевлар")]
    [InlineData("6")]
    [InlineData("VI")]
    [InlineData("класс_9")]
    public void ResolveArmor_UnknownThrowsWithHint(string raw)
    {
        var ex = Assert.Throws<ArgumentException>(() => VampireSoakModal.ResolveArmor(raw));
        Assert.Contains("класс_N", ex.Message);
        // Справочная команда /v_armor удалена — подсказка ведёт в /v_combat_help.
        Assert.Contains("/v_combat_help", ex.Message);
        Assert.DoesNotContain("/v_armor", ex.Message);
    }
}