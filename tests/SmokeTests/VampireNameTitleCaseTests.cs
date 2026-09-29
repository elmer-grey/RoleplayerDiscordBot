using Xunit;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Тесты на нормализацию имени персонажа (баг 3: «Имя Фамилия V»
/// превращалось в «Имя фамилия v» из-за NormalizeTitleCase, который
/// опускал регистр всего, кроме первого символа).
/// </summary>
public class VampireNameTitleCaseTests
{
    [Fact]
    public void CapitalizesOnlyFirstLetter_PreservesRestAsIs()
    {
        var draft = new VampireCharacter { Concept = "Хиппи", Nature = "Бонвиван", Demeanor = "Борец" };

        // Программный аналог того, что Program.cs делает для character_name.
        // Используем рефлексию, чтобы дотянуться до internal-метода.
        var mi = typeof(VampireCreateResolver).GetMethod(
            "NormalizeNameTitleCase",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(mi);

        string Norm(string s) => (string)mi!.Invoke(null, new object[] { s })!;

        // «имя фамилия v» → «Имя фамилия v» (заглавная только в первом слове).
        Assert.Equal("Имя фамилия v", Norm("имя фамилия v"));
        // «ИМЯ ФАМИЛИЯ V» → «ИМЯ ФАМИЛИЯ V» (остальное как ввёл пользователь).
        Assert.Equal("ИМЯ ФАМИЛИЯ V", Norm("ИМЯ ФАМИЛИЯ V"));
        // «Имя Фамилия V» → «Имя Фамилия V» (не трогаем уже правильное).
        Assert.Equal("Имя Фамилия V", Norm("Имя Фамилия V"));
        // Одиночное слово.
        Assert.Equal("Дракула", Norm("дракула"));
        // Пустая строка — без изменений.
        Assert.Equal("", Norm(""));
        // Trim.
        Assert.Equal("Анна", Norm("  анна  "));
    }
}
