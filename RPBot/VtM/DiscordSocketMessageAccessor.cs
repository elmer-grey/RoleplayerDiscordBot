using System;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Реальная реализация <see cref="IDiscordMessageAccessor"/> поверх
/// <see cref="DiscordSocketClient"/>. Используется в проде.
/// <para>
/// В тестах подменяется на <c>FakeDiscordMessageAccessor</c>.
/// </para>
/// <para>
/// Контракт: на каждом вызове <c>Update*</c>/<c>Delete</c> accessor заново
/// достаёт <c>IUserMessage</c> по (channelId, messageId) — handle хранит только
/// координаты, чтобы не удерживать ссылку на устаревший сокет-объект.
/// </para>
/// </summary>
public sealed class DiscordSocketMessageAccessor : IDiscordMessageAccessor
{
    private readonly DiscordSocketClient _client;

    public DiscordSocketMessageAccessor(DiscordSocketClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<DiscordMessageHandle?> TryGetHandleAsync(
        ulong channelId, ulong messageId, CancellationToken ct = default)
    {
        if (_client.ConnectionState != ConnectionState.Connected) return null;
        var msg = await TryGetMessageAsync(channelId, messageId, ct).ConfigureAwait(false);
        return msg == null ? null : new DiscordMessageHandle(channelId, messageId);
    }

    public async Task UpdateEmbedAsync(
        DiscordMessageHandle handle, Embed embed, CancellationToken ct = default)
    {
        var msg = await ResolveMessageAsync(handle, ct).ConfigureAwait(false);
        try
        {
            await msg.ModifyAsync(m => m.Embed = embed, new RequestOptions { CancelToken = ct })
                .ConfigureAwait(false);
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new MessageNotFoundException(handle.ChannelId, handle.MessageId);
        }
    }

    public async Task UpdateEmbedAndComponentsAsync(
        DiscordMessageHandle handle,
        Embed embed,
        MessageComponent? components,
        CancellationToken ct = default)
    {
        var msg = await ResolveMessageAsync(handle, ct).ConfigureAwait(false);
        try
        {
            await msg.ModifyAsync(m =>
            {
                m.Embed = embed;
                m.Components = components;
            }, new RequestOptions { CancelToken = ct }).ConfigureAwait(false);
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new MessageNotFoundException(handle.ChannelId, handle.MessageId);
        }
    }

    public async Task DeleteAsync(DiscordMessageHandle handle, CancellationToken ct = default)
    {
        var msg = await ResolveMessageAsync(handle, ct).ConfigureAwait(false);
        try
        {
            await msg.DeleteAsync(new RequestOptions { CancelToken = ct }).ConfigureAwait(false);
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new MessageNotFoundException(handle.ChannelId, handle.MessageId);
        }
    }

    private async Task<IUserMessage> ResolveMessageAsync(
        DiscordMessageHandle handle, CancellationToken ct)
    {
        var msg = await TryGetMessageAsync(handle.ChannelId, handle.MessageId, ct).ConfigureAwait(false);
        if (msg is IUserMessage um) return um;
        throw new MessageNotFoundException(handle.ChannelId, handle.MessageId);
    }

    /// <summary>
    /// Достать сообщение по (channelId, messageId): сначала через сокет-кэш
    /// клиента, а если канала там нет — через REST (<see cref="DiscordRestClient.GetChannelAsync"/>).
    /// </summary>
    /// <remarks>
    /// <para>Сокет-кэш <c>DiscordSocketClient</c> НЕ содержит REST-созданные
    /// DM-каналы (листы и DM-блоки шлются через <c>CreateDMChannelAsync</c>,
    /// который к кэшу их не добавляет). Из-за этого <c>_client.GetChannel</c>
    /// для DM-каналов возвращал null, sync считал сообщение несуществующим,
    /// инвалидировал регистрацию — и блоки/лист в DM никогда не обновлялись
    /// (логи 14.10: «handle=null для блока 'Health' … — инвалидирую» ×N).
    /// Fallback через REST достаёт и канал, и сообщение независимо от кэша.
    /// </para>
    /// <para>NotFound («сообщение/канал удалены») и прочие ошибки сеть-слоя
    /// развёрнуты так же, как в исходном коде: NotFound → null (invalidation);
    /// остальные исключения уходят наверх, чтобы sync посчитал errors.</para>
    /// </remarks>
    private async Task<IMessage?> TryGetMessageAsync(
        ulong channelId, ulong messageId, CancellationToken ct)
    {
        var channel = _client.GetChannel(channelId) as IMessageChannel;
        if (channel != null)
        {
            try
            {
                return await channel.GetMessageAsync(messageId, options: new RequestOptions
                {
                    CancelToken = ct,
                }).ConfigureAwait(false);
            }
            catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        // Fallback: канал вне сокет-кэша (REST-созданный DM и т.п.).
        try
        {
            var restChannel = await _client.Rest.GetChannelAsync(channelId, options: new RequestOptions
            {
                CancelToken = ct,
            }).ConfigureAwait(false);
            if (restChannel is IMessageChannel messageChannel)
            {
                var msg = await messageChannel.GetMessageAsync(messageId, options: new RequestOptions
                {
                    CancelToken = ct,
                }).ConfigureAwait(false);
                if (msg != null) return msg;
            }
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        return null;
    }
}
