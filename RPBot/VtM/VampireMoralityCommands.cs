using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработка кнопок блока «Мораль»: проверка совести, добавление/удаление
/// расстройства через SelectMenu.
/// </summary>
internal sealed class VampireMoralityCommands
{
    public async Task HandleMoralityButtonAsync(SocketMessageComponent component)
    {
        // ── DeferAsync сразу, до любых IO. Иначе ResolveGuildForCharacterAsync
        // + storage.LoadAsync + возможный бросок кубов могут уйти за 3 сек,
        // и Discord отвечает 'TimeoutException: Cannot defer after 3 seconds'
        // (баг 14 — «Проверка совести» работала через раз).
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            deferred = true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[MoralityBtn] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        if (!VampireMoralityComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Не удалось разобрать кнопку морали.");
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await SafeFollowupAsync(component, deferred, "❌ Чарник не найден.");
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Только владелец чарника может изменять мораль.");
            return;
        }

        switch (action)
        {
            case MoralityAction.RemoveLastDerangement:
                if (character.Derangements == null || character.Derangements.Count == 0)
                {
                    await SafeFollowupAsync(component, deferred, "ℹ️ Список расстройств пуст.");
                    return;
                }
                var removed = character.Derangements[^1];
                character.Derangements.RemoveAt(character.Derangements.Count - 1);
                await storage.UpsertAsync(character);
                // Немедленная синхронизация — embed блока «Мораль» и основной
                // лист должны обновиться до ephemeral-ответа (баг 13).
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    resolvedGuildId, charId, component.User.Id);
                await SafeFollowupAsync(component, deferred,
                    $"✅ Удалено расстройство «{removed}».");
                return;

            case MoralityAction.StartAddDerangement:
                await SafeFollowupAsync(component, deferred,
                    "Выберите расстройство для добавления:",
                    components: VampireMoralityComponents.Build(charId, withDerangementMenu: true));
                return;

            case MoralityAction.ConscienceCheck:
                await HandleConscienceCheckAsync(component, storage, character, charId, resolvedGuildId, deferred);
                return;
        }
    }

    /// <summary>
    /// Безопасный Followup: если удалось задеферить — шлём сообщение;
    /// если нет (двойной defer/токен истёк) — молча проглатываем.
    /// </summary>
    private static async Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text,
        MessageComponent? components = null)
    {
        if (!deferred)
        {
            try { await component.RespondAsync(text, components: components, ephemeral: !component.IsDmInteraction()); }
            catch (Exception ex)
            {
                // token expired — ответить уже нельзя; фиксируем для диагностики.
                try { BotLogger.Warn(LogCategory.Discord, $"[vtm-morality/safe-followup] RespondAsync failed: user={component.User.Id} text='{(text.Length > 60 ? text.Substring(0, 60) + "…" : text)}' {ex}"); } catch { }
            }
            return;
        }
        try { await component.FollowupAsync(text, components: components, ephemeral: !component.IsDmInteraction()); }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.Discord, $"[vtm-morality/safe-followup] FollowupAsync failed: user={component.User.Id} text='{(text.Length > 60 ? text.Substring(0, 60) + "…" : text)}' {ex}"); } catch { }
        }
    }

    /// <summary>
    /// Обработка нажатия «Проверка совести» (Roadmap #37, V20 стр. 333).
    /// Бросает пул по текущей Человечности/Пути, интерпретирует результат и применяет потери.
    /// </summary>
    private static async Task HandleConscienceCheckAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        bool deferred)
    {
        var currentHumanity = VampireFinishingResolver.ComputeHumanity(character);
        var poolSize = VampireConscienceResolver.ConscienceDicePool(character, currentHumanity);

        if (poolSize < 1)
        {
            await SafeFollowupAsync(component, deferred,
                "ℹ️ Пул проверки совести равен 0 (Человечность не задана). Бросок не требуется.");
            return;
        }

        var rng = new SystemRandomAdapter();
        var roll = VampireDicePool.RollV20(poolSize, rng);

        var conscienceResult = VampireConscienceResolver.Roll(roll.Dice);
        var apply = VampireConscienceResolver.Apply(conscienceResult.Outcome);

        var applied = VampireMoralityResolver.ApplyConscience(character, apply);
        await storage.UpsertAsync(character);
        // В DM component.GuildId == null — используем резолвленную guildId.
        // Немедленная синхронизация: embed блока «Мораль» и счётчики
        // человечности должны обновиться до того, как игрок увидит
        // результат броска (баг 13 — кнопка работала через раз).
        await VampireSyncHelper.RequestImmediateSyncAsync(
            resolvedGuildId, charId, component.User.Id);

        var embed = VampireEmbeds.BuildConscienceCheckEmbed(character, poolSize, roll, conscienceResult, apply, applied);
        var conscienceStrip = VampireDiceImageProvider.BuildStrip(roll.Dice, Array.Empty<int>());

        // Лист с кнопками публикуется в DM, поэтому у component нет
        // GuildId. VampireRollChannelPublisher.PublishAsync сам по себе
        // смотрит только на component.GuildId и возвращает false → fallback
        // шёл в DM (баг 13: «Проверка совести» уходила в личку, а не в
        // публичный канал бросков). Прокидываем guildId явно через
        // SetPendingGuildId.
        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, embed, null, conscienceStrip is FileAttachment sf ? new[] { sf } : null);

        // Политика вызова с листа: статический эмбед уходит в канал бросков,
        // а игроку в личку — ephemeral-дубликат того же эмбеда (всегда,
        // независимо от успеха публикации).
        try
        {
            if (conscienceStrip is FileAttachment stripFile)
            {
                if (deferred)
                    await component.FollowupWithFileAsync(stripFile, embed: embed, ephemeral: !component.IsDmInteraction());
                else
                    await component.RespondWithFileAsync(stripFile, embed: embed, ephemeral: !component.IsDmInteraction());
            }
            else if (deferred)
                await component.FollowupAsync(embed: embed, ephemeral: !component.IsDmInteraction());
            else
                await component.RespondAsync(embed: embed, ephemeral: !component.IsDmInteraction());
        }
        catch { /* token expired */ }

        if (published)
            return;

        // Публикация не удалась (канал не настроен и т.п.) — сообщаем об этом.
        await SafeFollowupAsync(component, deferred,
            "⚠️ Канал не настроен. Установите vtm_roll_channel " +
            "(BotUI или /set_server_property key:vtm_roll_channel).");
    }

    public async Task HandleMoralitySelectAsync(SocketMessageComponent component)
    {
        // ── DeferAsync сразу, до любых IO. Иначе ResolveGuildForCharacterAsync
        // + storage.LoadAsync уходят за 3 сек на холодном кеше, и Discord
        // показывает «Приложение не ответило» (баг 17 — SelectMenu расстройств
        // не работает).
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            deferred = true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[MoralitySelect] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        var charId = VampireMoralityComponents.TryParseSelectedMenu(component.Data.CustomId);
        if (charId == null)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось разобрать выбор расстройства.");
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId.Value);
        if (resolvedGuildId == 0)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId.Value);
        if (character == null)
        {
            await SafeFollowupAsync(component, deferred, "❌ Чарник не найден.");
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Только владелец чарника может менять мораль.");
            return;
        }
        var values = component.Data.Values;
        if (values == null || values.Count == 0)
        {
            await SafeFollowupAsync(component, deferred, "ℹ️ Ничего не выбрано.");
            return;
        }
        var picked = values.First();
        if (!VampireDerangementCatalog.IsKnown(picked))
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Неизвестное расстройство.");
            return;
        }
        character.Derangements ??= new System.Collections.Generic.List<string>();
        if (character.Derangements.Contains(picked))
        {
            await SafeFollowupAsync(component, deferred,
                $"ℹ️ «{picked}» уже в списке расстройств.");
            return;
        }
        character.Derangements.Add(picked);
        await storage.UpsertAsync(character);
        // Немедленная синхронизация — embed блока «Мораль» и основной лист
        // должны обновиться до ephemeral-ответа.
        await VampireSyncHelper.RequestImmediateSyncAsync(
            resolvedGuildId, charId.Value, component.User.Id);
        await SafeFollowupAsync(component, deferred,
            $"✅ Добавлено расстройство «{picked}».");
    }
}
