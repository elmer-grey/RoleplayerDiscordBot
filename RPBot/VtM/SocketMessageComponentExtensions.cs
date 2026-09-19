using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Extension-методы для <see cref="SocketMessageComponent"/>, которые
/// автоматически планируют автоудаление ephemeral-сообщений через
/// <see cref="WizardMessageCleaner"/>. Заменяют прямые вызовы
/// <c>component.RespondAsync(..., ephemeral: true)</c> в визарде, чтобы DM
/// не захламлялся подтверждениями «Обновлено», «Сохранено» и т.п.
/// </summary>
public static class SocketMessageComponentExtensions
{
    /// <summary>
    /// Стандартная задержка (3 секунды) для автоудаления ack-сообщений.
    /// За это время игрок успевает прочитать подтверждение, но DM не пухнет.
    /// </summary>
    public const int DefaultEphemeralDelaySeconds = 3;

    /// <summary>
    /// Ответить на компонент-взаимодействие ephemeral-сообщением и поставить его
    /// в очередь на удаление через <paramref name="delaySeconds"/> секунд.
    /// </summary>
    /// <remarks>
    /// <para>Полностью заменяет прямой <c>component.RespondAsync(text, ephemeral: true)</c>:
    /// диспатчит RespondAsync, затем через <see cref="WizardMessageCleaner"/> планирует
    /// удаление. Если RespondAsync упал, планирование не выполняется.</para>
    /// <para>Планирование лучше-чем-идеально: при сбое удаления (сообщение уже удалено,
    /// нет прав) глотаем исключение внутри воркера.</para>
    /// </remarks>
    public static async Task RespondEphemeralAsync(
        this SocketMessageComponent component,
        string text,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        await component.RespondAsync(text, ephemeral: true);
        // RespondAsync возвращает void — единственный путь cleanup'а здесь
        // это GetOriginalResponseAsync. Но он вызывается БЕЗ предшествующего
        // Defer/Followup/Modify, поэтому original response действительно
        // указывает на ephemeral-ответ и удаляется корректно. ScheduleEphemeralAsync
        // имеет защиту от non-ephemeral на случай если что-то пойдёт не так.
        WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
    }

