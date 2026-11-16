using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Кнопка «Проверка совести» под листом. Расстройства перенесены в
/// СТ-команду /v_derangements (решение владельца 2026-11-17): старые
/// live-сообщения с кнопками «Добавить/Удалить» получают подсказку.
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
            case MoralityAction.StartAddDerangement:
                // Расстройства переехали в СТ-инструмент /v_derangements —
                // старые кнопки live-сообщений только поясняют это.
                await SafeFollowupAsync(component, deferred,
                    "ℹ️ Расстройствами теперь управляет мастер: /v_derangements " +
                    "(таблица гильдии → персонаж → начислить/удалить).");
                return;

            case MoralityAction.ConscienceCheck:
                await HandleConscienceCheckAsync(component, storage, character, charId, resolvedGuildId, deferred);
                return;
        }
    }

    /// <summary>
    /// Безопасный Followup: если удалось задеферить — шлём сообщение;
    /// если нет (двойной defer/токен истёк) — молча проглатываем.
    /// В ЛС ответ транзитный: удаляется через 10 секунд (решение владельца
    /// 2026-11-16), итоги бросков остаются в канале бросков.
    /// </summary>
    private static Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text)
        => VampireDmReply.FollowupAsync(component, deferred, text);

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
        // Истерия: при фактической деградации Человечности — авто-проверка
        // Воли (V20), провал = немедленный приступ ярости (флаг InFrenzy).
        var hysteria = applied.AppliedHumanityLoss > 0
            ? VampireDerangementMechanics.RollHysteriaCheck(character, rng)
            : null;
        if (hysteria is { Triggered: true }) character.InFrenzy = true;
        await storage.UpsertAsync(character);
        // В DM component.GuildId == null — используем резолвленную guildId.
        // Немедленная синхронизация: embed блока «Мораль» и счётчики
        // человечности должны обновиться до того, как игрок увидит
        // результат броска (баг 13 — кнопка работала через раз).
        await VampireSyncHelper.RequestImmediateSyncAsync(
            resolvedGuildId, charId, component.User.Id);

        var conscienceStrip = VampireDiceImageProvider.BuildStrip(roll.Dice, Array.Empty<int>());
        // Картинка кубов должна жить ВНУТРИ embed (attachment://), а не рядом —
        // иначе Discord рендерит «embed и файл» как два отдельных блока
        // (фидбек владельца 2026-11-16).
        var embed = VampireEmbeds.BuildConscienceCheckEmbed(
            character, poolSize, roll, conscienceResult, apply, applied,
            conscienceStrip is FileAttachment sf2 ? sf2 : null);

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
        // независимо от успеха публикации). В ЛС он транзитный — удаляется
        // через 10 секунд (решение владельца 2026-11-16), итог остаётся в канале.
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, embed,
            conscienceStrip is FileAttachment stripFile ? stripFile : null);

        if (published)
            return;

        // Публикация не удалась (канал не настроен и т.п.) — сообщаем об этом.
        await SafeFollowupAsync(component, deferred,
            "⚠️ Канал не настроен. Установите vtm_roll_channel " +
            "(BotUI или /set_server_property key:vtm_roll_channel).");

        // Истерия: исход проверки Воли — после embed'а совести, в тот же пакет.
        if (hysteria != null)
            await VampireDerangementMechanics.PublishHysteriaResultAsync(
                component, deferred, resolvedGuildId, character, hysteria);
    }
}
