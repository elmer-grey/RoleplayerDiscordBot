using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// CustomId для SelectMenu выбора стимула ярости/Ротшрека:
/// <c>vam_frenzy_menu:&lt;kind&gt;:&lt;characterId&gt;</c>,
/// где <c>kind</c> = <c>fr</c> (Frenzy) или <c>rs</c> (Rötschreck).
/// </summary>
public static class VampireFrenzyStimulusComponents
{
    public const string Prefix = "vam_frenzy_menu";

    /// <summary>Собрать customId для SelectMenu.</summary>
    public static string BuildMenuId(VampireFrenzyResolver.FrenzyKind kind, Guid characterId)
    {
        var k = kind == VampireFrenzyResolver.FrenzyKind.Frenzy ? "fr" : "rs";
        return $"{Prefix}:{k}:{characterId:N}";
    }

    /// <summary>Это customId нашего меню стимулов.</summary>
    public static bool IsOurMenu(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

    /// <summary>Распарсить customId меню.</summary>
    public static bool TryParseMenu(string customId,
        out VampireFrenzyResolver.FrenzyKind kind,
        out Guid characterId)
    {
        kind = default;
        characterId = Guid.Empty;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":")) return false;

        var parts = customId.Split(':');
        if (parts.Length != 3) return false;
        kind = parts[1] switch
        {
            "fr" => VampireFrenzyResolver.FrenzyKind.Frenzy,
            "rs" => VampireFrenzyResolver.FrenzyKind.Rötschreck,
            _    => default,
        };
        if (kind == default) return false;
        if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
        return characterId != Guid.Empty;
    }
}
