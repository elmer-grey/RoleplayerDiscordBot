using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Кнопки блока «Описание».
/// </summary>
/// <remarks>
/// <para>CustomId: <c>vtm_desc:&lt;action&gt;:&lt;characterId&gt;</c>.</para>
/// <para>Сейчас — одна кнопка «Изменить» (Bio). В дальнейшем сюда добавится
/// «Перепривязать аватар».</para>
/// <para>Закрытие/открытие блока делается повторным нажатием лист-кнопки
/// <c>vtm_btn:Description</c> (toggle через <see cref="VampireDmBlockIndex"/>).</para>
/// </remarks>
public static class VampireDescriptionComponents
{
    public const string Prefix = "vtm_desc";

    /// <summary>Действие под блоком «Описание».</summary>
    public enum DescriptionAction
    {
        /// <summary>Текстовый ввод Bio в DM.</summary>
        Edit,
        /// <summary>Начать процесс смены аватарки (ожидание вложения в DM).</summary>
        ChangeAvatar,
        /// <summary>Текстовый ввод инвентаря в DM (приватный блок).</summary>
        EditInventory,
        /// <summary>Текстовый ввод «Известные факты» в DM (приватный блок).</summary>
        EditFacts,
    }

    public static MessageComponent Build(VampireCharacter c)
    {
        if (c == null) throw new ArgumentNullException(nameof(c));
        if (c.CharacterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(c));

        return new ComponentBuilder()
            .WithButton(            "Изменить биографию", BuildId(DescriptionAction.Edit, c.CharacterId), ButtonStyle.Primary)
            .WithButton("Изменить аватарку", BuildId(DescriptionAction.ChangeAvatar, c.CharacterId), ButtonStyle.Secondary)
            .WithButton("🎒 Изменить инвентарь", BuildId(DescriptionAction.EditInventory, c.CharacterId), ButtonStyle.Secondary)
            .WithButton("📜 Изменить факты", BuildId(DescriptionAction.EditFacts, c.CharacterId), ButtonStyle.Secondary)
            .Build();
    }

    public static string BuildId(DescriptionAction action, Guid characterId)
        => $"{Prefix}:{ActionToString(action)}:{characterId:N}";

    public static bool TryParse(string customId, out DescriptionAction action, out Guid characterId)
    {
        action = default;
        characterId = Guid.Empty;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":")) return false;
        var parts = customId.Split(':');
        if (parts.Length != 3) return false;
        if (!TryParseAction(parts[1], out action)) return false;
        if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
        return characterId != Guid.Empty;
    }

    public static bool IsOurButton(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

    private static string ActionToString(DescriptionAction a) => a switch
    {
        DescriptionAction.Edit          => "edit",
        DescriptionAction.ChangeAvatar  => "avatar",
        DescriptionAction.EditInventory => "inventory",
        DescriptionAction.EditFacts     => "facts",
        _ => throw new ArgumentOutOfRangeException(nameof(a), a, null),
    };

    private static bool TryParseAction(string s, out DescriptionAction action)
    {
        switch (s)
        {
            case "edit":      action = DescriptionAction.Edit;         return true;
            case "avatar":    action = DescriptionAction.ChangeAvatar; return true;
            case "inventory": action = DescriptionAction.EditInventory; return true;
            case "facts":     action = DescriptionAction.EditFacts;     return true;
            default:          action = default;                        return false;
        }
    }
}
