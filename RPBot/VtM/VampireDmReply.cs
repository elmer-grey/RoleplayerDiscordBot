using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Транзитные ответы на нажатия кнопок в ЛС (решение владельца 2026-11-16).
/// <para>Предупреждения, короткие статусы («канал не настроен», «ℹ️ …») и
/// ephemeral-дубликаты результатов бросков, отправляемые в ЛС как ответ на
/// кнопку блоков, автоматически удаляются через <see cref="TransientSeconds"/>
/// секунд — ЛС больше не захламляется вечными сообщениями. В каналах гильдии
/// поведение прежнее (ephemeral/постоянные сообщения).</para>
/// <para>Постоянные DM-сообщения визуальных блоков (описание, здоровье, мораль
/// и т. п.) сюда не входят — их жизненным циклом управляет <see cref="DmBlockToggle"/>.</para>
/// </summary>
internal static class VampireDmReply
{
    /// <summary>Задержка автоудаления транзитного ответа в ЛС, секунд.</summary>
    public const int TransientSeconds = 10;

    /// <summary>
    /// Ответ на кнопку: текст. В ЛС сообщение ставится в очередь на удаление
    /// через <see cref="TransientSeconds"/>; в гильдии остаётся как раньше.
    /// Сообщения с <paramref name="components"/> (меню/кнопки) не удаляются —
    /// интерактив должен оставаться доступным.
    /// </summary>
    public static async Task FollowupAsync(
        SocketMessageComponent component, bool deferred, string text,
        MessageComponent? components = null, int deleteAfter = TransientSeconds)
    {
        if (!deferred)
        {
            try { await component.RespondAsync(text, components: components, ephemeral: !component.IsDmInteraction()); }
            catch (Exception ex) { Warn(component, "RespondAsync", text, ex); }
            return;
        }
        try
        {
            var msg = await component.FollowupAsync(text, components: components, ephemeral: !component.IsDmInteraction());
            if (component.IsDmInteraction() && components == null && deleteAfter > 0)
                WizardMessageCleaner.ScheduleFollowupCleanupAsync(component, msg.Id, deleteAfter);
        }
        catch (Exception ex) { Warn(component, "FollowupAsync", text, ex); }
    }

    /// <summary>
    /// Ответ на кнопку: embed (опционально с вложением-страйпом кубов).
    /// В ЛС сообщение удаляется через <see cref="TransientSeconds"/> — итог
    /// броска всегда остаётся в канале бросков гильдии, в ЛС это дубль.
    /// </summary>
    public static async Task FollowupWithFileAsync(
        SocketMessageComponent component, bool deferred,
        Embed embed, FileAttachment? file = null, int deleteAfter = TransientSeconds)
    {
        if (!deferred)
        {
            try
            {
                if (file is FileAttachment f1)
                    await component.RespondWithFileAsync(f1, embed: embed, ephemeral: !component.IsDmInteraction());
                else
                    await component.RespondAsync(embed: embed, ephemeral: !component.IsDmInteraction());
            }
            catch (Exception ex) { Warn(component, "Respond(WithFile)Async", null, ex); }
            return;
        }
        try
        {
            IUserMessage msg = file is FileAttachment f
                ? await component.FollowupWithFileAsync(f, embed: embed, ephemeral: !component.IsDmInteraction())
                : await component.FollowupAsync(embed: embed, ephemeral: !component.IsDmInteraction());
            if (component.IsDmInteraction() && deleteAfter > 0)
                WizardMessageCleaner.ScheduleFollowupCleanupAsync(component, msg.Id, deleteAfter);
        }
        catch (Exception ex) { Warn(component, "Followup(WithFile)Async", null, ex); }
    }

    private static void Warn(SocketInteraction component, string op, string? text, Exception ex)
    {
        try
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[vtm-dm-reply/{op}] user={component.User.Id} " +
                $"text='{(text != null && text.Length > 60 ? text[..60] + "…" : text ?? "")}' " +
                $"{ex.GetType().Name}: {ex.Message}");
        }
        catch { }
    }
}
