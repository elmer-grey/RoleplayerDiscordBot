using System.Text;

namespace RPBot.Util;

/// <summary>
/// Экранирование текста под Discord-markdown. Ники игроков могут содержать
/// «_», «*», «~», «`» — без экранирования Discord превращает их в курсив/
/// зачёркивание/код и ломает отображение ника в embed-полях.
/// </summary>
public static class DiscordMarkdown
{
    private const string Specials = "_*~`>";

    public static string EscapeText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (Specials.Contains(ch))
                sb.Append('\\').Append(ch);
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }
}