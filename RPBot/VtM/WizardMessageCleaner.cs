using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Планировщик автоудаления ephemeral-сообщений визарда VtM.
///
/// <para>На Шагах 2-5 бот часто отвечает «✅ Сохранено», «⬅ Возврат на …»,
/// «❌ Шаг ещё не завершён» и т.п. через <see cref="SocketMessageComponent.RespondAsync(string, bool, Embed, RequestOptions, AllowedMentions, MessageComponent)"/>
/// с <c>ephemeral: true</c>. Эти сообщения накапливаются в DM у игрока и
/// захламляют переписку — особенно когда игрок часто мотает шаги туда-сюда.</para>
///
/// <para>Этот планировщик ставит такие сообщения в очередь на удаление
/// через <see cref="DefaultDelay"/> секунд. Если игрок ещё читает — он
/// успеет увидеть. Если нет — сообщение само исчезнет.</para>
///
/// <para>Использование: после <c>await component.RespondAsync(..., ephemeral: true)</c>
/// вызвать <c>WizardMessageCleaner.ScheduleEphemeralAsync(component, 5);</c>.
/// Сообщения с <c>ephemeral: true</c> удаляются через их же token (responded)
/// или через DM-канал по id — оба пути работают в Discord.Net.</para>
///
/// <para>Потокобезопасно. Очередь ограничена <see cref="MaxQueue"/> (защита
/// от утечек при шторме ошибок).</para>
/// </summary>
public static class WizardMessageCleaner
{
    /// <summary>Задержка удаления по умолчанию (секунды).</summary>
    public const int DefaultDelay = 5;

    /// <summary>Максимальный размер очереди. При переполнении — старейшие дропаются.</summary>
    public const int MaxQueue = 256;

    private static readonly ConcurrentQueue<Func<Task>> _queue = new();
    private static readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private static CancellationTokenSource? _cts;

