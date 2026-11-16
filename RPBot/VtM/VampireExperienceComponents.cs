using System;
using System.Collections.Generic;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Компоненты блока «Опыт» после редизайна 2026-11-17 (по мотивам шага 5.2
/// визарда): вместо модалок «Начислить/Потратить» — каскад
/// «категория → цель → подтверждение» с ценами V20 стр. 141
/// (см. <see cref="VampireExperienceSpendResolver"/>).
/// </summary>
/// <remarks>
/// CustomId (Prefix <c>vtm_xp</c>):
/// <list type="bullet">
/// <item><c>vtm_xp:cat:&lt;charId&gt;</c> — SelectMenu категорий;</item>
/// <item><c>vtm_xp:pick:&lt;charId&gt;:&lt;catIdx&gt;</c> — SelectMenu целей категории;</item>
/// <item><c>vtm_xp:buy:&lt;charId&gt;:&lt;catIdx&gt;:&lt;target&gt;</c> — кнопка «Купить»;</item>
/// <item><c>vtm_xp:plus1:&lt;charId&gt;</c> — кнопка «+1 XP»;</item>
/// <item><c>vtm_xp:menu:&lt;charId&gt;</c> — «Назад» к категории.</item>
/// </list>
/// Имя цели в customId — с '_' вместо пробелов (Discord-лимит 100 символов
/// соблюдается: самая длинная цель ~90 байт).
/// </remarks>
public static class VampireExperienceComponents
{
    public const string Prefix = "vtm_xp";

    /// <summary>Категории пикера (индекс кодируется в customId).</summary>
    public static readonly IReadOnlyList<(string Name, string Formula)> Categories = new[]
    {
        ("Характеристика",      "текущая ×4"),
        ("Способность",         "текущая ×2, новая 3"),
        ("Дисциплина",          "клан ×5 / чужая ×7 / каитиф ×6, новая 10"),
        ("Добродетель",         "текущая ×2"),
        ("Человечность / Путь", "текущая ×2"),
        ("Воля",                "текущая ×1"),
    };

    public static string CatCustomId(Guid characterId)
        => $"{Prefix}:cat:{characterId:N}";

    public static string PickCustomId(Guid characterId, int categoryIndex)
        => $"{Prefix}:pick:{characterId:N}:{categoryIndex}";

    public static string BuyCustomId(Guid characterId, int categoryIndex, string target)
        => $"{Prefix}:buy:{characterId:N}:{categoryIndex}:{Encode(target)}";

    public static string Plus1CustomId(Guid characterId)
        => $"{Prefix}:plus1:{characterId:N}";

    public static string MenuCustomId(Guid characterId)
        => $"{Prefix}:menu:{characterId:N}";

    public static bool IsOurs(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":", StringComparison.Ordinal);

    /// <summary>Разобрать customId пикера опыта.</summary>
    public static bool TryParse(
        string customId,
        out ExperienceAction action,
        out Guid characterId,
        out int categoryIndex,
        out string target)
    {
        action = ExperienceAction.Menu;
        characterId = Guid.Empty;
        categoryIndex = -1;
        target = "";
        if (!IsOurs(customId)) return false;
        var parts = customId.Split(':');
        if (parts.Length < 3) return false;
        if (!Guid.TryParseExact(parts[2], "N", out characterId) || characterId == Guid.Empty)
            return false;

        switch (parts[1])
        {
            case "cat":
                // Индекс категории приходит в Data.Values (SelectMenu).
                action = ExperienceAction.ShowCategory;
                return true;
            case "pick":
                // Категория в customId, цель — в Data.Values.
                if (parts.Length != 4 || !int.TryParse(parts[3], out categoryIndex)) return false;
                action = ExperienceAction.ShowCategory;
                return true;
            case "buy":
                if (parts.Length != 5 || !int.TryParse(parts[3], out categoryIndex)) return false;
                target = Decode(parts[4]);
                action = ExperienceAction.Buy;
                return true;
            case "plus1":
                action = ExperienceAction.GrantOne;
                return true;
            case "menu":
                action = ExperienceAction.Menu;
                return true;
            default:
                return false;
        }
    }

    /// <summary>CustomId кнопок-модалок (grant/spend) из старых live-сообщений —
    /// модалки убраны, но подсказку игроку покажем.</summary>
    public static bool TryParseLegacy(string customId, out string action)
    {
        action = "";
        if (!IsOurs(customId)) return false;
        var parts = customId.Split(':');
        if (parts.Length != 3) return false;
        if (parts[1] != "grant" && parts[1] != "spend") return false;
        action = parts[1];
        return true;
    }

    /// <summary>Главное меню блока «Опыт»: категории + «+1 XP».</summary>
    public static MessageComponent BuildMainMenu(Guid characterId)
    {
        var menu = new SelectMenuBuilder()
            .WithCustomId(CatCustomId(characterId))
            .WithPlaceholder("Что покупаем за опыт?")
            .WithMinValues(1)
            .WithMaxValues(1);
        for (var i = 0; i < Categories.Count; i++)
        {
            var (name, formula) = Categories[i];
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel(Truncate(name, 100))
                .WithValue(i.ToString())
                .WithDescription(formula));
        }
        return new ComponentBuilder()
            .WithSelectMenu(menu)
            .WithButton("＋1 XP", Plus1CustomId(characterId), ButtonStyle.Success)
            .Build();
    }

    /// <summary>SelectMenu целей категории.</summary>
    public static MessageComponent BuildTargetMenu(
        Guid characterId, int categoryIndex, string categoryLabel,
        IReadOnlyList<(string Target, string Label, string Description)> targets)
    {
        var menu = new SelectMenuBuilder()
            .WithCustomId(PickCustomId(characterId, categoryIndex))
            .WithPlaceholder($"Уточни: {categoryLabel}")
            .WithMinValues(1)
            .WithMaxValues(1);
        var limit = Math.Min(targets.Count, 25);
        for (var i = 0; i < limit; i++)
        {
            var t = targets[i];
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel(Truncate(t.Label, 100))
                .WithValue(i.ToString())
                .WithDescription(Truncate(t.Description, 100)));
        }
        return new ComponentBuilder()
            .WithSelectMenu(menu)
            .WithButton("↩︎ Назад", MenuCustomId(characterId), ButtonStyle.Secondary)
            .Build();
    }

    /// <summary>Кнопки подтверждения покупки.</summary>
    public static MessageComponent BuildConfirmButtons(
        Guid characterId, int categoryIndex, string target, int cost, bool affordable)
    {
        var label = affordable
            ? $"✅ Купить за {cost} XP"
            : $"✅ Купить за {cost} XP (не хватает)";
        return new ComponentBuilder()
            .WithButton(label, BuyCustomId(characterId, categoryIndex, target),
                affordable ? ButtonStyle.Success : ButtonStyle.Danger)
            .WithButton("↩︎ Назад", MenuCustomId(characterId), ButtonStyle.Secondary)
            .Build();
    }

    public static string Encode(string target) => (target ?? "").Replace(' ', '_');
    public static string Decode(string target) => (target ?? "").Replace('_', ' ');

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s[..(max - 1)] + "…";
}

/// <summary>Действия пикера опыта.</summary>
public enum ExperienceAction
{
    /// <summary>Категории + «+1 XP» (по умолчанию).</summary>
    Menu,
    /// <summary>SelectMenu целей открыт (категория выбрана).</summary>
    ShowCategory,
    /// <summary>Кнопка «Купить».</summary>
    Buy,
    /// <summary>Кнопка «+1 XP».</summary>
    GrantOne,
}
