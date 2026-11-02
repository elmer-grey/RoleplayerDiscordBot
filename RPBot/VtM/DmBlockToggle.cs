using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Хелпер для тоггла видимых блоков под листом персонажа в DM:
/// первый клик — открывает новое сообщение в DM и регистрирует его
/// в <see cref="VampireDmBlockIndex"/>;
/// повторный клик — удаляет сообщение и снимает регистрацию.
/// </summary>
internal static class DmBlockToggle
{
    /// <summary>
    /// Тоггл блока. Если блок уже открыт — закрывает, иначе открывает.
    /// Возвращает user-facing текст для ephemeral-ответа.
    /// </summary>
    /// <remarks>
    /// <para>Acknowledge должен происходить СРАЗУ, до любых IO операций
    /// (<see cref="VampireDmBlockIndex.LoadAsync"/>, <see cref="IDMChannel"/>
    /// создание и т.п.), иначе Discord отвечает
    /// <c>TimeoutException: Cannot defer an interaction after 3 seconds</c>
    /// (логи 2026-09-28: vtm_btn:wp, vtm_btn:clan). Сейчас это делает
    /// вызывающий <see cref="VampireSheetButtonHandler"/>; здесь defer
    /// выполняется только если interaction ещё не отвечена.</para>
    /// </remarks>
    public static async Task<string> TryToggleAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid characterId,
        DmBlockKind kind,
        Func<SocketUser, Task<(Embed? embed, MessageComponent? components)>> buildPayload)
    {
        // ── 1. Acknowledge. Вызывающий (VampireSheetButtonHandler) деферит
        // interaction раньше нас — повторный DeferAsync на то же
        // взаимодействие запрещён Discord (лог 2026-10-14: ×10 «Cannot
        // respond or defer twice»). Деферим только если interaction ещё
        // не отвечена (на случай будущих прямых вызовов).
        bool deferred = component.HasResponded;
        if (!deferred)
        {
            try
            {
                await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                deferred = true;
            }
            catch (Exception ex)
            {
                // Уже задеферили раньше (двойной клик) или токен истёк.
                BotLogger.Warn(LogCategory.VtM,
                    $"[DmBlockToggle] Не удалось DeferAsync: {ex.GetType().Name}: {ex.Message}");
            }
        }

        if (character == null)
            return "❌ Чарник не найден в хранилище.";

        // Безопасность: кнопки листа видит любой, но реагировать должен
        // только владелец персонажа.
        if (character.PlayerId != component.User.Id)
            return "⛔ Это не твой персонаж.";

        var index = new VampireDmBlockIndex(component.User.Id);
        await index.LoadAsync();

        var existing = index.Get(characterId.ToString("N"), kind);
        if (existing != null)
        {
            // Блок уже открыт — закрываем.
            bool deleted = false;
            try
            {
                var ch = await component.User.CreateDMChannelAsync();
                var msg = await ch.GetMessageAsync(existing.MessageId);
                if (msg is IUserMessage um)
                {
                    await um.DeleteAsync();
                    deleted = true;
                }
            }
            catch (Exception ex)
            {
                // Сообщение уже удалено / нет прав — индекс всё равно чистим,
                // иначе получим «призрачную» запись без живого сообщения.
                try { BotLogger.Info(LogCategory.VtM,
                    $"[DmBlockToggle] Закрытие {kind}: сообщение {existing.MessageId} не удалено ({ex.GetType().Name}: {ex.Message}) — чищу индекс"); } catch { }
            }
            await index.ClearAsync(characterId.ToString("N"), kind);
            // defer уже сделан — пользователь не видит «Скрыл блок.» в
            // ephemeral: это и так очевидно (сообщение исчезло в DM).
            return deleted ? "closed" : "closed_orphan";
        }

        var (embed, components) = await buildPayload(component.User);
        if (embed == null)
        {
            // followup нужен, чтобы игрок увидел причину пустоты.
            await SafeFollowupAsync(component, deferred,
                "ℹ️ Нечего показывать — у персонажа не заполнены данные для этого блока.");
            return "empty";
        }

        // ── Анти-дубль: при двух одновременных кликах может случиться
        // ситуация, когда оба вызова прошли проверку `existing == null` ещё
        // до того, как первый успел сделать SetAsync. Поэтому перед отправкой
        // нового сообщения **ещё раз** проверяем кэш индекса. Параллельный
        // вызов мог уже записать запись через SetAsync в этом же процессе
        // (внутри `gate`), поэтому второй LoadAsync с диска не нужен —
        // достаточно прочитать текущий снимок из памяти.
        var raceExisting = index.Get(characterId.ToString("N"), kind);
        if (raceExisting != null)
        {
            try
            {
                var ch = await component.User.CreateDMChannelAsync();
                var msg = await ch.GetMessageAsync(raceExisting.MessageId);
                if (msg is IUserMessage um)
                {
                    await um.ModifyAsync(m =>
                    {
                        m.Embed = embed;
                        m.Components = components;
                    });
                    return "updated_existing";
                }
            }
            catch (Exception ex)
            {
                try { BotLogger.Info(LogCategory.VtM,
                    $"[DmBlockToggle] Анти-дубль: edit существующего блока {kind} не удался ({ex.GetType().Name}: {ex.Message}) — создаю новое сообщение"); } catch { }
            }
        }

        // Открываем DM-канал и шлём новое сообщение.
        var dm = await component.User.CreateDMChannelAsync();
        var msg2 = await dm.SendMessageAsync(embed: embed, components: components);
        await index.SetAsync(characterId.ToString("N"), kind, dm.Id, msg2.Id);

        // Без текстового подтверждения — пользователь видит само сообщение в DM.
        return "opened";
    }

    /// <summary>
    /// Безопасный Followup: если удалось задеферить — шлём сообщение;
    /// если нет (двойной defer/токен истёк) — молча проглатываем.
    /// </summary>
    private static async Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text)
    {
        if (!deferred) return;
        try { await component.FollowupAsync(text, ephemeral: !component.IsDmInteraction()); }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM, $"[DmBlockToggle/safe-followup] FollowupAsync failed: user={component.User.Id} text='{(text.Length > 60 ? text.Substring(0, 60) + "…" : text)}' {ex}"); } catch { }
        }
    }
}

