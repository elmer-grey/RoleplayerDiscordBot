using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработчики slash-команд модуля VtM (Vampire: the Masquerade V20).
/// </summary>
/// <remarks>
/// <para>Сейчас обрабатываются команды привязки плееров:</para>
/// <list type="bullet">
/// <item><c>/v_bind &lt;name&gt; [user]</c> — назначить плеера персонажу (ST only).</item>
/// <item><c>/v_unbind &lt;name&gt;</c> — снять привязку (ST only).</item>
/// </list>
/// <para>ST-only права задаются на уровне регистрации команды
/// (<see cref="SlashCommandProperties.DefaultMemberPermissions"/>).</para>
/// <para>Сама проверка прав дублируется здесь — Discord-права могут не сработать
/// на этапе пре-регистрации у конкретных конфигураций гильдий.</para>
/// </remarks>
public sealed class VampireCommands
{
    private const string StPermission = "MANAGE_ROLES";

    // Фасады: каждый отвечает за свой домен и инкапсулирует логику.
    // Тонкий класс-фасад пересылает вызовы и держит стабильный публичный API
    // (методы и сигнатуры) для Program.cs и unit-тестов.
    private readonly VampireCharacterCommands _characters = new();
    private readonly VampireDiablerieCommands _diablerie = new();
    private readonly VampireExperienceCommands _experience = new();
    private readonly VampireDescriptionCommands _description = new();
    private readonly VampireMoralityCommands _morality = new();
    private readonly VampireSheetButtonHandler _sheet = new();

    /// <summary>
    /// <c>/v_bind &lt;name&gt; [user]</c>. Только рассказчик.
    /// </summary>
    public Task HandleBindAsync(SocketSlashCommand command) => _characters.HandleBindAsync(command);

    /// <summary>
    /// <c>/v_unbind &lt;name&gt;</c>. Только рассказчик.
    /// </summary>
    public Task HandleUnbindAsync(SocketSlashCommand command) => _characters.HandleUnbindAsync(command);

    // ── Хелперы ─────────────────────────────────────────────────────────

    /// <summary>
    /// <c>/v_show &lt;name|user&gt; [where]</c>. Доступно всем, кто видит команду.
    /// DM (default): лист с кнопками уходит получателю в личку; в канале — ephemeral «отправлено».
    /// Public: лист публикуется embed'ом в текущем канале (без кнопок).
    /// </summary>
    public Task HandleShowAsync(SocketSlashCommand command) => _characters.HandleShowAsync(command);

    // ── Создание персонажа (визард, шаг 1) ─────────────────────────────

    // ── Создание персонажа (визард, шаг 1) ─────────────────────────────

    /// <summary>
    /// <c>/v_create</c>. Доступно всем — игрок создаёт своего персонажа
    /// (или ST — NPC).
    /// </summary>
    /// <remarks>
    /// <para>В Этапе 1 реализован только шаг 1 «Концепция» (concept, clan, nature, demeanor, bio).
    /// Дальнейшие шаги (характеристики / способности / преимущества / штрихи)
    /// появятся в следующих релизах.</para>
    /// <para>Поведение:</para>
    /// <list type="bullet">
    /// <item>ephemeral-ответ в канал: «Запрос получен, начат процесс создания, перейдите в ЛС»;</item>
    /// <item>одновременно в ЛС игрока отправляется первый экран визарда (шаг 1).</item>
    /// </list>
    /// </remarks>
    public Task HandleCreateAsync(SocketSlashCommand command) => _characters.HandleCreateAsync(command);

    /// <summary>
    /// <c>/v_diablerie &lt;атакующий&gt; &lt;жертва&gt;</c>. Мастер-инструмент (V20,
    /// стр. 310–311): применяет итоги успешного диаблери к листам автоматически
    /// (понижение поколения и −1 Человечности атакующему, Окончательная смерть
    /// жертве) и синхронизирует листы. Доступ ограничивается на уровне Discord;
    /// механика — в справке /v_help, раздел «Диаблери».
    /// </summary>
    /// <summary>
    /// <c>/v_send &lt;name&gt; [user]</c>. Только рассказчик.
    /// Принудительно отправляет лист с кнопками конкретному игроку в ЛС.
    /// </summary>
    public Task HandleSendAsync(SocketSlashCommand command) => _characters.HandleSendAsync(command);

    /// <summary>
    /// <c>/v_show &lt;name&gt;</c>. Публичный embed без кнопок в канале.
    /// </summary>
    public Task HandleShowPublicAsync(SocketSlashCommand command) => _characters.HandleShowPublicAsync(command);

        /// <summary>
        /// <c>/v_list [prefix]</c>. Список всех персонажей на сервере (или фильтр по префиксу).
        /// Альтернатива substring-поиску в <c>/v_show name</c>: мгновенно, детерминированно,
        /// без таймаутов Discord autocomplete.
        /// </summary>
        public Task HandleListAsync(SocketSlashCommand command) => _characters.HandleListAsync(command);

        public Task HandleDiablerieAsync(SocketSlashCommand command) => _diablerie.HandleDiablerieAsync(command);

    // ── Кнопки под листом (vtm_btn:*) ─────────────────────────────────

    /// <summary>
    /// Обработчик нажатий на кнопки <see cref="VampireSheetComponents"/>.
    /// </summary>
    public Task HandleSheetButtonAsync(SocketMessageComponent component) => _sheet.HandleSheetButtonAsync(component);

    // ── Кнопки визарда (vtm_wiz:*) ────────────────────────────────────

    /// <summary>
    /// Обработчик нажатий на кнопки <see cref="VampireWizardComponents"/>.
    /// </summary>
    public async Task HandleWizardButtonAsync(SocketMessageComponent component)
    {
            await Task.Yield(); // Освобождаем gateway до defer — иначе тяжёлый код до этого может занять >3 сек

            // Если сессия была восстановлена с диска после рестарта бота
            // (RecoveredAtUtc != null), а игрок уже нажал любую кнопку
            // визарда — снимаем флаг, чтобы при следующем рестарте мы
            // повторно не отправляли ему prompt «Найдена резервная копия».
            // Делается ДО проверки существования сессии: даже если игрок
            // нажал кнопку, которая не найдёт сессию — он явно «в игре»,
            // и считать его сессию «застрявшей» больше не нужно.
            if (component.GuildId.HasValue)
            {
                VampireWizardRegistry.Instance.ClearRecoveredFlag(
                    component.GuildId.Value, component.User.Id);
            }

            // Сразу подтверждаем Discord'у, что приняли нажатие — иначе при
            // долгом RerenderWizardAsync (DM-канал, ModifyAsync) кнопка
            // считается «неответившей» и Discord повторяет интеракцию.
            // После DeferAsync все ответы идут через FollowupEphemeralAsync
            // (RespondAsync после Defer бросает InvalidOperationException
            // «Cannot respond, update, or defer twice to the same interaction»).
            //
            // Защита: если interaction уже невалиден (10062 — типично после
            // реконнекта/долгого SSL-разрыва, см. логи 11:32-11:35),
            // DeferAsync бросит HttpException. В этом случае мы НЕ выходим —
            // продолжаем обработку в «тихом» режиме: ответы уходят через
            // ModifyAsync DM-сообщения, а FollowupEphemeralAsync внутри
            // WizardMessageCleaner корректно скипает отправку при !HasResponded.
            // Иначе игрок видит «Ошибка взаимодействия» и не понимает, что
            // переход всё-таки произошёл.
            bool interactionAlive = component.HasResponded;
            if (!interactionAlive)
            {
                try
                {
                    await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                    interactionAlive = true;
                }
                catch (Discord.Net.HttpException dex)
                    when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                          || dex.Message.Contains("Unknown interaction", StringComparison.OrdinalIgnoreCase))
                {
                    BotLogger.Warn(LogCategory.Discord,
                        $"[WizardButton] DeferAsync упал ({dex.HttpCode} {dex.Message}) — продолжаем без ack, ModifyAsync пойдёт через DM-канал.");
                    interactionAlive = false;
                }
                catch (System.TimeoutException)
                {
                    BotLogger.Warn(LogCategory.Discord,
                        "[WizardButton] DeferAsync тайм-аут (>3s) — продолжаем без ack.");
                    interactionAlive = false;
                }
            }

            // Защита: если в кнопке есть arg-часть (Шаг 2: имя атрибута), пробуем TryParseWithArg.
            if (VampireWizardComponents.TryParseWithArg(
                    component.Data.CustomId, out var argAction, out var argCharId, out var arg))
            {
                await HandleWizardButtonWithArgAsync(component, argAction, arg, argCharId);
                return;
            }

            if (!VampireWizardComponents.TryParse(component.Data.CustomId, out var action, out var btnCharId))
            {
                await component.FollowupEphemeralAsync("⚠️ Не удалось разобрать кнопку визарда.", delaySeconds: 3);
                return;
            }

            // Лог каждого действия визарда (требование владельца 2026-10-28).
            // Исключение — ±-кнопки Шага 3 (задание очков Способностей): они
            // генерируют спам при настройке распределения, их не логируем
            // (как и ±-кнопки Шага 2, идущие через arg-путь ниже).
            if (action is not (VampireWizardAction.AbilityInc or VampireWizardAction.AbilityDec))
            {
                BotLogger.Info(LogCategory.VtM,
                    $"[WizardBtn] клик action={action} char={btnCharId} " +
                    $"user={component.User.Id} guild={component.GuildId?.ToString() ?? "dm"} " +
                    $"msg={component.Message?.Id.ToString() ?? "-"}");
            }

            // «✕ Закрыть» на сообщении справки: удаляет само сообщение справки.
            // Перехвачено ДО поиска сессии — закрытие работает, даже когда сессия
            // визарда уже завершена/сброшена.
            if (action == VampireWizardAction.StepHelpClose)
            {
                try
                {
                    await component.Message.DeleteAsync();
                }
                catch
                {
                    // Сообщение уже удалено (параллельный клик / автоудаление
                    // через WizardMessageCleaner) — не критично.
                }

                // Справка закрыта кнопкой «✕ Закрыть» — сбросить сохранённый id,
                // иначе тоггл «ℹ️ Справка» посчитает её открытой и следующий клик
                // будет «закрывать» уже несуществующее сообщение вместо открытия.
                var closedHelpSession = FindActiveSessionForUser(component.User.Id, btnCharId);
                if (closedHelpSession != null)
                {
                    lock (closedHelpSession.Gate)
                    {
                        closedHelpSession.StepHelpMessageId = null;
                    }
                    closedHelpSession.MarkDirty();
                }
                return;
            }

        // Визард живёт только в DM. Ищем сессию автора кнопки — в любой гильдии,
        // где у него есть активная сессия (для Этапа 1 — она одна).
        var session = FindActiveSessionForUser(component.User.Id, btnCharId);
        if (session == null)
        {
            await component.FollowupEphemeralAsync(
                "❌ Сессия создания персонажа не найдена. " +
                "Запустите `/v_create` в канале заново.",
                delaySeconds: 3);
            return;
        }

        // Защита: если бот ждёт текстовое значение поля (например, клан),
        // а игрок нажал кнопку, которая не относится к Concept-полю и не
        // отменяет визард, — не даём выполнить её. Сначала разберёмся с полем.
        if (session.PendingField != null && !IsAllowedWhilePendingField(action))
        {
            await component.FollowupEphemeralAsync(
                $"⏳ Сначала введите значение для «{HumanFieldName(session.PendingField)}» " +
                $"(или нажмите кнопку другого поля, чтобы сменить его).",
                delaySeconds: 3);
            return;
        }

        // Кнопка «ℹ️ Справка» — контекстная справка по текущему шагу визарда.
        // Разрешена на любом шаге и во время текстового ввода поля (allowlist
        // ниже), потому что справка не мутирует сессию и не трогает сообщение
        // визарда — уходит отдельным DM-сообщением с автоудалением.
        if (action == VampireWizardAction.StepHelp)
        {
            await SendStepHelpMessageAsync(component, session);
            return;
        }

        switch (action)
                {
                    case VampireWizardAction.SetConcept:
                await AskAndStoreAsync(component, session, "concept",
                    "Введите **амплуа** персонажа — чем он занимался до Становления (одно-два слова, например: «уличный мститель», «стареющий актёр»).");
                return;

            case VampireWizardAction.SetClan:
                await AskAndStoreAsync(component, session, "clan",
                    "Введите **клан** персонажа. Доступные кланы: " +
                    string.Join(", ", VampireParameterCatalog.Clans) +
                    ". Если персонаж не принадлежит ни к одному клану, напишите «каитиф».");
                return;

            case VampireWizardAction.SetNature:
                await AskAndStoreAsync(component, session, "nature",
                    "Введите **натуру** персонажа — его истинное «я», глубинная суть, " +
                    "которой он остаётся наедине с собой. Выбирается из списка архетипов V20 " +
                    "(стр. 92–101), например: «Автократ», «Бонвиван», «Борец», «Махинатор», " +
                    "«Мученик», «Подвижник», «Традиционалист». " +
                    "**Полный список архетипов (42): /v_help.** " +
                    "**Восстановление Воли происходит за Натуру** (V20 стр. 286): когда персонаж " +
                    "действует в соответствии со своей натурой, рассказчик может восстановить " +
                    "1–3 пункта Воли.");
                return;

            case VampireWizardAction.SetDemeanor:
                await AskAndStoreAsync(component, session, "demeanor",
                    "Введите **маску** персонажа — это «фасад», то, что он демонстрирует окружающим, " +
                    "как он выглядит в обществе. Маска не обязана совпадать с натурой: именно расхождение " +
                    "между Маской и Натурой — главный источник внутреннего конфликта и драмы персонажа. " +
                    "Тоже из архетипов V20 (стр. 92–101), например: «Конформист», «Одиночка», «Око бури». " +
                    "**Полный список архетипов (42): /v_help.**");
                return;

            case VampireWizardAction.SetBio:
                await AskAndStoreAsync(component, session, "bio",
                    "Введите **описание** персонажа — свободный текст до 2000 знаков (предыстория, заметки, важные детали). Можно пропустить.");
                return;

                        case VampireWizardAction.SetSire:
                            await AskAndStoreAsync(component, session, "sire",
                                "Введите имя **сира** — кто даровал вашему персонажу Становление (обратил в вампира).");
                            return;

                        case VampireWizardAction.ClearSire:
                            lock (session.Gate)
                            {
                                VampireCreateResolver.ApplyConceptField(session.Draft, "sire", "");
                            }
                            await ApplyConceptStepEditAsync(component, session);
                            await component.FollowupEphemeralAsync("✓ Сир очищен.", delaySeconds: 2);
                            return;

                                                case VampireWizardAction.SetChronicle:
                                                    await AskAndStoreAsync(component, session, "chronicle",
                                                        "Введите название **хроники** — сюжета, в котором участвует персонаж. " +
                                                        "Например: «Тени Петербурга», «Мирные переговоры». Можно пропустить, написав «нет» или «-».");
                                                    return;

                                                case VampireWizardAction.SetGeneration:
                            await AskAndStoreAsync(component, session, "generation",
                                "Введите **поколение** персонажа (число от 8 до 15). По умолчанию 13 — к нему принадлежит большинство современных Сородичей. " +
                                "Авт-факт «Поколение» займёт ранг = 13 − поколение и съест столько же очков пула фактов Шага 4.2: 8-е → 5 (весь пул), 12-е → 1, при 13-м и выше факт не создаётся. " +
                                "При 14-м поколении автоматически назначается недостаток «Четырнадцатое поколение» [2 пт], при 15-м — «Пятнадцатое поколение» [4 пт]: цена прибавляется к пулу Шага 5.2 (вне лимита 7 пт за добровольные недостатки). «Слабая кровь» — добровольный недостаток для любого поколения.");
                            return;

                        case VampireWizardAction.ResetGeneration:
                            lock (session.Gate)
                            {
                                VampireCreateResolver.ApplyConceptField(session.Draft, "generation", "13");
                            }
                            await ApplyConceptStepEditAsync(component, session);
                            return;

                        case VampireWizardAction.ClearBio:
                lock (session.Gate)
                {
                    VampireCreateResolver.ApplyConceptField(session.Draft, "bio", "");
                }
                await ApplyConceptStepEditAsync(component, session);
                await component.FollowupEphemeralAsync("✓ Описание очищено.", delaySeconds: 2);
                return;

            case VampireWizardAction.Next:
                            // Поведение «Далее» зависит от текущего шага.
                                        if (session.Step == VampireWizardStep.Abilities)
                            {
                                            if (!VampireAbilitiesResolver.IsAbilitiesComplete(session.Draft))
                                {
                                    await component.FollowupEphemeralAsync(
                                                    "❌ Шаг 3 ещё не завершён. Распределите все 27 пунктов по приоритету 13/9/5.", delaySeconds: 5);
                                    return;
                                }
                                            await CommitDraftAsync(component, session);
                                            try
                                            {
                                                var dm = await component.User.CreateDMChannelAsync();
                                                await VampireWizardDmHandler.RenderDisciplinesStepAsync(dm, session);
                                            }
                                            catch (Exception ex)
                                            {
                                                BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 3→4 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                            }
                                return;
                            }
                                        if (session.Step == VampireWizardStep.Attributes)
                                        {
                                            if (!VampireAttributesResolver.IsAttributesComplete(session.Draft))
                                            {
                                                await component.FollowupEphemeralAsync(
                                                    "❌ Шаг 2 ещё не завершён. Распределите все 15 пунктов по приоритету 7/5/3.", delaySeconds: 5);
                                                return;
                                            }
                                            await CommitDraftAsync(component, session);
                                            try
                                            {
                                                var dm = await component.User.CreateDMChannelAsync();
                                                await VampireWizardDmHandler.RenderAbilitiesStepAsync(dm, session);
                                            }
                                            catch (Exception ex)
                                            {
                                                BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 2→3 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                            }
                                            return;
                                        }

                            // По умолчанию — Шаг 1 «Концепция».
                            if (!VampireCreateResolver.IsConceptComplete(session.Draft))
                            {
                                var d = session.Draft;
                                var missing = new List<string>();
                                if (string.IsNullOrWhiteSpace(d.Concept))  missing.Add("Амплуа");
                                if (string.IsNullOrWhiteSpace(d.Clan))     missing.Add("Клан");
                                if (string.IsNullOrWhiteSpace(d.Nature))   missing.Add("Натура");
                                if (string.IsNullOrWhiteSpace(d.Demeanor)) missing.Add("Маска");
                                await component.FollowupEphemeralAsync(
                                    "❌ Концепция ещё не заполнена. Не хватает: " + string.Join(", ", missing) + ".", delaySeconds: 5);
                                return;
                            }
                            // Переход 1 → 2: рендерим Шаг 2 в DM.
                            await CommitDraftAsync(component, session);
                            try
                            {
                                var dm = await component.User.CreateDMChannelAsync();
                                await VampireWizardDmHandler.RenderAttributesStepAsync(dm, session);
                            }
                            catch (Exception ex)
                            {
                                BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 1→2 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                            }
                            return;

                        case VampireWizardAction.BackToConcept:
                            await component.FollowupEphemeralAsync("⬅ Возврат на Шаг 1 (Концепция).", delaySeconds: 3);
                            try
                            {
                                var dm = await component.User.CreateDMChannelAsync();
                                await VampireWizardDmHandler.RenderConceptStepAsync(dm, session);
                            }
                            catch (Exception ex)
                            {
                                BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 2→1 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                            }
                            return;

                                                case VampireWizardAction.BackToAttributes:
                                                    await component.FollowupEphemeralAsync("⬅ Возврат на Шаг 2 (характеристики).", delaySeconds: 3);
                                                    try
                                                    {
                                                        var dm = await component.User.CreateDMChannelAsync();
                                                        await VampireWizardDmHandler.RenderAttributesStepAsync(dm, session);
                                                    }
                                                    catch (Exception ex)
                                                    {
                                                        BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 3→2 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                    }
                                                    return;

                                                case VampireWizardAction.ResetAbilityProgress:
                                                    {
                                                        // Сбросить только способности активной группы (приоритет сохраняется).
                                                        var activeGroup = (VampireAbilityGroup)session.AbilityGroupIndex;
                                                        lock (session.Gate)
                                                        {
                                                            VampireAbilitiesResolver.ResetGroup(session.Draft, activeGroup);
                                                            // Выбранная способность может уйти в сбрасываемую
                                                            // группу — чистим выбор, чтобы ± не действовали
                                                            // на значение, которого больше нет (как на Шаге 2).
                                                            var selGroup = VampireAbilitiesCatalog.FindGroup(session.AbilitySelected ?? string.Empty);
                                                            if (selGroup.HasValue && selGroup.Value == activeGroup)
                                                            {
                                                                session.AbilitySelected = null;
                                                            }
                                                        }
                                                        await ModifyCurrentWizardStepAsync(component, session);
                                                        return;
                                                    }

                                                case VampireWizardAction.ResetAbilityAll:
                                                    // «Сбросить всё» — необратимая операция, требуем
                                                    // подтверждения (как на Шаге 2). Игрок может
                                                    // нажать «Отмена» и продолжить.
                                                    var confirmAb = new ComponentBuilder()
                                                        .WithButton("Отмена",
                                                            VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetAbilityAll, session.Draft.CharacterId),
                                                            ButtonStyle.Secondary)
                                                        .WithButton("✅ Сбросить",
                                                            VampireWizardComponents.BuildCustomId(VampireWizardAction.ConfirmResetAbilityAll, session.Draft.CharacterId),
                                                            ButtonStyle.Danger)
                                                        .Build();
                                                    await component.FollowupEphemeralAsync(
                                                        "⚠ Точно сбросить приоритет и все способности на Шаге 3? " +
                                                        "Это **необратимо** — все очки вернутся в пулы.",
                                                        components: confirmAb,
                                                        delaySeconds: 30);
                                                    return;

                                                case VampireWizardAction.ConfirmResetAbilityAll:
                                                    lock (session.Gate)
                                                    {
                                                        VampireAbilitiesResolver.ResetAll(session.Draft);
                                                        // Сбросить и UI-состояние выбора.
                                                        session.AbilityGroupIndex = 0;
                                                        session.AbilitySelected = null;
                                                    }
                                                    await ModifyCurrentWizardStepAsync(component, session);
                                                    // Удаляем диалог подтверждения, чтобы он не висел.
                                                    try { await component.Message.DeleteAsync(); }
                                                    catch (Exception delEx)
                                                    {
                                                        BotLogger.Warn(LogCategory.Discord,
                                                            $"Не удалось удалить диалог ConfirmResetAbilityAll: {delEx.Message}");
                                                    }
                                                    return;

