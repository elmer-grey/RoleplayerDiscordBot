using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Единая точка публикации VtM-бросков в канал <c>VtMRollChannelID</c>
/// (<see cref="ServerConfig.VtMRollChannelID"/>).
/// <para>Все VtM-броски (обычный <c>/vampire_roll</c>, расчёт урона
/// <c>/vampire_damage</c>, проверка совести, бросок воли) должны идти
/// сюда, а не в канал вызова.</para>
/// <para>Если канал не задан (ID == 0), бот сообщает пользователю
/// «не задан канал для таких бросков» и ничего не публикует.</para>
/// </summary>
public static class VampireRollChannelPublisher
{
    /// <summary>
    /// Геттер канала для заданного guild. По умолчанию — из сконфигурированного
    /// DiscordSocketClient. Можно переопределить в тестах.
    /// </summary>
    public static Func<ulong, ITextChannel?> ChannelGetter { get; set; } = DefaultChannelGetter;

    /// <summary>
    /// Геттер ServerConfig по guild. По умолчанию — Program.ServerConfigResolver.
    /// Можно переопределить в тестах.
    /// </summary>
    public static Func<ulong, ServerConfig?> ConfigGetter { get; set; } =
        guildId => Program.ServerConfigResolver?.Invoke(guildId);

    private static DiscordSocketClient? _client;

    /// <summary>
    /// Один раз при старте Program.cs сохраняет DiscordSocketClient,
    /// чтобы обработчики кнопок могли публиковать без своего DI.
    /// </summary>
    public static void Configure(DiscordSocketClient client)
    {
        _client = client;
        ChannelGetter = DefaultChannelGetter;
    }

        /// <summary>
        /// Карта «сообщение-embed» → «сообщение с PNG-кубами».
        /// <para>При обновлении броска (переброс за волю / повтор) старое
        /// PNG-сообщение удаляется, а новое записывается в карту вместо него —
        /// иначе после каждого действия в канале висит «лента» картинок
        /// предыдущих результатов, что мешает читать ленту бросков.</para>
        /// </summary>
        private static readonly ConcurrentDictionary<ulong, ulong> AttachmentsByRollMessageId = new();

        /// <summary>
        /// Регистрирует уже существующее сообщение с PNG для указанного
        /// roll-сообщения (используется из <c>VampireRollSlashModule</c>
        /// при первом броске, когда PNG публикуется отдельным каналом).
        /// </summary>
        public static void TrackAttachment(ulong rollMessageId, ulong attachmentMessageId)
        {
            if (rollMessageId == 0 || attachmentMessageId == 0) return;
            AttachmentsByRollMessageId[rollMessageId] = attachmentMessageId;
        }

        /// <summary>
        /// Забыть привязку PNG-сообщения к roll-сообщению. Вызывайте,
        /// когда roll-сообщение окончательно «закрыто» (GOTO/Готово/TTL).
        /// </summary>
        public static void ForgetAttachment(ulong rollMessageId)
        {
            if (rollMessageId == 0) return;
            AttachmentsByRollMessageId.TryRemove(rollMessageId, out _);
        }

    private static ITextChannel? DefaultChannelGetter(ulong channelId)
    {
        return _client?.GetChannel(channelId) as ITextChannel;
    }

    /// <summary>
    /// Только резолв целевого канала без отправки. Используется в тестах
    /// и как helper из PublishAsync.
    /// </summary>
    /// <returns>
    /// null, если канал не задан или конфиг не загружен.
    /// Иначе (cfg, channel).
    /// </returns>
    public static (ServerConfig Config, ITextChannel Channel)? ResolveChannel(ulong guildId)
    {
        var cfg = ConfigGetter(guildId);
        if (cfg == null || cfg.VtMRollChannelID == 0UL) return null;

        var channel = ChannelGetter(cfg.VtMRollChannelID);
        if (channel == null) return null;

        return (cfg, channel);
    }

