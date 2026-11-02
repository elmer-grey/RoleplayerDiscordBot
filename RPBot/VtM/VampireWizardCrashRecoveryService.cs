using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Сервис восстановления визарда после рестарта бота.
/// <para>Точки вызова:</para>
/// <list type="bullet">
///   <item><see cref="RunStartupAsync"/> — вызывается из <c>Program.OnReady</c>
///         сразу после <see cref="VampireWizardRegistry.LoadFromDiskAsync"/>:
///         отправляет игрокам prompt-сообщения с кнопками «Да, восстановить»/«Нет».
///         Параллельно удаляет черновики, которые лежат дольше 7 дней
///         (пользователь уже отказался давно).</item>
///   <item><see cref="HandleButtonAsync"/> — обработчик кнопок prompt'а.
///         «Да» — перерендерить DM-экран визарда, снять флаг.
///         «Нет» — отредактировать prompt на «архивное» сообщение.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>Жизненный цикл prompt-сообщения:</para>
/// <list type="bullet">
///   <item>После рестарта — отправляется в DM, рядом с последним сообщением
///         визарда (которое может быть недоступно, если удалено вручную).</item>
///   <item>«Да» → prompt редактируется на «Сессия восстановлена, продолжайте
///         с шага X». Текущий DM-экран визарда перерендеривается через
///         <see cref="VampireWizardDmHandler.RenderCurrentStepAsync"/> —
///         он сам удалит старый embed (если был) и пришлёт новый.</item>
///   <item>«Нет» → prompt редактируется на «Резервная копия сохранена,
///         введите /v_create, через неделю будет удалена».
///         Сессия остаётся в реестре до следующего старта бота, где
///         <see cref="RunStartupAsync"/> её удалит (если прошло ≥ 7 дней).</item>
/// </list>
/// <para>Через 7 дней после «Нет» — сессия удаляется из реестра и с диска.
/// При следующем рестарте бота <see cref="VampireWizardRegistry.LoadFromDiskAsync"/>
/// её уже не поднимет.</para>
/// </remarks>
public static class VampireWizardCrashRecoveryService
{
    /// <summary>Сколько дней хранить отклонённый черновик.</summary>
    public static readonly TimeSpan DeclinedTtl = TimeSpan.FromDays(7);

    /// <summary>
    /// Запустить восстановление после рестарта: разослать prompt'ы и
    /// удалить протухшие отклонённые черновики. Таймаут 30с на всё — это
    /// фоновая задача, главный поток OnReady ждать не должен.
    /// </summary>
    public static async Task RunStartupAsync()
    {
        try
        {
            await Task.WhenAll(
                NotifyRecoveredSessionsAsync(),
                DropExpiredDeclinedSessionsAsync()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[CrashRecovery] Ошибка при стартовой обработке: {ex.Message}");
            }
            catch
            {
                // Логгер может быть ещё не инициализирован — молча игнорируем.
            }
        }
    }

    private static async Task NotifyRecoveredSessionsAsync()
    {
        var sessions = VampireWizardRegistry.Instance.Snapshot();
        var discord = TryGetDiscordClient();
        if (discord == null) return;
        var now = DateTime.UtcNow;

        foreach (var session in sessions)
        {
            // Только сессии с проставленным RecoveredAtUtc (т.е. поднятые с диска
            // и ещё не тронутые игроком после рестарта).
            if (!session.RecoveredAtUtc.HasValue) continue;
            // Протухшие черновики НЕ уведомляем — игрок уже давно отказался
            // (или дедлайн уже истёк). DropExpiredDeclinedSessionsAsync ниже
            // их удалит.
            if (now - session.RecoveredAtUtc.Value >= DeclinedTtl) continue;

            try
            {
                var user = discord.GetUser(session.PlayerId);
                IUser? dmUser = user;
                if (dmUser == null)
                {
                    // Пользователь не в общем кеше (бот не разделяет гильдию
                    // с ним, или кеш ещё не прогрелся). Пытаемся скачать через REST.
                    try { dmUser = await discord.Rest.GetUserAsync(session.PlayerId).ConfigureAwait(false); }
                    catch { dmUser = null; }
                }
                if (dmUser == null)
                {
                    BotLogger.Warn(LogCategory.VtM,
                        $"[CrashRecovery] Не удалось найти пользователя {session.PlayerId} для восстановления сессии.");
                    continue;
                }

                var dm = await dmUser.CreateDMChannelAsync().ConfigureAwait(false);
                await dm.SendMessageAsync(
                    text: VampireWizardCrashRecoveryComponents.BuildPromptMessage(session),
                    components: VampireWizardCrashRecoveryComponents.BuildPrompt(session.GuildId, session.PlayerId)
                ).ConfigureAwait(false);

                BotLogger.Info(LogCategory.VtM,
                    $"[CrashRecovery] Отправлен prompt восстановления игроку {session.PlayerId} (шаг {session.Step}).");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[CrashRecovery] Не удалось отправить prompt игроку {session.PlayerId}: {ex.Message}");
            }
        }
    }