                                                case VampireWizardAction.CancelResetAbilityAll:
                                                    // Просто перерисовываем текущий экран — данные остаются.
                                                    await ModifyCurrentWizardStepAsync(component, session);
                                                    // Удаляем диалог подтверждения, чтобы он не висел.
                                                    try { await component.Message.DeleteAsync(); }
                                                    catch (Exception delEx)
                                                    {
                                                        BotLogger.Warn(LogCategory.Discord,
                                                            $"Не удалось удалить диалог CancelResetAbilityAll: {delEx.Message}");
                                                    }
                                                    return;

                                                case VampireWizardAction.AbilityMax:
                                                    {
                                                        // П.11 фидбека 2026-10-25: «⏫ Макс.» — повторяем
                                                        // Increment до первого отказа резолвера (потолок
                                                        // шага + остаток бюджета группы); неудачный
                                                        // Increment НЕ меняет draft, поэтому накопленное
                                                        // до отказа и есть максимум.
                                                        if (string.IsNullOrEmpty(session.AbilitySelected))
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сначала выберите способность в выпадающем меню выше.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireAbilitiesCatalog.FindGroup(session.AbilitySelected).HasValue)
                                                        {
                                                            // Способность больше не в каталоге (крайний
                                                            // случай) — сбрасываем выбор и перерисовываем.
                                                            lock (session.Gate) { session.AbilitySelected = null; }
                                                            await component.FollowupEphemeralAsync("⚠️ Выбранная способность больше не доступна. Выберите другую в меню.", delaySeconds: 5);
                                                            await ModifyCurrentWizardStepAsync(component, session);
                                                            return;
                                                        }
                                                        var maxGroup = VampireAbilitiesCatalog.FindGroup(session.AbilitySelected)!.Value;
                                                        int abilityApplied = 0;
                                                        string? abilityFail = null;
                                                        lock (session.Gate)
                                                        {
                                                            session.AbilityGroupIndex = (int)maxGroup;
                                                            for (int i = 0; i < 13; i++)
                                                            {
                                                                var mdec = VampireAbilitiesResolver.Increment(session.Draft!, maxGroup, session.AbilitySelected);
                                                                if (!mdec.IsSuccess)
                                                                {
                                                                    abilityFail = mdec.Message;
                                                                    break;
                                                                }
                                                                abilityApplied++;
                                                            }
                                                        }
                                                        if (abilityApplied == 0)
                                                        {
                                                            await component.FollowupEphemeralAsync("⏫ Максимум уже достигнут: " + abilityFail, delaySeconds: 4);
                                                            return;
                                                        }
                                                        await ModifyCurrentWizardStepAsync(component, session);
                                                        return;
                                                    }

                                                case VampireWizardAction.AbilityInc:
                                                case VampireWizardAction.AbilityDec:
                                                    {
                                                        // Кнопка −/+ (без arg) — берём способность и группу из сессии.
                                                        if (string.IsNullOrEmpty(session.AbilitySelected))
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сначала выберите способность в выпадающем меню выше.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireAbilitiesCatalog.FindGroup(session.AbilitySelected).HasValue)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Выбранная способность больше не доступна. Выберите другую в меню.", delaySeconds: 5);
                                                            lock (session.Gate) { session.AbilitySelected = null; }
                                                            await ModifyCurrentWizardStepAsync(component, session);
                                                            return;
                                                        }
                                                        var group = VampireAbilitiesCatalog.FindGroup(session.AbilitySelected)!.Value;

                                                        bool hadSpec;
                                                                                                                VampireAbilitiesResolver.VampireAbilitiesDecision dec;
                                                                                                                lock (session.Gate)
                                                                                                                {
                                                                                                                    session.AbilityGroupIndex = (int)group;
                                                                                                                    hadSpec = session.Draft != null
                                                                                                                        && session.Draft.Specializations != null
                                                                                                                        && session.Draft.Specializations.ContainsKey(session.AbilitySelected);
                                                                                                                    // Перед if-null выше, но flow-анализ через lock не сшивает
                                                                                                                    // состояние — используем явное !, безопасное здесь.
                                                                                                                    var draft = session.Draft!;
                                                                                                                    dec = action == VampireWizardAction.AbilityInc
                                                                                                                        ? VampireAbilitiesResolver.Increment(draft, group, session.AbilitySelected)
                                                                                                                        : VampireAbilitiesResolver.Decrement(draft, group, session.AbilitySelected);
                                                                                                                }
                                                                                                                if (!dec.IsSuccess)
                                                                                                                {
                                                                                                                    await component.FollowupEphemeralAsync("❌ " + dec.Message, delaySeconds: 5);
                                                                                                                    return;
                                                                                                                }

                                                                                                                // Если декремент опустил способность ниже 4, и при этом
                                                                                                                // у неё была выбрана специализация — она удалена из draft
                                                                                                                // (правило V20 стр. 101). Сообщаем отдельным эфемером.
                                                                                                                bool specRemoved = false;
                                                                                                                lock (session.Gate)
                                                                                                                {
                                                                                                                    if (hadSpec
                                                                                                                        && session.Draft != null
                                                                                                                        && session.Draft.Specializations != null
                                                                                                                        && !session.Draft.Specializations.ContainsKey(session.AbilitySelected))
                                                                                                                    {
                                                                                                                        specRemoved = true;
                                                                                                                    }
                                                                                                                }
                                                                                                                await ModifyCurrentWizardStepAsync(component, session);
                                                                                                                if (specRemoved)
                                                                                                                {
                                                                                                                    await component.FollowupEphemeralAsync(
                                                                                                                        $"⚠ Специализация параметра «{session.AbilitySelected}» была удалена (значение упало ниже 4).",
                                                                                                                        delaySeconds: 5);
                                                                                                                }
                                                                                                                return;
                                                                                                            }

                                                // ── Шаг 4 «Преимущества»: кнопки (часть — обрабатывается через selectmenu) ──

                                                case VampireWizardAction.DisciplineInc:
                                                case VampireWizardAction.DisciplineDec:
                                                case VampireWizardAction.BackgroundInc:
                                                case VampireWizardAction.BackgroundDec:
                                                case VampireWizardAction.BackgroundRemove:
                                                case VampireWizardAction.BackgroundRename:
                                                case VampireWizardAction.VirtueInc:
                                                case VampireWizardAction.VirtueDec:
                                                    {
                                                        // Эти actions несут аргументы и обрабатываются отдельным selectmenu-entry-point.
                                                        await component.FollowupEphemeralAsync("⚠️ Внутренняя ошибка визарда (adv без аргумента).", delaySeconds: 5);
                                                        return;
                                                    }

                                                case VampireWizardAction.VirtueSelect:
                                                    {
                                                        // Игрок выбрал добродетель в SelectMenu Шага 4.3 —
                                                        // сохраняем и перерисовываем, чтобы появились
                                                        // кнопки −/+ для выбранной добродетели.
                                                        if (session.Step != VampireWizardStep.Advantages
                                                            || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Virtues)
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                "⚠️ Выбор добродетели доступен только на Шаге 4.3.",
                                                                delaySeconds: 3);
                                                            return;
                                                        }
                                                        // Имя добродетели берём из Values (как в DisciplineSelect),
                                                        // а НЕ из CustomId — customId у VirtueSelect без arg
                                                        // (формат «vtm_wiz:virtue_select:{guid}»), и старый
                                                        // ExtractCustomIdArg возвращал null → игрок видел
                                                        // «⚠️ Некорректное имя добродетели» и ModifyAsync
                                                        // не вызывался (баг step43-still-broken).
                                                        var selected = component.Data.Values;
                                                        if (selected == null || selected.Count == 0)
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                "⚠️ Добродетель не выбрана.",
                                                                delaySeconds: 3);
                                                            return;
                                                        }
                                                        var virtueArg = selected.First();
                                                        if (string.IsNullOrWhiteSpace(virtueArg)
                                                            || !VampireParameterCatalog.Virtues.Contains(virtueArg))
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"⚠️ Некорректное имя добродетели: {virtueArg}",
                                                                delaySeconds: 3);
                                                            return;
                                                        }
                                                        lock (session.Gate) { session.VirtueSelected = virtueArg; }
                                                        // Сохраняем draft — вынесено из под лока, чтобы не
                                                        // держать Gate во время I/O (см. похожий фикс в
                                                        // HandleAdvArgButtonAsync / AttrSelect).
                                                        await CommitDraftAsync(component, session);
                                                        // ModifyAsync in-place: ровно та же логика, что и
                                                        // у других SelectMenu (AttrSelect, DisciplineSelect,
                                                        // BackgroundSelect) — единая обёртка
                                                        // ModifyCurrentWizardStepAsync сама берёт DM-канал
                                                        // из кеша сессии (GetOrCreateDmChannelAsync), чтобы
                                                        // не открывать новый канал на каждый клик и не
                                                        // сжигать 3-сек окно Discord.
                                                        await ModifyCurrentWizardStepAsync(component, session);
                                                        return;
                                                    }

                                                case VampireWizardAction.BackgroundAdd:
                                                    {
                                                        // Защита от нажатия при исчерпанном пуле фактов —
                                                        // не открываем текстовый ввод, иначе ask-сообщение
                                                        // остаётся в DM, даже если AddBackground потом
                                                        // отказывает с «пул исчерпан» (баг
                                                        // bg-add-when-pool-empty). В нормальном UI кнопка
                                                        // уже заблокирована через BuildForBackgroundsStep,
                                                        // но эта проверка страхует от race-condition
                                                        // и от подделанного customId.
                                                        if (VampireAdvantagesResolver.RemainingBackgroundPool(session.Draft) <= 0)
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Пул фактов ({VampireAdvantagesCatalog.BackgroundPool}) уже исчерпан. " +
                                                                "Сначала удалите или понизьте ранг существующего факта.",
                                                                delaySeconds: 5);
                                                            return;
                                                        }
                                                        // Открываем текстовый ввод для имени нового факта.
                                                        // Логика как у полей Шага 1 (AskAndStoreAsync):
                                                        // обычное (не эфемерное) сообщение-подсказка в DM,
                                                        // которое самоудалится после корректного ответа.
                                                        // Не используем session.PendingField, чтобы
                                                        // IsAllowedWhilePendingField не блокировал
                                                        // остальные кнопки (см. Program.cs: ветка
                                                        // !IsNullOrEmpty(PendingBackgroundOp)
                                                        // срабатывает раньше ветки PendingField).
                                                        await TryDeletePendingWizardMessagesAsync(
                                                            (IDMChannel)await session.GetOrCreateDmChannelAsync(component.User), session);
                                                        lock (session.Gate)
                                                        {
                                                            session.PendingBackgroundOp = "add";
                                                        }
                                                        var channel = await session.GetOrCreateDmChannelAsync(component.User);
                                                        var ask = await channel.SendMessageAsync(
                                                            "✏️ Введите имя нового факта биографии " +
                                                            "(например, `Стадо`, `Богатство`, `Союзники`):\n\n" +
                                                            "_(Ответьте текстом в этом же ЛС — я подставлю значение в черновик.)_");
                                                        lock (session.Gate)
                                                        {
                                                            session.PendingAskMessageId = ask.Id;
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.DisciplineRename:
                                                    {
                                                        // Перенесено в HandleWizardButtonWithArgAsync
                                                        // (эта ветка недостижима: customId с arg парсится
                                                        // TryParseWithArg раньше).
                                                        await component.FollowupEphemeralAsync(
                                                            "⚠️ Переименование дисциплин Каитифа обрабатывается в arg-ветке.", delaySeconds: 5);
                                                        return;
                                                    }

                                                case VampireWizardAction.ResetAdvDisciplines:
                                                case VampireWizardAction.ResetAdvBackgrounds:
                                                case VampireWizardAction.ResetAdvVirtues:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сброс экрана доступен только на Шаге 4.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (action == VampireWizardAction.ResetAdvDisciplines)
                                                        {
                                                            lock (session.Gate)
                                                            {
                                                                VampireAdvantagesResolver.ResetDisciplines(session.Draft);
                                                                session.DisciplineSelected = null;
                                                            }
                                                            await component.FollowupEphemeralAsync("🧹 Дисциплины сброшены (значения = 0).", delaySeconds: 3);
                                                        }
                                                        else if (action == VampireWizardAction.ResetAdvBackgrounds)
                                                        {
                                                            lock (session.Gate)
                                                            {
                                                                VampireAdvantagesResolver.ResetBackgrounds(session.Draft);
                                                                session.BackgroundSelected = null;
                                                            }
                                                            await component.FollowupEphemeralAsync("🧹 Факты биографии удалены.", delaySeconds: 3);
                                                        }
                                                        else
                                                        {
                                                            lock (session.Gate)
                                                            {
                                                                VampireAdvantagesResolver.ResetVirtues(session.Draft);
                                                                session.VirtueSelected = null;
                                                            }
                                                            await component.FollowupEphemeralAsync("🧹 Добродетели сброшены к 1/1/1.", delaySeconds: 3);
                                                        }
                                                        // ModifyAsync in-place: локальная правка внутри шага,
                                                        // НЕ пересоздаём сообщение.
                                                        await ModifyCurrentWizardStepAsync(component, session);
                                                        return;
                                                    }

                                                case VampireWizardAction.ResetAdvProgress:
                                                case VampireWizardAction.ResetAdvAll:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сброс доступен только на Шаге 4.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // «Сбросить всё» — необратимая операция, требуем
                                                        // подтверждения. Игрок может нажать «Отмена» и
                                                        // продолжить с того, что уже распределено.
                                                        var confirmAdv = new ComponentBuilder()
                                                            .WithButton("✅ Сбросить",
                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.ConfirmResetAdvAll, session.Draft.CharacterId),
                                                                ButtonStyle.Danger)
                                                            .WithButton("Отмена",
                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetAdvAll, session.Draft.CharacterId),
                                                                ButtonStyle.Secondary)
                                                            .Build();
                                                        // Диалог шлём отдельным ephemeral-сообщением —
                                                        // оно само исчезнет после нажатия любой кнопки,
                                                        // а DM-сообщение визарда перерисуется через Rerender.
                                                        await component.FollowupEphemeralAsync(
                                                            "⚠ Точно сбросить дисциплины, факты и добродетели? " +
                                                            "Это **необратимо** — все очки Шага 4 вернутся в пулы.",
                                                            components: confirmAdv,
                                                            delaySeconds: 30);
                                                        return;
                                                    }

                                                case VampireWizardAction.ConfirmResetAdvAll:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сброс доступен только на Шаге 4.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        lock (session.Gate)
                                                        {
                                                            VampireAdvantagesResolver.ResetProgress(session.Draft);
                                                            session.DisciplineSelected = null;
                                                            session.BackgroundSelected = null;
                                                            session.VirtueSelected = null;
                                                            // Сбрасываем и текстовые ожидания — иначе после
                                                            // «Сбросить всё» кнопка «✎ Переименовать» в
                                                            // Шаге 4.1 продолжит показывать подсказку
                                                            // «Введите новое имя…» от старого запроса.
                                                            session.PendingDisciplineRename = null;
                                                            session.PendingBackgroundOp = null;
                                                            // Возвращаем игрока на 4.1 — старт подшага.
                                                            // Раньше форма оставалась на текущем подшаге,
                                                            // и при исчерпанном пуле фактов игрок не мог
                                                            // заново начать раскладку.
                                                            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Disciplines;
                                                        }
                                                        // Полная перерисовка через Render — DM-сообщение
                                                        // пересоздаётся, чтобы вернуться на 4.1.
                                                        try
                                                        {
                                                            var dm = await component.User.CreateDMChannelAsync();
                                                            await VampireWizardDmHandler.RenderAdvantagesBySubStepAsync(dm, session,
                                                                VampireWizardAdvantagesSubStep.Disciplines);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord,
                                                                $"Ошибка при возврате на 4.1 после ResetAdvAll [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        // Удаляем диалог подтверждения, чтобы он не висел.
                                                        try { await component.Message.DeleteAsync(); }
                                                        catch (Exception delEx)
                                                        {
                                                            BotLogger.Warn(LogCategory.Discord,
                                                                $"Не удалось удалить диалог ResetAdvAll: {delEx.Message}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.CancelResetAdvAll:
                                                    {
                                                        // Удаляем диалог подтверждения.
                                                        try { await component.Message.DeleteAsync(); }
                                                        catch (Exception delEx)
                                                        {
                                                            BotLogger.Warn(LogCategory.Discord,
                                                                $"Не удалось удалить диалог CancelResetAdvAll: {delEx.Message}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.BackToAbilities:
                                                    {
                                                        await component.FollowupEphemeralAsync("⬅ Возврат на Шаг 3 (способности).", delaySeconds: 3);
                                                        try
                                                        {
                                                            var dm = await component.User.CreateDMChannelAsync();
                                                            await VampireWizardDmHandler.RenderAbilitiesStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 4→3 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.BackToDisciplines:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Возврат на 4.1 доступен только с под-экранов Шага 4.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        await component.FollowupEphemeralAsync("⬅ Возврат на Шаг 4.1 (дисциплины).", delaySeconds: 3);
                                                        try
                                                        {
                                                            var dm = await component.User.CreateDMChannelAsync();
                                                            await VampireWizardDmHandler.RenderDisciplinesStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 4.2/4.3→4.1 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.BackToBackgrounds:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages
                                                            || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Virtues)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Возврат на 4.2 доступен только с Шага 4.3.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        await component.FollowupEphemeralAsync("⬅ Возврат на Шаг 4.2 (факты).", delaySeconds: 3);
                                                        try
                                                        {
                                                            var dm = await component.User.CreateDMChannelAsync();
                                                            await VampireWizardDmHandler.RenderBackgroundsStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 4.3→4.2 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.NextAdvToBackgrounds:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages
                                                            || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Disciplines)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Этот переход доступен только с Шага 4.1.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireAdvantagesResolver.IsDisciplinesComplete(session.Draft))
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Шаг 4.1 ещё не завершён. Осталось {VampireAdvantagesResolver.RemainingDisciplinePool(session.Draft)} очков дисциплин.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        await CommitDraftAsync(component, session);
                                                        lock (session.Gate)
                                                        {
                                                            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Backgrounds;
                                                            session.BackgroundSelected = null;
                                                        }
                                                        try
                                                        {
                                                            var dm = await component.User.CreateDMChannelAsync();
                                                            await VampireWizardDmHandler.RenderBackgroundsStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 4.1→4.2 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.NextAdvToVirtues:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages
                                                            || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Backgrounds)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Этот переход доступен только с Шага 4.2.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireAdvantagesResolver.IsBackgroundsComplete(session.Draft))
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Шаг 4.2 ещё не завершён. Осталось {VampireAdvantagesResolver.RemainingBackgroundPool(session.Draft)} очков фактов.",
                                                                delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync ДОЛЖЕН быть ПЕРВЫМ async-вызовом после validate —
                                                        // иначе CommitDraftAsync + CreateDMChannelAsync + RenderVirtuesStepAsync
                                                        // суммарно выходят за 3-сек окно Discord на медленном DM,
                                                        // и игрок видит «Приложение не ответило вовремя».
                                                        // Тот же фикс, что уже применён к SelectMenu Шага 5
                                                        // и VirtueSelect (см. files/vtm-step43-and-step5-timeout-fixes-checkpoint.md).
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        await CommitDraftAsync(component, session);
                                                        // ВАЖНО: устанавливаем sub-step ДО Render, чтобы
                                                        // даже при ошибке SendMessageAsync состояние
                                                        // сессии уже соответствовало экрану 4.3 и
                                                        // повторный клик не оставлял висеть старое 4.2.
                                                        lock (session.Gate)
                                                        {
                                                            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Virtues;
                                                            session.VirtueSelected = null;
                                                        }
                                                        try
                                                        {
                                                            // Кеш DM-канала из сессии вместо CreateDMChannelAsync,
                                                            // иначе открытие канала заново на медленном DM
                                                            // съедает 3-сек окно Discord.
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.RenderVirtuesStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 4.2→4.3 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.NextAdvToFinishing:
                                                    {
                                                        if (session.Step != VampireWizardStep.Advantages
                                                            || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Virtues)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Этот переход доступен только с Шага 4.3.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireAdvantagesResolver.IsVirtuesComplete(session.Draft))
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Шаг 4.3 ещё не завершён. Осталось {VampireAdvantagesResolver.RemainingVirtuePool(session.Draft)} очков добродетелей.",
                                                                delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync ПЕРВЫМ async-вызовом — см. фикс NextAdvToVirtues.
                                                        // Здесь это КРИТИЧНО: до правки первым async-вызовом был
                                                        // CreateDMChannelAsync + RenderFinishingStepAsync, что
                                                        // гарантированно сжигало 3-сек окно Discord на медленном DM
                                                        // и игрок видел «Приложение не ответило вовремя» при
                                                        // завершении Шага 4.3.
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        await CommitDraftAsync(component, session);
                                                        // ВАЖНО: сначала фиксируем состояние сессии,
                                                        // иначе при ошибке Render может остаться
                                                        // состояние «Шаг 4.3», но экран уже удалён.
                                                        lock (session.Gate)
                                                        {
                                                            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.None;
                                                            session.Step = VampireWizardStep.MeritsFlaws;
                                                        }
                                                        // Переход между шагами — фиксируем на диске явно,
                                                        // чтобы sessions.json не отставал от текущего шага.
                                                        session.MarkDirty();
                                                        await session.FlushIfDirtyAsync();
                                                        try
                                                        {
                                                            // П.3 баг-репорта: Шаг 5.1 открывается НОВЫМ сообщением
                                                            // (старое сообщение 4.3 удаляется), чтобы после
                                                            // завершения создания лист персонажа оказался самым
                                                            // последним сообщением в ЛС. Внутри самого Шага 5.1
                                                            // продолжаем пользоваться ModifyMeritsFlawsStepAsync.
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.RenderMeritsFlawsStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 4.3→5 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                            await component.FollowupEphemeralAsync("❌ Не удалось открыть Шаг 5.", delaySeconds: 3);
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.FinishingReset:
                                                    {
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сброс Шага 5 доступен только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // Диалог подтверждения: ephemeral с кнопками, само
                                                        // удалится после нажатия, Rerender перерисует Шаг 5.
                                                        var confirmFin = new ComponentBuilder()
                                                            .WithButton("✅ Сбросить",
                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.ConfirmResetFinishing, session.Draft.CharacterId),
                                                                ButtonStyle.Danger)
                                                            .WithButton("Отмена",
                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetFinishing, session.Draft.CharacterId),
                                                                ButtonStyle.Secondary)
                                                            .Build();
                                                        // Динамический пул: с учётом Merits/Flaws «потолок» может быть
                                                        // больше 15 (при купленных Flaws) или меньше (при купленных
                                                        // Merits). Раньше хардкодили 15 — после покупки ДиН текст
                                                        // расходился с реальным состоянием (баг 10, 11).
                                                        var effectivePool = VampireFinishingResolver.EffectiveFreebiePool(session.Draft);
                                                        await component.FollowupEphemeralAsync(
                                                            $"⚠ Точно вернуть все {effectivePool} свободных пунктов в пул? " +
                                                            "Это **необратимо** — все траты на Шаге 5 (свободные пункты) " +
                                                            "и Шаге 5.1 (Достоинства и Недостатки) будут потеряны.",
                                                            components: confirmFin,
                                                            delaySeconds: 30);
                                                        return;
                                                    }

                                                                                                case VampireWizardAction.FinishingApplyFinalize:
                                                                                                    {
                                                                                                        // Шаг 5.2: второе нажатие — реальная заморозка после диалога.
                                                                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Заморозка Шага 5 доступна только из Шага 5.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                                        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("🔒 Шаг 5 уже заморожен.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            VampireFinishingResolver.ConfirmStep5(session.Draft);
                                                                                                        }
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при заморозке Шага 5: {ex.Message}");
                                                                                                        }
                                                                                                        // Удаляем диалог подтверждения, чтобы он не висел.
                                                                                                        try { await component.Message.DeleteAsync(); }
                                                                                                        catch (Exception delEx)
                                                                                                        {
                                                                                                            BotLogger.Warn(LogCategory.Discord,
                                                                                                                $"Не удалось удалить диалог FinishingApplyFinalize: {delEx.Message}");
                                                                                                        }
                                                                                                        await component.FollowupEphemeralAsync(
                                                                                                            "🔒 Шаг 5 заморожен. Свободные пункты больше недоступны; выбор ДиН на Шаге 5.1 заблокирован.",
                                                                                                            delaySeconds: 3);
                                                                                                        return;
                                                                                                    }

                                                case VampireWizardAction.ConfirmResetFinishing:
                                                    {
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сброс Шага 5 доступен только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync ДОЛЖЕН быть первым async-вызовом — иначе
                                                        // CommitDraftAsync + CreateDMChannelAsync + RenderFinishingStepAsync
                                                        // уходят за 3 секунды на медленном DM. Раньше этот
                                                        // обработчик зависал с «Приложение не ответило вовремя».
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        lock (session.Gate)
                                                        {
                                                            VampireFinishingResolver.ResetFreebies(session.Draft);
                                                            // Полный сброс Шага 5 включает и Шаг 5.1 (ДиН):
                                                            // обещание диалога — «распределение 5.2 и выбранные
                                                            // ДиН будут потеряны». Раньше удалялись только траты
                                                            // 5.2, а Достоинства/Недостатки молча оставались —
                                                            // дезинформация.
                                                            VampireMeritsFlawsResolver.RemoveAllMerits(session.Draft);
                                                            VampireMeritsFlawsResolver.RemoveAllFlaws(session.Draft);
                                                            // Поколенческий авто-недостаток восстанавливается:
                                                            // он определяется поколением (Шаг 1), а не игроком.
                                                            VampireMeritsFlawsResolver.SyncAutoGenerationFlaw(session.Draft);
                                                            session.MfSelectedKind = null;
                                                            session.MfSelectedForRemoval = null;
                                                            session.MfPage = 0;
                                                            session.FreebieCascadeStep = VampireFreebieCascadeStep.None;
                                                            session.FinishingTarget = null;
                                                            session.FinishingSubgroup = null;
                                                        }
                                                        await CommitDraftAsync(component, session);
                                                        try
                                                        {
                                                            // Кеш канала из сессии вместо CreateDMChannelAsync — на
                                                            // медленном DM открытие канала заново каждый раз
                                                            // съедало 3-сек окно Discord (см. AskAndStoreAsync).
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при сбросе Шага 5: {ex.Message}");
                                                        }
                                                        // Удаляем диалог подтверждения, чтобы он не висел.
                                                        try { await component.Message.DeleteAsync(); }
                                                        catch (Exception delEx)
                                                        {
                                                            BotLogger.Warn(LogCategory.Discord,
                                                                $"Не удалось удалить диалог ConfirmResetFinishing: {delEx.Message}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.CancelResetFinishing:
                                                    {
                                                        // Ничего не сбрасываем, просто перерисовываем текущий экран.
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        await CommitDraftAsync(component, session);
                                                        try
                                                        {
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при отмене сброса Шага 5: {ex.Message}");
                                                        }
                                                        // Удаляем диалог подтверждения, чтобы он не висел.
                                                        try { await component.Message.DeleteAsync(); }
                                                        catch (Exception delEx)
                                                        {
                                                            BotLogger.Warn(LogCategory.Discord,
                                                                $"Не удалось удалить диалог CancelResetFinishing: {delEx.Message}");
                                                        }
                                                        return;
                                                    }

                                                                                                case VampireWizardAction.FinishingRemoveMf:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Удаление ДиН доступно только на Шаге 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("🔒 Шаг 5 заморожен — удаление ДиН недоступно.", delaySeconds: 5);
                                                                                                            return;
                                                                                                        }
                                                                                                        var key = session.MfSelectedForRemoval;
                                                                                                        if (string.IsNullOrEmpty(key))
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync(
                                                                                                                "⚠️ Сначала выберите пункт для удаления в меню «Мои ДиН».",
                                                                                                                delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        // Не defer'им заранее — текст выше уходит мгновенно.
                                                                                                        // defer позже, если будет удаление.
                                                                                                        var parts = key.Split(':', 2);
                                                                                                        if (parts.Length != 2)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync($"⚠️ Некорректный ключ: {key}", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                                        var kind = parts[0];
                                                                                                        var name = parts[1];
                                                                                                        VampireMeritsFlawsResolver.Decision dec;
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            dec = kind == "merit"
                                                                                                                ? VampireMeritsFlawsResolver.RemoveMerit(session.Draft, name)
                                                                                                                : VampireMeritsFlawsResolver.RemoveFlaw(session.Draft, name);
                                                                                                            session.MfSelectedForRemoval = null;
                                                                                                        }
                                                                                                        if (!dec.IsSuccess)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("❌ " + dec.Message, delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyMeritsFlawsStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при перерисовке Шага 5.1 после удаления: {ex.Message}");
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.FinishingOpenMeritsCatalog:
                                                                                                case VampireWizardAction.FinishingOpenFlawsCatalog:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Выбор каталога Достоинств/Недостатков доступен только на Шаге 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("🔒 Свободные очки заморожены. Сначала вернитесь в редактирование листа (через «✏ Изменить» в черновике).", delaySeconds: 5);
                                                                                                            return;
                                                                                                        }
                                                                                                        // Переключение раздела: устанавливаем MfSelectedKind и
                                                                                                        // сбрасываем MfSelectedForRemoval — игрок сменил
                                                                                                        // раздел, прошлый выбор мог относиться к другому.
                                                                                                        // Также сбрасываем MfPage — блок каталога
                                                                                                        // актуален только в разделе, где открыли.
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            session.MfSelectedKind = action == VampireWizardAction.FinishingOpenMeritsCatalog
                                                                                                                ? VampireMfKind.Merit
                                                                                                                : VampireMfKind.Flaw;
                                                                                                            session.MfSelectedForRemoval = null;
                                                                                                            session.MfPage = 0;
                                                                                                        }
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyMeritsFlawsStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при перерисовке Шага 5.1 после открытия каталога: {ex.Message}");
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.FinishingResetMfStep:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Сброс Шага 5.1 доступен только из Шага 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        // Диалог подтверждения: ephemeral с кнопками.
                                                                                                        // Текст ТОЧНО такой, как для Шага 5 (раньше для Шага 5
                                                                                                        // уже была такая формулировка — игроки привыкли).
                                                                                                        var confirmMf = new ComponentBuilder()
                                                                                                            .WithButton("✅ Сбросить",
                                                                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.ConfirmResetMfStep, session.Draft.CharacterId),
                                                                                                                ButtonStyle.Danger)
                                                                                                            .WithButton("Отмена",
                                                                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetMfStep, session.Draft.CharacterId),
                                                                                                                ButtonStyle.Secondary)
                                                                                                            .Build();
                                                                                                        await component.FollowupEphemeralAsync(
                                                                                                            "⚠ Точно вернуть Достоинства и Недостатки? " +
                                                                                                            "Это **необратимо** — весь выбор на Шаге 5.1 будет потерян.",
                                                                                                            components: confirmMf,
                                                                                                            delaySeconds: 30);
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.ConfirmResetMfStep:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Сброс Шага 5.1 доступен только из Шага 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            // Полная очистка Шага 5.1. После этого
                                                                                                            // EffectiveFreebiePool снова станет 15
                                                                                                            // (плюс цена поколенческого авто-флаа
                                                                                                            // при ген 14–15 — восстанавливается).
                                                                                                            VampireMeritsFlawsResolver.RemoveAllMerits(session.Draft);
                                                                                                            VampireMeritsFlawsResolver.RemoveAllFlaws(session.Draft);
                                                                                                            // Поколенческий авто-недостаток восстанавливается:
                                                                                                            // он определяется поколением (Шаг 1), а не игроком.
                                                                                                            VampireMeritsFlawsResolver.SyncAutoGenerationFlaw(session.Draft);
                                                                                                            session.MfSelectedKind = null;
                                                                                                            session.MfSelectedForRemoval = null;
                                                                                                        }
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyMeritsFlawsStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при сбросе Шага 5.1: {ex.Message}");
                                                                                                        }
                                                                                                        // Удаляем диалог подтверждения, чтобы он не висел.
                                                                                                        try { await component.Message.DeleteAsync(); }
                                                                                                        catch (Exception delEx)
                                                                                                        {
                                                                                                            BotLogger.Warn(LogCategory.Discord,
                                                                                                                $"Не удалось удалить диалог ConfirmResetMfStep: {delEx.Message}");
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.CancelResetMfStep:
                                                                                                    {
                                                                                                        // Отмена сброса Шага 5.1: просто закрываем диалог,
                                                                                                        // данные не трогаем. Экран Шага 5.1 уже на месте,
                                                                                                        // перерисовывать не нужно.
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Отмена доступна только из Шага 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        try { await component.Message.DeleteAsync(); }
                                                                                                        catch (Exception delEx)
                                                                                                        {
                                                                                                            BotLogger.Warn(LogCategory.Discord,
                                                                                                                $"Не удалось удалить диалог CancelResetMfStep: {delEx.Message}");
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.FinishingGoToFinishingStep:
                                                                                                    {
                                                                                                        // Шаг 5.1 → Шаг 5.2. Сохраняем состояние, пересоздаём
                                                                                                        // сообщение (delete + send), чтобы перейти в новый шаг
                                                                                                        // — внутри Шага 5.1 сообщение НЕ пересоздаётся,
                                                                                                        // но переход между шагами — единственный момент,
                                                                                                        // когда положено «снести» старый экран.
                                                                                                        if (session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Переход доступен только с Шага 5.1.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            session.Step = VampireWizardStep.FinishingTouches;
                                                                                                            // FreebieCascadeStep сбрасываем — каскад Шага 5.2
                                                                                                            // начнётся заново, со своей начальной категорией.
                                                                                                            session.FreebieCascadeStep = VampireFreebieCascadeStep.None;
                                                                                                            session.FinishingTarget = null;
                                                                                                            session.FinishingSubgroup = null;
                                                                                                        }
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при переходе 5.1→5.2 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                                                                            await component.FollowupEphemeralAsync("❌ Не удалось открыть Шаг 5.2.", delaySeconds: 3);
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.FinishingBackToMfStep:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Возврат на Шаг 5.1 доступен только с Шага 5.2.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        // Заморозка Шага 5 НЕ блокирует навигацию между шагами —
                                                                                                        // только выбор ДиН на Шаге 5.1. Иначе игрок застревает
                                                                                                        // на 5.2 без возможности перейти к 5.1 / 4.3 / завершению.
                                                                                                        // См. bug-freeze-blocks-5-1-nav.
                                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                                        await CommitDraftAsync(component, session);
                                                                                                        lock (session.Gate)
                                                                                                        {
                                                                                                            session.Step = VampireWizardStep.MeritsFlaws;
                                                                                                            session.FreebieCascadeStep = VampireFreebieCascadeStep.None;
                                                                                                            session.FinishingTarget = null;
                                                                                                            session.FinishingSubgroup = null;
                                                                                                            session.MfSelectedForRemoval = null;
                                                                                                        }
                                                                                                        try
                                                                                                        {
                                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                                            await VampireWizardDmHandler.ModifyMeritsFlawsStepAsync(dm, session);
                                                                                                        }
                                                                                                        catch (Exception ex)
                                                                                                        {
                                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 5.2→5.1 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                                                                            await component.FollowupEphemeralAsync("❌ Не удалось вернуться на Шаг 5.1.", delaySeconds: 3);
                                                                                                        }
                                                                                                        return;
                                                                                                    }

                                                                                                case VampireWizardAction.FinishingDone:
                                                    {
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Завершение Шага 5 доступно только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        if (!VampireFinishingResolver.IsFinishingComplete(session.Draft))
                                                        {
                                                            var remaining = VampireFinishingResolver.RemainingFreebies(session.Draft);
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Шаг 5 ещё не завершён. Осталось {remaining} свободных пунктов. " +
                                                                "Сначала потратьте их или подтвердите завершение через «⚠ Подтвердить и заморозить».", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // Пункт 19: защита от преждевременного завершения —
                                                        // все параметры с итогом ≥ 4 должны иметь специализацию.
                                                        var missingSpecs = VampireFinishingResolver.CountMissingSpecializations(session.Draft);
                                                        if (missingSpecs > 0)
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                $"❌ Сначала распределите все свободные пункты.\n" +
                                                                $"Не задано специализаций: {missingSpecs}. " +
                                                                "Выберите параметр через меню специализаций выше и введите специализацию.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        await CommitDraftAsync(component, session);

                                                        // DeferAsync ДОЛЖЕН быть первым — иначе CreateDMChannelAsync +
                                                        // GetMessageAsync + ModifyAsync уходят за 3 секунды на медленном DM.
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());

                                                        // П.3 баг-репорта: «внешний вид листа» (черновой/превью)
                                                        // публикуется ОТДЕЛЬНЫМ сообщением, а сообщение Шага 5.2
                                                        // удаляется — как и при переходе к итоговому листу.
                                                        try
                                                        {
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            if (session.DmMessageId is ulong oldPreviewId)
                                                            {
                                                                try
                                                                {
                                                                    var oldMsg = await dm.GetMessageAsync(oldPreviewId);
                                                                    if (oldMsg is IUserMessage oldUm) await oldUm.DeleteAsync();
                                                                }
                                                                catch { /* 404 — уже удалено, не критично */ }
                                                            }
                                                            var header = "📜 **Черновой лист персонажа**\n" +
                                                                "_Это превью — финальная версия появится после «Сохранить»; " +
                                                                "там же будет доступен ввод имени персонажа._\n\n";
                                                            var preview = await dm.SendMessageAsync(
                                                                header,
                                                                embed: VampireSheetEmbed.Build(session.Draft),
                                                                components: VampireWizardComponents.BuildForDraftSheetPreview(session.Draft));
                                                            lock (session.Gate) { session.DmMessageId = preview.Id; }
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при показе чернового листа: {ex.Message}");
                                                        }
                                                        // Уведомление ephemeral убрано: превью и так видно
                                                        // в DM (мы отредактировали сообщение через ModifyAsync),
                                                        // а FollowupAsync(ephemeral:true) оставлял «хвост»
                                                        // уведомлений в ЛС (баг 1 из списка 2026-09-28).
                                                        return;
                                                    }

                                                case VampireWizardAction.SaveSheet:
                                                    {
                                                        // Сохранение черновика: фиксируем черновик, если
                                                        // имя не задано — открываем ввод имени, иначе
                                                        // спрашиваем аватарку (если пусто), иначе публикуем.
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Сохранение доступна только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // Гард от двойного «💾»: второй клик до завершения
                                                        // публикации создавал бы ДВА одинаковых листа в DM.
                                                        bool alreadyPublishing;
                                                        lock (session.Gate) { alreadyPublishing = session.PublishInProgress; }
                                                        if (alreadyPublishing)
                                                        {
                                                            await component.FollowupEphemeralAsync(
                                                                "⛔ Публикация уже запущена — дождитесь листа в личке.",
                                                                delaySeconds: 5);
                                                            return;
                                                        }
                                                        lock (session.Gate)
                                                        {
                                                            session.PublishInProgress = true;
                                                        }
                                                        await CommitDraftAsync(component, session);

                                                        if (VampireWizardCommands.IsDefaultCharacterName(session.Draft))
                                                        {
                                                            // Имя пустое (или «Тестовый вампир» по умолчанию) —
                                                            // открываем ввод имени по той же логике, что
                                                            // и поля Шага 1. Публикация НЕ началась — снимаем флаг.
                                                            lock (session.Gate) { session.PublishInProgress = false; }
                                                            await AskAndStoreAsync(component, session, "character_name",
                                                                "Введите **имя персонажа** для итогового листа.");
                                                            return;
                                                        }

                                                        // Если аватарка ещё не задана — спросим через кнопки.
                                                        if (string.IsNullOrWhiteSpace(session.Draft.AvatarUrl))
                                                        {
                                                            lock (session.Gate) { session.PublishInProgress = false; }
                                                            await VampireWizardCommands.PromptForAvatarAsync(component.User, session);
                                                            await component.FollowupEphemeralAsync(
                                                                "📨 Запросил аватарку в личке. Сделайте выбор или пропустите.",
                                                                delaySeconds: 2);
                                                            return;
                                                        }

                                                        // Всё есть — публикуем лист и закрываем сессию.
                                                        await component.FollowupEphemeralAsync("💾 Сохраняю лист…", delaySeconds: 2);
                                                        await VampireWizardCommands.PublishFinalSheetAsync(component.User, session);
                                                        return;
                                                    }

                                                case VampireWizardAction.EditSheet:
                                                    {
                                                        // Возвращаемся к редактированию черновика. Чтобы
                                                        // кнопки Шага 5 снова были доступны — снимаем
                                                        // финализацию Шага 5 (если была) и перерисовываем
                                                        // Шаг 1. Draft сохранён, потери данных нет.
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Возврат к редактированию доступен только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync первым — иначе CreateDMChannelAsync +
                                                        // RenderConceptStepAsync зависают на медленном DM
                                                        // (см. фикс ConfirmResetFinishing).
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        lock (session.Gate)
                                                        {
                                                            VampireFinishingResolver.UnconfirmStep5(session.Draft);
                                                            session.Step = VampireWizardStep.Concept;
                                                        }
                                                        await CommitDraftAsync(component, session);
                                                        try
                                                        {
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.ModifyConceptStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате к редактированию [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        await component.FollowupEphemeralAsync(
                                                            "✏ Возврат к редактированию. Можно пройти по шагам заново.",
                                                            delaySeconds: 3);
                                                        return;
                                                    }

                                                case VampireWizardAction.FinishingFinalize:
                                                                                                    {
                                                                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("⚠️ Подтверждение Шага 5 доступно только из Шага 5.", delaySeconds: 5);
                                                                                                            return;
                                                                                                        }
                                                                                                        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
                                                                                                        {
                                                                                                            await component.FollowupEphemeralAsync("🔒 Шаг 5 уже заморожен.", delaySeconds: 3);
                                                                                                            return;
                                                                                                        }
                                                                                                        // Диалог подтверждения. ВАЖНО: после заморозки Шага 5
                                                                                                        // ВЫБОР ДиН на Шаге 5.1 будет заблокирован — этот пункт
                                                                                                        // был добавлен в ответ на сообщение игрока, который
                                                                                                        // случайно мог потерять свои уже выбранные ДиН.
                                                                                                        var confirmApply = new ComponentBuilder()
                                                                                                            .WithButton("✅ Заморозить",
                                                                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.FinishingApplyFinalize, session.Draft.CharacterId),
                                                                                                                ButtonStyle.Danger)
                                                                                                            .WithButton("Отмена",
                                                                                                                VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetFinishing, session.Draft.CharacterId),
                                                                                                                ButtonStyle.Secondary)
                                                                                                            .Build();
                                                                                                        await component.FollowupEphemeralAsync(
                                                                                                            "⚠ Вы уверены? Тогда нераспределённые очки будут утеряны, " +
                                                                                                            "а выбор Достоинств и Недостатков на Шаге 5.1 будет заблокирован.",
                                                                                                            components: confirmApply,
                                                                                                            delaySeconds: 10);
                                                                                                        return;
                                                                                                    }

                                                case VampireWizardAction.BackToAdvantages:
                                                    {
                                                                                                        if (session.Step != VampireWizardStep.FinishingTouches
                                                                                                            && session.Step != VampireWizardStep.MeritsFlaws)
                                                                                                        {
                                                                                            await component.FollowupEphemeralAsync("⚠️ Возврат к 4.3 доступен только из Шага 5.", delaySeconds: 5);
                                                                                            return;
                                                                                        }
                                                                                        // DeferAsync первым — см. фикс ConfirmResetFinishing.
                                                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                                                        await CommitDraftAsync(component, session);
                                                                                        // Шаг 5.1 → 4.3: выбросить текущий экран Шага 5.1
                                                                                        // не нужен — бот снова отрисует Шаг 4.3 на том же
                                                                                        // DM-сообщении (ModifyVirtuesStepAsync кеширует
                                                                                        // DmMessageId, см. точку входа на 4.3).
                                                                                        // ВАЖНО: обязательно сбрасываем Step+SubStep в Advantages/Virtues,
                                                                                        // иначе игрок, вернувшийся на 4.3, не сможет снова нажать
                                                                                        // «Далее → Шаг 5.1» — NextAdvToFinishing проверяет ровно эту
                                                                                        // комбинацию и при несовпадении отвечает
                                                                                        // «⚠ Этот переход доступен только с Шага 4.3».
                                                                                        lock (session.Gate)
                                                                                        {
                                                                                            session.Step = VampireWizardStep.Advantages;
                                                                                            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Virtues;
                                                                                            session.FreebieCascadeStep = VampireFreebieCascadeStep.None;
                                                                                            session.FinishingTarget = null;
                                                                                            session.FinishingSubgroup = null;
                                                                                            session.MfSelectedForRemoval = null;
                                                                                        }
                                                                                        // Фиксируем возврат на диске — сессия грязная.
                                                                                        session.MarkDirty();
                                                                                        await session.FlushIfDirtyAsync();

                                                                                        try
                                                                                        {
                                                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                                                            await VampireWizardDmHandler.ModifyVirtuesStepAsync(dm, session);
                                                                                        }
                                                                                        catch (Exception ex)
                                                                                        {
                                                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате 5→4.3 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                                                        }
                                                                                        // Через FollowupEphemeralAsync — иначе сообщение «↩️ Возврат»
                                                                                        // остаётся в DM до ручного удаления (см. WizardMessageCleaner).
                                                                                        await component.FollowupEphemeralAsync("↩️ Возврат к Шагу 4.3 (добродетели).", delaySeconds: 3);
                                                                                        return;
                                                                                    }

                                                case VampireWizardAction.FinishingBackFromSubgroup:
                                                    {
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Возврат в каскаде Шага 5 доступен только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync первым — см. фикс ConfirmResetFinishing.
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        lock (session.Gate)
                                                        {
                                                            session.FreebieCascadeStep = VampireFreebieCascadeStep.Target;
                                                            session.FinishingTarget = null;
                                                            session.FinishingSubgroup = null;
                                                        }
                                                        try
                                                        {
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате каскада Шага 5 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.FinishingBackFromField:
                                                    {
                                                        if (session.Step != VampireWizardStep.FinishingTouches)
                                                        {
                                                            await component.FollowupEphemeralAsync("⚠️ Возврат в каскаде Шага 5 доступен только из Шага 5.", delaySeconds: 5);
                                                            return;
                                                        }
                                                        // DeferAsync первым — см. фикс ConfirmResetFinishing.
                                                        if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                                                        // Возврат с поля (Step 3) на подгруппу (Step 2) — только для Attribute/Ability.
                                                        bool hasSubgroup = session.FinishingTarget == VampireFinishingResolver.FreebieTarget.Attribute
                                                            || session.FinishingTarget == VampireFinishingResolver.FreebieTarget.Ability;
                                                        lock (session.Gate)
                                                        {
                                                            if (hasSubgroup)
                                                            {
                                                                session.FreebieCascadeStep = VampireFreebieCascadeStep.Subgroup;
                                                                session.FinishingSubgroup = null;
                                                            }
                                                            else
                                                            {
                                                                session.FreebieCascadeStep = VampireFreebieCascadeStep.Target;
                                                                session.FinishingTarget = null;
                                                            }
                                                        }
                                                        try
                                                        {
                                                            var dm = await session.GetOrCreateDmChannelAsync(component.User);
                                                            await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
                                                        }
                                                        catch (Exception ex)
                                                        {
                                                            BotLogger.Error(LogCategory.Discord, $"Ошибка при возврате каскада Шага 5 [char={session.Draft.CharacterId.ToString("N")}] {ex}");
                                                        }
                                                        return;
                                                    }

                                                case VampireWizardAction.FinishingInc:
                                                    {
                                                        // Шаг 5 — SelectMenu; основная обработка идёт в HandleWizardSelectAsync.
                                                        await component.FollowupEphemeralAsync("⚠️ Шаг 5 работает через меню выбора, а не через кнопки.", delaySeconds: 5);
                                                        return;
                                                    }

                                                case VampireWizardAction.FinishingPickTarget:
                                                case VampireWizardAction.FinishingPickSubgroup:
                                                case VampireWizardAction.FinishingApplyField:
                                                    {
                                                        // Защитный case: эти action приходят только из SelectMenu (обрабатываются
                                                        // в Program.cs:HandleSelectMenuExecuted). Если событие пришло как кнопка —
                                                        // значит, кто-то подделал customId.
                                                        BotLogger.Warn(LogCategory.Discord,
                                                            $"Неожиданный action {action} как кнопка (customId={component.Data.CustomId}).");
                                                        await component.FollowupEphemeralAsync("⚠️ Этот action ожидается из меню, а не из кнопки.", delaySeconds: 5);
                                                        return;
                                                    }

                        case VampireWizardAction.ResetAttrProgress:
                            lock (session.Gate)
                            {
                                VampireAttributesResolver.ResetProgress(session.Draft);
                                session.AttrSelected = null;
                            }
                            await ModifyCurrentWizardStepAsync(component, session);
                            return;

                        case VampireWizardAction.ResetAttrGroup:
                            {
                                var group = (VampireAttributeGroup)session.AttrPageIndex;
                                lock (session.Gate)
                                {
                                    VampireAttributesResolver.ResetGroup(session.Draft, group);
                                    // Если выбранный атрибут попал в сбрасываемую группу,
                                    // чистим выбор, чтобы плейсхолдер вернулся к дефолтному.
                                    var selectedGroup = VampireAttributeCatalog.FindGroup(session.AttrSelected ?? string.Empty);
                                    if (selectedGroup.HasValue && selectedGroup.Value == group)
                                    {
                                        session.AttrSelected = null;
                                    }
                                }
                                await ModifyCurrentWizardStepAsync(component, session);
                                return;
                            }

                        case VampireWizardAction.ResetAttrAll:
                            // «Сбросить всё» — необратимая операция, требуем
                            // подтверждения. Игрок может нажать «Отмена» и
                            // продолжить с тем, что уже распределено.
                            var confirmAttr = new ComponentBuilder()
                                .WithButton("Отмена",
                                    VampireWizardComponents.BuildCustomId(VampireWizardAction.CancelResetAttrAll, session.Draft.CharacterId),
                                    ButtonStyle.Secondary)
                                .WithButton("✅ Сбросить",
                                    VampireWizardComponents.BuildCustomId(VampireWizardAction.ConfirmResetAttrAll, session.Draft.CharacterId),
                                    ButtonStyle.Danger)
                                .Build();
                            // Диалог шлём отдельным ephemeral-сообщением —
                            // оно само исчезнет после нажатия любой кнопки,
                            // а DM-сообщение визарда перерисуется через Modify.
                            // Followup (не Respond) — Respond после DeferAsync бросает
                            // InvalidOperationException «Cannot respond, update, or defer twice».
                            await component.FollowupEphemeralAsync(
                                "⚠ Точно сбросить приоритет и все атрибуты на Шаге 2? " +
                                "Это **необратимо** — все очки вернутся в пулы.",
                                components: confirmAttr,
                                delaySeconds: 30);
                            return;

                        case VampireWizardAction.ConfirmResetAttrAll:
                            lock (session.Gate)
                            {
                                VampireAttributesResolver.ResetAll(session.Draft);
                                session.AttrSelected = null;
                                session.AttrPageIndex = 0;
                            }
                            await ModifyCurrentWizardStepAsync(component, session);
                            // Удаляем диалог подтверждения, чтобы он не висел.
                            try { await component.Message.DeleteAsync(); }
                            catch (Exception delEx)
                            {
                                BotLogger.Warn(LogCategory.Discord,
                                    $"Не удалось удалить диалог ConfirmResetAttrAll: {delEx.Message}");
                            }
                            await component.FollowupEphemeralAsync("🧹 Шаг 2 сброшен (приоритет и все атрибуты обнулены).", delaySeconds: 3);
                            return;

                        case VampireWizardAction.CancelResetAttrAll:
                            // Просто перерисовываем текущий экран — данные остаются.
                            await ModifyCurrentWizardStepAsync(component, session);
                            // Удаляем диалог подтверждения, чтобы он не висел.
                            try { await component.Message.DeleteAsync(); }
                            catch (Exception delEx)
                            {
                                BotLogger.Warn(LogCategory.Discord,
                                    $"Не удалось удалить диалог CancelResetAttrAll: {delEx.Message}");
                            }
                            return;

                        case VampireWizardAction.AttrInc:
                        case VampireWizardAction.AttrDec:
                            {
                                // Эти actions на Шаге 2 несут имя атрибута в customId-arg.
                                // Парсинг и обработка делаются через отдельный entry-point из HandleWizardButtonWithArgAsync.
                                await component.FollowupEphemeralAsync("⚠️ Внутренняя ошибка визарда (attr без аргумента).", delaySeconds: 5);
                                return;
                            }

                        case VampireWizardAction.Cancel:
                            // Шаг 1 отмены: НЕ стираем сессию и draft, а показываем
                            // ephemeral-диалог подтверждения. Если игрок передумает —
                            // кнопка «Продолжить визард» просто удалит ephemeral и оставит
                            // основное сообщение как было.
                            // Followup (не Respond) — Respond после DeferAsync бросает
                            // InvalidOperationException «Cannot respond, update, or defer twice».
                            var cancelEb = VampireWizardDmHandler.BuildCancelSummary(session.Draft);
                            var cancelComp = VampireWizardComponents.BuildForCancelConfirm(session.Draft);
                            await component.FollowupEphemeralAsync(
                                embed: cancelEb.Build(),
                                components: cancelComp,
                                delaySeconds: 60);
                            return;

                        case VampireWizardAction.ConfirmCancel:
                            // Шаг 2 отмены: игрок подтвердил. Снимаем сессию, в DM
                            // пишем финальное сообщение об отмене (отдельное, чтобы
                            // старое сообщение визарда не висело с устаревшим состоянием).
                            // Remove по scope (гильдия+игрок): RemoveByUser гасил бы
                            // визарды во ВСЕХ гильдиях, если у игрока их несколько.
                            var cancelRemoved = VampireWizardRegistry.Instance.Remove(session.GuildId, session.PlayerId);
                            // Сбрасываем sessions.json на диск, иначе после рестарта
                            // бота сессия «восстановится» из файла и /v_create
                            // снова покажет черновик как активный (баг vtm-draft-not-finalized).
                            if (cancelRemoved)
                            {
                                try
                                {
                                    await VampireWizardRegistry.Instance.FlushAsync();
                                }
                                catch (Exception cancelFlushEx)
                                {
                                    BotLogger.Warn(LogCategory.VtM,
                                        $"[VampireWizard] Не удалось сбросить sessions.json после отмены визарда " +
                                        $"для {component.User.Id}: {cancelFlushEx.Message}");
                                }
                            }
                            try
                            {
                                var dmConfirm = await component.User.CreateDMChannelAsync();
                                // Чистим «хвосты» — ask/error-сообщения бота, если
                                // игрок нажал «Отмена» во время ожидания ввода.
                                await VampireWizardCommands.TryDeletePendingWizardMessagesAsync(dmConfirm, session);
                                ulong? oldId;
                                lock (session.Gate) { oldId = session.DmMessageId; }
                                if (oldId.HasValue)
                                {
                                    try
                                    {
                                        var msgConfirm = await dmConfirm.GetMessageAsync(oldId.Value);
                                        if (msgConfirm is IUserMessage umConfirm)
                                        {
                                            try { await umConfirm.DeleteAsync(); } catch { /* 404 */ }
                                        }
                                    }
                                    catch { /* недоступно */ }
                                }
                                await dmConfirm.SendMessageAsync(VampireWizardDmHandler.BuildCancelledMessage());
                            }
                            catch { /* swallow — главное что сессия снята */ }
                            await component.FollowupEphemeralAsync("❌ Визард отменён. Все введённые данные сброшены.", delaySeconds: 6);
                            return;

                        case VampireWizardAction.ResumeWizard:
                            // Игрок передумал отменять — перерисовываем текущий шаг
                            // визарда на месте через ModifyAsync, не «прыгая» в DM.
                            await ModifyCurrentWizardStepAsync(component, session);
                            return;

            default:
                await component.FollowupEphemeralAsync("⚠️ Неизвестное действие визарда.", delaySeconds: 5);
                return;
        }
    }

                    /// <summary>
                    /// Обработка кнопок визарда с дополнительным аргументом (Шаг 2 «Характеристики»).
                    /// Поддерживает attr_inc / attr_dec с именем атрибута в arg.
                    /// </summary>
                    /// <remarks>
                    /// <b>DeferAsync НЕ вызываем</b> — caller (<see cref="HandleWizardButtonAsync"/>)
                    /// уже задеферил interaction до того, как передал управление сюда. Двойной
                    /// DeferAsync на одной и той же кнопке ловит Discord как
                    /// "Cannot respond or defer twice to the same interaction" (см. лог
                    /// 23:40:35 от 13.09.2026).
                    /// </remarks>
                    private async Task HandleWizardButtonWithArgAsync(
                        SocketMessageComponent component,
                        VampireWizardAction action,
                        string arg,
                        Guid characterId = default)
                    {
                        var session = FindActiveSessionForUser(component.User.Id, characterId);
                        if (session == null)
                        {
                            // Arg-кнопки (± атрибутов и пр.) — логируем отказ
                            // тоже: сессия должна была найтись.
                            BotLogger.Warn(LogCategory.VtM,
                                $"[WizardBtn] arg action={action} arg={arg}: сессия не найдена " +
                                $"user={component.User.Id} char={characterId}");
                            await component.FollowupEphemeralAsync(
                                "❌ Сессия создания персонажа не найдена. " +
                                "Запустите `/v_create` в канале заново.",
                                delaySeconds: 3);
                            return;
                        }

                        // Лог arg-кнопок визарда (кроме ±-кнопок Шага 2 — спам при
                        // раскладке приоритетов; требование владельца 2026-10-28).
                        if (action is not (VampireWizardAction.AttrInc or VampireWizardAction.AttrDec))
                        {
                            BotLogger.Info(LogCategory.VtM,
                                $"[WizardBtn] arg-клик action={action} arg={arg} char={characterId} " +
                                $"user={component.User.Id} guild={component.GuildId?.ToString() ?? "dm"}");
                        }

                        // Защита: Шаг 2 недоступен, пока игрок не закрыл Concept-поле.
                        if (session.PendingField != null)
                        {
                            await component.FollowupEphemeralAsync(
                                $"⏳ Сначала введите значение для «{HumanFieldName(session.PendingField)}».",
                                delaySeconds: 3);
                            return;
                        }

                        // Arg-action допустимы на Шаге 2 (атрибуты), Шаге 4
                                                // (дисциплины/факты/добродетели), Шаге 5 (freebie-каскад)
                                                // и Шаге 5.1 (добавление каталожных ДиН с arg=canonical name).
                                                // Раньше была жёсткая проверка `== Attributes`, из-за
                                                // которой кнопки ± дисциплин/фактов/добродетелей падали
                                                // в default с текстом «доступно только на Шаге 2» (см. баг 12).
                                                if (session.Step != VampireWizardStep.Attributes
                                                    && session.Step != VampireWizardStep.Advantages
                                                    && session.Step != VampireWizardStep.FinishingTouches
                                                    && session.Step != VampireWizardStep.MeritsFlaws)
                                                {
                                                    await component.FollowupEphemeralAsync(
                                                        $"⚠️ Эта кнопка недоступна на текущем шаге ({session.Step}).",
                                                        delaySeconds: 3);
                                                    return;
                                                }

                        switch (action)
                        {
                            case VampireWizardAction.AttrInc:
                                {
                                    VampireAttributesDecision dec;
                                    lock (session.Gate)
                                    {
                                        dec = VampireAttributesResolver.Increment(session.Draft, arg);
                                    }
                                    if (!dec.IsSuccess)
                                    {
                                        await component.FollowupEphemeralAsync("❌ " + dec.Message, delaySeconds: 3);
                                        return;
                                    }
                                    // Не выводим «обновлено» — это вызывает подпрыгивание
                                    // DM из-за появления/исчезновения ephemeral через 1с.
                                    // ModifyAsync сам по себе обновляет экран на месте.
                                    await ModifyCurrentWizardStepAsync(component, session);
                                    return;
                                }
                            case VampireWizardAction.AttrDec:
                                {
                                    VampireAttributesDecision dec;
                                    lock (session.Gate)
                                    {
                                        dec = VampireAttributesResolver.Decrement(session.Draft, arg);
                                    }
                                    if (!dec.IsSuccess)
                                    {
                                        await component.FollowupEphemeralAsync("❌ " + dec.Message, delaySeconds: 3);
                                        return;
                                    }
                                    await ModifyCurrentWizardStepAsync(component, session);
                                    // Если декремент опустил атрибут ниже 4, и у этого
                                    // атрибута была выбрана специализация, она была
                                    // удалена из draft. Сообщаем игроку отдельным
                                    // ephemeral, чтобы он видел причину (правило
                                    // V20 стр. 101).
                                    if (dec.RemovedSpecialization != null)
                                    {
                                        await component.FollowupEphemeralAsync(
                                            $"⚠ Специализация параметра «{dec.RemovedSpecialization}» была удалена (значение упало ниже 4).",
                                            delaySeconds: 5);
                                    }
                                    return;
                                }
                            case VampireWizardAction.AttrMax:
                                {
                                    // П.11 фидбека 2026-10-25: «⏫ Макс.» — повторяем
                                    // Increment до первого отказа резолвера. Он же кодирует
                                    // и потолок атрибута, и остаток бюджета группы, а
                                    // неудачный Increment НЕ меняет draft — поэтому всё
                                    // накопленное до отказа и есть искомый максимум.
                                    int attrApplied = 0;
                                    string? attrFail = null;
                                    lock (session.Gate)
                                    {
                                        for (int i = 0; i < 13; i++)
                                        {
                                            var mdec = VampireAttributesResolver.Increment(session.Draft, arg);
                                            if (!mdec.IsSuccess)
                                            {
                                                attrFail = mdec.Message;
                                                break;
                                            }
                                            attrApplied++;
                                        }
                                    }
                                    if (attrApplied == 0)
                                    {
                                        await component.FollowupEphemeralAsync("⏫ Максимум уже достигнут: " + attrFail, delaySeconds: 4);
                                        return;
                                    }
                                    await ModifyCurrentWizardStepAsync(component, session);
                                    return;
                                }
                            case VampireWizardAction.AttrGroupSelect:
                                {
                                    // arg = текущая группа (контроль), выбор = новая группа.
                                    // Единый стиль с AbilityGroupSelect (Шаг 3): вместо
                                    // бывших кнопок «◀ Группа / Группа ▶» группа листается
                                    // SelectMenu; логика смены AttrPageIndex и сброс
                                    // AttrSelected — из старых кейсов AttrPageNext/Prev.
                                    var selection = component.Data.Values?.FirstOrDefault();
                                    if (string.IsNullOrEmpty(selection)
                                        || !System.Enum.TryParse<VampireAttributeGroup>(selection, out var newGroup))
                                    {
                                        await component.FollowupEphemeralAsync(
                                            $"⚠ Выбранная группа не распознана: {selection}", delaySeconds: 3);
                                        return;
                                    }
                                    lock (session.Gate)
                                    {
                                        session.AttrPageIndex = (int)newGroup;
                                        // Сбрасываем выбранный атрибут, если он не в новой группе.
                                        if (!string.IsNullOrEmpty(session.AttrSelected))
                                        {
                                            var grp = VampireAttributeCatalog.FindGroup(session.AttrSelected);
                                            if (!grp.HasValue || grp.Value != newGroup)
                                            {
                                                session.AttrSelected = null;
                                            }
                                        }
                                    }
                                    await ModifyCurrentWizardStepAsync(component, session);
                                    return;
                                }

                            // ── Шаг 4 «Преимущества» ───────────────────────────
                            // Кнопки ± для дисциплин / фактов / добродетелей.
                            // arg = имя параметра. Раньше падали в default с
                            // "Неизвестное действие с аргументом" (баг 11).
                            case VampireWizardAction.DisciplineInc:
                            case VampireWizardAction.DisciplineMax:
                            case VampireWizardAction.DisciplineDec:
                            case VampireWizardAction.BackgroundInc:
                            case VampireWizardAction.BackgroundMax:
                            case VampireWizardAction.BackgroundDec:
                            case VampireWizardAction.BackgroundRemove:
                            case VampireWizardAction.BackgroundRename:
                            case VampireWizardAction.VirtueInc:
                            case VampireWizardAction.VirtueMax:
                            case VampireWizardAction.VirtueDec:
                                {
                                    if (session.Step != VampireWizardStep.Advantages
                                        && session.Step != VampireWizardStep.FinishingTouches)
                                    {
                                        await component.FollowupEphemeralAsync(
                                            "⚠️ Эта кнопка доступна только на Шаге 4 (преимущества) или Шаге 5 (freebie).",
                                            delaySeconds: 3);
                                        return;
                                    }

                                    // Делегируем обработку в преимущественный
                                    // обработчик — он единый для обоих шагов
                                    // (Шаг 4 — обязательная трата, Шаг 5 — freebie).
                                    var dec = await HandleAdvArgButtonAsync(component, session, action, arg);
                                    if (dec == null)
                                    {
                                        // Метод сам отправил ответ и закрыл interaction.
                                        return;
                                    }
                                    var decision = dec.Value;
                                    if (!decision.IsSuccess)
                                    {
                                        await component.FollowupEphemeralAsync("❌ " + decision.Message, delaySeconds: 3);
                                        return;
                                    }
                                    await ModifyCurrentWizardStepAsync(component, session);
                                // Не выводим «обновлено» — ModifyAsync уже обновил экран,
                                // а ephemeral вызывает подпрыгивание DM.
                                return;
                            }

                            // ── Шаг 4.1 «Переименование дисциплины Каитифа» ─
                            // Открывает текстовый ввод: бот шлёт статическое
                            // сообщение в DM и ждёт ответа (как при AskAndStoreAsync).
                            // arg = имя переименовываемой дисциплины.
                            case VampireWizardAction.DisciplineRename:
                                {
                                    if (session.Step != VampireWizardStep.Advantages
                                        || session.AdvantagesSubStep != VampireWizardAdvantagesSubStep.Disciplines)
                                    {
                                        await component.FollowupEphemeralAsync(
                                            "⚠️ Переименовывать дисциплины можно только на Шаге 4.1.",
                                            delaySeconds: 3);
                                        return;
                                    }
                                    if (!VampireAdvantagesCatalog.IsCaitiff(session.Draft.Clan))
                                    {
                                        await component.FollowupEphemeralAsync(
                                            "⚠️ Переименовывать можно только дисциплины Каитифа.",
                                            delaySeconds: 3);
                                        return;
                                    }
                                    var disciplineName = arg;
                                    if (string.IsNullOrWhiteSpace(disciplineName))
                                    {
                                        await component.FollowupEphemeralAsync(
                                            "⚠️ Не указано имя переименовываемой дисциплины.",
                                            delaySeconds: 3);
                                        return;
                                    }
                                    // ВАЖНО: проверяем пул ДО открытия текстового ввода.
                                    // Rename пустого слота Каитифа тратит 1 очко из пула
                                    // (резолвер создаёт запись со значением 1 — это контракт UX).
                                    // Если пул уже исчерпан — открывать ввод нельзя: юзер введёт
                                    // имя, получит ошибку, а PendingDisciplineRename останется
                                    // заполненным и Шаг 4.1 залипнет до полного сброса.
                                    bool slotExists = session.Draft.Disciplines != null
                                        && session.Draft.Disciplines.ContainsKey(disciplineName);
                                    if (!slotExists
                                        && VampireAdvantagesResolver.TotalDisciplineSpent(session.Draft) + 1
                                            > VampireAdvantagesCatalog.DisciplinePool)
                                    {
                                        await component.FollowupEphemeralAsync(
                                            "❌ Пул дисциплин исчерпан — нельзя создать новую запись. " +
                                            "Сначала сбросьте одну из переименованных или переименуйте уже существующую.",
                                            delaySeconds: 5);
                                        return;
                                    }
                                    lock (session.Gate) { session.PendingDisciplineRename = disciplineName; }
                                    // Шлём обычное (НЕ эфемерное) сообщение-подсказку в DM.
                                    // Раньше сообщение приходило как ephemeral и исчезало
                                    // слишком быстро — игрок не успевал прочесть.
                                    // Обычное сообщение удалится автоматически после
                                    // корректного ответа (см. Program.cs: TryDeleteAskMessageAsync).
                                    try
                                    {
                                        var dmRename = await session.GetOrCreateDmChannelAsync(component.User);
                                        var askRename = await dmRename.SendMessageAsync(
                                            $"✏️ Введите новое имя для дисциплины «{disciplineName}» " +
                                            $"(например, `Анимализм`, `Прорицание`, `Воздействие`):\n\n" +
                                            "_(Ответьте текстом в этом же ЛС — я подставлю значение в черновик.)_");
                                        lock (session.Gate) { session.PendingAskMessageId = askRename.Id; }
                                    }
                                    catch (Exception ex)
                                    {
                                        BotLogger.Error(LogCategory.Discord, $"DisciplineRename: ask-msg: {ex.Message}");
                                    }
                                    // ModifyAsync in-place: обновляем UI, чтобы кнопка
                                    // «✎ Переименовать» заблокировалась с подписью
                                    // «Введите новое имя «...»» — защита от двойного нажатия
                                    // и визуальный сигнал, что ввод открыт.
                                    await ModifyCurrentWizardStepAsync(component, session);
                                    return;
                                }

                            default:
                                await component.FollowupEphemeralAsync("⚠️ Неизвестное действие с аргументом: " + action, delaySeconds: 3);
                                return;
                        }
                    }

    /// <summary>
    /// Обработка arg-action кнопок Шага 4 (дисциплины / факты / добродетели).
    /// На Шаге 4 — обязательная трата; на Шаге 5 — freebie.
    /// </summary>
    /// <returns>
    /// <c>null</c> — метод сам отправил ответ (например, для Remove/Rename,
    /// которые открывают текстовый ввод). Иначе — <see cref="VampireAdvantagesResolver.Decision"/>.
    /// </returns>
    private static async Task<VampireAdvantagesResolver.Decision?> HandleAdvArgButtonAsync(
        SocketMessageComponent component,
        VampireWizardSession session,
        VampireWizardAction action,
        string arg)
    {
        VampireAdvantagesResolver.Decision dec;
        switch (action)
        {
            case VampireWizardAction.DisciplineInc:
                lock (session.Gate)
                {
                    session.DisciplineSelected = arg;
                    dec = VampireAdvantagesResolver.IncrementDiscipline(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.DisciplineDec:
                lock (session.Gate)
                {
                    session.DisciplineSelected = arg;
                    dec = VampireAdvantagesResolver.DecrementDiscipline(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.BackgroundInc:
                lock (session.Gate)
                {
                    dec = VampireAdvantagesResolver.IncrementBackground(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.BackgroundDec:
                lock (session.Gate)
                {
                    dec = VampireAdvantagesResolver.DecrementBackground(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.BackgroundRemove:
                // Удаление факта — сразу применяется, без текстового ввода.
                lock (session.Gate)
                {
                    dec = VampireAdvantagesResolver.RemoveBackground(session.Draft, arg);
                }
                if (!dec.IsSuccess)
                {
                    await component.FollowupEphemeralAsync("❌ " + dec.Message, delaySeconds: 3);
                    return null;
                }
                await ModifyCurrentWizardStepAsync(component, session);
                return null;

            case VampireWizardAction.BackgroundRename:
                // Переименование открывает текстовый ввод. Сохраняем
                // «rename:{oldName}» в PendingBackgroundOp, и шлём статическое
                // ask-сообщение в DM (как AskAndStoreAsync для Шага 1).
                // НЕ FollowupEphemeral — ephemeral удаляется через секунду
                // и игрок не успевает ввести текст.
                session.PendingBackgroundOp = $"rename:{arg}";
                try
                {
                    var dmRename = await session.GetOrCreateDmChannelAsync(component.User);
                    var askRename = await dmRename.SendMessageAsync(
                        $"✏️ Введите новое имя для факта «{arg}»:\n\n" +
                        "_(Ответьте текстом в этом же ЛС — я подставлю значение в черновик.)_");
                    lock (session.Gate) { session.PendingAskMessageId = askRename.Id; }
                }
                catch (Exception ex)
                {
                    BotLogger.Error(LogCategory.Discord, $"BackgroundRename: ask-msg: {ex.Message}");
                }
                return null;

            case VampireWizardAction.VirtueInc:
                lock (session.Gate)
                {
                    dec = VampireAdvantagesResolver.IncrementVirtue(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.VirtueDec:
                lock (session.Gate)
                {
                    dec = VampireAdvantagesResolver.DecrementVirtue(session.Draft, arg);
                }
                return dec;

            case VampireWizardAction.DisciplineMax:
            case VampireWizardAction.BackgroundMax:
            case VampireWizardAction.VirtueMax:
                {
                    // П.11 фидбека 2026-10-25: «⏫ Макс.» — повторяем Increment
                    // до первого отказа резолвера (весь бюджет и потолки
                    // кодированы в нём); неудачный Increment НЕ меняет draft —
                    // накопленное до отказа и есть максимум.
                    int advApplied = 0;
                    string? advFail = null;
                    lock (session.Gate)
                    {
                        for (int i = 0; i < 13; i++)
                        {
                            var mdec = action switch
                            {
                                VampireWizardAction.DisciplineMax
                                    => VampireAdvantagesResolver.IncrementDiscipline(session.Draft, arg),
                                VampireWizardAction.BackgroundMax
                                    => VampireAdvantagesResolver.IncrementBackground(session.Draft, arg),
                                _ => VampireAdvantagesResolver.IncrementVirtue(session.Draft, arg),
                            };
                            if (!mdec.IsSuccess)
                            {
                                advFail = mdec.Message;
                                break;
                            }
                            advApplied++;
                        }
                    }
                    if (advApplied == 0)
                    {
                        await component.FollowupEphemeralAsync("⏫ Максимум уже достигнут: " + advFail, delaySeconds: 4);
                        return null;
                    }
                    if (action == VampireWizardAction.DisciplineMax)
                        session.DisciplineSelected = arg;
                    await ModifyCurrentWizardStepAsync(component, session);
                    return null;
                }

                        case VampireWizardAction.FinishingAddMerit:
                        case VampireWizardAction.FinishingAddFlaw:
                            {
                                // Шаг 5.1 — добавление каталожного Достоинства/Недостатка.
                                // arg = каноническое имя из каталога.
                                if (session.Step != VampireWizardStep.MeritsFlaws)
                                {
                                    await component.FollowupEphemeralAsync(
                                        "⚠️ Добавление ДиН доступно только на Шаге 5.1.", delaySeconds: 3);
                                    return null;
                                }
                                if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
                                {
                                    await component.FollowupEphemeralAsync(
                                        "🔒 Шаг 5 уже заморожен. Сначала вернитесь в редактирование листа (через «✏ Изменить» в черновике).",
                                        delaySeconds: 5);
                                    return null;
                                }
                                // Специальные значения arg "band:…"/"__clear_band__" от
                                // устаревших сообщений с band-фильтром и "__placeholder__"
                                // от заблокированного меню больше не являются пунктами
                                // каталога — фильтр заменён пагинацией блоками.
                                // Старые значения просто игнорируем (UI уже перерисован).
                                if (!string.IsNullOrEmpty(arg)
                                    && (arg.StartsWith("band:", StringComparison.Ordinal)
                                        || arg == "__clear_band__"
                                        || arg == "__placeholder__"))
                                {
                                    return null;
                                }
                                VampireMeritsFlawsResolver.Decision mfDec;
                                lock (session.Gate)
                                {
                                    mfDec = action == VampireWizardAction.FinishingAddMerit
                                        ? VampireMeritsFlawsResolver.AddMeritFromCatalog(session.Draft, arg)
                                        : VampireMeritsFlawsResolver.AddFlawFromCatalog(session.Draft, arg);
                                }
                                if (!mfDec.IsSuccess)
                                {
                                    await component.FollowupEphemeralAsync("❌ " + mfDec.Message, delaySeconds: 3);
                                    return null;
                                }
                                await ModifyCurrentWizardStepAsync(component, session);
                                return null;
                            }

                        default:
                return VampireAdvantagesResolver.Decision.Fail(
                    VampireAdvantagesResolver.Failure.UnknownField,
                    $"Неизвестное действие: {action}");
        }
    }

    private static async Task AskAndStoreAsync(
        SocketMessageComponent component,
        VampireWizardSession session,
        string field,
        string prompt)
    {
        // Сразу подтверждаем Discord-interaction, иначе на медленном DM
        // (новый канал, лагающий интернет) channel.SendMessageAsync ниже
        // не успевает за 3 секунды — interaction умирает с
        // 10062 Unknown interaction, а все нажатые за время блокировки
        // кнопки каскадом падают с TimeoutException.
        // DeferAsync с ephemeral:true — тихий ack, игрок ничего лишнего
        // в канале не видит (диалог идёт в DM через ask-сообщение ниже).
        try
        {
            if (!component.HasResponded)
                await component.DeferAsync(ephemeral: !component.IsDmInteraction());
        }
        catch
        {
            // Уже ответили другим путём — не критично.
        }

        // Один CreateDMChannelAsync на весь метод: и для удаления предыдущего
        // ask-сообщения, и для отправки нового. Раньше канал открывался дважды
        // подряд — на медленном DM это съедало 3-сек окно Discord и игрок
        // видел «Приложение не ответило вовремя».
        var channel = await session.GetOrCreateDmChannelAsync(component.User);

        // Если уже было открытое поле (с ask-msg и/или error-msg) —
        // удаляем их все, чтобы DM не пух при переключении между полями.
        await TryDeletePendingWizardMessagesAsync(channel, session);

        session.PendingField = field;
        // Шлём обычное (не эфемерное) сообщение-подсказку в DM. Оно будет
        // удалено, как только игрок даст корректный ответ (см. Program.cs:
        // TryDeleteAskMessageAsync). Если игрок нажмёт другую кнопку
        // раньше — следующий вызов AskAndStoreAsync перезапишет это сообщение.
        var ask = await channel.SendMessageAsync(
            prompt + "\n\n_(Ответьте текстом в этом же ЛС — я подставлю значение в черновик.)_");
        session.PendingAskMessageId = ask.Id;
    }

    /// <summary>
    /// Локальная копия <c>Program.TryDeleteAskMessageAsync</c> — вызывается
    /// из <see cref="AskAndStoreAsync"/> до отправки нового ask-сообщения.
    /// Удаляет прежний ask-плюс все накопившиеся сообщения об ошибках
    /// валидации, чтобы DM не пух при переключении между полями Concept.
    /// </summary>
    private static async Task TryDeletePendingWizardMessagesAsync(
        IDMChannel channel,
        VampireWizardSession session)
    {
        if (session.PendingAskMessageId is ulong askId)
        {
            session.PendingAskMessageId = null;
            try
            {
                var msg = await channel.GetMessageAsync(askId);
                if (msg is IUserMessage um)
                    await um.DeleteAsync();
            }
            catch
            {
                // Уже удалено / нет прав — игнор.
            }
        }

        if (session.PendingErrorMessageIds.Count > 0)
        {
            var ids = session.PendingErrorMessageIds.ToArray();
            session.PendingErrorMessageIds.Clear();
            foreach (var errId in ids)
            {
                try
                {
                    var msg = await channel.GetMessageAsync(errId);
                    if (msg is IUserMessage um)
                        await um.DeleteAsync();
                }
                catch
                {
                    // Уже удалено / нет прав — игнор.
                }
            }
        }
    }

    /// <summary>
    /// Проверка: можно ли выполнить кнопку <paramref name="action"/>, пока
    /// бот ждёт текстовый ввод для <c>session.PendingField</c>?
    /// </summary>
    /// <remarks>
    /// Разрешаем:
    /// <list type="bullet">
    ///   <item>любые кнопки Шага 1 «Концепция» (Set*/Clear*/SkipBio/ResetGeneration)
    ///   — игрок может захотеть сменить ожидаемое поле;</item>
    ///   <item>отмену (Cancel/ConfirmCancel) и ResumeWizard.</item>
    /// </list>
    /// Всё остальное (Next, BackTo*, кнопки Шагов 2-5) — запрещено: сначала
    /// нужно либо ввести значение, либо сменить поле.
    /// </remarks>
    private static bool IsAllowedWhilePendingField(VampireWizardAction action)
    {
        switch (action)
                {
                            // Шаг 1 — поля Концепции.
                            case VampireWizardAction.SetConcept:
            case VampireWizardAction.SetClan:
            case VampireWizardAction.SetNature:
            case VampireWizardAction.SetDemeanor:
            case VampireWizardAction.SetBio:
            case VampireWizardAction.SetSire:
            case VampireWizardAction.SetGeneration:
            case VampireWizardAction.ClearSire:
            case VampireWizardAction.ClearBio:
            case VampireWizardAction.ResetGeneration:
        // Навигация/отмена — всегда разрешены.
            case VampireWizardAction.Cancel:
            case VampireWizardAction.ConfirmCancel:
            case VampireWizardAction.ResumeWizard:
            // Справка по шагу — только чтение, разрешена и во время ввода.
            case VampireWizardAction.StepHelp:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Человекочитаемое имя поля визарда (для ephemeral-подсказки).
    /// </summary>
    private static string HumanFieldName(string field) => field switch
    {
        "concept"    => "Амплуа",
        "clan"       => "Клан",
        "nature"     => "Натура",
        "demeanor"   => "Маска",
        "bio"        => "Описание",
        "sire"       => "Сир",
        "generation" => "Поколение",
        _            => field,
    };

    /// <summary>
    /// Локальная правка внутри Шага 1: применить изменение draft'а,
    /// обновить DM-сообщение визарда на месте (ModifyAsync), а не delete+send,
    /// и подтвердить коротким ephemeral. Логика отличается от
    /// <see cref="RerenderWizardAsync"/> тем, что НЕ удаляет сообщение —
    /// иначе при серии Clear*/Reset*-правок DM пух бы дубликатами.
    /// </summary>
    private static async Task ApplyConceptStepEditAsync(
        SocketMessageComponent component,
        VampireWizardSession session)
    {
        try
        {
            ulong? msgId;
            lock (session.Gate) { msgId = session.DmMessageId; }
            if (!msgId.HasValue)
            {
                // Нет сохранённого id — fallback на полный ререндер.
                await RerenderWizardAsync(component, session);
                return;
            }
            var dm = await session.GetOrCreateDmChannelAsync(component.User);
            try
            {
                var msg = await dm.GetMessageAsync(msgId.Value);
                if (msg is IUserMessage um)
                {
                    var text = VampireCreateResolver.BuildConceptStatusMessage(session.Draft);
                    var components = VampireWizardComponents.BuildForConceptStep(session.Draft);
                    await um.ModifyAsync(m =>
                    {
                        m.Content = text;
                        m.Components = components;
                    });
                    return;
                }
            }
            catch
            {
                // Сообщение недоступно (404/403) — откатимся на полный ререндер.
            }
            await RerenderWizardAsync(component, session);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[WizardRerender] Шаг 1 (Концепция), Modify-fallback → полный ререндер failed: char={session.Draft.CharacterId.ToString("N")} {ex}");
        }
    }

    /// <summary>
    /// Отправить в DM контекстную справку по текущему шагу визарда (кнопка
    /// «ℹ️ Справка»). Основное сообщение визарда не трогаем — справка уходит
    /// ОТДЕЛЬНЫМ сообщением ниже, с кнопкой «✕ Закрыть» и автоудалением через
    /// <see cref="WizardMessageCleaner"/> (5 минут), чтобы личка не захламлялась.
    /// </summary>
    private static async Task SendStepHelpMessageAsync(
        SocketMessageComponent component,
        VampireWizardSession session)
    {
        // Шаг 4 разветвляется на 4.1/4.2/4.3 — контент и футер справки берём
        // из session.AdvantagesSubStep; draft нужен для блока «Ваши дисциплины».
        VampireCharacter? draft;
        VampireWizardAdvantagesSubStep advSub;
        ulong? openHelpId;
        lock (session.Gate)
        {
            draft = session.Draft;
            advSub = session.AdvantagesSubStep;

            // Тоггл: если справка уже открыта — второе нажатие закрывает ЕЁ ЖЕ
            // (удаляет сохранённое сообщение), а не открывает дубликат.
            openHelpId = session.StepHelpMessageId;
            session.StepHelpMessageId = null;
            session.MarkDirty();

            // Гонка двойного клика: отправка ещё в полёте — игнорируем этот клик.
            if (openHelpId == null && session.StepHelpSendInProgress) return;
            if (openHelpId == null) session.StepHelpSendInProgress = true;
        }

        if (openHelpId != null)
        {
            try
            {
                var openDm = await session.GetOrCreateDmChannelAsync(component.User);
                await openDm.DeleteMessageAsync(openHelpId.Value);
                BotLogger.Info(LogCategory.VtM,
                    $"[WizardStepHelp] Справка закрыта повторным нажатием (msg={openHelpId.Value}).");
                return;
            }
            catch (Exception closeEx)
            {
                // Сообщение уже удалено (игрок закрыл сам / автоудаление) —
                // открываем справку заново, чтобы кнопка не становилась «мёртвой».
                BotLogger.Info(LogCategory.VtM,
                    $"[WizardStepHelp] Открытая справка msg={openHelpId.Value} не удалена ({closeEx.GetType().Name}) — открываю заново.");
            }
            lock (session.Gate)
            {
                if (session.StepHelpSendInProgress) return;
                session.StepHelpSendInProgress = true;
            }
        }

        try
        {
            var help = VampireWizardStepHelp.BuildStepHelpEmbed(session.Step, draft, advSub);
            if (help == null)
            {
                await component.FollowupEphemeralAsync("ℹ️ Для этого шага справка недоступна.", delaySeconds: 3);
                return;
            }

            var dm = await session.GetOrCreateDmChannelAsync(component.User);
            var msg = await dm.SendMessageAsync(
                embed: help,
                components: VampireWizardStepHelp.BuildCloseComponents(draft!.CharacterId));
            WizardMessageCleaner.ScheduleAsync(msg, 300);

            // Запоминаем id справки + шаг (и подшаг Шага 4), на котором она открыта:
            // ReplaceAsync при переходе на другой шаг закроет её автоматически.
            lock (session.Gate)
            {
                session.StepHelpMessageId = msg.Id;
                session.StepHelpStep = session.Step;
                session.StepHelpSubStep = session.AdvantagesSubStep;
            }
            session.MarkDirty();

            BotLogger.Info(LogCategory.VtM,
                $"[WizardStepHelp] Отправлена справка по шагу {session.Step} (подшаг {advSub}) для character={draft.CharacterId.ToString("N")}.");
        }
        finally
        {
            lock (session.Gate) { session.StepHelpSendInProgress = false; }
        }
    }

    private static async Task RerenderWizardAsync(
        SocketMessageComponent component,
        VampireWizardSession session)
    {
        // Каждый RerenderWizardAsync — это удалить старое DM-сообщение
        // визарда и отправить свежее (см. VampireWizardDmHandler.ReplaceAsync).
        // Это даёт игроку «свежий верх» DM после текстовых вводов без
        // ручной прокрутки. Используйте только для ПЕРЕХОДОВ между шагами;
        // для локальных правок внутри шага — ModifyCurrentWizardStepAsync.
        try
        {
            var dm = await session.GetOrCreateDmChannelAsync(component.User);
            if (session.Step == VampireWizardStep.Attributes)
            {
                await VampireWizardDmHandler.RenderAttributesStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.Abilities)
            {
                await VampireWizardDmHandler.RenderAbilitiesStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.Advantages)
            {
                await RerenderAdvantagesAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.MeritsFlaws)
            {
                await VampireWizardDmHandler.RenderMeritsFlawsStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.FinishingTouches)
            {
                await VampireWizardDmHandler.RenderFinishingStepAsync(dm, session);
            }
            else
            {
                await VampireWizardDmHandler.RenderConceptStepAsync(dm, session);
            }
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[WizardRerender] Полный ререндер failed: step={session.Step} sub={session.AdvantagesSubStep} char={session.Draft.CharacterId.ToString("N")} {ex}");
        }
    }

    /// <summary>
    /// Локальная правка внутри текущего шага визарда: обновить DM-сообщение
    /// на месте через ModifyAsync (НЕ delete+send). DM не «прыгает» вверх,
    /// SelectMenu не сбрасывает выбор, контекст не теряется.
    /// </summary>
    /// <remarks>
    /// <para>Используется для ± атрибутов/способностей/дисциплин/добродетелей,
    /// выбора из SelectMenu, переключения страниц — то есть когда
    /// <c>session.Step</c> и <c>session.AdvantagesSubStep</c> НЕ меняются.</para>
    /// <para>Если сообщение недоступно (404/timeout) — fallback на полный
    /// ререндер через <see cref="RerenderWizardAsync"/>.</para>
    /// </remarks>
    private static async Task ModifyCurrentWizardStepAsync(
        SocketMessageComponent component,
        VampireWizardSession session)
    {
        try
        {
            var dm = await session.GetOrCreateDmChannelAsync(component.User);
            if (session.Step == VampireWizardStep.Attributes)
            {
                await VampireWizardDmHandler.ModifyAttributesStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.Abilities)
            {
                await VampireWizardDmHandler.ModifyAbilitiesStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.Advantages)
            {
                await ModifyCurrentAdvantagesSubStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.MeritsFlaws)
            {
                await VampireWizardDmHandler.ModifyMeritsFlawsStepAsync(dm, session);
            }
            else if (session.Step == VampireWizardStep.FinishingTouches)
            {
                await VampireWizardDmHandler.ModifyFinishingStepAsync(dm, session);
            }
            else
            {
                await VampireWizardDmHandler.ModifyConceptStepAsync(dm, session);
            }
        }
        catch (Exception ex)
        {
            // ModifyAsync упал — fallback на полный ререндер, чтобы игрок
            // не застрял на пустом/неактуальном экране.
            BotLogger.Warn(
                LogCategory.Discord,
                $"[WizardModify] ModifyCurrentWizardStepAsync failed: {ex.GetType().Name}: {ex.Message}. " +
                $"Fallback to RerenderWizardAsync.");
            await RerenderWizardAsync(component, session);
        }
    }

    /// <summary>
    /// Локальная правка текущего под-шага Шага 4 (ModifyAsync).
    /// </summary>
    private static async Task ModifyCurrentAdvantagesSubStepAsync(
        IDMChannel dm,
        VampireWizardSession session)
    {
        switch (session.AdvantagesSubStep)
        {
            case VampireWizardAdvantagesSubStep.Disciplines:
                await VampireWizardDmHandler.ModifyDisciplinesStepAsync(dm, session);
                return;
            case VampireWizardAdvantagesSubStep.Backgrounds:
                await VampireWizardDmHandler.ModifyBackgroundsStepAsync(dm, session);
                return;
            case VampireWizardAdvantagesSubStep.Virtues:
                await VampireWizardDmHandler.ModifyVirtuesStepAsync(dm, session);
                return;
        }
    }

    /// <summary>
    /// Перерисовать текущий под-шаг Шага 4 в DM (через
    /// <see cref="VampireWizardDmHandler.ReplaceAsync"/>: delete + send).
    /// </summary>
    private static async Task RerenderAdvantagesAsync(
        SocketMessageComponent component,
        VampireWizardSession session)
    {
        try
        {
            // Кеш канала из сессии вместо CreateDMChannelAsync — на медленном
            // DM открытие канала заново каждый раз съедало 3-сек окно Discord
            // и игрок видел «Приложение не ответило вовремя».
            var dm = await session.GetOrCreateDmChannelAsync(component.User);
            await RerenderAdvantagesAsync(dm, session);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[WizardRerender] Ререндер Шага 4 failed: sub={session.AdvantagesSubStep} char={session.Draft.CharacterId.ToString("N")} {ex}");
        }
    }

    /// <summary>
    /// Перерисовать под-шаг Шага 4 — без Component (безопасный внутренний
    /// вариант для повторного использования из RerenderWizardAsync).
    /// </summary>
    private static async Task RerenderAdvantagesAsync(IDMChannel dm, VampireWizardSession session)
    {
        switch (session.AdvantagesSubStep)
        {
            case VampireWizardAdvantagesSubStep.Disciplines:
                await VampireWizardDmHandler.RenderDisciplinesStepAsync(dm, session);
                return;
            case VampireWizardAdvantagesSubStep.Backgrounds:
                await VampireWizardDmHandler.RenderBackgroundsStepAsync(dm, session);
                return;
            case VampireWizardAdvantagesSubStep.Virtues:
                await VampireWizardDmHandler.RenderVirtuesStepAsync(dm, session);
                return;
        }
    }

    private async Task CommitDraftAsync(SocketMessageComponent component, VampireWizardSession session)
    {
        if (!component.GuildId.HasValue) return;
        var storage = await VampireStorageCache.GetAsync(component.GuildId.Value);
        await storage.UpsertDraftAsync(session.Draft);

        // Если у игрока ещё нет активного — ставим первый черновик активным.
        var registry = VampireActiveRegistry.Instance;
        var existing = registry.GetActiveCharacterId(component.GuildId.Value, component.User.Id);
        if (!existing.HasValue)
        {
            registry.SetActiveCharacterId(component.GuildId.Value, component.User.Id, session.Draft.CharacterId);
        }

        // Помечаем сессию грязной и сразу пишем на диск — чтобы sessions.json
        // не отставал от текущего состояния Draft. Без явного flush файл
        // обновляется только раз в N секунд (см. VampireWizardFlushLoopAsync),
        // и при крэше/ребуте между шагами игрок терял прогресс.
        session.MarkDirty();
        try
        {
            await session.FlushIfDirtyAsync();
        }
        catch (Exception ex)
        {
            // Persist — не критичный путь; основная логика уже отработала.
            BotLogger.Warn(LogCategory.VtM,
                $"CommitDraftAsync: не удалось сбросить sessions.json: {ex.Message}");
        }
    }

    private static VampireWizardSession? FindActiveSessionForUser(
        ulong userId, Guid characterId = default)
    {
        // Сравниваем по characterId из customId кнопки (2-я часть): у игрока может
        // быть активная сессия в нескольких гильдиях, и тогда GetByUser вернёт
        // «первую попавшуюся» — клики одной сессии попадут в другую.
        var byCharacter = VampireWizardRegistry.Instance.GetByCharacter(userId, characterId);
        if (byCharacter != null) return byCharacter;
        return VampireWizardRegistry.Instance.GetByUser(userId);
    }

    // ── Поиск по каталогу ДиН, Шаг 5.1 (п.7 фидбека 2026-10-24) ────────

    /// <summary>
    /// Кнопка «🔍 Поиск» на Шаге 5.1: открывает модалку с запросом.
    /// Модалку нельзя открыть после DeferAsync, поэтому метод вызывается
    /// из <c>Program.ProcessButtonAsync</c> ДО визард-диспатча и отвечает
    /// <c>RespondWithModalAsync</c> без defer (по образцу блока «Опыт»).
    /// </summary>
    public async Task HandleMeritFlawsSearchButtonAsync(SocketMessageComponent component)
    {
        await Task.Yield();
        if (!VampireMfSearchComponents.TryParseGuid(component.Data.CustomId, out var charId))
        {
            await component.RespondEphemeralAsync("⚠️ Не удалось разобрать кнопку поиска ДиН.", delaySeconds: 5);
            return;
        }

        var session = FindActiveSessionForUser(component.User.Id, charId);
        if (session == null)
        {
            await component.RespondEphemeralAsync(
                "❌ Сессия создания персонажа не найдена. " +
                "Запустите `/v_create` в канале заново.",
                delaySeconds: 5);
            return;
        }
        if (session.PendingField != null)
        {
            await component.RespondEphemeralAsync(
                $"⏳ Сначала введи значение для «{HumanFieldName(session.PendingField)}».",
                delaySeconds: 5);
            return;
        }
        if (session.Step != VampireWizardStep.MeritsFlaws)
        {
            await component.RespondEphemeralAsync("⚠️ Поиск ДиН доступен только на Шаге 5.1.", delaySeconds: 5);
            return;
        }
        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
        {
            await component.RespondEphemeralAsync(
                "🔒 Шаг 5 заморожен. Сначала вернись в редактирование листа («✏ Изменить» в черновике).",
                delaySeconds: 5);
            return;
        }

        // Модальное окно само подтверждает interaction — defer не нужен.
        await component.RespondWithModalAsync(
            VampireMfSearchComponents.BuildSearchModal(session.Draft.CharacterId));
    }

    /// <summary>
    /// Сабмит модалки поиска ДиН: ищем по каталогу Достоинств и Недостатков
    /// (вхождения в имя и описание, без учёта регистра), результат — ephemeral
    /// SelectMenu (до 25 опций). Выбор пункта добавляет его в draft тем же
    /// резолвером, что и каталог Шага 5.1.
    /// </summary>
    public async Task HandleMeritFlawsSearchModalAsync(SocketModal modal)
    {
        if (!VampireMfSearchComponents.TryParseSegment(
                modal.Data.CustomId, VampireMfSearchComponents.ModalSegment, out var charId))
        {
            await modal.RespondTransientAsync("⚠️ Не удалось разобрать модалку поиска ДиН.", delaySeconds: 5);
            return;
        }

        var session = FindActiveSessionForUser(modal.User.Id, charId);
        if (session == null)
        {
            await modal.RespondTransientAsync(
                "❌ Сессия создания персонажа не найдена. " +
                "Запустите `/v_create` в канале заново.",
                delaySeconds: 5);
            return;
        }
        if (session.PendingField != null)
        {
            await modal.RespondTransientAsync(
                $"⏳ Сначала введи значение для «{HumanFieldName(session.PendingField)}».",
                delaySeconds: 5);
            return;
        }
        if (session.Step != VampireWizardStep.MeritsFlaws)
        {
            await modal.RespondTransientAsync(
                "⚠️ Поиск ДиН доступен только на Шаге 5.1.",
                delaySeconds: 5);
            return;
        }
        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
        {
            await modal.RespondTransientAsync(
                "🔒 Шаг 5 заморожен. Сначала вернись в редактирование листа («✏ Изменить» в черновике).",
                delaySeconds: 5);
            return;
        }

        var query = VampireMfSearchComponents.ReadQuery(modal);
        if (string.IsNullOrWhiteSpace(query))
        {
            await modal.RespondTransientAsync(
                "🔍 Пустой запрос — введи слово (например: «хакер», «Здоровье», «Обаяние»).",
                delaySeconds: 5);
            return;
        }

        // Совпадения по имени приоритетнее совпадений по описанию;
        // внутри групп — короче имя выше (ближе к запросу).
        List<(string Kind, string Name, int Cost, string Category, string Description, bool NameHit)> matches = new();
        if (query.Length <= 2)
        {
            // Слишком короткий запрос: ищем только по началу имени — иначе
            // 1–2 буквы дают «все подряд» и пользы от поиска нет.
            matches.AddRange(CollectMfMatches(merits: true, query, byPrefixOnly: true));
            matches.AddRange(CollectMfMatches(merits: false, query, byPrefixOnly: true));
        }
        else
        {
            matches.AddRange(CollectMfMatches(merits: true, query, byPrefixOnly: false));
            matches.AddRange(CollectMfMatches(merits: false, query, byPrefixOnly: false));
        }

        if (matches.Count == 0)
        {
            await modal.RespondTransientAsync(
                $"🔍 По запросу «{query}» ничего не найдено в каталоге ДиН. Попробуй другое слово.",
                delaySeconds: 5);
            return;
        }

        var ordered = matches
            .OrderBy(m => m.NameHit ? 0 : 1)
            .ThenBy(m => m.Name.Length)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Take(VampireMfSearchComponents.MaxOptions)
            .ToList();

        var menu = new SelectMenuBuilder()
            .WithCustomId(VampireMfSearchComponents.BuildPickCustomId(session.Draft.CharacterId))
            .WithPlaceholder("Выбери ДиН из найденных");
        foreach (var m in ordered)
        {
            var kindLabel = m.Kind == "merit" ? "Достоинство" : "Недостаток";
            var costLabel = m.Kind == "merit" ? $"цена {m.Cost} б.п." : $"возврат {m.Cost} б.п.";
            var label = $"{m.Name} — {kindLabel}, {costLabel}";
            if (label.Length > 100) label = label[..99] + "…";
            var desc = $"{m.Category}: {m.Description}".Trim();
            if (string.IsNullOrWhiteSpace(desc)) desc = kindLabel;
            if (desc.Length > 100) desc = desc[..99] + "…";
            menu.AddOption(label, $"{m.Kind}:{m.Name}", desc);
        }

        var components = new ComponentBuilder().WithSelectMenu(menu).Build();
        // Результат поиска ДиН: всегда ephemeral и БЕЗ таймера автоудаления —
        // игрок сам его закроет (решение владельца 2026-11-02). В гильдии
        // ephemeral не мешает остальным, а меню остаётся активным, пока игрок
        // не выберет пункт.
        await modal.RespondAsync(
            $"🔍 «{query}» — найдено {ordered.Count}. Выбери пункт — добавлю в ДиН:",
            components: components,
            ephemeral: true);
    }

    /// <summary>
    /// Выбор пункта из результатов поиска ДиН: показывает ephemeral-карточку
    /// («что это такое») с ОДНОЙ из двух кнопок — «➕ Добавить» (если пункта нет
    /// в персонаже) или «➖ Удалить» (если есть); для поколенческого авто-недостатка
    /// кнопок нет. Саму операцию выполняет кнопка карточки
    /// (<see cref="HandleMfSearchCardButtonAsync"/>) тем же резолвером, что и каталог
    /// Шага 5.1. Решение владельца 2026-11-02.
    /// </summary>
    /// <remarks>
    /// Карточка — ephemeral-ответ БЕЗ таймера автоудаления (игрок закроет сам).
    /// Пункт карточки фиксируется в сессии (<c>MfCardHash/MfCardKind/MfCardName</c>):
    /// кнопка карточки валидна, пока не открыта другая.
    /// </remarks>
    public async Task HandleMeritFlawsSearchPickAsync(SocketMessageComponent component)
    {
        await Task.Yield();
        if (!VampireMfSearchComponents.TryParseSegment(
                component.Data.CustomId, VampireMfSearchComponents.PickSegment, out var charId))
        {
            await AckPickAsync(component, "⚠️ Не удалось разобрать меню результата поиска ДиН.");
            return;
        }

        var session = FindActiveSessionForUser(component.User.Id, charId);
        if (session == null)
        {
            await AckPickAsync(
                component,
                "❌ Сессия создания персонажа не найдена. " +
                "Запустите `/v_create` в канале заново.");
            return;
        }
        if (session.PendingField != null)
        {
            await AckPickAsync(
                component,
                $"⏳ Сначала введи значение для «{HumanFieldName(session.PendingField)}».");
            return;
        }
        if (session.Step != VampireWizardStep.MeritsFlaws)
        {
            await AckPickAsync(component, "⚠️ Добавление ДиН доступно только на Шаге 5.1.");
            return;
        }
        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
        {
            await AckPickAsync(
                component,
                "🔒 Шаг 5 уже заморожен. Сначала вернитесь в редактирование листа (через «✏ Изменить» в черновике).");
            return;
        }

        // Тихий ack: дальше всё через FollowupAsync (по образцу
        // HandleVampireWizardFinishingAddMfAsync — двойной defer запрещён Discord).
        bool interactionAlive = component.HasResponded;
        if (!interactionAlive)
        {
            try
            {
                await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            }
            catch (Discord.Net.HttpException dex)
                when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                      || dex.Message.Contains("Unknown interaction", StringComparison.OrdinalIgnoreCase))
            {
                BotLogger.Warn(LogCategory.Discord,
                    $"[MfSearchPick] DeferAsync упал ({dex.HttpCode} {dex.Message}) — продолжаем без ack.");
            }
            catch (System.TimeoutException)
            {
                BotLogger.Warn(LogCategory.Discord,
                    "[MfSearchPick] DeferAsync тайм-аут (>3s) — продолжаем без ack.");
            }
        }

        var picked = component.Data.Values?.FirstOrDefault();
        if (string.IsNullOrEmpty(picked))
        {
            await AckPickAsync(component, "⚠️ Пункт не выбран.");
            return;
        }
        var sep = picked.IndexOf(':');
        if (sep <= 0)
        {
            await AckPickAsync(
                component,
                "⚠️ Не удалось определить тип пункта (Достоинство/Недостаток). Попробуй поиск заново.");
            return;
        }
        var kind = picked[..sep];
        var name = picked[(sep + 1)..];
        if (kind != "merit" && kind != "flaw")
        {
            await AckPickAsync(
                component,
                "⚠️ Не удалось определить тип пункта (Достоинство/Недостаток). Попробуй поиск заново.");
            return;
        }

        // Каноническое имя и запись каталога (для цены/категории/описания карточки).
        string canonical;
        if (kind == "merit")
            canonical = VampireMeritsFlawsCatalog.FindMerit(name)?.Name ?? string.Empty;
        else
            canonical = VampireMeritsFlawsCatalog.FindFlaw(name)?.Name ?? string.Empty;
        if (string.IsNullOrEmpty(canonical))
        {
            await AckPickAsync(component, $"⚠️ «{name}» не найдено в каталоге ДиН. Попробуй поиск заново.");
            return;
        }

        bool isAuto;
        bool has;
        lock (session.Gate)
        {
            isAuto = kind == "flaw"
                     && VampireMeritsFlawsResolver.AutoWeakBloodFlawName(session.Draft) == canonical;
            has = kind == "merit"
                ? (session.Draft.Merits?.ContainsKey(canonical) ?? false)
                : (session.Draft.Flaws?.ContainsKey(canonical) ?? false);
            // Карточка фиксируется в сессии: кнопка валидна, пока не открыта другая.
            session.MfCardHash = VampireMfSearchComponents.BuildItemHash(canonical);
            session.MfCardKind = kind;
            session.MfCardName = canonical;
        }

        var status = isAuto
            ? "назначено автоматически полем «Поколение» (Шаг 1) — снимается/заменяется сменой поколения"
            : has ? "уже есть в персонаже" : "пока нет в персонаже";

        var eb = BuildMfSearchCardEmbed(kind, canonical, status);
        ComponentBuilder? cb = null;
        if (!isAuto)
        {
            cb = new ComponentBuilder();
            if (has)
            {
                cb.WithButton("➖ Удалить",
                    VampireMfSearchComponents.BuildCardCustomId(
                        charId, VampireMfSearchComponents.CardRemoveAction, canonical),
                    ButtonStyle.Danger);
            }
            else
            {
                cb.WithButton("➕ Добавить",
                    VampireMfSearchComponents.BuildCardCustomId(
                        charId, VampireMfSearchComponents.CardAddAction, canonical),
                    ButtonStyle.Success);
            }
        }

        await AckCardAsync(component, eb.Build(), cb?.Build());
    }

    /// <summary>
    /// Кнопка на карточке mfsearch («➕ Добавить» / «➖ Удалить»): выполняет операцию
    /// тем же резолвером, что и каталог Шага 5.1, снимает кнопки с карточки, ставит
    /// итог в её статус и перерисовывает Шаг 5.1. Отказ резолвера — ephemeral-сообщение
    /// без таймера; карточка остаётся с кнопками (можно поправить и повторить).
    /// </summary>
    public async Task HandleMfSearchCardButtonAsync(SocketMessageComponent component)
    {
        await Task.Yield();
        if (!VampireMfSearchComponents.TryParseCard(
                component.Data.CustomId, out var charId, out var action, out var itemHash))
        {
            await AckPickAsync(component, "⚠️ Не удалось разобрать кнопку карточки ДиН.");
            return;
        }

        var session = FindActiveSessionForUser(component.User.Id, charId);
        if (session == null)
        {
            await AckPickAsync(
                component,
                "❌ Сессия создания персонажа не найдена. " +
                "Запустите `/v_create` в канале заново.");
            return;
        }
        if (session.PendingField != null)
        {
            await AckPickAsync(
                component,
                $"⏳ Сначала введи значение для «{HumanFieldName(session.PendingField)}».");
            return;
        }
        if (session.Step != VampireWizardStep.MeritsFlaws)
        {
            await AckPickAsync(component, "⚠️ Изменение ДиН доступно только на Шаге 5.1.");
            return;
        }
        if (VampireFinishingResolver.IsStep5Finalized(session.Draft))
        {
            await AckPickAsync(
                component,
                "🔒 Шаг 5 уже заморожен. Сначала вернитесь в редактирование листа (через «✏ Изменить» в черновике).");
            return;
        }

        string? kind;
        string? name;
        bool stale;
        lock (session.Gate)
        {
            stale = session.MfCardHash == null
                    || !string.Equals(session.MfCardHash, itemHash, StringComparison.Ordinal);
            kind = session.MfCardKind;
            name = session.MfCardName;
        }
        if (stale)
        {
            await AckPickAsync(
                component,
                "⚠️ Карточка устарела — пункт уже был изменён или открыта другая карточка. Повторите поиск.");
            return;
        }
        if (kind == null || name == null)
        {
            await AckPickAsync(component, "⚠️ Пункт карточки не определён. Повторите поиск.");
            return;
        }

        bool add = action == VampireMfSearchComponents.CardAddAction;
        VampireMeritsFlawsResolver.Decision mfDec;
        lock (session.Gate)
        {
            mfDec = kind == "merit"
                ? (add
                    ? VampireMeritsFlawsResolver.AddMeritFromCatalog(session.Draft, name)
                    : VampireMeritsFlawsResolver.RemoveMerit(session.Draft, name))
                : (add
                    ? VampireMeritsFlawsResolver.AddFlawFromCatalog(session.Draft, name)
                    : VampireMeritsFlawsResolver.RemoveFlaw(session.Draft, name));
        }
        if (!mfDec.IsSuccess)
        {
            await AckPickAsync(component, "❌ " + mfDec.Message);
            return;
        }

        // Успех: обновляем карточку — снимаем кнопки, итог в поле «Статус».
        // UpdateAsync и есть ответ interaction'а (defer не нужен).
        string status = (add ? "✅ " : "🗑 ") + mfDec.Message;
        try
        {
            await component.UpdateAsync(m =>
            {
                m.Embed = BuildMfSearchCardEmbed(kind, name!, status).Build();
                m.Components = new ComponentBuilder().Build();
            });
        }
        catch (System.TimeoutException)
        {
            BotLogger.Warn(LogCategory.Discord,
                "[MfSearchCard] UpdateAsync тайм-аут (>3s) — карточка не обновлена.");
        }
        catch (Discord.Net.HttpException dex)
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[MfSearchCard] UpdateAsync упал ({dex.HttpCode} {dex.Message}).");
        }
        await ModifyCurrentWizardStepAsync(component, session);
    }

    /// <summary>
    /// Отправить ephemeral-карточку ДиН (БЕЗ таймера автоудаления — игрок закроет сам).
    /// FollowupAsync после defer, RespondAsync до; протухший interaction — тихий пропуск.
    /// </summary>
    private static async Task AckCardAsync(
        SocketMessageComponent component, Embed embed, MessageComponent? components)
    {
        try
        {
            if (component.HasResponded)
                await component.FollowupAsync(embed: embed, components: components, ephemeral: true);
            else
                await component.RespondAsync(embed: embed, components: components, ephemeral: true);
        }
        catch (System.TimeoutException)
        {
            BotLogger.Warn(LogCategory.System,
                "[MfSearchPick] AckCardAsync: тайм-аут Discord (>3s) — карточка не отправлена.");
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                  || dex.Message.Contains("Unknown interaction", StringComparison.OrdinalIgnoreCase))
        {
            BotLogger.Warn(LogCategory.System,
                $"[MfSearchPick] AckCardAsync: взаимодействие истекло ({dex.HttpCode}) — карточка не отправлена.");
        }
        catch (System.InvalidOperationException ioEx)
        {
            // FollowupAsync после неудавшегося Defer — тихо пропускаем.
            BotLogger.Warn(LogCategory.System,
                $"[MfSearchPick] AckCardAsync: {ioEx.GetType().Name}: {ioEx.Message}");
        }
    }

    /// <summary>
    /// Embed карточки выбранного в mfsearch пункта: имя в заголовке, тип/цена в
    /// полях, описание каталога телом, статус — последним полем.
    /// </summary>
    private static EmbedBuilder BuildMfSearchCardEmbed(string kind, string canonicalName, string status)
    {
        string typeName, category, description, priceLine;
        int cost;
        if (kind == "merit")
        {
            var e = VampireMeritsFlawsCatalog.FindMerit(canonicalName);
            typeName = "Достоинство";
            category = e?.Category ?? "—";
            cost = e?.Cost ?? 0;
            priceLine = $"{cost} б.п. (тратятся свободные пункты Шага 5.2)";
            description = e?.Description ?? "Описание отсутствует в каталоге.";
        }
        else
        {
            var e = VampireMeritsFlawsCatalog.FindFlaw(canonicalName);
            typeName = "Недостаток";
            category = e?.Category ?? "—";
            cost = e?.Cost ?? 0;
            priceLine = $"+{cost} б.п. (возврат к пулу свободных пунктов Шага 5.2)";
            description = e?.Description ?? "Описание отсутствует в каталоге.";
        }
        if (description.Length > 1500) description = description[..1497] + "…";
        return new EmbedBuilder()
            .WithTitle(canonicalName)
            .WithColor(kind == "merit" ? Discord.Color.Green : Discord.Color.DarkRed)
            .WithDescription(description)
            .AddField("Тип", $"{typeName} · {category}", inline: true)
            .AddField("Цена", priceLine, inline: true)
            .AddField("Статус", status, inline: false)
            .WithFooter("Поиск ДиН · Шаг 5.1");
    }

    /// <summary>
    /// Ответ на выбор пункта в меню результатов поиска ДиН: всегда ephemeral
    /// и БЕЗ таймера автоудаления — игрок сам его закроет (решение владельца
    /// 2026-11-02). Если взаимодействие уже протухло (Defer упал) — тихо
    /// пропускаем: шаг всё равно перерисован через DM, а «висячего» ответа
    /// не будет.
    /// </summary>
    private static async Task AckPickAsync(SocketMessageComponent component, string text)
    {
        try
        {
            if (component.HasResponded)
            {
                await component.FollowupAsync(text, ephemeral: true);
            }
            else
            {
                await component.RespondAsync(text, ephemeral: true);
            }
        }
        catch (System.TimeoutException)
        {
            BotLogger.Warn(LogCategory.System,
                "[MfSearchPick] AckPickAsync: тайм-аут Discord (>3s) — ответ не отправлен.");
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                  || dex.Message.Contains("Unknown interaction", StringComparison.OrdinalIgnoreCase))
        {
            BotLogger.Warn(LogCategory.System,
                $"[MfSearchPick] AckPickAsync: взаимодействие истекло ({dex.HttpCode}) — ответ не отправлен.");
        }
        catch (System.InvalidOperationException ioEx)
        {
            // FollowupAsync после неудавшегося Defer — тихо пропускаем.
            BotLogger.Warn(LogCategory.System,
                $"[MfSearchPick] AckPickAsync: {ioEx.GetType().Name}: {ioEx.Message}");
        }
    }

    /// <summary>
    /// Собрать совпадения по одному разделу каталога (merits/flaws):
    /// приоритет у вхождений в имя, затем — в описание.
    /// </summary>
    private static List<(string Kind, string Name, int Cost, string Category, string Description, bool NameHit)>
        CollectMfMatches(bool merits, string query, bool byPrefixOnly)
    {
        var result = new List<(string, string, int, string, string, bool)>();
        var entries = merits
            ? VampireMeritsFlawsCatalog.Merits.Select(e => (e.Name, e.Cost, e.Category, e.Description))
            : VampireMeritsFlawsCatalog.Flaws.Select(e => (e.Name, e.Cost, e.Category, e.Description));
        foreach (var (name, cost, category, description) in entries)
        {
            bool nameHit = byPrefixOnly
                ? name.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                : name.Contains(query, StringComparison.OrdinalIgnoreCase);
            bool descHit = !byPrefixOnly &&
                !string.IsNullOrWhiteSpace(description) &&
                description.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!nameHit && !descHit) continue;
            result.Add((merits ? "merit" : "flaw", name, cost, category, description, nameHit));
        }
        return result;
    }

    /// <summary>
    /// Обработка нажатия на кнопки Grant/Spend опыта (Roadmap #34).
    /// Открывает модалку с полем «Количество».
    /// </summary>
    public Task HandleExperienceButtonAsync(SocketMessageComponent component) => _experience.HandleExperienceButtonAsync(component);

    /// <summary>
    /// Обработка нажатий кнопок блока «Описание» (vtm_desc:*).
    /// </summary>
    public Task HandleDescriptionButtonAsync(SocketMessageComponent component) => _description.HandleDescriptionButtonAsync(component);

    /// <summary>
    /// Обработка нажатий кнопок блока «Мораль» (Roadmap #37):
    /// осталась «Проверка совести»; расстройства — в /v_derangements.
    /// </summary>
    public Task HandleMoralityButtonAsync(SocketMessageComponent component) => _morality.HandleMoralityButtonAsync(component);

    /// <summary>
    /// Обработка кнопок блока «Воля» (vtm_will:*).
    /// Потратить 1 пункт воли (spend) или восстановить 1 (restore).
    /// V20 стр. 116: 1 пункт воли = +1 к одному повторному броску, либо
    /// автоматический успех при сопротивлении ярости/ротшреку, либо
    /// «игнорирование повреждений» (бросок куба воли на каждое отменяемое).
    /// </summary>
    /// <remarks>
    /// <para>Текущий шаг — только обновляем запас пунктов воли. Бросок куба
    /// воли для «игнорирования повреждений» будет добавлен отдельной фичей.</para>
    /// </remarks>
    public async Task HandleWillpowerButtonAsync(SocketMessageComponent component)
    {
        if (!VampireWillpowerComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await component.RespondEphemeralAsync("⚠️ Не удалось разобрать кнопку воли.");
            return;
        }
        // Лист с кнопками публикуется и в DM (через /v_send).
        // В DM component.GuildId == null — резолвим гильду через helper.
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await component.RespondEphemeralAsync("⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await component.RespondEphemeralAsync("❌ Чарник не найден.");
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await component.RespondEphemeralAsync("⚠️ Только владелец чарника может менять волю.");
            return;
        }

#pragma warning disable CS0618 // WillpowerPoints устарело для листа, но используется runtime-кнопкой.
        character.EnsureWillpowerPointsValid();
        // П.6 баг-репорта: потолок воли = Смелость + WillpowerBonus (кэп 1..10),
        // а не устаревшее поле Willpower (по умолчанию 5).
        var ceiling = VampireFinishingResolver.ComputeWillpower(character);
        var current = character.WillpowerPoints;

        switch (action)
        {
            case WillpowerAction.SpendOne:
                if (current <= 0)
                {
                    await component.RespondEphemeralAsync("ℹ️ Нечего тратить — запас воли пуст.");
                    return;
                }
                // DeferAsync ДО sync — иначе sync с открытыми DM-блоками + UpsertAsync
                // на медленном канале уходят за 3 сек и interaction падает с
                // «Приложение не отвечает» (баг 13/14: кнопка работает через раз).
                if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                character.WillpowerPoints = current - 1;
                await storage.UpsertAsync(character);
                // Раньше использовался RequestDebounceAsync (1.5 с задержка) — из-за
                // неё embed блока «Воля» успевал отстать от ephemeral-ответа, и игрок
                // видел «Потрачено, остаток 4/5», а в embed всё ещё 5/5 (баг 5).
                // Сейчас синхронизируем лист и DM-блоки СРАЗУ, без debounce —
                // игрок увидит обновлённый блок вместе с ephemeral-подтверждением.
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    resolvedGuildId, charId, component.User.Id);
                await component.FollowupEphemeralAsync(
                    $"✅ Потрачен 1 пункт воли. Остаток: **{character.WillpowerPoints}** / {ceiling}.", delaySeconds: 3);
                return;

            case WillpowerAction.RestoreOne:
                if (current >= ceiling)
                {
                    await component.FollowupEphemeralAsync(
                        $"ℹ️ Запас воли уже полный: {current} / {ceiling}.", delaySeconds: 3);
                    return;
                }
                if (!component.HasResponded) await component.DeferAsync(ephemeral: !component.IsDmInteraction());
                character.WillpowerPoints = current + 1;
                await storage.UpsertAsync(character);
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    resolvedGuildId, charId, component.User.Id);
                await component.FollowupEphemeralAsync(
                    $"✅ Восстановлен 1 пункт воли. Запас: **{character.WillpowerPoints}** / {ceiling}.", delaySeconds: 3);
                return;

            default:
                await component.RespondEphemeralAsync("⚠️ Неизвестное действие воли.");
                return;
        }
#pragma warning restore CS0618
    }

    /// <summary>
    /// Обработка кнопок блока «Здоровье» (vtm_health:*).
    /// Нанесение урона (+1 ячейка) — V20 стр. 92 (печатная 304–305);
    /// залечивание «/», «✕», «■» — V5-модель лечения (испытания Крови),
    /// пробуждение (испытание Крови при пробуждении, V5 печатная 221) и
    /// охота (−1 Голод за нажатие, V5 печатная 212–214) — согласовано
    /// с владельцем 2026-10-17.
    /// </summary>
    public async Task HandleHealthButtonAsync(SocketMessageComponent component)
    {
        if (!VampireHealthComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await component.RespondEphemeralAsync("⚠️ Не удалось разобрать кнопку здоровья.");
            return;
        }

        // DeferAsync первым делом — sync пишет в Discord по сети и легко
        // уходит за 3 секунды, тогда без defer будет «Приложение не отвечает».
        bool deferred = false;
        try { await component.DeferAsync(ephemeral: !component.IsDmInteraction()); deferred = true; }
        catch { deferred = false; }

        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await SafeFollowup(component, deferred,
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await SafeFollowup(component, deferred, "❌ Чарник не найден.");
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await SafeFollowup(component, deferred, "⚠️ Только владелец чарника может менять здоровье.");
            return;
        }

        character.Health ??= new HealthState(7);
        var h = character.Health;

        switch (action)
        {
            case HealthAction.ApplyNonLethal:
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж мёртв.");
                    return;
                }
                h.ApplyNonLethal(1);
                break;
            case HealthAction.ApplyLethal:
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж уже мёртв.");
                    return;
                }
                h.ApplyLethal(1);
                break;
            case HealthAction.ApplyAggravated:
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж уже мёртв.");
                    return;
                }
                h.ApplyAggravated(1);
                break;
            case HealthAction.HealLegacy:
                await SafeFollowup(component, deferred,
                    "ℹ️ Кнопка «Лечение 1» заменена тремя кнопками залечивания — нажмите нужную из них.");
                return;
            case HealthAction.WakeUp:
            {
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж мёртв.");
                    return;
                }
                if (h.IsTorpor)
                {
                    await SafeFollowup(component, deferred,
                        "🛏 Персонаж уже в торпоре — выход из торпора решается по правилам торпора (без кнопки пробуждения).");
                    return;
                }
                var (wakeReport, wakeDie, wakeSuccess) = ApplyWakeUp(h, character);
                await storage.UpsertAsync(character);
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    resolvedGuildId, charId, component.User.Id);
                var wakeStatus = h.IsTorpor ? "🛏 Торпор." : "✅ Состояние обновлено.";

                // П.13 фидбека 2026-10-25 + фидбек 2026-11-16: пробуждение —
                // полноценное событие с испытанием Крови, кубик должен быть
                // нарисован ВНУТРИ embed (как в совести), а не текстом/файлом рядом.
                var wakeStrip = VampireDiceImageProvider.BuildStrip(
                    new[] { wakeDie }, Array.Empty<int>());
                var wakeEmbed = new EmbedBuilder()
                    .WithTitle("☀️ Пробуждение от дневного сна")
                    .WithDescription($"**{character.CharacterName}**\n{wakeReport}\n{wakeStatus}\n{VampireHealthEmbed.BuildHungerLine(character)}")
                    .WithColor(wakeSuccess ? VampireSheetEmbed.DefaultColor : Color.DarkOrange)
                    .WithFooter("V20/V5 · испытание Крови");
                if (wakeStrip is FileAttachment wakeStripFile)
                    wakeEmbed.WithImageUrl("attachment://" + wakeStripFile.FileName);
                var wakeResultEmbed = wakeEmbed.Build();

                // Публикация в канал VtM-бросков гильды (кнопки приходят из ЛС,
                // component.GuildId == null — гильду задаём через SetPendingGuildId).
                // Если канал не привязан — PublishAsync тихо вернёт false.
                if (resolvedGuildId > 0)
                {
                    VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
                    await VampireRollChannelPublisher.PublishAsync(
                        component, wakeResultEmbed, null,
                        wakeStrip is FileAttachment wf ? new[] { wf } : null);
                }

                // DM-ответ — дубликат embed с кубиком, транзитный (10 секунд,
                // решение владельца 2026-11-16); итог остаётся в канале бросков.
                await VampireDmReply.FollowupWithFileAsync(
                    component, deferred, wakeResultEmbed,
                    wakeStrip is FileAttachment wakeFile ? wakeFile : null);
                return;
            }
            case HealthAction.HuntFeed:
            {
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж мёртв.");
                    return;
                }
                if (h.IsTorpor)
                {
                    await SafeFollowup(component, deferred,
                        "🛏 Персонаж в торпоре — охотиться он не может.");
                    return;
                }
                var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
                if (hungerBefore <= 0)
                {
                    await SafeFollowup(component, deferred,
                        "ℹ️ Голод уже 0 — персонаж сыт, охота не требуется.");
                    return;
                }
                // Редизайн охоты (решение владельца 2026-11-17): кнопка открывает
                // выбор района → способ → бросок → сцена питья. Логика живёт в
                // VampireHuntCommands (customId vtm_hunt:*).
                await SafeFollowup(component, deferred,
                    $"🩸 **{character.CharacterName}** идёт на охоту (Голод: {hungerBefore}).\nВыбери район:",
                    components: VampireHuntComponents.BuildDistrictMenu(charId));
                return;
            }
            case HealthAction.HealNonLethal:
            case HealthAction.HealLethal:
            case HealthAction.HealAggravated:
            {
                if (h.IsDead)
                {
                    await SafeFollowup(component, deferred, "☠️ Персонаж мёртв — лечение невозможно.");
                    return;
                }
                if (h.IsTorpor)
                {
                    await SafeFollowup(component, deferred,
                        "🛏 Персонаж в торпоре — сначала пробуждение (кровь + проверка пробуждения). Залечивание кнопками недоступно.");
                    return;
                }
                var (healReport, proceed) = ApplyV5Heal(h, action, character);
                if (!proceed)
                {
                    await SafeFollowup(component, deferred, healReport);
                    return;
                }
                await storage.UpsertAsync(character);
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    resolvedGuildId, charId, component.User.Id);
                var healthStatus = h.IsDead ? "☠️ Окончательная смерть."
                    : h.IsTorpor ? "🛏 Торпор."
                    : h.IsIncapacitated ? "💀 При смерти."
                    : "✅ Состояние обновлено.";
                await SafeFollowup(component, deferred,
                    $"{healReport}\n{healthStatus}\n{VampireHealthEmbed.Build(character).Description}");
                return;
            }
            default:
                await SafeFollowup(component, deferred, "⚠️ Неизвестное действие здоровья.");
                return;
        }

        await storage.UpsertAsync(character);
        // В DM component.GuildId == null — используем уже резолвленную guildId.
        // Раньше был RequestDebounceAsync (1.5 с) — из-за этого embed блока
        // «Здоровье» в DM не успевал обновиться к моменту ответа (баг 8),
        // а тоггл-кнопка «Здоровье» в основном листе могла породить дубль
        // блока (баг 10). Используем немедленную синхронизацию.
        await VampireSyncHelper.RequestImmediateSyncAsync(
            resolvedGuildId, charId, component.User.Id);
        var status = h.IsDead ? "☠️ Окончательная смерть."
            : h.IsTorpor ? "🛏 Торпор."
            : h.IsIncapacitated ? "💀 При смерти."
            : "✅ Состояние обновлено.";
        await SafeFollowup(component, deferred,
            $"{status}\n{VampireHealthEmbed.Build(character).Description}");
    }

    /// <summary>
    /// Книжное заживление по согласованной V5-модели (2026-10-17):
    /// <list type="bullet">
    ///   <item>«/» — полный ход + 1 испытание Крови;</item>
    ///   <item>«✕» — полный ход + 2 испытания Крови;</item>
    ///   <item>«■» — 3 испытания Крови (книжный лимит «не чаще одного раза в
    ///   ночь» без механической проверки — на совести игрока и мастера).</item>
    /// </list>
    /// Уровень снимается независимо от результата испытаний (V5 печатная 218,
    /// 221); каждый провал → Голод +1. Переполнение Голода из «■»-залечивания
    /// → торпор без проверки ярости (V5 печатная 221); провал испытания при
    /// Голоде 5 из «/»/«✕» — проверка сопротивления голодной ярости, решает
    /// мастер (V5 печатная 219). Кровь (BloodPool) в лечении не участвует.
    /// Возвращает (текст-отчёт, выполнено); <c>proceed=false</c> — отказ.
    /// </summary>
    private static (string Report, bool Proceed) ApplyV5Heal(
        HealthState h, HealthAction action, VampireCharacter character)
    {
        if (action is not (HealthAction.HealNonLethal or HealthAction.HealLethal or HealthAction.HealAggravated))
            throw new ArgumentOutOfRangeException(nameof(action), action, "не действие залечивания");

        var (target, rouseCount) = action switch
        {
            HealthAction.HealNonLethal  => ("«/»", 1),
            HealthAction.HealLethal     => ("«✕»", 2),
            _                            => ("«■»", 3),
        };

        bool healed = action switch
        {
            HealthAction.HealNonLethal  => h.HealNonLethalCell(),
            HealthAction.HealLethal     => h.HealLethalCell(),
            _                             => h.HealAggravatedCell(),
        };
        if (!healed)
            return ($"ℹ️ Отметок {target} на шкале нет — лечить нечего.", false);

        var rng = new SystemRandomAdapter();
        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        var dice = new List<string>(rouseCount);
        var fails = 0;
        for (int i = 0; i < rouseCount; i++)
        {
            var (die, success) = VampireDicePool.RollRouseCheck(rng);
            dice.Add(success ? $"🎲 {die} — успех" : $"🎲 {die} — провал");
            if (!success) fails++;
        }

        var report = new List<string>
        {
            $"🩸 Залечен 1 уровень {target}. Тратится полный ход.",
            $"Испытания Крови: {string.Join(", ", dice)}.",
        };

        bool torpor = false;
        var hungerAfter = hungerBefore;
        if (action == HealthAction.HealAggravated)
        {
            if (hungerBefore + fails > VampireDicePool.MaxHunger)
            {
                // V5 печатная 221: переполнение Голода из тяжёлого заживления —
                // торпор, без проверки голодной ярости.
                torpor = true;
                report.Add("🛏 Испытания Крови выталкивают Голод выше 5 — персонаж впадает в ТОРПОР (без проверки ярости).");
            }
            else
            {
                hungerAfter = Math.Min(VampireDicePool.MaxHunger, hungerBefore + fails);
            }
            report.Add("⏰ «■»-залечивание — не чаще одного раза в ночь (на совести игрока и мастера).");
        }
        else if (fails > 0)
        {
            hungerAfter = Math.Min(VampireDicePool.MaxHunger, hungerBefore + fails);
        }

        if (torpor) h.EnterTorpor();
        character.Hunger = hungerAfter;
        if (hungerAfter != hungerBefore)
            report.Add($"Голод: **{hungerBefore} → {hungerAfter}** (+1 за провал испытания).");
        if (!torpor && fails > 0 && hungerAfter >= VampireDicePool.MaxHunger)
        {
            report.Add("⚠️ Голод 5 и провал испытания Крови — нужна проверка сопротивления голодной ярости (сложность по таблице стимулов, V5 печатная 219; решает мастер).");
        }
        return (string.Join("\n", report), true);
    }

    /// <summary>
    /// Пробуждение от дневного сна (V5 печатная ~221, «Пробуждение»):
    /// каждое пробуждение — испытание Крови (RollRouseCheck, 1d10 ≥ 6).
    /// Успех — Голод без изменений; провал → Голод +1; провал, когда Голод
    /// должен превысить 5, — НЕ голодная ярость, а сразу торпор
    /// (<see cref="HealthState.EnterTorpor"/>). Возвращает текст отчёта.
    /// </summary>
    private static (string Report, int Die, bool Success) ApplyWakeUp(HealthState h, VampireCharacter character)
    {
        var (die, success) = VampireDicePool.RollRouseCheck(new SystemRandomAdapter());
        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        if (success)
            return ($"☀️ Персонаж пробуждается от дневного сна. Испытание Крови: 🎲 {die} — успех. Голод остаётся {hungerBefore}.", die, success);
        if (hungerBefore >= VampireDicePool.MaxHunger)
        {
            // V5 печатная ~221: «Если он проваливает это испытание и из-за этого
            // значение Голода должно превысить 5 … вместо этого он впадает в торпор».
            h.EnterTorpor();
            return ($"🎲 {die} — провал. Голод должен превысить 5 — вместо голодной ярости персонаж впадает в ТОРПОР (V5 печатная 221).", die, success);
        }
        character.Hunger = hungerBefore + 1;
        return ($"☀️ Персонаж пробуждается от дневного сна. Испытание Крови: 🎲 {die} — провал. Голод: **{hungerBefore} → {hungerBefore + 1}** (+1 за провал испытания при пробуждении).", die, success);
    }

    /// <summary>
    /// Безопасный Followup после DeferAsync: если удалось задеферить —
    /// шлём сообщение; иначе (двойной defer / токен истёк) — молча проглатываем.
    /// В ЛС ответ транзитный — удаляется через 10 секунд (решение владельца
    /// 2026-11-16); в гильдовом канале остаётся ephemeral как раньше.
    /// </summary>
    private static async Task SafeFollowup(
        SocketMessageComponent component, bool deferred, string text,
        MessageComponent? components = null)
    {
        if (!deferred) return;
        await VampireDmReply.FollowupAsync(component, deferred, text, components);
    }

    /// <summary>
    /// Кнопки подтверждения заявки /v_stedit (блок D ST-инструментария).
    /// Подтверждение ПЕРЕСТРАИВАЕТ план на актуальном состоянии листа
    /// (состояние могло измениться с момента превью) и только потом применяет.
    /// <para>Результат (решение владельца 2026-10-29) редактирует НА МЕСТЕ это
    /// же ephemeral-сообщение: первое нажатие снимает кнопки (однократность),
    /// превью становится «⏳ Применяю…», а затем переписывается текстом
    /// результата «✅ …». Отдельных висящих сообщений с кнопками не остаётся.
    /// Механика — как в ephemeral-пагинации v_help (UpdateAsync →
    /// ModifyOriginalResponseAsync, проверено в проде).</para>
    /// </summary>
    public async Task HandleStEditButtonAsync(SocketMessageComponent component)
    {
        if (!VampireStEditComponents.TryParse(
            component.Data.CustomId, out var action, out var userId, out var charId))
        {
            await component.RespondEphemeralAsync("⚠️ Не удалось разобрать кнопку ST-правки.");
            return;
        }

        // Заявки лежат по ключу userId автора команды; ephemeral-сообщение
        // видно только ему, но проверкой закрываем и пересылку кнопок.
        if (component.User.Id != userId)
        {
            await component.RespondEphemeralAsync(
                "⚠️ Это подтверждение чужой заявки — своя появится после /v_stedit.");
            return;
        }

        if (action == "cancel")
        {
            VampireStEditPendingStore.Clear(component.User.Id);
            if (!await TrySettleAsync(component, "Отменено — заявка снята."))
            {
                bool deferred = false;
                try { await component.DeferAsync(ephemeral: !component.IsDmInteraction()); deferred = true; }
                catch { deferred = false; }
                await SafeFollowup(component, deferred, "Отменено — заявка снята.");
            }
            return;
        }

        // Подтверждение: забрать заявку (TTL 15 минут, тот же персонаж).
        var request = VampireStEditPendingStore.Take(component.User.Id, charId);
        if (request == null)
        {
            const string notFound =
                "⌛ Заявка не найдена — истекли 15 минут или уже подтверждена. Наберите /v_stedit заново.";
            if (!await TrySettleAsync(component, notFound))
            {
                bool deferred = false;
                try { await component.DeferAsync(ephemeral: !component.IsDmInteraction()); deferred = true; }
                catch { deferred = false; }
                await SafeFollowup(component, deferred, notFound);
            }
            return;
        }

        // Первый ACK правкой на месте: к моменту нажатия кнопки уже сняты и
        // превью временно превращается в «⏳ Применяю…». Дальше медленная
        // работа (GetAsync/ApplyAsync может длиться > 3 с) не рискует лимитом
        // Discord, а это же сообщение спокойно переписывается результатом.
        bool settled = await TrySettleAsync(component, "⏳ Применяю правку…");
        bool deferredFallback = false;
        if (!settled)
        {
            // Фолбэк (ephemeral-правка не прошла): старый путь — defer +
            // результат отдельным сообщением.
            try { await component.DeferAsync(ephemeral: !component.IsDmInteraction()); deferredFallback = true; }
            catch { deferredFallback = false; }
        }

        var storage = await VampireStorageCache.GetAsync(request.GuildId);
        var character = storage?.GetByCharacterId(request.CharacterId);
        if (storage == null || character == null)
        {
            await FinishAsync(component, settled, deferredFallback,
                "❌ Чарник не найден (удалён?).");
            return;
        }

        var error = VampireStEditService.Plan(request, character, out var plan);
        if (error != null || plan == null)
        {
            await FinishAsync(component, settled, deferredFallback,
                "⚠️ Состояние листа изменилось, правка больше не проходит:\n" + error);
            return;
        }

        var result = await VampireStEditService.ApplyAsync(
            request, component.User.Id, plan);
        await FinishAsync(component, settled, deferredFallback,
            result ?? "❌ Чарник не найден при применении.");
    }

    /// <summary>
    /// Переписать сообщение с кнопками на месте (ephemeral сохраняется):
    /// текст результата, embed превью снят, кнопки убраны. UpdateAsync
    /// заодно ACK-ит взаимодействие. false — не удалось (например, сообщение
    /// удалено) → вызывающий уходит в defer + followup.
    /// </summary>
    private static async Task<bool> TrySettleAsync(SocketMessageComponent component, string text)
    {
        try
        {
            await component.UpdateAsync(m =>
            {
                m.Content = text;
                m.Embed = null;
                m.Components = new ComponentBuilder().Build();
            });
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Финальный текст результата: обычно — правка на месте
    /// (ModifyOriginalResponseAsync после UpdateAsync-ACK);
    /// в фолбэке — отдельное сообщение после defer (как раньше).
    /// </summary>
    private static async Task FinishAsync(
        SocketMessageComponent component, bool settled, bool deferredFallback, string text)
    {
        if (!settled)
        {
            await SafeFollowup(component, deferredFallback, text);
            return;
        }
        try
        {
            await component.ModifyOriginalResponseAsync(m =>
            {
                m.Content = text;
                m.Embed = null;
                m.Components = new ComponentBuilder().Build();
            });
        }
        catch
        {
            // Редкий фолбэк: @original недоступен (сообщение удалено) —
            // отдельным сообщением: лучше так, чем потерять результат.
            try { await component.FollowupAsync(text, ephemeral: !component.IsDmInteraction()); }
            catch { /* и это не прошло — взаимодействие уже ACK-нуто */ }
        }
    }
}

/// <summary>
/// Публичные операции визарда, доступные из Program.cs (текстовый ввод).
/// </summary>
public static class VampireWizardCommands
{
    /// <summary>
    /// Имя «по умолчанию», если игрок не задал имя персонажа.
    /// Используется только в визарде как placeholder; настоящее имя
    /// обычно вводится перед финализацией листа.
    /// </summary>
    public const string DefaultCharacterName = "Тестовый вампир";

    /// <summary>Истина, если имя пустое или равно placeholder.</summary>
    public static bool IsDefaultCharacterName(VampireCharacter draft)
    {
        if (draft == null) return true;
        var n = (draft.CharacterName ?? "").Trim();
        return n.Length == 0
            || string.Equals(n, DefaultCharacterName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Публикация финального листа в DM и закрытие сессии.
    /// Вызывается из <c>Program.cs</c> после ввода имени и из
    /// <see cref="VampireCommands"/> при нажатии «💾 Сохранить»
    /// (когда имя уже задано).
    /// </summary>
    public static async Task PublishFinalSheetAsync(
        SocketUser user,
        VampireWizardSession session)
    {
        if (user == null || session == null) return;

        try
        {
            var dm = await user.CreateDMChannelAsync();
                // При финальной публикации лист сразу идёт с кнопками (как при
                // /v_send): «Описание / Воля / Здоровье / Клан / Мораль»
                // и второй ряд «Опыт» + «Ярость». Так игрок сможет сразу
                // взаимодействовать с листом — крутить волю, начислять опыт,
                // открывать описание.
            var storage = await VampireStorageCache.GetAsync(session.GuildId);

            // ── A + C: только что опубликованный персонаж автоматически
            // становится активным (предыдущий активный, если был,
            // автоматически замещается — это поведение реестра
            // VampireActiveRegistry по ключу playerId). Служебное сообщение
            // отправляем ДО листа: после завершения создания лист персонажа
            // должен оказаться самым последним сообщением в ЛС (п.3 баг-репорта).
            try
            {
                // Служебная фраза имеет смысл только если у игрока уже есть
                // ДРУГИЕ сохранённые персонажи. Считаем с исключением текущего
                // CharacterId: драфт мог быть УЖЕ сохранён в storage (п.27 —
                // сохранение сразу после ввода имени, а также загрузка аватарки),
                // и тогда наивный CountByPlayerId насчитывал бы и сам новый
                // драфт — на ПЕРВОМ персонаже фраза про «Активный персонаж»
                // появлялась зря (п.12 фидбека 2026-10-25). Первый персонаж
                // кнопки не получает (bug 34: показывается при числе ПРЕЖНИХ
                // персонажей > 1) — и «переключаться» не на что.
                var priorCharacters = storage.CountByPlayerIdExcluding(
                    session.PlayerId, session.Draft.CharacterId);
                VampireActiveRegistry.Instance.SetActiveCharacterId(
                    session.GuildId, session.PlayerId, session.Draft.CharacterId);
                if (priorCharacters > 0)
                {
                    var charName = string.IsNullOrWhiteSpace(session.Draft.CharacterName)
                        ? "персонаж"
                        : session.Draft.CharacterName;
                    await dm.SendMessageAsync(
                        $"Теперь можно переключать активного персонажа: сейчас активный — **{charName}**. " +
                        "Для смены нажмите кнопку «Активный персонаж» на другом листе персонажа.");
                }
            }
            catch (Exception activeEx)
            {
                // Некритично — активность уже установлена в реестре выше.
                BotLogger.Warn(LogCategory.Discord,
                    $"PublishFinalSheetAsync: не удалось отправить служебное сообщение об активности: {activeEx.Message}");
            }

            // При финальной публикации лист сразу идёт с кнопками (как при
            // /v_send): «Описание / Воля / Здоровье / Клан / Мораль»
            // и второй ряд «Опыт» + «Ярость». Так игрок сможет сразу
            // взаимодействовать с листом — крутить волю, начислять опыт,
            // открывать описание.
            var (showToggle, isActive) = VampireSheetComponents.ResolveActiveToggle(
                storage, session.GuildId, session.Draft);
            var msg = await dm.SendMessageAsync(
                embed: VampireSheetEmbed.Build(session.Draft),
                components: VampireSheetComponents.Build(
                    session.Draft,
                    showActiveToggle: showToggle,
                    isActive: isActive,
                    showExperienceButton: true,
                    showFrenzyButton: true,
                    showBlushButton: true,
                    guildId: session.GuildId));

                // Регистрируем лист в displayIndex — чтобы при будущих нажатиях
                // кнопок handler мог найти сообщение и обновить его.
                var displayIndex = new VampireDisplayIndex(session.GuildId);
                await displayIndex.LoadAsync();
                await displayIndex.RegisterAsync(
                    session.Draft.CharacterId.ToString("N"),
                    msg.Channel.Id,
                    msg.Id,
                    SheetMessageKind.DmSheetWithButtons);
                await displayIndex.SaveAsync();

                // «Канал листов персонажей» (vtm_sheet_channel): при финализации
                // публичная копия листа (без кнопок) публикуется в отдельный канал
                // и регистрируется как PublicSheet — глобальная синхронизация
                // дальше поддерживает её актуальной вместе с DM-копией.
                // Отказ канала листов не должен ломать финализацию.
                if (session.GuildId != 0)
                {
                    try
                    {
                        var publishedSheet = await VampireSheetChannelPublisher.PublishAsync(
                            session.GuildId, VampireSheetEmbed.Build(session.Draft));
                        if (publishedSheet.HasValue)
                        {
                            await displayIndex.RegisterAsync(
                                session.Draft.CharacterId.ToString("N"),
                                publishedSheet.Value.ChannelId,
                                publishedSheet.Value.MessageId,
                                SheetMessageKind.PublicSheet);
                            await displayIndex.SaveAsync();
                            BotLogger.Info(LogCategory.VtM,
                                $"[vtm-sheet-channel] Лист {session.Draft.CharacterId.ToString("N")} «{session.Draft.CharacterName}» опубликован в канале {publishedSheet.Value.ChannelId} (сообщение {publishedSheet.Value.MessageId}).");
                        }
                    }
                    catch (Exception sheetPubEx)
                    {
                        BotLogger.Warn(LogCategory.VtM,
                            $"PublishFinalSheetAsync: публикация в канал листов не удалась (не критично): {sheetPubEx.Message}");
                    }
                }

                                // Собрать HelpBundle и положить в HelpNotes draft'а
                                // (это сработает для кнопки ℹ️ Справка и для /v_help).
                                // П.6 фидбека: перед сборкой HelpNotes и Upsert подтягиваем
                                // запас воли к потолку (однократная инициализация через
                                // Ensure) — иначе в справку пишется легаси-дефолт 5/7.
                                session.Draft.EnsureWillpowerPointsValid();
                                session.Draft.HelpNotes = VampireHelpBundleBuilder.Build(session.Draft);
                                var helpStorage = await VampireStorageCache.GetAsync(session.GuildId);
                                if (helpStorage != null)
                                {
                                    await helpStorage.UpsertDraftAsync(session.Draft);
                                    // Сразу пишем на диск: до этого изменения жили только
                                    // в RAM, и при рестарте бота персонаж терялся.
                                    // Wizard-сессия (sessions.json) и сторадж (characters_*.json)
                                    // — независимые файлы: первый пишется flush-loop'ом
                                    // визарда, второй — здесь вручную.
                                    await helpStorage.SaveAsync();
                                }

                                // Опубликовать embed справки отдельным сообщением под листом —
                                // пользователь может «листать» разделы через SelectMenu.
                                                                // Баг 2026-09-27: раньше справка публиковалась автоматически
                                                                // сразу после листа. Пользователь не просил — справка появлялась
                                                                // «из ниоткуда», и потом кнопка «ℹ️» создавала второе сообщение
                                                                // вместо тоггла. Теперь справка публикуется ТОЛЬКО при нажатии
                                                                // кнопки «ℹ️ Справка» под листом.
                                                                // (Код сохранён закомментированным для истории.)
                                                                /* ВЫКЛЮЧЕНО: автопубликация справки после листа.
                                                                var firstSection = VampireHelpCatalog.AllSections()[0];
                                                                try
                                                                {
                                                                    var helpMsg = await dm.SendMessageAsync(
                                                                        embed: VampireHelpEmbed.Build(firstSection.Key, session.Draft),
                                                                        components: VampireHelpComponents.BuildHelpOverlay(firstSection.Key));
                                                                    await displayIndex.LoadAsync();
                                                                    await displayIndex.RegisterAsync(
                                                                        $"help:{session.Draft.CharacterId:N}",
                                                                        helpMsg.Channel.Id,
                                                                        helpMsg.Id,
                                                                        SheetMessageKind.DmHelpMessage);
                                                                    await displayIndex.SaveAsync();

                                                                    var dmBlockByPlayer = new VampireDmBlockIndex(session.PlayerId);
                                                                    await dmBlockByPlayer.SetAsync(
                                                                        session.Draft.CharacterId.ToString("N"),
                                                                        DmBlockKind.Help,
                                                                        helpMsg.Channel.Id,
                                                                        helpMsg.Id);
                                                                }
                                                                catch (Exception hex)
                                                                {
                                                                    BotLogger.Warn(LogCategory.Discord,
                                                                        $"Не удалось опубликовать HelpBundle-сообщение: {hex.Message}");
                                                                }
                                                                */

                // Удаляем превью-лист из DM (тот самый embed с подписью
                // «Черновой лист персонажа / Это превью — финальная версия
                // появится после "Сохранить"»), чтобы он не висел рядом
                // с уже финальным листом. Это сообщение WizardDmHandler
                // хранит в session.DmMessageId и модифицирует при
                // ConfirmFinishingAsync.
                if (session.DmMessageId is ulong previewId && previewId != msg.Id)
                {
                    try
                    {
                        var prev = await dm.GetMessageAsync(previewId);
                        if (prev is IUserMessage prevUm) await prevUm.DeleteAsync();
                    }
                    catch (Exception ex)
                    {
                        BotLogger.Error(LogCategory.Discord,
                            $"Не удалось удалить превью-лист (id={previewId}): {ex.Message}");
                    }
                    session.DmMessageId = null;
                }

                // Удаляем тестовый лист от /v_start — финальная публикация
                // завершена, и подстреленный тестовый лист в DM больше не нужен.
                await VampireStartService.TryDeleteTestSheetAsync(session.PlayerId, dm);

                // Удаляем сессию из реестра — визард завершён. Только на УСПЕХЕ:
                // раньше это было в finally, и при любом сбое публикации сессия
                // исчезала без листа — игрок терял черновик навсегда. Теперь при
                // ошибке сессия остаётся, можно снова нажать «💾 Сохранить».
                var removed = VampireWizardRegistry.Instance.Remove(session.GuildId, session.PlayerId);
                if (removed)
                {
                    try
                    {
                        await VampireWizardRegistry.Instance.FlushAsync();
                    }
                    catch (Exception flushEx)
                    {
                        BotLogger.Warn(LogCategory.VtM,
                            $"[VampireWizard] Не удалось сбросить sessions.json после удаления сессии " +
                            $"({session.PlayerId}@{session.GuildId}): {flushEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Публикация провалилась: снимаем флаг «идёт публикация», чтобы
                // игрок мог повторить «💾 Сохранить» на живой сессии.
                lock (session.Gate) { session.PublishInProgress = false; }
                BotLogger.Error(LogCategory.Discord, $"Ошибка при публикации листа: {ex.Message}");
            }
        }

            /// <summary>
            /// Публичная обёртка <c>AskAndStore</c> для вызовов из
            /// <see cref="Program"/> (например, ввод специализаций Шага 5).
            /// Удаляет прежний ask-msg и накопившиеся ошибки, шлёт новое
            /// обычное (не эфемерное) сообщение в DM и сохраняет
            /// <c>PendingField</c> + <c>PendingAskMessageId</c>.
            /// </summary>
            public static async Task AskAndStoreAsync(
                SocketUser user,
                VampireWizardSession session,
                string field,
                string prompt)
            {
                if (user == null) throw new ArgumentNullException(nameof(user));
                if (session == null) throw new ArgumentNullException(nameof(session));

                var dm = await user.CreateDMChannelAsync();
                await TryDeletePendingWizardMessagesAsync(dm, session);

                session.PendingField = field;
                var ask = await dm.SendMessageAsync(
                    prompt + "\n\n_(Ответьте текстом в этом же ЛС — я подставлю значение в черновик.)_");
                session.PendingAskMessageId = ask.Id;
            }

            /// <summary>
            /// Удаляет ранее сохранённые ask-msg и error-msg из DM, чтобы
            /// диалог не пух при повторных вызовах AskAndStoreAsync.
            /// </summary>
            public static async Task TryDeletePendingWizardMessagesAsync(
                IDMChannel channel,
                VampireWizardSession session)
            {
                if (session.PendingAskMessageId is ulong askId)
                {
                    session.PendingAskMessageId = null;
                    try
                    {
                        var msg = await channel.GetMessageAsync(askId);
                        if (msg is IUserMessage um)
                            await um.DeleteAsync();
                    }
                    catch
                    {
                        // Уже удалено / нет прав — игнор.
                    }
                }

                if (session.PendingErrorMessageIds.Count > 0)
                {
                    var ids = session.PendingErrorMessageIds.ToArray();
                    session.PendingErrorMessageIds.Clear();
                    foreach (var errId in ids)
                    {
                        try
                        {
                            var msg = await channel.GetMessageAsync(errId);
                            if (msg is IUserMessage um)
                                await um.DeleteAsync();
                        }
                        catch
                        {
                            // Уже удалено / нет прав — игнор.
                        }
                    }
                }
            }

        /// <summary>
        /// Шлёт в DM сообщение с тремя кнопками для опциональной аватарки.
        /// Используется и из SaveSheet (когда имя уже было задано), и из
        /// DM-обработчика character_name (когда пользователь только что
        /// прислал имя, а аватарка ещё не выбрана).
        /// </summary>
        public static async Task PromptForAvatarAsync(
            SocketUser user,
            VampireWizardSession session)
        {
            if (user == null || session == null) return;
            var channel = await session.GetOrCreateDmChannelAsync(user);

            // Чистим старые ask/error-сообщения.
            try
            {
                await TryDeletePendingWizardMessagesAsync(channel, session);
            }
            catch (Exception delEx)
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[PromptForAvatar] не удалось зачистить pending-сообщения: " +
                    $"{delEx.GetType().Name}: {delEx.Message}");
            }

            // Удаляем превью-лист (как это делает PublishFinalSheetAsync).
            if (session.DmMessageId is ulong previewId)
            {
                try
                {
                    var prev = await channel.GetMessageAsync(previewId);
                    if (prev is IUserMessage prevUm) await prevUm.DeleteAsync();
                }
                catch { /* игнор */ }
                session.DmMessageId = null;
            }

            var prompt = await channel.SendMessageAsync(
                "🖼 **Хотите добавить аватарку для листа?**\n" +
                "• **📷 Картинкой** — пришлите файл-вложение в следующем сообщении.\n" +
                "• **🔗 Ссылкой** — пришлите https-ссылку на jpg/png/webp (imgur, Discord, pinterest, tenor).\n" +
                "• **⏭ Пропустить** — лист опубликуется без аватарки.\n\n" +
                "_Если не ответите за 2 минуты — пропущу автоматически._",
                components: VampireWizardAvatarComponents.BuildButtons(session.Draft.CharacterId));

            session.PendingAskMessageId = prompt.Id;
            session.PendingField = null; // не текстовое поле, а кнопочный выбор
        }
    }

/// <summary>
/// Потокобезопасный кеш per-guild <see cref="VampireStorage"/>, чтобы
/// не создавать новый инстанс (и не грузить с диска) на каждой slash-команде.
/// </summary>
internal static class VampireStorageCache
{
    // Lazy<Task<>> — фикс гонки: раньше инстанс клался в кеш ДО LoadAsync, и второй
    // поток получал незагруженное хранилище: читал пустой реестр, делал Upsert,
    // а завершившаяся LoadAsync заменяла словарь и теряла вставленного персонажа.
    // Теперь все, кто пришёл во время загрузки, дожидаются ОДНОГО и того же task'а.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        ulong, Lazy<Task<VampireStorage>>> _byGuild = new();

    public static async Task<VampireStorage> GetAsync(ulong guildId)
    {
        var lazy = _byGuild.GetOrAdd(guildId, k => new Lazy<Task<VampireStorage>>(
            () => CreateLoadedAsync(k),
            System.Threading.LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        catch
        {
            // Упавшее создание нельзя оставлять в кеше: Lazy кеширует faulted Task
            // навсегда — убираем, чтобы следующее обращение повторило попытку.
            _byGuild.TryRemove(System.Collections.Generic.KeyValuePair.Create(guildId, lazy));
            throw;
        }
    }

    private static async Task<VampireStorage> CreateLoadedAsync(ulong guildId)
    {
        var created = new VampireStorage(guildId);
        await created.LoadAsync().ConfigureAwait(false);
        return created;
    }

    /// <summary>Сбросить кеш (для тестов и для изменений конфигурации).</summary>
    public static void Invalidate(ulong guildId)
    {
        _byGuild.TryRemove(guildId, out _);
    }

    /// <summary>
    /// Перечислить все известные кэшу guildId (для резолва storage в DM,
    /// когда component.GuildId пуст).
    /// </summary>
    public static IEnumerable<ulong> EnumerateKnownGuildIds()
    {
        // ConcurrentDictionary.Keys — потокобезопасный снапшот.
        return _byGuild.Keys.ToArray();
    }
}

