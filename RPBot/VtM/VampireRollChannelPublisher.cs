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
    /// Пост embed и (опц.) кнопок в канал VtM-бросков. В канале вызова
    /// отправляет эфемерное подтверждение.
    /// </summary>
    public static async Task<IUserMessage?> PublishAsync(
        SocketSlashCommand command,
        Embed embed,
        MessageComponent? components = null,
        IReadOnlyList<FileAttachment>? extraAttachments = null)
    {
        if (command.GuildId is not { } guildId)
        {
            await RespondOrFollowupAsync(command,
                "VtM-броски работают только на сервере.");
            return null;
        }

        var cfg = ConfigGetter(guildId);
        if (cfg == null)
        {
            await RespondOrFollowupAsync(command,
                "Конфигурация сервера не загружена.");
            return null;
        }

        if (cfg.VtMRollChannelID == 0UL)
        {
            await RespondOrFollowupAsync(command,
                "⚠️ Не задан канал для таких бросков. " +
                "Установите vtm_roll_channel в BotUI.");
            return null;
        }

        var channel = ChannelGetter(cfg.VtMRollChannelID);
        if (channel == null)
        {
            await RespondOrFollowupAsync(command,
                $"⚠️ Канал VtM-бросков <#{cfg.VtMRollChannelID}> недоступен.");
            return null;
        }

        var msg = await channel.SendMessageAsync(embed: embed, components: components);

        // Отдельное сообщение с PNG-кубиками — сразу под embed'ом.
        if (extraAttachments != null && extraAttachments.Count > 0)
        {
            try
            {
                var attachmentMsg = await channel.SendFilesAsync(extraAttachments,
                    messageReference: new MessageReference(
                        msg.Id,
                        failIfNotExists: false),
                    allowedMentions: AllowedMentions.None);
                // Запоминаем связь embed↔PNG, чтобы при следующем действии
                // (переброс за волю / повтор) старое PNG-сообщение было удалено.
                // Раньше (согласование 2026-09-27) эта связь не регистрировалась,
                // и в ленте висели дубли картинок по каждому reroll.
                TrackAttachment(msg.Id, attachmentMsg.Id);
            }
            catch (Exception)
            {
                // Сообщение с embed'ом уже ушло; картинки — best-effort.
            }
        }

        // Если slash-команда была вызвана прямо в VtMRollChannel — не плодим
        // дубль: короткое упоминание, что бросок ушёл. Раньше здесь был
        // пустой RespondAsync, но Discord отвечает 50006 «Cannot send an
        // empty message» на пустой content — даже если ephemeral.
        if (command.Channel.Id == cfg.VtMRollChannelID)
            await RespondOrFollowupAsync(command, "✅ Бросок опубликован.");
        else
            await RespondOrFollowupAsync(command,
                $"🎲 Бросок опубликован в {channel.Mention}.");
        return msg;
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
    /// <paramref name="extraAttachments"/>) отправить их отдельным
    /// сообщением сразу под ним.
    /// </summary>
    /// <remarks>
    /// Используется handler'ом переброса/повтора: после нажатия кнопки
    /// меняется embed, и под ним публикуются PNG-кубы нового результата
    /// (Discord embed не вмещает несколько картинок).
    /// </remarks>
    /// <param name="targetMessage">Сообщение, которое нужно обновить (в нём embed + кнопки).</param>
    /// <param name="embed">Новый embed.</param>
    /// <param name="components">Новые кнопки (например, после переброса — «Повторить» + «Готово»).</param>
    /// <param name="extraAttachments">PNG-файлы нового броска. null/пусто = ничего не шлём.</param>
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
            });
        }
        catch
        {
            return false;
        }

        if (extraAttachments != null && extraAttachments.Count > 0)
        {
            try
            {
                var channel = targetMessage.Channel as ITextChannel;
                        if (channel == null) return true;

                        // Удаляем прошлое PNG-сообщение для этого roll-сообщения,
                        // чтобы в ленте не висела «гирлянда» картинок предыдущих
                        // результатов (перебросы за волю / повторы). Делаем
                        // best-effort: если уже удалено / бот потерял доступ —
                        // тихо продолжаем.
                        if (AttachmentsByRollMessageId.TryGetValue(targetMessage.Id, out var oldAttachmentId)
                            && oldAttachmentId != 0 && oldAttachmentId != targetMessage.Id)
                        {
                            try
                            {
                                var old = await channel.GetMessageAsync(oldAttachmentId);
                                if (old is IUserMessage oldMsg)
                                    await oldMsg.DeleteAsync();
                            }
                            catch
                            {
                                // Не нашли / нет прав — едем дальше.
                            }
                            AttachmentsByRollMessageId.TryRemove(targetMessage.Id, out _);
                        }

                        var sent = await channel.SendFilesAsync(extraAttachments,
                            messageReference: new MessageReference(
                                targetMessage.Id,
                                failIfNotExists: false),
                            allowedMentions: AllowedMentions.None);

                        // Запоминаем ID нового PNG — при следующем действии оно будет удалено.
                        if (sent != null)
                            AttachmentsByRollMessageId[targetMessage.Id] = sent.Id;
                    }
                    catch
                    {
                        // embed уже обновлён; PNG — best-effort.
                    }
                }
                return true;
            }
}