    /// <summary>
    /// Запустить фонового воркера. Идемпотентно — повторный вызов не создаёт второй поток.
    /// </summary>
    public static void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    /// <summary>
    /// Остановить воркера (используется в тестах и при шатдауне).
    /// </summary>
    public static void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        _cts = null;
    }

    /// <summary>
    /// Поставить ephemeral-ответ компонента в очередь на удаление.
    /// <para>Работает в трёх случаях:</para>
    /// <list type="number">
    /// <item>Компонент уже <c>HasResponded</c> — тогда через
    /// <see cref="IComponentInteraction.GetOriginalResponseAsync"/> получаем
    /// IUserMessage и планируем его удаление через N секунд.</item>
    /// <item>Компонент ещё не <c>HasResponded</c> — тогда планирование
    /// бессмысленно (сообщения ещё нет), пропускаем.</item>
    /// </list>
    /// </summary>
    /// <param name="component">Компонент, который ответил ephemeral-сообщением.</param>
    /// <param name="delaySeconds">Задержка перед удалением. 0 или меньше — пропуск.</param>
    public static void ScheduleEphemeralAsync(SocketMessageComponent component, int delaySeconds = DefaultDelay)
    {
        if (component == null) return;
        if (delaySeconds <= 0) return;
        if (!component.HasResponded) return; // сообщение ещё не отправлено — нечего удалять

        Enqueue(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds)).ConfigureAwait(false);
                // GetOriginalResponseAsync возвращает «исходный ответ» interaction.
                // После Defer + Followup + Modify(DM) он указывает на ПОСЛЕДНЕЕ
                // сообщение, отправленное через interaction token — а это в нашем
                // сценарии DM-сообщение визарда, а не ephemeral. Поэтому:
                //   1) проверяем флаг MessageFlags.Ephemeral;
                //   2) если флага нет — это DM-сообщение, его удалять нельзя
                //      (иначе Шаг визарда исчезнет у игрока через 5 секунд).
                var response = await component.GetOriginalResponseAsync().ConfigureAwait(false);
                var isEphemeral = (response.Flags & MessageFlags.Ephemeral) == MessageFlags.Ephemeral;
                if (!isEphemeral)
                {
                    BotLogger.Warn(
                        LogCategory.System,
                        $"[WizardCleaner] ПРОПУСК удаления non-ephemeral original response " +
                        $"(id={response.Id}, channel={response.Channel.Id}, " +
                        $"content={(response.Content?.Length > 0 ? response.Content.Substring(0, Math.Min(40, response.Content.Length)) : "")}). " +
                        $"Лимит Discord.Net: после Followup/Modify оригинальный ответ указывает на последнее сообщение в канале. " +
                        $"Нужно использовать ScheduleAsync(IUserMessage) напрямую.");
                    return;
                }
                await response.DeleteAsync().ConfigureAwait(false);
            }
            catch
            {
                // Если сообщение уже удалено или бот потерял права — игнорируем.
            }
        });
    }

    /// <summary>
    /// Поставить в очередь на удаление произвольное сообщение (не из интеракции).
    /// Используется, например, чтобы удалить системные подсказки, которые
    /// бот сам отправил в DM-канал.
    /// </summary>
    /// <param name="message">Сообщение для удаления.</param>
    /// <param name="delaySeconds">Задержка.</param>
    public static void ScheduleAsync(IUserMessage message, int delaySeconds = DefaultDelay)
    {
        if (message == null) return;
        if (delaySeconds <= 0) return;
        BotLogger.Info(
            LogCategory.System,
            $"[WizardCleaner] ScheduleAsync: scheduled msg id={message.Id} channel={message.Channel.Id} delay={delaySeconds}s.");
        Enqueue(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds)).ConfigureAwait(false);
                BotLogger.Info(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleAsync: deleting msg id={message.Id} channel={message.Channel.Id}.");
                await message.DeleteAsync().ConfigureAwait(false);
                BotLogger.Info(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleAsync: deleted msg id={message.Id}.");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleAsync: failed to delete msg id={message.Id} channel={message.Channel.Id}: {ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Поставить ephemeral-followup сообщение в очередь на удаление через interaction token.
    /// Используется для <c>FollowupAsync(text, ephemeral:true)</c>: обычное
    /// <c>message.DeleteAsync()</c> для ephemeral не работает (Discord возвращает
    /// 10008 Unknown Message), нужно <c>DELETE /webhooks/&lt;app&gt;/&lt;token&gt;/messages/&lt;id&gt;</c>.
    /// </summary>
    public static void ScheduleFollowupCleanupAsync(SocketMessageComponent component, ulong followupMessageId, int delaySeconds = DefaultDelay)
    {
        if (component == null || followupMessageId == 0) return;
        if (delaySeconds <= 0) return;
        // Фиксируем параметры заранее, чтобы воркер не зависел от лайфтайма interaction.
        var appId = component.ApplicationId;
        var token = component.Token;
        if (appId == 0 || string.IsNullOrEmpty(token))
        {
            BotLogger.Warn(
                LogCategory.System,
                $"[WizardCleaner] ScheduleFollowupCleanupAsync: missing appId/token for followup id={followupMessageId} — skip.");
            return;
        }
        BotLogger.Info(
            LogCategory.System,
            $"[WizardCleaner] ScheduleFollowupCleanupAsync: scheduled followup id={followupMessageId} delay={delaySeconds}s.");
        Enqueue(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds)).ConfigureAwait(false);
                BotLogger.Info(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleFollowupCleanupAsync: deleting followup id={followupMessageId} via interaction token.");
                await InteractionFollowupDeleter.DeleteAsync(appId, token, followupMessageId).ConfigureAwait(false);
                BotLogger.Info(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleFollowupCleanupAsync: deleted followup id={followupMessageId}.");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(
                    LogCategory.System,
                    $"[WizardCleaner] ScheduleFollowupCleanupAsync: failed to delete followup id={followupMessageId}: {ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    private static void Enqueue(Func<Task> task)
    {
        // Ограничиваем очередь — старейшие дропаем при переполнении.
        while (_queue.Count >= MaxQueue)
        {
            if (!_queue.TryDequeue(out _)) break;
            BotLogger.Warn(LogCategory.VtM,
                "[WizardMessageCleaner] Очередь переполнена — самое старое сообщение дропнуто.");
        }
        _queue.Enqueue(task);
        try { _signal.Release(); } catch (SemaphoreFullException) { /* already signaled */ }
    }

    private static async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            if (!_queue.TryDequeue(out var task)) continue;
            _ = Task.Run(async () =>
            {
                try { await task().ConfigureAwait(false); }
                catch { /* не должен бросать наружу */ }
            });
        }
    }
}
