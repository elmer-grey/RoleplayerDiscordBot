using System;
using System.Threading;
using System.Threading.Tasks;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Сервис глобальной синхронизации видимых листов персонажа и блоков под листом.
/// </summary>
/// <remarks>
/// <para>Зависит от трёх внешних слоёв:</para>
/// <list type="bullet">
///   <item><see cref="VampireStorage"/> — источник истины персонажа (горячая замена
///   не подменяется: при каждом обращении читается текущий снимок).</item>
///   <item><see cref="VampireDisplayIndex"/> — где хранятся ссылки на сообщения
///   с листом (DM + public).</item>
///   <item><see cref="VampireDmBlockIndex"/> — где хранятся ссылки на видимые
///   блоки под листом в DM конкретного игрока. Передаётся не как зависимость —
///   см. <see cref="SyncDmBlocksForUserAsync"/>.</item>
///   <item><see cref="IDiscordMessageAccessor"/> — сетевой слой (реальный или тест-fake).</item>
/// </list>
/// <para>Метод <see cref="SyncCharacterAsync"/> единообразно для всех сообщений по
/// персонажу: пересобирает embed (и компоненты, где они заданы), вызывает
/// <see cref="IDiscordMessageAccessor"/>, при <see cref="MessageNotFoundException"/> —
/// снимает регистрацию из индекса.</para>
/// </remarks>
public class VampireSyncService
{
    private readonly VampireStorage _storage;
    private readonly VampireDisplayIndex _displayIndex;
    private readonly IDiscordMessageAccessor _discord;