    private static async Task DropExpiredDeclinedSessionsAsync()
    {
        var now = DateTime.UtcNow;
        var sessions = VampireWizardRegistry.Instance.Snapshot();
        foreach (var session in sessions)
        {
            // Если игрок явно отказался — отсчёт идёт от DeclinedAtUtc.
            // Иначе — от RecoveredAtUtc (приблизительно, на случай если бот
            // перезапустился между prompt'ом и реакцией игрока).
            DateTime? anchorUtc = session.DeclinedAtUtc ?? session.RecoveredAtUtc;
            if (!anchorUtc.HasValue) continue;
            if (now - anchorUtc.Value < DeclinedTtl) continue;

            // Протухший черновик: удаляем из реестра и с диска.
            try
            {
                VampireWizardRegistry.Instance.Remove(session.GuildId, session.PlayerId);
                await VampireWizardRegistry.Instance.FlushAsync().ConfigureAwait(false);
                BotLogger.Info(LogCategory.VtM,
                    $"[CrashRecovery] Удалён протухший черновик визарда для игрока {session.PlayerId} (гильдия {session.GuildId}).");
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[CrashRecovery] Не удалось удалить протухший черновик {session.PlayerId}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Обработчик кнопки prompt'а.
    /// </summary>
    /// <returns>true — кнопка наша, обработана; false — customId не наш.</returns>
    public static async Task<bool> HandleButtonAsync(SocketMessageComponent component)
    {
        if (component?.Data?.CustomId is not { } cid) return false;
        if (!VampireWizardCrashRecoveryComponents.TryParse(
                cid, out var action, out var guildId, out var playerId))
        {
            return false;
        }

        // Авторизация: только владелец сессии может нажать кнопку.
        if (component.User.Id != playerId)
        {
            await component.RespondAsync("Эта кнопка не для тебя.", ephemeral: !component.IsDmInteraction()).ConfigureAwait(false);
            return true;
        }

        // Сегодняшняя сессия может уже измениться (например, игрок успел
        // нажать /v_create). Тогда кнопка неактуальна — отвечаем и
        // редактируем prompt.
        var current = VampireWizardRegistry.Instance.Get(guildId, playerId);
        if (current == null || !current.RecoveredAtUtc.HasValue)
        {
            try
            {
                await component.Message.ModifyAsync(m =>
                {
                    m.Content =
                        "ℹ️ Эта резервная копия больше не актуальна — сессия уже обработана или удалена.";
                    m.Components = null;
                }).ConfigureAwait(false);
            }
            catch { /* сообщение уже удалено — не критично */ }
            return true;
        }

        // Снимаем флаг ДО любых await — иначе параллельный
        // NotifyRecoveredSessionsAsync мог бы повторно отправить prompt
        // для той же сессии.
        VampireWizardRegistry.Instance.ClearRecoveredFlag(guildId, playerId);

        if (action == VampireWizardCrashRecoveryComponents.ActionNo)
        {
            try
            {
                current.DeclinedAtUtc = DateTime.UtcNow;
                await component.Message.ModifyAsync(m =>
                {
                    m.Content = VampireWizardCrashRecoveryComponents.BuildDeclinedMessage();
                    m.Components = null;
                }).ConfigureAwait(false);
            }
            catch { /* сообщение удалено — не критично */ }
            return true;
        }

        // ActionYes — перерендерить DM-экран визарда.
        try
        {
            var dm = await component.User.CreateDMChannelAsync().ConfigureAwait(false);
            await VampireWizardDmHandler.RenderCurrentStepAsync(dm, current).ConfigureAwait(false);

            var stepName = StepName(current);
            await component.Message.ModifyAsync(m =>
            {
                m.Content = VampireWizardCrashRecoveryComponents.BuildRestoredMessage(stepName);
                m.Components = null;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[CrashRecovery] Не удалось восстановить сессию игрока {playerId}: {ex.Message}");
            try
            {
                await component.Message.ModifyAsync(m =>
                {
                    m.Content =
                        "❌ Не удалось восстановить сессию. Попробуйте ввести `/v_create` на сервере.";
                    m.Components = null;
                }).ConfigureAwait(false);
            }
            catch (Exception mex)
            {
                try { BotLogger.Warn(LogCategory.VtM, $"[CrashRecovery] Fail-ветка: ModifyAsync также failed: player={playerId} {mex.GetType().Name}: {mex.Message}"); } catch { }
            }
        }
        return true;
    }

    /// <summary>
    /// Получить текущий Discord-клиент из <see cref="Program.Instance"/>.
    /// Возвращает null, если клиент ещё не создан (вызов до Ready).
    /// </summary>
    private static DiscordSocketClient? TryGetDiscordClient()
    {
        try
        {
            var instance = Program.Instance;
            if (instance == null) return null;
            var field = typeof(Program).GetField("_client",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return field?.GetValue(instance) as DiscordSocketClient;
        }
        catch
        {
            return null;
        }
    }

    private static string StepName(VampireWizardSession session)
        => VampireWizardCrashRecoveryComponents.GetStepDisplayName(session.Step, session.AdvantagesSubStep);
}