    /// <summary>
    /// Followup-аналог: отправить ephemeral-сообщение после Defer и поставить его
    /// в очередь на удаление.
    /// </summary>
    /// <remarks>
    /// <para>Раньше планирование шло через <see cref="WizardMessageCleaner.ScheduleEphemeralAsync"/>
    /// (костыль с <c>GetOriginalResponseAsync</c>). Он возвращал не то сообщение —
    /// после <c>Defer + Followup + Modify(DM)</c> original response указывал на
    /// DM-сообщение визарда, и cleaner иногда удалял его вместо ephemeral.
    /// Теперь сохраняем ID и канал самого <c>FollowupAsync</c>-результата
    /// и удаляем напрямую через <see cref="WizardMessageCleaner.ScheduleAsync(IUserMessage, int)"/>.</para>
    /// </remarks>
    public static async Task FollowupEphemeralAsync(
        this SocketMessageComponent component,
        string text,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        // Если DeferAsync ранее упал (interaction уже невалиден — типично
        // при сетевых сбоях), FollowupAsync бросит InvalidOperationException.
        // В этом случае молча пропускаем — вся полезная работа уже сделана
        // через ModifyAsync DM-сообщения (HandleWizardButtonAsync шлёт
        // финальный экран шага напрямую в DM-канал), а ephemeral-ack
        // просто не отправится. Без этого игрок видел бы «Ошибка
        // взаимодействия» и не понимал, что переход состоялся.
        if (!component.HasResponded)
        {
            BotLogger.Warn(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync: skip — interaction не подтверждён (HasResponded=false). text='{(text.Length > 60 ? text.Substring(0, 60) + "…" : text)}'.");
            return;
        }
        var sent = await component.FollowupAsync(text, ephemeral: true);
        // Защита: на случай если Followup вернул null (теоретически) — fallback
        // на старый путь через GetOriginalResponseAsync, чтобы не терять cleanup.
        if (sent != null)
        {
            BotLogger.Info(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync: sent id={sent.Id} channel={sent.Channel.Id} ephemeral_flag={(sent.Flags & MessageFlags.Ephemeral) == MessageFlags.Ephemeral} delay={delaySeconds}s.");
            WizardMessageCleaner.ScheduleFollowupCleanupAsync(component, sent.Id, delaySeconds);
        }
        else
        {
            BotLogger.Warn(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync: FollowupAsync вернул null, fallback на ScheduleEphemeralAsync.");
            WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
        }
    }

    /// <summary>
    /// FollowupAsync с MessageComponent (кнопки) — с автоудалением через <paramref name="delaySeconds"/>.
    /// Используется для диалогов подтверждения в визарде («Сбросить всё», «Отмена визарда»),
    /// где после Defer нужен Followup (а не Respond — Respond после Defer бросает
    /// InvalidOperationException «Cannot respond, update, or defer twice»).
    /// </summary>
    public static async Task FollowupEphemeralAsync(
        this SocketMessageComponent component,
        string text,
        MessageComponent components,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        var sent = await component.FollowupAsync(text, components: components, ephemeral: true);
        if (sent != null)
        {
            BotLogger.Info(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync: sent id={sent.Id} channel={sent.Channel.Id} with_components=True delay={delaySeconds}s.");
            WizardMessageCleaner.ScheduleFollowupCleanupAsync(component, sent.Id, delaySeconds);
        }
        else
        {
            BotLogger.Warn(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync(text, components): FollowupAsync вернул null, fallback на ScheduleEphemeralAsync.");
            WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
        }
    }

    /// <summary>
    /// FollowupAsync с Embed + MessageComponent (кнопки) — с автоудалением через <paramref name="delaySeconds"/>.
    /// Используется для диалога отмены визарда (Cancel), где игрок видит embed
    /// с уже введёнными полями + кнопки «Продолжить» / «Подтвердить отмену».
    /// </summary>
    public static async Task FollowupEphemeralAsync(
        this SocketMessageComponent component,
        Embed embed,
        MessageComponent components,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        var sent = await component.FollowupAsync(embed: embed, components: components, ephemeral: true);
        if (sent != null)
        {
            BotLogger.Info(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync: sent id={sent.Id} channel={sent.Channel.Id} embed_with_components=True delay={delaySeconds}s.");
            WizardMessageCleaner.ScheduleFollowupCleanupAsync(component, sent.Id, delaySeconds);
        }
        else
        {
            BotLogger.Warn(
                LogCategory.System,
                $"[WizardCleaner] FollowupEphemeralAsync(embed, components): FollowupAsync вернул null, fallback на ScheduleEphemeralAsync.");
            WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
        }
    }

    /// <summary>
    /// RespondAsync с MessageComponent (кнопки) — с автоудалением через <paramref name="delaySeconds"/>.
    /// </summary>
    public static async Task RespondEphemeralAsync(
        this SocketMessageComponent component,
        string text,
        MessageComponent components,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        await component.RespondAsync(text, embeds: null, isTTS: false, ephemeral: true, allowedMentions: null, components: components);
        // RespondAsync возвращает void — см. перегрузку выше.
        WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
    }

    /// <summary>
    /// RespondAsync с Embed + MessageComponent (кнопки) — с автоудалением через <paramref name="delaySeconds"/>.
    /// Используется для диалога отмены визарда, где игрок видит карточку с уже введёнными полями.
    /// </summary>
    public static async Task RespondEphemeralAsync(
        this SocketMessageComponent component,
        Embed embed,
        MessageComponent components,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        await component.RespondAsync(embed: embed, components: components, ephemeral: true);
        WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
    }
}
