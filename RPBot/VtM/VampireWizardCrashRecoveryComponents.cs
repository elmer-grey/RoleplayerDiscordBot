using Discord;

namespace RPBot.VtM;

/// <summary>
/// Кнопки для prompt-сообщения «Найдена резервная копия листа».
/// Отправляется игроку в DM после рестарта бота, если в реестре осталась
/// активная сессия визарда с непустым <see cref="VampireWizardSession.RecoveredAtUtc"/>.
/// </summary>
/// <remarks>
/// <para>Формат customId: <c>vtz_rec:{action}:{guildId}:{playerId}</c>.
/// Префикс <c>vtz_rec:</c> — чтобы отделить от основной ветки
/// <c>vtm_wiz:</c> и не светить Guid персонажа (которого ещё нет — сессия
/// в процессе создания).</para>
/// </remarks>
public static class VampireWizardCrashRecoveryComponents
{
    public const string Prefix = "vtz_rec";

    /// <summary>Действие кнопки: восстановить сессию визарда.</summary>
    public const string ActionYes = "yes";
    /// <summary>Действие кнопки: отказаться, оставить черновик на диске.</summary>
    public const string ActionNo = "no";

    /// <summary>
    /// Собрать customId для кнопки.
    /// </summary>
    public static string BuildCustomId(string action, ulong guildId, ulong playerId)
        => $"{Prefix}:{action}:{guildId}:{playerId}";

    /// <summary>
    /// Распарсить customId. Возвращает false, если формат не наш.
    /// </summary>
    public static bool TryParse(string customId, out string action, out ulong guildId, out ulong playerId)
    {
        action = "";
        guildId = 0;
        playerId = 0;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":")) return false;
        var parts = customId.Split(':', 4);
        if (parts.Length != 4) return false;
        if (parts[1] != ActionYes && parts[1] != ActionNo) return false;
        if (!ulong.TryParse(parts[2], out guildId)) return false;
        if (!ulong.TryParse(parts[3], out playerId)) return false;
        action = parts[1];
        return true;
    }

    /// <summary>
    /// Текст уведомления. Показываем имя текущего шага визарда, чтобы игрок
    /// понимал, на каком моменте его «подобрали».
    /// </summary>
    public static string BuildPromptMessage(VampireWizardSession session)
    {
        var stepName = StepDisplayName(session.Step, session.AdvantagesSubStep);
        return
            "⚠️ **Найдена резервная копия листа персонажа**\n" +
            "Бот перезапускался во время создания. " +
            $"Последний сохранённый шаг: **{stepName}**.\n\n" +
            "Желаете продолжить с этого места?";
    }

    /// <summary>
    /// Текст после нажатия «Нет». Остаётся как архивная «заглушка» в DM,
    /// пока бот не удалит черновик через 7 дней (затем удалит и это сообщение).
    /// </summary>
    public static string BuildDeclinedMessage()
    {
        return
            "📦 **Резервная копия листа сохранена.**\n" +
            "Чтобы восстановить — введите `/vampire_create` в канале на сервере.\n" +
            "Через неделю черновик будет удалён автоматически.";
    }

    /// <summary>
    /// Текст после нажатия «Да». Это информационное сообщение —
    /// основной экран визарда будет отрендерен отдельно через
    /// <see cref="VampireWizardDmHandler.RenderCurrentStepAsync"/>.
    /// </summary>
    public static string BuildRestoredMessage(string stepName)
    {
        return
            "✅ **Сессия восстановлена.**\n" +
            $"Продолжайте с шага **{stepName}**.";
    }

    /// <summary>
    /// Построить компонент с кнопками «Да, восстановить» и «Нет».
    /// </summary>
    public static MessageComponent BuildPrompt(ulong guildId, ulong playerId)
    {
        var cb = new ComponentBuilder()
            .WithButton(
                new ButtonBuilder()
                    .WithLabel("Да, восстановить")
                    .WithCustomId(BuildCustomId(ActionYes, guildId, playerId))
                    .WithStyle(ButtonStyle.Success),
                row: 0)
            .WithButton(
                new ButtonBuilder()
                    .WithLabel("Нет")
                    .WithCustomId(BuildCustomId(ActionNo, guildId, playerId))
                    .WithStyle(ButtonStyle.Secondary),
                row: 0);
        return cb.Build();
    }

    /// <summary>
    /// Краткое имя текущего шага визарда для отображения в UI.
    /// </summary>
    public static string GetStepDisplayName(VampireWizardStep step, VampireWizardAdvantagesSubStep sub)
    {
        return StepDisplayName(step, sub);
    }

    private static string StepDisplayName(VampireWizardStep step, VampireWizardAdvantagesSubStep sub)
    {
        return step switch
        {
            VampireWizardStep.Concept => "Шаг 1 — Концепция",
            VampireWizardStep.Attributes => "Шаг 2 — Характеристики",
            VampireWizardStep.Abilities => "Шаг 3 — Способности",
            VampireWizardStep.Advantages => sub switch
            {
                VampireWizardAdvantagesSubStep.Disciplines => "Шаг 4.1 — Дисциплины",
                VampireWizardAdvantagesSubStep.Backgrounds => "Шаг 4.2 — Факты биографии",
                VampireWizardAdvantagesSubStep.Virtues => "Шаг 4.3 — Добродетели",
                _ => "Шаг 4 — Преимущества",
            },
            VampireWizardStep.MeritsFlaws => "Шаг 5.1 — Достоинства и Недостатки",
            VampireWizardStep.FinishingTouches => "Шаг 5.2 — Последние штрихи",
            VampireWizardStep.Completed => "Завершён",
            _ => "Неизвестно",
        };
    }
}
