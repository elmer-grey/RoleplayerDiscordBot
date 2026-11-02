using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Публикация листов персонажей в канал <see cref="ServerConfig.VtMSheetChannelID"/>.
/// <para>«Канал, в котором будут храниться листы персонажей»: при финализации
/// визарда публичный embed листа (без кнопок) публикуется здесь и регистрируется
/// в <see cref="VampireDisplayIndex"/> как <see cref="SheetMessageKind.PublicSheet"/>,
/// поэтому дальше он автоматически актуализируется глобальной синхронизацией
/// (<see cref="VampireSyncService"/>) вместе с DM-копией листа.</para>
/// Если канал не задан (ID == 0) или недоступен — публикация тихо пропускается:
/// финализация персонажа не должна зависеть от состояния канала листов.
/// </summary>
public static class VampireSheetChannelPublisher
{
    /// <summary>Геттер канала для заданного guild. Переопределяется в тестах.</summary>
    public static Func<ulong, ITextChannel?> ChannelGetter { get; set; } = DefaultChannelGetter;

    /// <summary>Геттер ServerConfig по guild. По умолчанию — Program.ServerConfigResolver.</summary>
    public static Func<ulong, ServerConfig?> ConfigGetter { get; set; } =
        guildId => Program.ServerConfigResolver?.Invoke(guildId);

    private static DiscordSocketClient? _client;

    /// <summary>Один раз при старте Program.cs сохраняет DiscordSocketClient.</summary>
    public static void Configure(DiscordSocketClient client)
    {
        _client = client;
        ChannelGetter = DefaultChannelGetter;
    }

    private static ITextChannel? DefaultChannelGetter(ulong channelId)
        => _client?.GetChannel(channelId) as ITextChannel;

    /// <summary>
    /// Опубликовать embed листа в канал листов гильдии.
    /// </summary>
    /// <returns>(channelId, messageId) успешной публикации;
    /// null — канал не задан, недоступен или отправка не удалась.</returns>
    public static async Task<(ulong ChannelId, ulong MessageId)?> PublishAsync(ulong guildId, Embed embed)
    {
        var cfg = ConfigGetter(guildId);
        if (cfg == null || cfg.VtMSheetChannelID == 0UL) return null;

        var channel = ChannelGetter(cfg.VtMSheetChannelID);
        if (channel == null)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[vtm-sheet-channel] Канал листов {cfg.VtMSheetChannelID} на {guildId} недоступен — публикация пропущена.");
            return null;
        }

        try
        {
            var msg = await channel.SendMessageAsync(embed: embed);
            return (channel.Id, msg.Id);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[vtm-sheet-channel] Публикация листа в канал {cfg.VtMSheetChannelID} на {guildId} не удалась: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}