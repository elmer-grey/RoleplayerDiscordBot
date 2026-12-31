using Discord;
using Discord.WebSocket;

namespace RPBot;

/// <summary>
/// Определение контекста взаимодействия: личные сообщения (DM) или гильдия.
/// </summary>
public static class InteractionContextExtensions
{
    /// <summary>
    /// Взаимодействие произошло в ЛС?
    /// В ЛС ephemeral-сообщения не используются: они исчезают при закрытии
    /// чата, поэтому все ack'и отправляются обычными сообщениями.
    /// </summary>
    public static bool IsDmInteraction(this SocketMessageComponent component) =>
        component.GuildId is null || component.Channel is IDMChannel;

    public static bool IsDmInteraction(this SocketModal modal) =>
        modal.GuildId is null;

    public static bool IsDmInteraction(this SocketSlashCommand command) =>
        command.GuildId is null || command.Channel is IDMChannel;
}
