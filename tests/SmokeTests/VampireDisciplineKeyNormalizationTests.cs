using System.Collections.Generic;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты для <see cref="VampireDisciplineKeyNormalization"/>.
/// Проверяют: канонизацию регистровых вариантов каталожных имён,
/// нетронутость чужих (некаталожных) ключей и no-op для уже чистых словарей.
/// </summary>
public class VampireDisciplineKeyNormalizationTests
{
    [Fact]
    public void Empty_NoOp()
    {
        var chars = new Dictionary<System.Guid, VampireCharacter>();
        Assert.Equal(0, VampireDisciplineKeyNormalization.Normalize(chars));
    }

    [Fact]
    public void CaseVariant_Normalized_And_Idempotent()
    {
        var c = new VampireCharacter { PlayerName = "p1" };
        c.Disciplines["затмение"] = 2;
        c.FreebieDisciplines["ЯСНОВИДЕНИЕ"] = 1;

        Assert.True(VampireDisciplineKeyNormalization.NormalizeCharacter(c));
        Assert.Equal(2, c.Disciplines["Затмение"]);
        Assert.False(c.Disciplines.ContainsKey("затмение"));
        Assert.Equal(1, c.FreebieDisciplines["Ясновидение"]);

        // Идемпотентность: второй проход ничего не меняет.
        Assert.False(VampireDisciplineKeyNormalization.NormalizeCharacter(c));
    }

    [Fact]
    public void UnknownKey_NonCaitiff_LogsOnly_NotTouched()
    {
        var c = new VampireCharacter { PlayerName = "p1", Clan = "Тремер" };
        c.Disciplines["Затмени"] = 1;
        c.Disciplines["Ясновидение"] = 1;

        // Ключ не канонизируется (нет в каталоге) и не удаляется —
        // только попадает в лог.
        Assert.False(VampireDisciplineKeyNormalization.NormalizeCharacter(c));
        Assert.Equal(1, c.Disciplines["Затмени"]);
        Assert.Equal(1, c.Disciplines["Ясновидение"]);
    }

    [Fact]
    public void CaseVariant_ConflictWithExisting_KeepsBoth()
    {
        var c = new VampireCharacter { PlayerName = "p1", Clan = "Тремер" };
        c.Disciplines["затмение"] = 1;
        c.Disciplines["Затмение"] = 2;

        Assert.False(VampireDisciplineKeyNormalization.NormalizeCharacter(c));
        // Канонический ключ сохранил своё значение, неканонический не тронут.
        Assert.Equal(2, c.Disciplines["Затмение"]);
        Assert.Equal(1, c.Disciplines["затмение"]);
    }
}