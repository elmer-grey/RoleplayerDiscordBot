using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Кнопка обновления панели «Стол партии» (/vampire_table) и парсер customId.
/// </summary>
/// <remarks>
/// <para>CustomId: <c>vtm_table:refresh:&lt;guildId&gt;</c>. Гильдия зашивается
/// в идентификатор: панель публикуется в канале, при обновлении сверяем её
/// с каналом нажавшего.</para>
/// </remarks>
public static class VampireTableComponents
{
    public const string Prefix = "vtm_table";

    /// <summary>Ряд с кнопкой «🔄 Обновить» (edit-in-place).</summary>
    public static MessageComponent Refresh(ulong guildId)
        => new ComponentBuilder()
            .WithButton("🔄 Обновить", BuildId(guildId), ButtonStyle.Secondary)
            .Build();

    public static string BuildId(ulong guildId)
        => $"{Prefix}:refresh:{guildId}";

    public static bool TryParseRefresh(string customId, out ulong guildId)
    {
        guildId = 0;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":", StringComparison.Ordinal)) return false;
        var parts = customId.Split(':');
        if (parts.Length != 3) return false;
        if (!string.Equals(parts[1], "refresh", StringComparison.Ordinal)) return false;
        return ulong.TryParse(parts[2], out guildId);
    }

    /// <summary>Это customId кнопок панели.</summary>
    public static bool IsOurButton(string customId)
        => !string.IsNullOrEmpty(customId)
           && customId.StartsWith(Prefix + ":", StringComparison.Ordinal);
}