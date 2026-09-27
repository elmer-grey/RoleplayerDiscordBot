using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Embed блока «Опыт», отображаемый в DM под листом по кнопке «Опыт».
/// Показывает текущий запас опыта, потраченный/доступный, и кнопки
/// «Начислить»/«Потратить», открывающие модалку для ввода суммы.
/// </summary>
public static class VampireExperienceEmbed
{
    /// <summary>
    /// Собрать embed блока «Опыт».
    /// </summary>
    public static Embed Build(VampireCharacter c)
    {
        if (c == null) throw new ArgumentNullException(nameof(c));

        var eb = new EmbedBuilder
        {
            Title = string.IsNullOrWhiteSpace(c.CharacterName)
                ? "Безымянный вампир"
                : c.CharacterName,
            Color = VampireSheetEmbed.DefaultColor,
            Description = "Опыт (V20 стр. 116)",
        };

        int current = Math.Max(0, c.ExperienceCurrent);
        int total = Math.Max(0, c.ExperienceTotal);
        var spent = total - current;
        if (spent < 0) spent = 0;

        eb.AddField(new EmbedFieldBuilder
        {
            Name = "Доступно",
            Value = $"`{current}`",
            IsInline = true,
        });

        eb.AddField(new EmbedFieldBuilder
        {
            Name = "Потрачено",
            Value = total > 0 ? $"`{spent}`" : "—",
            IsInline = true,
        });

        eb.AddField(new EmbedFieldBuilder
        {
            Name = "Всего за карьеру",
            Value = total > 0 ? $"`{total}`" : "—",
            IsInline = true,
        });

        eb.Footer = new EmbedFooterBuilder
        {
            Text = "VtM V20 · блок «Опыт»",
        };

        return eb.Build();
    }
}
