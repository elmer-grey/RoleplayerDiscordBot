using System;
using System.Text;
using Discord;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Отдельный embed «Описание» — Bio + аватар, показывается по кнопке под
/// основным листом персонажа (<see cref="VampireSheetEmbed"/>).
/// </summary>
/// <remarks>
/// <para>Используется, когда пользователь хочет подробное описание внешности
/// и предыстории персонажа. В основном embed'е Bio не выводится, чтобы
/// оставить место под характеристики / способности / дисциплины.</para>
/// <para>Если Bio пустое и аватара нет — возвращается <c>null</c>, и
/// бот может сообщить «описание недоступно».</para>
/// </remarks>
public static class VampireDescriptionEmbed
{
    /// <summary>Максимальная длина Bio (≤ Discord EmbedBuilder.MaxDescriptionLength).</summary>
    public const int MaxBioLength = 4000;

    /// <summary>Максимальная длина инвентаря (лимит поля embed 1024).</summary>
    public const int MaxInventoryLength = 1000;

    /// <summary>Максимальная длина «Известных фактов» (лимит поля embed 1024).</summary>
    public const int MaxKnownFactsLength = 1000;

    /// <summary>
    /// Собрать embed описания персонажа.
    /// </summary>
    /// <param name="c">Персонаж.</param>
    /// <param name="includePrivate">
    /// Включать приватные блоки «Инвентарь» и «Известные факты» (видны только
    /// в DM-листе). В публичный embed на сервере блоки НЕ включаются.
    /// </param>
    /// <returns>Готовый embed или <c>null</c>, если нет ни Bio, ни аватара.</returns>
    public static Embed? Build(VampireCharacter c, bool includePrivate = true)
    {
        if (c == null) throw new ArgumentNullException(nameof(c));

        bool hasBio = !string.IsNullOrWhiteSpace(c.Bio);
        bool hasAvatar = !string.IsNullOrWhiteSpace(c.AvatarUrl)
                         && Uri.TryCreate(c.AvatarUrl, UriKind.Absolute, out var uri)
                         && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        var hasPrivate = includePrivate
            && (!string.IsNullOrWhiteSpace(c.Inventory)
                || !string.IsNullOrWhiteSpace(c.KnownFacts));

        if (!hasBio && !hasAvatar && !hasPrivate) return null;

        var eb = new EmbedBuilder
        {
            Title = string.IsNullOrWhiteSpace(c.CharacterName)
                ? "Безымянный вампир"
                : c.CharacterName,
            Color = VampireSheetEmbed.DefaultColor,
        };

        if (hasAvatar)
            eb.ThumbnailUrl = c.AvatarUrl;

        if (hasBio)
            eb.Description = Truncate(c.Bio, MaxBioLength);

        // Краткая шапка: игрок + клан/поколение.
        var headerParts = new StringBuilder();
        if (!string.IsNullOrEmpty(c.PlayerName))
            headerParts.Append("**Игрок:** ")
                .Append(DiscordMarkdown.EscapeText(c.PlayerName))
                .Append('\n');
        if (!string.IsNullOrWhiteSpace(c.Clan))
        {
            headerParts.Append("**Клан:** ").Append(c.Clan);
            if (c.Generation > 0 && c.Generation != 13)
                headerParts.Append(" (").Append(c.Generation).Append("-е поколение)");
            headerParts.Append('\n');
        }
        if (!string.IsNullOrWhiteSpace(c.Nature))
            headerParts.Append("**Натура:** ").Append(c.Nature);
        if (headerParts.Length > 0)
        {
            eb.AddField(new EmbedFieldBuilder
            {
                Name = "════════ Идентификация ════════",
                Value = headerParts.ToString().TrimEnd(),
                IsInline = false,
            });
        }

        // Приватные блоки (блок H): только в DM, на сервер не публикуются.
        if (includePrivate)
        {
            eb.AddField(new EmbedFieldBuilder
            {
                Name = "════════ 🎒 Инвентарь ════════",
                Value = string.IsNullOrWhiteSpace(c.Inventory)
                    ? "_(пусто — нажми «🎒 Изменить инвентарь»)_"
                    : Truncate(c.Inventory.Trim(), MaxInventoryLength),
                IsInline = false,
            });
            eb.AddField(new EmbedFieldBuilder
            {
                Name = "════════ 📜 Известные факты ════════",
                Value = string.IsNullOrWhiteSpace(c.KnownFacts)
                    ? "_(пусто — нажми «📜 Изменить факты»)_"
                    : Truncate(c.KnownFacts.Trim(), MaxKnownFactsLength),
                IsInline = false,
            });
        }

        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Описание по VtM V20 Anniversary · /v_show",
        };

        return eb.Build();
    }

    private static string Truncate(string s, int max)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= max) return s;
        return s.Substring(0, Math.Max(0, max - 1)) + "…";
    }
}
