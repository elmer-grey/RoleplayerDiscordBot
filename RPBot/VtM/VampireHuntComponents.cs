using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM;

/// <summary>Действия охоты (кастомные ID <c>vtm_hunt:…</c>).</summary>
public enum HuntAction
{
    /// <summary>SelectMenu района охоты — показать меню способов.</summary>
    SelectDistrict,
    /// <summary>SelectMenu способа охоты — бросок охоты.</summary>
    SelectMethod,
    /// <summary>Кнопка «Продолжить кормиться» — бросок сопротивления Зверю.</summary>
    Feed,
    /// <summary>Кнопка «Оставить в покое» — закрыть сцену.</summary>
    Stop,
}

/// <summary>
/// Компоненты охоты (решение владельца 2026-11-17):
/// SelectMenu района → SelectMenu способа → бросок → при успехе сцена питья
/// («Продолжить кормиться» / «Оставить в покое»).
/// </summary>
/// <remarks>
/// CustomId:
/// <list type="bullet">
/// <item><c>vtm_hunt:d:&lt;charId&gt;</c> — меню района;</item>
/// <item><c>vtm_hunt:m:&lt;districtIdx&gt;:&lt;charId&gt;</c> — меню способа;</item>
/// <item><c>vtm_hunt:feed:&lt;charId&gt;</c> / <c>vtm_hunt:stop:&lt;charId&gt;</c> — кнопки сцены.</item>
/// </list>
/// Сцена stateless: состояние — только Голод персонажа в листе.
/// </remarks>
public static class VampireHuntComponents
{
    public const string Prefix = "vtm_hunt";

    public static string BuildDistrictMenuId(Guid characterId)
        => $"{Prefix}:d:{characterId:N}";

    public static string BuildMethodMenuId(int districtIndex, Guid characterId)
        => $"{Prefix}:m:{districtIndex}:{characterId:N}";

    public static string BuildFeedUserId(HuntAction action, Guid characterId)
    {
        if (action != HuntAction.Feed && action != HuntAction.Stop)
            throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(HuntAction));
        return $"{Prefix}:{ActionToString(action)}:{characterId:N}";
    }

    public static bool IsOurs(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":", StringComparison.Ordinal);

    public static bool TryParse(
        string customId, out HuntAction action, out int districtIndex, out Guid characterId)
    {
        action = default;
        districtIndex = -1;
        characterId = Guid.Empty;
        if (!IsOurs(customId)) return false;
        var parts = customId.Split(':');
        switch (parts.Length)
        {
            case 3 when parts[1] == "d":
                action = HuntAction.SelectDistrict;
                return Guid.TryParseExact(parts[2], "N", out characterId) && characterId != Guid.Empty;
            case 4 when parts[1] == "m":
                action = HuntAction.SelectMethod;
                districtIndex = int.TryParse(parts[2], out var idx) && idx >= 0 ? idx : -1;
                return Guid.TryParseExact(parts[3], "N", out characterId) && characterId != Guid.Empty;
            case 3:
            {
                if (parts[1] != "feed" && parts[1] != "stop") return false;
                action = parts[1] == "feed" ? HuntAction.Feed : HuntAction.Stop;
                return Guid.TryParseExact(parts[2], "N", out characterId) && characterId != Guid.Empty;
            }
            default:
                return false;
        }
    }

    /// <summary>SelectMenu районов охоты.</summary>
    public static MessageComponent BuildDistrictMenu(Guid characterId)
    {
        if (characterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(characterId));
        var menu = new SelectMenuBuilder()
            .WithCustomId(BuildDistrictMenuId(characterId))
            .WithPlaceholder("Выберите район охоты…")
            .WithMinValues(1)
            .WithMaxValues(1);
        for (var i = 0; i < VampireHuntCatalog.Districts.Count; i++)
        {
            var district = VampireHuntCatalog.Districts[i];
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel($"{district.Name} (сложность {district.Difficulty})")
                .WithValue(i.ToString())
                .WithDescription(Truncate(district.Description, 100)));
        }
        return new ComponentBuilder().WithSelectMenu(menu).Build();
    }

    /// <summary>SelectMenu способов охоты (плюс «Другое»).</summary>
    public static MessageComponent BuildMethodMenu(int districtIndex, Guid characterId)
    {
        if (characterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(characterId));
        var menu = new SelectMenuBuilder()
            .WithCustomId(BuildMethodMenuId(districtIndex, characterId))
            .WithPlaceholder("Выберите способ охоты…")
            .WithMinValues(1)
            .WithMaxValues(1);
        for (var i = 0; i < VampireHuntCatalog.Methods.Count; i++)
        {
            var method = VampireHuntCatalog.Methods[i];
            menu.AddOption(new SelectMenuOptionBuilder()
                .WithLabel($"{method.Name} ({method.Characteristic} + {method.Ability})")
                .WithValue(i.ToString())
                .WithDescription(Truncate(method.Description, 100)));
        }
        menu.AddOption(new SelectMenuOptionBuilder()
            .WithLabel("Другое (свой способ)")
            .WithValue("other")
            .WithDescription("Вручную: /v_roll «характеристика + способность»"));
        return new ComponentBuilder().WithSelectMenu(menu).Build();
    }

    /// <summary>Кнопки сцены питья: «Продолжить кормиться» / «Оставить в покое».</summary>
    public static MessageComponent BuildSceneButtons(Guid characterId)
    {
        if (characterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(characterId));
        return new ComponentBuilder()
            .WithButton("🩸 Продолжить кормиться",
                BuildFeedUserId(HuntAction.Feed, characterId), ButtonStyle.Danger, row: 0)
            .WithButton("🛑 Оставить в покое",
                BuildFeedUserId(HuntAction.Stop, characterId), ButtonStyle.Secondary, row: 0)
            .Build();
    }

    private static string ActionToString(HuntAction action) => action switch
    {
        HuntAction.Feed => "feed",
        HuntAction.Stop => "stop",
        _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(HuntAction)),
    };

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s[..(max - 1)] + "…";
}