    public VampireSyncService(
        VampireStorage storage,
        VampireDisplayIndex displayIndex,
        IDiscordMessageAccessor discord)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _displayIndex = displayIndex ?? throw new ArgumentNullException(nameof(displayIndex));
        _discord = discord ?? throw new ArgumentNullException(nameof(discord));
    }

    /// <summary>
    /// Обновить все видимые листы персонажа (DM + public).
    /// </summary>
    public async Task<SyncResult> SyncCharacterAsync(Guid characterId, CancellationToken ct = default)
    {
        var ch = _storage.GetByCharacterId(characterId);
        if (ch == null)
            return new SyncResult(0, 0, 0);

        var messages = _displayIndex.GetMessages(characterId.ToString("N"));
        var result = await UpdateSheetMessagesAsync(ch, messages, ct).ConfigureAwait(false);
        try { BotLogger.Info(LogCategory.Discord,
            "[vtm-sync] char=" + characterId.ToString("N") +
            " лист: updated=" + result.Updated + " missing=" + result.Missing +
            " errors=" + result.Errors); } catch { }
        return result;
    }

    /// <summary>
    /// Обновить видимые блоки под листом в DM конкретного игрока.
    /// </summary>
    public async Task<SyncResult> SyncDmBlocksForUserAsync(
        ulong userId,
        Guid characterId,
        CancellationToken ct = default)
    {
        var ch = _storage.GetByCharacterId(characterId);
        if (ch == null)
            return new SyncResult(0, 0, 0);

        var blocks = new VampireDmBlockIndex(userId);
        await blocks.LoadAsync(ct).ConfigureAwait(false);
        var all = blocks.GetAll(characterId.ToString("N"));
        // ── Диагностика: логируем, что вообще нашлось в индексе. Раньше при
        // баге «кнопка нажата — embed блока не обновляется» в логах не было
        // ни строчки, и было непонятно: индекс пуст, ошибка сети или
        // просто не нашли storage по guildId.
        if (all.Count == 0)
        {
            try { BotLogger.Info(LogCategory.Discord,
                $"[vtm-sync] user={userId} char={characterId:N} — нет открытых DM-блоков в индексе"); } catch { }
            return new SyncResult(0, 0, 0);
        }
        try { BotLogger.Info(LogCategory.Discord,
            "[vtm-sync] user=" + userId + " char=" + characterId.ToString("N") +
            " — обновляю " + all.Count + " блок(ов): " + string.Join(", ", all.Keys)); } catch { }
        int updated = 0, missing = 0, errors = 0;

        foreach (var kv in all)
        {
            ct.ThrowIfCancellationRequested();
            var refr = kv.Value;
            DiscordMessageHandle? handle;
            try
            {
                handle = await _discord.TryGetHandleAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                errors++;
                continue;
            }

            if (handle == null)
            {
                try { BotLogger.Info(LogCategory.Discord,
                    "[vtm-sync] handle=null для блока '" + kv.Key + "' (channel=" + refr.ChannelId + ", message=" + refr.MessageId + ") — инвалидирую"); } catch { }
                await blocks.ClearAsync(characterId.ToString("N"), kv.Key, ct).ConfigureAwait(false);
                missing++;
                continue;
            }

            try
            {
                await UpdateOneDmBlockAsync(handle.Value, ch, kv.Key, ct).ConfigureAwait(false);
                updated++;
            }
            catch (OperationCanceledException) { throw; }
            catch (MessageNotFoundException)
            {
                try { BotLogger.Info(LogCategory.Discord,
                    "[vtm-sync] MessageNotFound для блока '" + kv.Key + "' (channel=" + refr.ChannelId + ", message=" + refr.MessageId + ")"); } catch { }
                await blocks.ClearAsync(characterId.ToString("N"), kv.Key, ct).ConfigureAwait(false);
                missing++;
            }
            catch (Exception ex)
            {
                try { BotLogger.Error(LogCategory.Discord,
                    "[vtm-sync] ошибка обновления блока '" + kv.Key + "': " + ex.GetType().Name + ": " + ex.Message); } catch { }
                errors++;
            }
        }

        try { BotLogger.Info(LogCategory.Discord,
            "[vtm-sync] user=" + userId + " char=" + characterId.ToString("N") +
            " — итог: updated=" + updated + " missing=" + missing + " errors=" + errors); } catch { }
        return new SyncResult(updated, missing, errors);
    }

    // ─── helpers ─────────────────────────────────────────────────────

    /// <summary>Собрать компоненты для листа в DM с учётом того, есть ли у игрока
    /// несколько чарников в гильдии (тогда показываем кнопку «Активный»).</summary>
    private static Discord.MessageComponent BuildDmSheetComponents(
        VampireStorage storage,
        VampireCharacter ch)
    {
        var (showToggle, isActive) = VampireSheetComponents.ResolveActiveToggle(
            storage, storage.GuildId, ch);
        return VampireSheetComponents.Build(
            ch,
            showActiveToggle: showToggle,
            isActive: isActive,
            showExperienceButton: true,
            showFrenzyButton: true,
            showBlushButton: true,
            guildId: storage.GuildId);
    }

    private async Task<SyncResult> UpdateSheetMessagesAsync(
        VampireCharacter ch,
        System.Collections.Generic.IReadOnlyList<DisplayMessageRef> messages,
        CancellationToken ct)
    {
        int updated = 0, missing = 0, errors = 0;

        foreach (var refr in messages)
        {
            ct.ThrowIfCancellationRequested();
            DiscordMessageHandle? handle;
            try
            {
                handle = await _discord.TryGetHandleAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                errors++;
                continue;
            }

            if (handle == null)
            {
                await _displayIndex.UnregisterAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
                missing++;
                continue;
            }

            try
            {
                var embed = VampireSheetEmbed.Build(ch);
                var components = refr.Kind == SheetMessageKind.DmSheetWithButtons
                    ? BuildDmSheetComponents(_storage, ch)
                    : null;
                if (components != null)
                    await _discord.UpdateEmbedAndComponentsAsync(handle.Value, embed, components, ct).ConfigureAwait(false);
                else
                    await _discord.UpdateEmbedAsync(handle.Value, embed, ct).ConfigureAwait(false);
                updated++;
            }
            catch (OperationCanceledException) { throw; }
            catch (MessageNotFoundException)
            {
                await _displayIndex.UnregisterAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
                missing++;
            }
            catch
            {
                errors++;
            }
        }

        return new SyncResult(updated, missing, errors);
    }

    private Task UpdateOneDmBlockAsync(
        DiscordMessageHandle handle,
        VampireCharacter ch,
        DmBlockKind kind,
        CancellationToken ct)
    {
        switch (kind)
        {
            case DmBlockKind.Description:
            {
                var desc = VampireDescriptionEmbed.Build(ch);
                if (desc == null)
                    throw new InvalidOperationException("Описание недоступно (нет Bio и аватара)");
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    desc,
                    VampireDescriptionComponents.Build(ch),
                    ct);
            }
            case DmBlockKind.Willpower:
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    VampireWillpowerEmbed.Build(ch),
                    VampireWillpowerComponents.Build(ch.CharacterId),
                    ct);
            case DmBlockKind.Health:
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    VampireHealthEmbed.Build(ch),
                    VampireHealthComponents.Build(ch.CharacterId),
                    ct);
            case DmBlockKind.Morality:
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    VampireMoralityEmbed.BuildEmbed(ch),
                    VampireMoralityComponents.Build(ch.CharacterId),
                    ct);
            case DmBlockKind.Frenzy:
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    VampireFrenzyEmbed.Build(ch),
                    VampireFrenzyComponents.Build(ch),
                    ct);
            case DmBlockKind.Experience:
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    VampireExperienceEmbed.Build(ch),
                    VampireExperienceComponents.BuildMainMenu(ch.CharacterId),
                    ct);
            case DmBlockKind.Clan:
            {
                var embed = VampireClanEmbed.Build(ch);
                if (embed == null)
                    throw new InvalidOperationException("Clan embed недоступен (нет клана у персонажа)");
                return _discord.UpdateEmbedAndComponentsAsync(
                    handle,
                    embed,
                    null,
                    ct);
            }
            case DmBlockKind.Help:
                // Справка — интерактивный overlay (HelpBundle со своим меню
                // навигации, включая выбранную страницу). Перерисовывать её из
                // дебаунсера изменений персонажа нельзя: reset'нулось бы место,
                // на котором остановился игрок, а фоновая подсветка меняется
                // слишком редко, чтобы того стоить. Личные подсветки обновятся
                // при следующем открытии блока. Личный блок: 2026-10-24,
                // «Unknown block kind Help» сыпался на каждый sync.
                return Task.CompletedTask;
            default:
                throw new InvalidOperationException($"Unknown block kind {kind}");
        }
    }

    /// <summary>
    /// Комбинированная синхронизация: главный лист (DM + public), все открытые
    /// трейт-блоки конкретного игрока в DM И все опубликованные «Столы партии»
    /// гильдии (см. <see cref="SyncPartyTablesAsync"/>). Вызывать из любого
    /// места, где состояние персонажа могло измениться.
    /// <para>Метод <c>virtual</c> для подмены в тестах (например,
    /// <see cref="VampireChangeDebouncerTests"/>).</para>
    /// </summary>
    public virtual async Task<SyncResult> SyncAllAsync(
        Guid characterId,
        ulong userId,
        CancellationToken ct = default)
    {
        var sheetTask = SyncCharacterAsync(characterId, ct);
        var blocksTask = SyncDmBlocksForUserAsync(userId, characterId, ct);
        var tableTask = SyncPartyTablesAsync(ct);
        await Task.WhenAll(sheetTask, blocksTask, tableTask).ConfigureAwait(false);
        var sheet = await sheetTask.ConfigureAwait(false);
        var blocks = await blocksTask.ConfigureAwait(false);
        var table = await tableTask.ConfigureAwait(false);
        return new SyncResult(
            sheet.Updated + blocks.Updated + table.Updated,
            sheet.Missing + blocks.Missing + table.Missing,
            sheet.Errors + blocks.Errors + table.Errors);
    }

    /// <summary>
    /// Обновить все опубликованные сообщения «Стол партии» (embed
    /// <see cref="VampireTableEmbed"/>). Таблица строится по всем привязанным
    /// персонажам гильдии, поэтому не подпадает под per-character индексы:
    /// раньше она обновлялась только кнопкой «Обновить» или повторным
    /// /v_table, и после /v_stedit оставалась со старыми числами (репорт
    /// 2026-10-28). Сообщения индексируются <see cref="VampireTableIndex"/>;
    /// MessageNotFound снимает регистрацию. Пустой индекс — тихий ранний
    /// выход: если таблицу никто не открывал, обновлять нечего.
    /// </summary>
    private async Task<SyncResult> SyncPartyTablesAsync(CancellationToken ct)
    {
        var index = new VampireTableIndex(_storage.GuildId);
        await index.LoadAsync(ct).ConfigureAwait(false);
        var refs = index.GetAll();
        if (refs.Count == 0)
            return new SyncResult(0, 0, 0);

        var bound = VampireTableEmbed.FilterBound(_storage.ListAll());
        var embed = VampireTableEmbed.Build(bound);
        var components = VampireTableComponents.Refresh(_storage.GuildId);

        int updated = 0, missing = 0, errors = 0;
        foreach (var refr in refs)
        {
            ct.ThrowIfCancellationRequested();
            DiscordMessageHandle? handle;
            try
            {
                handle = await _discord.TryGetHandleAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                errors++;
                continue;
            }

            if (handle == null)
            {
                await index.UnregisterAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
                missing++;
                continue;
            }

            try
            {
                await _discord.UpdateEmbedAndComponentsAsync(handle.Value, embed, components, ct).ConfigureAwait(false);
                updated++;
            }
            catch (OperationCanceledException) { throw; }
            catch (MessageNotFoundException)
            {
                await index.UnregisterAsync(refr.ChannelId, refr.MessageId, ct).ConfigureAwait(false);
                missing++;
            }
            catch (Exception ex)
            {
                try { BotLogger.Warn(LogCategory.Discord,
                    "[vtm-sync] таблица msg=" + refr.MessageId + ": " +
                    ex.GetType().Name + ": " + ex.Message); } catch { }
                errors++;
            }
        }

        try { BotLogger.Info(LogCategory.Discord,
            "[vtm-sync] guild=" + _storage.GuildId + " таблица: updated=" +
            updated + " missing=" + missing + " errors=" + errors); } catch { }
        return new SyncResult(updated, missing, errors);
    }
}

/// <summary>
/// Сводка результата синхронизации.
/// </summary>
/// <param name="Updated">Успешно обновлено сообщений.</param>
/// <param name="Missing">Сообщений не найдено (индекс очищен).</param>
/// <param name="Errors">Сообщений с ошибкой (прочие исключения).</param>
public readonly record struct SyncResult(int Updated, int Missing, int Errors)
{
    public bool HasAny => Updated + Missing + Errors > 0;
}
