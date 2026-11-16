using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM;

/// <summary>Действие СТ-меню расстройств (<c>/v_derangements</c>).</summary>
public enum DerangementStAction
{
    /// <summary>SelectMenu «выбрать персонажа» — показать его карточку расстройств.</summary>
    Pick,
    /// <summary>SelectMenu «начислить расстройство» (каталог V20).</summary>
    Add,
    /// <summary>SelectMenu «удалить расстройство» (текущий список персонажа).</summary>
    Remove,
}

/// <summary>
/// Компоненты СТ-инструмента расстройств (решение владельца 2026-11-17):
/// игрок сам больше НЕ выбирает расстройства — только мастер через
/// <c>/v_derangements</c> (таблица чарников + каскад «игрок → расстройство»).
/// </summary>
/// <remarks>
/// CustomId:
/// <list type="bullet">
/// <item><c>vtm_drmg:pick:&lt;charId&gt;</c> — SelectMenu выбора персонажа;</item>
/// <item><c>vtm_drmg:add:&lt;charId&gt;</c> — SelectMenu каталога расстройств;</item>
/// <item><c>vtm_drmg:del:&lt;charId&gt;</c> — SelectMenu списка расстройств персонажа.</item>
/// </list>
/// </remarks>
public static class VampireDerangementStComponents
{
    public const string Prefix = "vtm_drmg";

    public static string BuildId(DerangementStAction action, Guid characterId)
        => $"{Prefix}:{ActionToString(action)}:{characterId:N}";

    public static bool IsOurs(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":", StringComparison.Ordinal);

    public static bool TryParse(
        string customId, out DerangementStAction action, out Guid characterId)
    {
        action = default;
        characterId = Guid.Empty;
        if (!IsOurs(customId)) return false;
        var parts = customId.Split(':');
        if (parts.Length != 3 || !TryParseAction(parts[1], out action)) return false;
        // SelectMenu выбора персонажа не привязан к конкретному чарнику.
        if (action == DerangementStAction.Pick && parts[2] == "all")
            return true;
        return Guid.TryParseExact(parts[2], "N", out characterId) && characterId != Guid.Empty;
    }

    public static string PickMenuCustomId => $"{Prefix}:pick:all";

    /// <summary>SelectMenu персонажей гильдии.</summary>
    public static MessageComponent BuildPickMenu(
        IReadOnlyList<(Guid Id, string Name, string Hint)> candidates)
    {
        var menu = new SelectMenuBuilder()
            .WithCustomId(PickMenuCustomId)
            .WithPlaceholder("Выберите персонажа…")
            .WithMinValues(1)
            .WithMaxValues(1);
        foreach (var c in candidates)
        {
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel(Truncate(c.Name, 100))
                .WithValue(c.Id.ToString("N"))
                .WithDescription(Truncate(string.IsNullOrEmpty(c.Hint) ? "нет расстройств" : c.Hint, 100)));
        }
        return new ComponentBuilder().WithSelectMenu(menu).Build();
    }

    /// <summary>SelectMenu каталога расстройств (начислить).</summary>
    public static SelectMenuBuilder BuildAddMenuBuilder(Guid characterId)
    {
        var menu = new SelectMenuBuilder()
            .WithCustomId(BuildId(DerangementStAction.Add, characterId))
            .WithPlaceholder("➕ Начислить расстройство…")
            .WithMinValues(1)
            .WithMaxValues(1);
        foreach (var d in VampireDerangementCatalog.All())
        {
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel(Truncate(d.NameRu, 100))
                .WithValue(d.NameRu)
                .WithDescription(Truncate(d.Effect, 100)));
        }
        return menu;
    }

    /// <summary>SelectMenu расстройств персонажа (удалить). При пустом списке — null.</summary>
    public static SelectMenuBuilder? BuildRemoveMenuBuilder(Guid characterId, IReadOnlyList<string> derangements)
    {
        if (derangements.Count == 0) return null;
        var menu = new SelectMenuBuilder()
            .WithCustomId(BuildId(DerangementStAction.Remove, characterId))
            .WithPlaceholder("➖ Удалить расстройство…")
            .WithMinValues(1)
            .WithMaxValues(1);
        foreach (var d in derangements)
        {
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel(Truncate(d, 100))
                .WithValue(d)
                .WithDescription(VampireDerangementCatalog.IsKnown(d) ? "из каталога V20" : "заметка мастера"));
        }
        return menu;
    }

    /// <summary>Каскад карточки: «начислить» + (если есть что) «удалить».</summary>
    public static MessageComponent BuildCardMenus(Guid characterId, IReadOnlyList<string> derangements)
    {
        var builder = new ComponentBuilder().WithSelectMenu(BuildAddMenuBuilder(characterId));
        var remove = BuildRemoveMenuBuilder(characterId, derangements);
        if (remove != null) builder.WithSelectMenu(remove);
        return builder.Build();
    }

    private static string ActionToString(DerangementStAction action) => action switch
    {
        DerangementStAction.Pick   => "pick",
        DerangementStAction.Add    => "add",
        DerangementStAction.Remove => "del",
        _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(DerangementStAction)),
    };

    private static bool TryParseAction(string s, out DerangementStAction action)
    {
        switch (s)
        {
            case "pick": action = DerangementStAction.Pick;   return true;
            case "add":  action = DerangementStAction.Add;    return true;
            case "del":  action = DerangementStAction.Remove; return true;
            default:     action = default;                    return false;
        }
    }

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s[..(max - 1)] + "…";
}
