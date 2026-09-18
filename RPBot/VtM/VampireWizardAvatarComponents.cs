using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Кнопки для шага «добавить аватарку» в визарде после Шага 5.
/// Игрок выбирает: прислать картинку-вложением, прислать ссылку,
/// либо пропустить шаг.
/// </summary>
public static class VampireWizardAvatarComponents
{
    public const string Prefix = "vtm_wizav";

    public enum Action
    {
        AwaitingAttach,
        AwaitingLink,
        Skip,
    }

    public static string BuildCustomId(Action action, Guid characterId)
        => $"{Prefix}:{ToToken(action)}:{characterId:N}";

    public static bool TryParse(string customId, out Action action, out Guid characterId)
    {
        action = default;
        characterId = Guid.Empty;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":", StringComparison.Ordinal)) return false;
        var rest = customId.Substring(Prefix.Length + 1);
        var parts = rest.Split(':');
        if (parts.Length != 2) return false;
        if (!TryParseAction(parts[0], out action)) return false;
        if (!Guid.TryParseExact(parts[1], "N", out characterId)) return false;
        return true;
    }

    /// <summary>Сообщение + кнопки для шага «прислать аватарку».</summary>
    public static MessageComponent BuildButtons(Guid characterId)
    {
        var cb = new ComponentBuilder()
            .WithButton("📷 Картинкой",
                BuildCustomId(Action.AwaitingAttach, characterId), ButtonStyle.Primary)
            .WithButton("🔗 Ссылкой",
                BuildCustomId(Action.AwaitingLink, characterId), ButtonStyle.Secondary)
            .WithButton("⏭ Пропустить",
                BuildCustomId(Action.Skip, characterId), ButtonStyle.Danger);
        return cb.Build();
    }

    private static string ToToken(Action a) => a switch
    {
        Action.AwaitingAttach => "attach",
        Action.AwaitingLink => "link",
        Action.Skip => "skip",
        _ => throw new ArgumentOutOfRangeException(nameof(a)),
    };

    private static bool TryParseAction(string token, out Action action)
    {
        switch (token)
        {
            case "attach": action = Action.AwaitingAttach; return true;
            case "link": action = Action.AwaitingLink; return true;
            case "skip": action = Action.Skip; return true;
            default: action = default; return false;
        }
    }
}