    /// <summary>
    /// Гейт канала для slash-бросков VtM: команда разрешена только в канале
    /// <c>VtMRollChannelID</c>; администраторам сервера — из любого канала.
    /// </summary>
    /// <remarks>
    /// Возвращает true, когда бросок разрешён. false — публикация запрещена:
    /// метод уже ответил ephemeral-ошибкой, и вызывающий обязан завершить
    /// обработку. С «варианта 4» (решение владельца 2026-10-17) отдельного
    /// поста-публикации больше нет — сам ответ slash-команды и есть статический
    /// пост, поэтому гейт решает только «можно / нельзя».
    /// </remarks>
    public static async Task<bool> GateSlashChannelAsync(SocketSlashCommand command)
    {
        if (!command.GuildId.HasValue)
        {
            await RespondOrFollowupAsync(command, "VtM-броски работают только на сервере.");
            return false;
        }

        var cfg = ConfigGetter(command.GuildId.Value);
        if (cfg == null || cfg.VtMRollChannelID == 0UL)
        {
            await RespondOrFollowupAsync(command,
                "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                "(BotUI или /set_server_property key:vtm_roll_channel).");
            return false;
        }

        var userIsAdministrator =
            command.User is SocketGuildUser { GuildPermissions.Administrator: true };

        if (!MayRollFromChannel(command.Channel.Id, cfg.VtMRollChannelID, userIsAdministrator))
        {
            await RespondOrFollowupAsync(command,
                "❌ Этот канал не предназначен для модуля Vampire" +
                $" — броски публикуются в <#{cfg.VtMRollChannelID}>.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Политика канала вызова: не-администратор может бросать только в канале
    /// VtM-бросков; администратору — из любого канала сервера.
    /// </summary>
    public static bool MayRollFromChannel(ulong callerChannelId, ulong rollChannelId, bool isAdministrator)
        => callerChannelId == rollChannelId || isAdministrator;

    /// <summary>
    /// Публикация статического embed в канал VtM-бросков по guildId —
    /// для контекстов, у которых нет SlashCommand (модалки, кнопки листа).
    /// Возвращает false, если конфиг не загружен / канал не настроен /
    /// канал недоступен / отправка не удалась — вызывающий сам решает,
    /// что показать игроку.
    /// </summary>
    public static async Task<bool> PublishForGuildAsync(
        ulong guildId, Embed embed, MessageComponent? components = null)
    {
        var cfg = ConfigGetter(guildId);
        if (cfg == null || cfg.VtMRollChannelID == 0UL) return false;

        var channel = ChannelGetter(cfg.VtMRollChannelID);
        if (channel == null) return false;

        try
        {
            await channel.SendMessageAsync(embed: embed, components: components);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Публикация embed в VtMRollChannel для шага 4 <c>/vampire_start</c>.
    /// <para>В отличие от <see cref="PublishAsync(SocketSlashCommand, Embed, MessageComponent?, IReadOnlyList{FileAttachment}?)"/>,
    /// <b>НЕ</b> вызывает <c>command.RespondAsync</c> — slash-команда
    /// <c>/vampire_start</c> уже задеферена в
    /// <c>VampireStartSlashModule.DispatchAsync</c>, и любой второй
    /// <c>RespondAsync</c> приводит к <c>InvalidOperationException:
    /// Cannot respond twice to the same interaction</c>.</para>
    /// <para>Решение: принимает только guildId + embed, отправляет
    /// embed + (опц.) PNG-кубы в VtMRollChannel, возвращает
    /// структурированный результат — вызывающий код сам решает, что
    /// писать пользователю в FollowupAsync.</para>
    /// </summary>
    /// <param name="guildId">ID гильдии, на которой вызвали команду.</param>
    /// <param name="embed">Готовое embed-сообщение (например, BuildTestRollEmbed).</param>
    /// <param name="extraAttachments">
    /// Доп. файлы отдельным сообщением под embed'ом (PNG-кубы d10).
    /// null/пусто = ничего не шлём.
    /// </param>
    /// <returns>
    /// <c>StartPublishResult</c> со статусом публикации:
    /// <see cref="StartPublishStatus.Published"/> — успех;
    /// <see cref="StartPublishStatus.ChannelNotConfigured"/> — VtMRollChannelID == 0;
    /// <see cref="StartPublishStatus.ConfigMissing"/> — ServerConfig не загружен;
    /// <see cref="StartPublishStatus.ChannelUnavailable"/> — канал не найден.
    /// </returns>
    public static async Task<StartPublishResult> PublishForStartAsync(
        ulong guildId,
        Embed embed,
        IReadOnlyList<FileAttachment>? extraAttachments = null)
    {
        var cfg = ConfigGetter(guildId);
        if (cfg == null)
            return new StartPublishResult(StartPublishStatus.ConfigMissing, 0, null);

        if (cfg.VtMRollChannelID == 0UL)
            return new StartPublishResult(StartPublishStatus.ChannelNotConfigured, 0, null);

        var channel = ChannelGetter(cfg.VtMRollChannelID);
        if (channel == null)
            return new StartPublishResult(
                StartPublishStatus.ChannelUnavailable, cfg.VtMRollChannelID, null);

        try
        {
            await channel.SendMessageAsync(embed: embed);
        }
        catch (Exception ex)
        {
            return new StartPublishResult(
                StartPublishStatus.SendFailed, cfg.VtMRollChannelID, null, ex.Message);
        }

        // PNG-кубы отдельным сообщением — best-effort.
        if (extraAttachments != null && extraAttachments.Count > 0)
        {
            try
            {
                await channel.SendFilesAsync(extraAttachments);
            }
            catch
            {
                // embed уже ушёл; картинки — best-effort.
            }
        }

        return new StartPublishResult(
            StartPublishStatus.Published, cfg.VtMRollChannelID, channel.Mention);
    }

    /// <summary>Статус публикации в VtMRollChannel для шага 4 /vampire_start.</summary>
    public enum StartPublishStatus
    {
        /// <summary>Embed (и опц. PNG) успешно отправлены в VtMRollChannel.</summary>
        Published,
        /// <summary>ServerConfig не загружен для данной гильдии.</summary>
        ConfigMissing,
        /// <summary>VtMRollChannelID == 0 — канал не настроен.</summary>
        ChannelNotConfigured,
        /// <summary>Канал с указанным ID не найден в кеше Discord.</summary>
        ChannelUnavailable,
        /// <summary>SendMessageAsync бросил исключение.</summary>
        SendFailed,
    }

    /// <summary>Результат публикации в VtMRollChannel для шага 4 /vampire_start.</summary>
    /// <param name="Status">Что произошло.</param>
    /// <param name="ChannelId">ID целевого канала (0 если неизвестен).</param>
    /// <param name="ChannelMention">Discord- mention канала (null если канал не задан/недоступен).</param>
    /// <param name="ErrorMessage">Текст ошибки (только для <see cref="StartPublishStatus.SendFailed"/>).</param>
    public readonly record struct StartPublishResult(
        StartPublishStatus Status,
        ulong ChannelId,
        string? ChannelMention,
        string? ErrorMessage = null)
    {
        /// <summary>True, если публикация прошла.</summary>
        public bool IsPublished => Status == StartPublishStatus.Published;
    }

    /// <summary>
    /// Ответ slash-команды = сам пост («вариант 4», решение владельца
    /// 2026-10-17): статическое сообщение с эмбедом, (опц.) PNG-стрипа кубов
    /// и (опц.) кнопками. Никаких отдельных публикаций и эфемерных
    /// подтверждений; кнопки живут прямо под постом-ответом.
    /// <para>Гейт <see cref="GateSlashChannelAsync"/> уже гарантирует, что
    /// команда выполнена в канале VtM-бросков (либо вызвана администратором).</para>
    /// <para>Возвращает сообщение-ответ (его ID записывается в реестр
    /// перебросов) или null, если ответить не удалось (токен истёк).</para>
    /// </summary>
    public static async Task<IUserMessage?> PublishAsync(
        SocketSlashCommand command,
        Embed embed,
        MessageComponent? components = null,
        IReadOnlyList<FileAttachment>? extraAttachments = null)
    {
        var embeds = new[] { embed };
        try
        {
            if (extraAttachments is { Count: > 0 } && extraAttachments[0].Stream is { CanRead: true })
            {
                // Стрит кубов идёт вложением самого ответа команды:
                // WithImageUrl("attachment://vampire_roll_strip.png") из
                // BuildRollEmbed резолвится в этом же сообщении.
                if (command.HasResponded)
                    return await command.FollowupWithFileAsync(
                        extraAttachments[0], embeds: embeds,
                        ephemeral: false, components: components);
                await command.RespondWithFileAsync(
                    extraAttachments[0], embeds: embeds,
                    ephemeral: false, components: components);
                return await command.GetOriginalResponseAsync();
            }

            if (command.HasResponded)
                return await command.FollowupAsync(
                    embeds: embeds, ephemeral: false, components: components);
            await command.RespondAsync(
                embeds: embeds, ephemeral: false, components: components);
            return await command.GetOriginalResponseAsync();
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == System.Net.HttpStatusCode.NotFound)
        {
            // Токен истёк — ответ не уйдёт; вызывающий залогирует null.
            return null;
        }
    }

    /// <summary>
    /// Если взаимодействие уже отвечено (через Defer) — FollowupAsync(embed),
    /// иначе RespondAsync. Безопасно после DeferAsync и до него.
    /// </summary>
    private static async Task RespondOrFollowupAsync(
        SocketSlashCommand command, Embed embed)
    {
        try
        {
            if (command.HasResponded)
                await command.FollowupAsync(embed: embed, ephemeral: true);
            else
                await command.RespondAsync(embed: embed, ephemeral: true);
        }
        catch (Discord.Net.HttpException)
        {
            // Токен истёк — ничего не делаем.
        }
    }

    /// <summary>
    /// Если взаимодействие уже отвечено (через Defer) — FollowupAsync,
    /// иначе RespondAsync. Безопасно после DeferAsync и до него.
    /// </summary>
    private static async Task RespondOrFollowupAsync(
        SocketSlashCommand command,
        string content)
    {
        try
        {
            if (command.HasResponded)
                await command.FollowupAsync(content, ephemeral: true);
            else
                await command.RespondAsync(content, ephemeral: true);
        }
        catch (Discord.Net.HttpException)
        {
            // Токен истёк — ничего не делаем.
        }
    }

    /// <summary>
    /// Пост из контекста кнопки (для будущих кнопок «сопротивление /
    /// игнорирование повреждения»). Использует guild из component.GuildId.
    /// </summary>
    /// <remarks>
    /// Если канал не задан — возвращает false без каких-либо ответов
    /// (вызывающий код сам решает, что показать).
    /// </remarks>
    public static async Task<bool> PublishAsync(
        SocketMessageComponent component,
        Embed embed,
        MessageComponent? components = null)
    {
        // Лист с кнопками публикуется В DM (через /vampire_send), а не на
        // сервере. component.GuildId у таких нажатий == null, поэтому раньше
        // мы всегда возвращали false и fallback уходил в DM через
        // component.RespondAsync(ephemeral:true) — то есть проверка совести
        // уходила в ЛС игрока, а не в публичный канал VtM-бросков.
        // Теперь резолвим гильду через переданный guildId (вызывающий код
        // уже получил его из customId/VampireActiveRegistry), а если он
        // неизвестен — пробуем component.GuildId как раньше.
        ulong guildId = _pendingGuildId.HasValue ? _pendingGuildId.Value : component.GuildId.GetValueOrDefault();
        _pendingGuildId = null;
        if (guildId == 0) return false;

        var cfg = ConfigGetter(guildId);
        if (cfg == null || cfg.VtMRollChannelID == 0UL) return false;

        var channel = ChannelGetter(cfg.VtMRollChannelID);
        if (channel == null) return false;

        await channel.SendMessageAsync(embed: embed, components: components);
        return true;
    }

    /// <summary>
    /// «Контекст» для следующего вызова <see cref="PublishAsync(SocketMessageComponent, Embed, MessageComponent?)"/>.
    /// Используется обработчиками кнопок DM-листа, где <c>component.GuildId</c>
    /// равен null и нужен guildId, полученный из customId/VampireActiveRegistry.
    /// </summary>
    /// <remarks>
    /// <para>Однократный thread-local: после первого <c>PublishAsync</c>
    /// сбрасывается. Это позволяет корректно работать с async-кодом
    /// (без async-local явной передачи).</para>
    /// <para>Перед вызовом из обработчика кнопки в DM установите
    /// <see cref="SetPendingGuildId"/>, после вызова <c>PublishAsync</c>
    /// слот автоматически очищается.</para>
    /// </remarks>
    [ThreadStatic]
    private static ulong? _pendingGuildId;

    /// <summary>
    /// Задать guildId для следующего <see cref="PublishAsync(SocketMessageComponent, Embed, MessageComponent?)"/>
    /// из кнопки DM-листа.
    /// </summary>
    public static void SetPendingGuildId(ulong guildId) => _pendingGuildId = guildId;

    /// <summary>
    /// Обновить embed + кнопки в существующем сообщении, и (если есть
    /// <paramref name="extraAttachments"/>) прикрепить их КАК ATTACHMENT
    /// прямо в это же сообщение (Discord заменит старую картинку в embed'е).
    /// </summary>
    /// <remarks>
    /// <para>Используется handler'ом переброса/повтора: после нажатия кнопки
    /// меняется embed, и под ним публикуются PNG-кубы нового результата.</para>
    /// <para>Раньше логика была двухшаговая: <c>ModifyAsync</c> (embed)
    /// + <c>SendFilesAsync</c> (отдельное PNG-сообщение). В ленте
    /// висела «гирлянда» картинок — на каждый reroll новая. Теперь PNG
    /// встраивается прямо в embed через <c>attachment://</c>, и в канале
    /// остаётся одно сообщение-кубок, которое просто обновляется.</para>
    /// </remarks>
    public static async Task<bool> ReplaceEmbedAndSendAttachmentsAsync(
        IUserMessage targetMessage,
        Embed embed,
        MessageComponent? components = null,
        IReadOnlyList<FileAttachment>? extraAttachments = null)
    {
        if (targetMessage == null) return false;
        try
        {
            await targetMessage.ModifyAsync(msg =>
            {
                msg.Embed = embed;
                msg.Components = components;
                // Новый PNG-strip как attachment: Discord заменит картинку в
                // embed (WithImageUrl("attachment://...") с тем же именем файла)
                // или добавит новую — оба варианта лучше «гирлянды».
                if (extraAttachments != null && extraAttachments.Count > 0)
                    msg.Attachments = extraAttachments.ToArray();
            });
               }
        catch
        {
            return false;
        }

        // Если раньше это сообщение имело отдельное PNG-сообщение
        // (старая логика с SendFilesAsync), удаляем его как «артефакт».
        if (AttachmentsByRollMessageId.TryGetValue(targetMessage.Id, out var oldAttachmentId)
            && oldAttachmentId != 0 && oldAttachmentId != targetMessage.Id)
        {
            try
            {
                var channel = targetMessage.Channel as ITextChannel;
                if (channel != null)
                {
                    var old = await channel.GetMessageAsync(oldAttachmentId);
                    if (old is IUserMessage oldMsg)
                        await oldMsg.DeleteAsync();
                }
            }
            catch
            {
                // Не нашли / нет прав — едем дальше.
            }
            AttachmentsByRollMessageId.TryRemove(targetMessage.Id, out _);
        }

        return true;
    }
}
