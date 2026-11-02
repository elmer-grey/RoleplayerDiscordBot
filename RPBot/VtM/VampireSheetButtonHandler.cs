using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработка кнопок главной панели листа (Описание/Воля/Здоровье/Клан/Мораль/Опыт/Ярость/ToggleActive).
/// </summary>
internal sealed class VampireSheetButtonHandler
{
    /// <summary>
    /// Per-(guildId, playerId) lock для toggle-операций активного персонажа.
    /// Защищает от ситуации, когда игрок жмёт «Активный» на двух листах
    /// одновременно: SetActiveCharacterId идемпотентен по последней записи,
    /// но без lock'а сообщение «сейчас активный X» может уйти проигравшему.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong, ulong), object>
        _toggleLocks = new();

    public async Task HandleSheetButtonAsync(SocketMessageComponent component)
    {
        // ── 1. Acknowledge сразу. До любых IO: storage.LoadAsync может занять
        // >3 секунд на холодном кеше, и без defer Discord отвечает
        // 'TimeoutException: Cannot defer after 3 seconds' (логи 2026-09-28).
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            deferred = true;
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[SheetButton] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}");
        }

        if (!VampireSheetComponents.TryParse(component.Data.CustomId, out var action, out var charId, out var guildIdFromId))
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Не удалось разобрать кнопку.");
            return;
        }
        if (component.GuildId.HasValue)
        {
            // Лист с кнопками публикуется ТОЛЬКО в DM через /v_send.
            // /v_show на сервере шлёт embed без кнопок. Если кто-то нажал
            // кнопку в канале сервера — отвечаем, что кнопки только в личке.
            await SafeFollowupAsync(component, deferred,
                "Кнопки листа доступны только в личке (через /v_send).");
            return;
        }
        // В DM GuildId пустой. Берём из customId; если там 0 (старые кнопки)
        // — ищем через реестр активных персонажей.
        ulong guildId = guildIdFromId;
        if (guildId == 0)
        {
            var ownerId = component.User.Id;
            guildId = VampireActiveRegistry.Instance.GetLastGuildForPlayer(ownerId);
            if (guildId == 0)
            {
                await SafeFollowupAsync(component, deferred,
                    "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
                return;
            }
        }
        var storage = await VampireStorageCache.GetAsync(guildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await SafeFollowupAsync(component, deferred, "❌ Чарник не найден в хранилище.");
            return;
        }

        switch (action)
        {
            case VampireSheetAction.Description:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Description,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireDescriptionEmbed.Build(character),
                         VampireDescriptionComponents.Build(character))));
                return;
            }
            case VampireSheetAction.Willpower:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Willpower,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireWillpowerEmbed.Build(character),
                         VampireWillpowerComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Health:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Health,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireHealthEmbed.Build(character),
                         VampireHealthComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Clan:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Clan,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireClanEmbed.Build(character), null)));
                return;
            }
            case VampireSheetAction.Morality:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Morality,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireMoralityEmbed.BuildEmbed(character),
                         VampireMoralityComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Experience:
            {
                // Опыт — блок в личке (toggle, как Воля/Мораль). Показывает
                // текущий запас и кнопки «Начислить»/«Потратить», которые
                // открывают модалку. Повторное нажатие скрывает блок.
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Experience,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireExperienceEmbed.Build(character),
                         VampireExperienceComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Frenzy:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, storage, character, charId, DmBlockKind.Frenzy,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireFrenzyEmbed.Build(character),
                         VampireFrenzyComponents.Build(character))));
                return;
            }
            case VampireSheetAction.Blush:
            {
                // Авторизация: испытание меняет лист (Голод) — только владелец.
                if (character.PlayerId != component.User.Id)
                {
                    await SafeFollowupAsync(component, deferred, "⛔ Это не твой персонаж.");
                    return;
                }
                await HandleBlushAsync(component, storage, character, charId, deferred);
                return;
            }
            case VampireSheetAction.ToggleActive:
                await ToggleActiveAsync(component, storage, character, charId, deferred);
                return;
            case VampireSheetAction.Help:
            {
                // Кнопка «ℹ️ Справка» — открывает HelpBundle (SelectMenu + первая секция)
                // в личке игрока. Тоггл: если сообщение уже есть — закрываем,
                // иначе публикуем.
                if (character.PlayerId != component.User.Id)
                {
                    await SafeFollowupAsync(component, deferred, "⛔ Это не твой персонаж.");
                    return;
                }

                var index = new VampireDmBlockIndex(component.User.Id);
                await index.LoadAsync();
                var helpKey = charId.ToString("N");
                var existing = index.Get(helpKey, DmBlockKind.Help);
                if (existing != null)
                {
                    try
                    {
                        var ch = await component.User.CreateDMChannelAsync();
                        var msg = await ch.GetMessageAsync(existing.MessageId);
                        if (msg is IUserMessage um)
                            await um.DeleteAsync();
                    }
                    catch { /* игнор */ }
                    try
                    {
                        await index.ClearAsync(helpKey, DmBlockKind.Help);
                    }
                    catch (Exception ex)
                    {
                        // M13: не блокируем UX — если индекс не дочистился,
                        // игрок всё равно увидит, что сообщение удалено.
                        // Без этого юзер получал "Приложение не ответило"
                        // при крэшах FileIndex.
                        try { BotLogger.Warn(LogCategory.Discord,
                            $"[vtm-help-close] index.ClearAsync failed: {ex.GetType().Name}: {ex.Message}"); }
                        catch { /* логгер — best effort */ }
                    }
                    // defer уже сделан в начале метода.
                    return;
                }

                var firstSection = VampireHelpCatalog.AllSections()[0];
                var dm = await component.User.CreateDMChannelAsync();
                var helpMsg = await dm.SendMessageAsync(
                    embed: VampireHelpEmbed.Build(firstSection.Key, character),
                    components: VampireHelpComponents.BuildHelpOverlay(firstSection.Key));
                await index.SetAsync(helpKey, DmBlockKind.Help, dm.Id, helpMsg.Id);
                // defer уже сделан в начале метода.
                return;
            }
            default:
                await SafeFollowupAsync(component, deferred, "⚠️ Неизвестное действие кнопки.");
                return;
        }
    }

    /// <summary>
    /// Кнопка «🫀 Искра жизни» (V5 стр. 218-219): испытание Крови 1d10 ≥ 6;
    /// провал — Голод +1. Провал испытания при Голоде 5 триггерит автоматическую
    /// проверку сдерживания голодной ярости (V5 стр. 208/220/222). Бросок с
    /// листа — уходит в канал бросков, игроку в личку — ephemeral-дубликат
    /// (политика совести, см. HandleConscienceAsync).
    /// </summary>
    private static async Task HandleBlushAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        bool deferred)
    {
        var guildId = storage.GuildId;
        var rouse = VampireRouseCheck.Roll(character.Hunger, new SystemRandomAdapter());
        BotLogger.Info(LogCategory.System,
            $"[vtm_blush] user={component.User.Id} char={charId:N} die={rouse.Die} " +
            $"success={rouse.Success} hunger={rouse.HungerBefore}->{rouse.HungerAfter}");

        // Провал испытания при Голоде 5 → проверка сдерживания голодной ярости.
        var triggeredFrenzy = VampireHungerFrenzy.ShouldTriggerRage(rouse);
        VampireHungerFrenzy.FrenzyResistanceResult? resistance = null;
        var willpowerPool = 0;
        if (triggeredFrenzy)
        {
            willpowerPool = VampireHungerFrenzy.ResistancePoolSize(character);
            var dice = VampireHungerFrenzy.RollResistance(willpowerPool, new SystemRandomAdapter());
            resistance = VampireHungerFrenzy.Resolve(dice);
            if (!resistance.Held) character.InFrenzy = true;
        }

        if (rouse.HungerChanged) character.Hunger = rouse.HungerAfter;
        bool sheetChanged = rouse.HungerChanged || (resistance != null && !resistance.Held);
        if (sheetChanged)
        {
            await storage.UpsertAsync(character);
            // В DM component.GuildId == null — резолвим через storage (как совесть).
            await VampireSyncHelper.RequestImmediateSyncAsync(guildId, charId, component.User.Id);
        }

        var blushEmbed = VampireHungerFrenzy.BuildBlushEmbed(rouse);
        var blushStrip = VampireDiceImageProvider.BuildStrip(new[] { rouse.Die }, Array.Empty<int>());

        Embed? frenzyEmbed = null;
        FileAttachment? frenzyStrip = null;
        if (resistance != null)
        {
            frenzyEmbed = VampireHungerFrenzy.BuildEmbed(willpowerPool, resistance);
            frenzyStrip = VampireDiceImageProvider.BuildStrip(resistance.Dice, Array.Empty<int>());
        }

        // Канал бросков: испытание (и, при триггере, отдельным постом — сдерживание).
        VampireRollChannelPublisher.SetPendingGuildId(guildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, blushEmbed, null,
            blushStrip is FileAttachment blushFile ? new[] { blushFile } : null);
        if (frenzyEmbed != null)
        {
            VampireRollChannelPublisher.SetPendingGuildId(guildId);
            published &= await VampireRollChannelPublisher.PublishAsync(
                component, frenzyEmbed, null,
                frenzyStrip is FileAttachment frenzyFile ? new[] { frenzyFile } : null);
        }

        // Эфемерные дубликаты в личку — всегда, независимо от публикации
        // (политика совести: игрок видит результат своих бросков лично).
        try
        {
            if (blushStrip is FileAttachment blushDmFile)
            {
                if (deferred)
                    await component.FollowupWithFileAsync(blushDmFile, embed: blushEmbed, ephemeral: true);
                else
                    await component.RespondWithFileAsync(blushDmFile, embed: blushEmbed, ephemeral: true);
            }
            else if (deferred)
                await component.FollowupAsync(embed: blushEmbed, ephemeral: true);
            else
                await component.RespondAsync(embed: blushEmbed, ephemeral: true);

            if (frenzyEmbed != null)
            {
                if (frenzyStrip is FileAttachment frenzyDmFile)
                    await component.FollowupWithFileAsync(frenzyDmFile, embed: frenzyEmbed, ephemeral: true);
                else
                    await component.FollowupAsync(embed: frenzyEmbed, ephemeral: true);
            }
        }
        catch { /* token expired */ }

        if (published)
            return;

        // Публикация не удалась (канал не настроен и т.п.) — сообщаем об этом.
        await SafeFollowupAsync(component, deferred,
            "⚠️ Канал не настроен. Установите vtm_roll_channel " +
            "(BotUI или /set_server_property key:vtm_roll_channel).");
    }

    private static async Task ToggleActiveAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        bool deferred)
    {
        var guildId = storage.GuildId;
        var playerId = component.User.Id;
        var registry = VampireActiveRegistry.Instance;

        // M12: сериализуем параллельные клики одного игрока. Lock — per
        // (guildId, playerId), на других игроков не влияет.
        var gate = _toggleLocks.GetOrAdd((guildId, playerId), _ => new object());
        string? reply = null;
        lock (gate)
        {
            var ownedByPlayer = storage.ListAll()
                .Where(c => c.PlayerId == playerId)
                .ToList();

            if (ownedByPlayer.Count <= 1)
            {
                reply = "ℹ️ У вас только один персонаж — кнопка активности не нужна.";
            }
            else
            {
                var current = registry.GetActiveCharacterId(guildId, playerId);
                if (current.HasValue && current.Value == charId)
                {
                    reply = $"Сейчас активный «{character.CharacterName}». " +
                        "Для изменения нажмите кнопку «Активный персонаж» на другом листе персонажа.";
                }
                else
                {
                    registry.SetActiveCharacterId(guildId, playerId, charId);
                    reply = $"Сейчас активный «{character.CharacterName}». " +
                        "Для изменения нажмите кнопку «Активный персонаж» на другом листе персонажа.";
                }
            }
        }

        await SafeFollowupAsync(component, deferred, reply!);
    }

    /// <summary>
    /// Безопасный Followup: если удалось задеферить в начале — шлём сообщение;
    /// если нет (двойной клик / токен истёк) — молча проглатываем.
    /// </summary>
    private static async Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text)
    {
        if (!deferred)
        {
            try { await component.RespondAsync(text, ephemeral: !component.IsDmInteraction()); }
            catch (Exception ex)
            {
                // token expired / unknown interaction — первичная ошибка уже залогирована выше.
                try { BotLogger.Warn(LogCategory.Discord, $"[vtm-sheet/safe-followup] RespondAsync failed: customId={component.Data.CustomId} user={component.User.Id} text='{Truncate(text)}' {ex}"); } catch { }
            }
            return;
        }
        try { await component.FollowupAsync(text, ephemeral: !component.IsDmInteraction()); }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.Discord, $"[vtm-sheet/safe-followup] FollowupAsync failed: customId={component.Data.CustomId} user={component.User.Id} text='{Truncate(text)}' {ex}"); } catch { }
        }
    }

    private static string Truncate(string s) => s.Length > 60 ? s.Substring(0, 60) + "…" : s;
}
