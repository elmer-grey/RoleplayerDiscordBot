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
    /// Контекст взаимодействия — личные сообщения (DM)?
    /// </summary>
    /// <remarks>
    /// <para>В ЛС ephemeral-сообщения НЕ используются: они исчезают при
    /// закрытии чата, а игрок теряет подтверждения визарда. Все ack'и
    /// кнопок/меню/модалок в DM отправляются обычными сообщениями с той же
    /// автоочисткой через <see cref="WizardMessageCleaner"/>.</para>
    /// <para>Признак DM — отсутствие <c>GuildId</c>; проверка
    /// <c>Channel is IDMChannel</c> — подстраховка.</para>
    /// </remarks>
    public static bool IsDmInteraction(this SocketMessageComponent component) =>
        component.GuildId is null || component.Channel is IDMChannel;

    public static bool IsDmInteraction(this SocketModal modal) =>
        modal.GuildId is null;

    /// <summary>
    /// Ответить на модалку с автосборкой сообщения.
    /// <para>В ЛС ответ отправляется обычным сообщением (ephemeral в DM
    /// исчезает при закрытии чата), которое планируется к удалению через
    /// <paramref name="delaySeconds"/> секунд; в гильдии — ephemeral, Discord
    /// убирает его сам, и отдельная очистка не нужна.</para>
    /// </summary>
    /// <remarks>У <see cref="SocketModal.RespondAsync"/> нет параметра
    /// задержки: захватываем отправленное сообщение через
    /// <c>GetOriginalResponseAsync</c> и планируем удаление.</remarks>
    public static async Task RespondTransientAsync(
        this SocketModal modal,
        string text,
        int delaySeconds = DefaultEphemeralDelaySeconds)
    {
        bool dm = modal.IsDmInteraction();
        await modal.RespondAsync(text, ephemeral: !dm);
        if (!dm) return;
        try
        {
            var sent = await modal.GetOriginalResponseAsync().ConfigureAwait(false);
            if (sent != null) WizardMessageCleaner.ScheduleAsync(sent, delaySeconds);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[WizardCleaner] RespondTransientAsync(modal): не удалось захватить ответ: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static bool IsDmInteraction(this SocketSlashCommand command) =>
        command.GuildId is null || command.Channel is IDMChannel;

    /// <summary>
    /// Ответить на компонент-взаимодействие и поставить ответ в очередь на
    /// удаление через <paramref name="delaySeconds"/> секунд. В гильдии ответ
    /// ephemeral (как раньше), в ЛС — обычное сообщение (ephemeral в DM
    /// исчезает при закрытии чата).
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
        bool dm = component.IsDmInteraction();
        await component.RespondAsync(text, ephemeral: !dm);
        if (dm)
        {
            // RespondAsync в DM не ephemeral — ScheduleEphemeralAsync пропустит
            // удаление (guard по флагу Ephemeral). Ловим сообщение сразу после
            // ответа (до Defer/Modify, иначе original уплывёт) и чистим по ссылке.
            await ScheduleOriginalCleanupAsync(component, delaySeconds);
            return;
        }
        // RespondAsync возвращает void — единственный путь cleanup'а здесь
        // это GetOriginalResponseAsync. Но он вызывается БЕЗ предшествующего
        // Defer/Followup/Modify, поэтому original response действительно
        // указывает на ephemeral-ответ и удаляется корректно. ScheduleEphemeralAsync
        // имеет защиту от non-ephemeral на случай если что-то пойдёт не так.
        WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
    }

    private static async Task ScheduleOriginalCleanupAsync(
        SocketMessageComponent component, int delaySeconds)
    {
        try
        {
            var sent = await component.GetOriginalResponseAsync().ConfigureAwait(false);
            if (sent != null) WizardMessageCleaner.ScheduleAsync(sent, delaySeconds);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[WizardCleaner] ScheduleOriginalCleanupAsync: не удалось захватить исходный ответ: {ex.GetType().Name}: {ex.Message}");
        }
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
        var sent = await component.FollowupAsync(text, ephemeral: !component.IsDmInteraction());
        // Защита: на случай если Followup вернул null (теоретически) — fallback
        // на старый путь через GetOriginalResponseAsync, чтобы не терять cleanup.
        if (sent != null)
        {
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
        var sent = await component.FollowupAsync(text, components: components, ephemeral: !component.IsDmInteraction());
        if (sent != null)
        {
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
        var sent = await component.FollowupAsync(embed: embed, components: components, ephemeral: !component.IsDmInteraction());
        if (sent != null)
        {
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
        bool dm = component.IsDmInteraction();
        await component.RespondAsync(text, embeds: null, isTTS: false, ephemeral: !dm, allowedMentions: null, components: components);
        if (dm)
        {
            await ScheduleOriginalCleanupAsync(component, delaySeconds);
            return;
        }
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
        bool dm = component.IsDmInteraction();
        await component.RespondAsync(embed: embed, components: components, ephemeral: !dm);
        if (dm)
        {
            await ScheduleOriginalCleanupAsync(component, delaySeconds);
            return;
        }
        WizardMessageCleaner.ScheduleEphemeralAsync(component, delaySeconds);
    }
}
