using System;
using System.ComponentModel;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Действия для кнопок визарда создания персонажа (в DM).
/// </summary>
/// <remarks>
/// <para>Эти кнопки показываются только в DM у создателя визарда
/// и обрабатываются отдельно от кнопок листа персонажа
/// (<see cref="VampireSheetAction"/>).</para>
/// <para>CustomId формат: <c>vtm_wiz:{action}:{characterId}</c>.</para>
/// </remarks>
public enum VampireWizardAction
{
    /// <summary>Задать поле «Амплуа» (concept).</summary>
    SetConcept,
    /// <summary>Задать поле «Клан» (clan).</summary>
    SetClan,
    /// <summary>Задать поле «Натура» (nature).</summary>
    SetNature,
    /// <summary>Задать поле «Маска» (demeanor).</summary>
    SetDemeanor,
    /// <summary>Задать поле «Описание» (bio) — опционально.</summary>
    SetBio,
    /// <summary>Очистить поле «Описание».</summary>
    ClearBio,
    /// <summary>Задать поле «Сир» (Sire) — кто обратил. Опционально.</summary>
    SetSire,
    /// <summary>Очистить поле «Сир».</summary>
    ClearSire,
        /// <summary>Задать поле «Хроника» (Chronicle) — название сюжета. Опционально.</summary>
        SetChronicle,
    /// <summary>Задать поле «Поколение» (Generation, 8-15; 13 = стандарт неоната).</summary>
    SetGeneration,
    /// <summary>Сбросить поколение к 13 (дефолт).</summary>
    ResetGeneration,
    /// <summary>Перейти к следующему шагу (доступно, когда все обязательные поля заполнены).</summary>
    Next,
    /// <summary>Первый шаг отмены: показать сводку draft и попросить подтверждение.</summary>
    Cancel,
    /// <summary>Подтвердить отмену визарда после сводки (второй шаг).</summary>
    ConfirmCancel,
    /// <summary>Передумал отменять — вернуться к текущему шагу визарда.</summary>
    ResumeWizard,

    /// <summary>Показать контекстную справку по текущему шагу (кнопка «ℹ️ Справка»).</summary>
    StepHelp,
    /// <summary>Закрыть сообщение справки (кнопка «✕ Закрыть» — удаляет его).</summary>
    StepHelpClose,

        // ── Шаг 2 «Характеристики 7/5/3» ─────────────────────────────────────

        /// <summary>Увеличить атрибут на 1 (Шаг 2). Action-arg = имя атрибута.</summary>
        AttrInc,
        /// <summary>Уменьшить атрибут на 1 (Шаг 2).</summary>
        AttrDec,

        /// <summary>
        /// «⏫ Макс.» (Шаг 2, п.11 фидбека 2026-10-25): влить в атрибут максимум
        /// очков за одно нажатие — резолвер вызывается в цикле до первого
        /// отказа (потолок атрибута + остаток бюджета группы). Action-arg = имя атрибута.
        /// </summary>
        AttrMax,
                /// <summary>SelectMenu выбора приоритета 7/5/3 (Шаг 2).</summary>
                AttrPriority,
                /// <summary>SelectMenu выбора атрибута в группе (Шаг 2). Action-arg = имя группы.</summary>
                AttrSelect,
                /// <summary>SelectMenu переключения группы атрибутов (Шаг 2, единый стиль с Шагом 3). Action-arg = текущая группа.</summary>
                AttrGroupSelect,
                /// <summary>Сбросить прогресс Шага 2 (только атрибуты; приоритет сохраняется).</summary>
                ResetAttrProgress,
                /// <summary>Сбросить атрибуты только в активной группе (приоритет и остальные группы сохраняются).</summary>
                ResetAttrGroup,
                /// <summary>Сбросить всё на Шаге 2 (приоритет и атрибуты).</summary>
                ResetAttrAll,
                /// <summary>Подтвердить сброс всего Шага 2 (после диалога-предупреждения).</summary>
                ConfirmResetAttrAll,
                /// <summary>Отменить сброс Шага 2 (вернуться к текущему шагу).</summary>
                CancelResetAttrAll,
                /// <summary>Вернуться на Шаг 1 (Концепция).</summary>
                BackToConcept,

                // ── Шаг 3 «Способности 13/9/5» ─────────────────────────────────────

                /// <summary>SelectMenu выбора приоритета 13/9/5 (Шаг 3).</summary>
                AbilityPriority,
                /// <summary>SelectMenu выбора активной группы способностей (Шаг 3). Action-arg = имя группы.</summary>
                AbilityGroupSelect,
                /// <summary>SelectMenu выбора способности в активной группе (Шаг 3). Action-arg = имя группы.</summary>
                AbilitySelect,
                /// <summary>Увеличить выбранную способность на 1 (Шаг 3). Без arg — берётся из session.AbilitySelected.</summary>
                AbilityInc,
                /// <summary>Уменьшить выбранную способность на 1 (Шаг 3).</summary>
                AbilityDec,

                /// <summary>
                /// «⏫ Макс.» (Шаг 3, п.11 фидбека 2026-10-25): влить в выбранную способность
                /// максимум очков (цикл Increment до отказа резолвера). Без arg — берётся из session.AbilitySelected.
                /// </summary>
                AbilityMax,
                /// <summary>Задать специализацию (SelectMenu выбора подсказки или «Своя»). Action-arg = имя параметра.</summary>
                SpecChoice,
                /// <summary>Установить выбранную специализацию (SelectMenu). Action-arg = имя параметра.</summary>
                SpecSet,
                /// <summary>Сбросить прогресс Шага 3 (только способности активной группы; приоритет сохраняется).</summary>
                ResetAbilityProgress,
                /// <summary>Сбросить всё на Шаге 3 (приоритет и способности).</summary>
                ResetAbilityAll,
                /// <summary>Подтверждение полного сброса Шага 3 (после диалога).</summary>
                ConfirmResetAbilityAll,
                /// <summary>Отмена полного сброса Шага 3.</summary>
                CancelResetAbilityAll,
                /// <summary>Вернуться на Шаг 2 (Характеристики).</summary>
                BackToAttributes,

                // ── Шаг 4 «Преимущества» (дисциплины/факты/добродетели) ────────

                /// <summary>Выбрать дисциплину в SelectMenu (Шаг 4.1). Action-arg = имя дисциплины.</summary>
                DisciplineSelect,
                /// <summary>Увеличить дисциплину на 1 (Шаг 4.1). Action-arg = имя дисциплины.</summary>
                DisciplineInc,
                /// <summary>Уменьшить дисциплину на 1 (Шаг 4.1).</summary>
                DisciplineDec,

                /// <summary>
                /// «⏫ Макс.» (Шаг 4.1, п.11 фидбека): влить в дисциплину максимум очков
                /// (цикл Increment до отказа резолвера). Action-arg = имя дисциплины.
                /// </summary>
                DisciplineMax,
                /// <summary>Переименовать дисциплину Каитифа (Шаг 4.1, открывает текстовый ввод). Action-arg = старое имя.</summary>
                DisciplineRename,
                /// <summary>Добавить факт биографии (Шаг 4.2, открывает текстовый ввод имени).</summary>
                BackgroundAdd,
                /// <summary>Выбрать факт в SelectMenu (Шаг 4.2). Action-arg = имя факта.</summary>
                BackgroundSelect,
                /// <summary>Удалить факт биографии (Шаг 4.2). Action-arg = имя факта.</summary>
                BackgroundRemove,
                /// <summary>Переименовать факт биографии (Шаг 4.2, открывает текстовый ввод). Action-arg = старое имя.</summary>
                BackgroundRename,
                /// <summary>Увеличить ранг факта на 1 (Шаг 4.2). Action-arg = имя факта.</summary>
                BackgroundInc,
                /// <summary>Уменьшить ранг факта на 1 (Шаг 4.2). Action-arg = имя факта.</summary>
                BackgroundDec,

                /// <summary>
                /// «⏫ Макс.» (Шаг 4.2, п.11 фидбека): поднять ранг факта до максимума
                /// (цикл Increment до отказа резолвера). Action-arg = имя факта.
                /// </summary>
                BackgroundMax,
                /// <summary>Увеличить добродетель на 1 (Шаг 4.3). Action-arg = имя добродетели.</summary>
                VirtueInc,
                /// <summary>Уменьшить добродетель на 1 (Шаг 4.3).</summary>
                VirtueDec,

                /// <summary>
                /// «⏫ Макс.» (Шаг 4.3, п.11 фидбека): поднять добродетель до максимума
                /// (цикл Increment до отказа резолвера). Action-arg = имя добродетели.
                /// </summary>
                VirtueMax,
                /// <summary>Выбрать добродетель в SelectMenu (Шаг 4.3). Action-arg = имя добродетели.</summary>
                VirtueSelect,
                /// <summary>Сбросить только дисциплины (Шаг 4.1).</summary>
                ResetAdvDisciplines,
                /// <summary>Сбросить только факты биографии (Шаг 4.2).</summary>
                ResetAdvBackgrounds,
                /// <summary>Сбросить только добродетели (Шаг 4.3).</summary>
                ResetAdvVirtues,
                /// <summary>Сбросить прогресс всего Шага 4 (дисциплины/факты/добродетели).</summary>
                ResetAdvProgress,
                /// <summary>Сбросить всё на Шаге 4 (то же, что и <see cref="ResetAdvProgress"/>).</summary>
                ResetAdvAll,
                /// <summary>Подтвердить сброс всего Шага 4 (после диалога-предупреждения).</summary>
                ConfirmResetAdvAll,
                /// <summary>Отменить сброс Шага 4 (вернуться к текущему шагу).</summary>
                CancelResetAdvAll,
                /// <summary>Подтвердить сброс Шага 5 (freebie-пула) после диалога-предупреждения.</summary>
                ConfirmResetFinishing,
                /// <summary>Отменить сброс Шага 5.</summary>
                CancelResetFinishing,
                /// <summary>Вернуться на Шаг 3 (Способности).</summary>
                BackToAbilities,
                /// <summary>Вернуться на Шаг 4.1 (Дисциплины) — с под-экранов 4.2/4.3.</summary>
                BackToDisciplines,
                /// <summary>Вернуться на Шаг 4.2 (Факты биографии) — с под-экрана 4.3.</summary>
                BackToBackgrounds,
                /// <summary>Перейти к Шагу 4.2 (Факты биографии).</summary>
                NextAdvToBackgrounds,
                /// <summary>Перейти к Шагу 4.3 (Добродетели).</summary>
                NextAdvToVirtues,
                /// <summary>Перейти к Шагу 5 (Последние штрихи).</summary>
                NextAdvToFinishing,

                // ── Шаг 5 «Последние штрихи» ────────────────────────────────

                /// <summary>SelectMenu свободных пунктов: target+field+sign. Action-arg = "{sign}:{target}:{field}".</summary>
                FinishingInc,
                /// <summary>Шаг 5 каскад: выбор категории свободного пункта (Step 1).</summary>
                FinishingPickTarget,
                /// <summary>Шаг 5 каскад: выбор подгруппы (Step 2, только Attribute/Ability). Action-arg = target.</summary>
                FinishingPickSubgroup,
                /// <summary>Шаг 5 каскад: применить +/− к выбранному полю (Step 3). Action-arg = "{sign}:{target}:{field}".</summary>
                FinishingApplyField,
                /// <summary>Шаг 5 каскад: вернуться с подгруппы (Step 2) на категории (Step 1).</summary>
                FinishingBackFromSubgroup,
                /// <summary>Шаг 5 каскад: вернуться с поля (Step 3) на подгруппу (Step 2).</summary>
                FinishingBackFromField,
                /// <summary>Кнопка «Сбросить всё» на Шаге 5 (откатить все траты).</summary>
                FinishingReset,
                /// <summary>Завершить Шаг 5 и перейти к Шагу 6 (или показать лист).</summary>
                FinishingDone,
                /// <summary>Подтвердить завершение Шага 5 через диалог (когда пул ещё не пуст).
                /// После этого специализации разрешены, а траты freebie заморожены.</summary>
                FinishingFinalize,
                /// <summary>Вернуться на Шаг 4.3 (Добродетели).</summary>
                BackToAdvantages,

                // ── Шаг 5.1 «Достоинства и Недостатки» (Merits/Flaws) ─────

                /// <summary>Шаг 5.1: открыть каталог Достоинств для выбора. Action-arg = пусто.</summary>
                FinishingOpenMeritsCatalog,
                /// <summary>Шаг 5.1: открыть каталог Недостатков для выбора. Action-arg = пусто.</summary>
                FinishingOpenFlawsCatalog,
                /// <summary>Шаг 5.1: добавить выбранное Достоинство из каталога. Action-arg = canonical name.</summary>
                FinishingAddMerit,
                /// <summary>Шаг 5.1: добавить выбранный Недостаток из каталога. Action-arg = canonical name.</summary>
                FinishingAddFlaw,
                /// <summary>Шаг 5.1: SelectMenu выбора ДиН для удаления. Action-arg = пусто.</summary>
                FinishingPickMfToRemove,
                /// <summary>Шаг 5.1: удалить ранее выбранный ДиН. Action-arg = пусто (берётся из MfSelectedForRemoval).</summary>
                FinishingRemoveMf,
                /// <summary>Шаг 5.1: «Сбросить этот шаг» — очистить Merits и Flaws.</summary>
                FinishingResetMfStep,
                                /// <summary>Шаг 5.1: подтверждение сброса (вторая стадия диалога).</summary>
                                ConfirmResetMfStep,
                                /// <summary>Шаг 5.1: отмена сброса (закрыть диалог без изменений).</summary>
                                CancelResetMfStep,
                /// <summary>Шаг 5.1 → 5.2: перейти к распределению свободных пунктов.</summary>
                FinishingGoToFinishingStep,
                /// <summary>Шаг 5.2 → 5.1: вернуться на Шаг 5.1 (только если Шаг 5.2 ещё не заморожен).</summary>
                FinishingBackToMfStep,
                /// <summary>Шаг 5.2: первое нажатие «Заморозить» — открыть диалог подтверждения.</summary>
                FinishingConfirmFinalize,
                /// <summary>Шаг 5.2: второе нажатие — применить заморозку (Step5Finalized = true).</summary>
                FinishingApplyFinalize,

                // ── «Черновой лист» после Шага 5 ─────────────────────────────────

                /// <summary>Сохранить черновой лист персонажа (финализирует черновик).
                /// Если имя не задано — открывает ввод имени; иначе публикует лист.</summary>
                SaveSheet,
                /// <summary>Вернуться к редактированию черновика (на Шаг 1). Draft сохраняется.</summary>
                EditSheet,
            }

/// <summary>
/// Кнопки визарда создания персонажа для DM-сообщения.
/// </summary>
public static class VampireWizardComponents
{
    public const string Prefix = "vtm_wiz";

    /// <summary>
    /// Собрать customId для «заглушки» (placeholder-кнопка, ничего
    /// не делает). Каждая такая кнопка в одном сообщении должна иметь
    /// уникальный customId, иначе Discord API вернёт
    /// <c>50035 COMPONENT_CUSTOM_ID_DUPLICATED</c>.
    /// <para>Используйте разные <paramref name="slot"/> для разных
    /// кнопок в одном ряду/сообщении (например, "row3a", "row3b").</para>
    /// </summary>
    public static string BuildNoopCustomId(Guid characterId, string slot)
        => $"{Prefix}:noop:{characterId:N}:{slot}";

    /// <summary>
    /// Собрать набор кнопок для шага 1 (концепция) с учётом текущего состояния черновика.
    /// </summary>
    /// <param name="draft">Текущий черновик персонажа (для определения, какие кнопки показывать).</param>
    /// <returns>Компонент с кнопками в 1-2 ряда.</returns>
    public static MessageComponent BuildForConceptStep(VampireCharacter draft, string? pendingField = null)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (draft.CharacterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(draft));

        var cb = new ComponentBuilder();

        // Discord лимит — 5 ActionRow на сообщение, в каждом — до 5 элементов.
        // Шаг 1 имеет 5 логических рядов, задаём row явно.
        // Заполненные поля помечаются префиксом «✓ », чтобы визуально
        // показать прогресс заполнения концепта. Цвет намеренно остаётся
        // Secondary (серый) — Success (зелёный) уже занят под «Далее»,
        // Danger (красный) под «Отмена», а Primary (синий) в Шагах 2–5
        // закреплён за «Сбросить группу». Чтобы не путать игрока, за
        // «галочку прогресса» отвечает только значок ✓.
        var conceptDone = !string.IsNullOrWhiteSpace(draft.Concept);
        var clanDone = !string.IsNullOrWhiteSpace(draft.Clan);
        var natureDone = !string.IsNullOrWhiteSpace(draft.Nature);
        var demeanorDone = !string.IsNullOrWhiteSpace(draft.Demeanor);

        // Если в данный момент открыт текстовый ввод для поля X — кнопка X
        // блокируется и получает подпись «… (ввод ниже)», чтобы игрок
        // не дёргал её повторно и сразу видел, что ввод уже активен.
        // Поддерживаемые имена полей: concept/clan/nature/demeanor/sire/generation/bio.
        string FieldLabel(string baseLabel, string fieldName, string displayName)
        {
            return pendingField == fieldName
                ? $"{baseLabel} (ввод ниже)"
                : baseLabel;
        }
        bool FieldDisabled(string fieldName) => pendingField == fieldName;

        // Ряд 0 (5 кнопок max): Амплуа, Клан, Маска, Натура, Хроника.
                // «Хроника» опциональна, но всегда показывается в визарде (на Шаге 1,
                // где заполняется шапка листа). Не помечена обязательной, как clan/nature/demeanor,
                // и не блокирует «Далее».
                var chronicleDone = !string.IsNullOrWhiteSpace(draft.Chronicle);
                cb.WithButton(conceptDone ? FieldLabel("✓ Амплуа", "concept", "амплуа") : FieldLabel("Амплуа", "concept", "амплуа"),
                        BuildCustomId(VampireWizardAction.SetConcept, draft.CharacterId),
                        ButtonStyle.Secondary, disabled: FieldDisabled("concept"), row: 0)
                  .WithButton(clanDone ? FieldLabel("✓ Клан", "clan", "клан") : FieldLabel("Клан", "clan", "клан"),
                        BuildCustomId(VampireWizardAction.SetClan, draft.CharacterId),
                        ButtonStyle.Secondary, disabled: FieldDisabled("clan"), row: 0)
                  .WithButton(natureDone ? FieldLabel("✓ Натура", "nature", "натура") : FieldLabel("Натура", "nature", "натура"),
                        BuildCustomId(VampireWizardAction.SetNature, draft.CharacterId),
                        ButtonStyle.Secondary, disabled: FieldDisabled("nature"), row: 0)
                  .WithButton(demeanorDone ? FieldLabel("✓ Маска", "demeanor", "маска") : FieldLabel("Маска", "demeanor", "маска"),
                        BuildCustomId(VampireWizardAction.SetDemeanor, draft.CharacterId),
                        ButtonStyle.Secondary, disabled: FieldDisabled("demeanor"), row: 0)
                  .WithButton(chronicleDone ? FieldLabel("✓ Хроника", "chronicle", "хроника") : FieldLabel("Хроника", "chronicle", "хроника"),
                        BuildCustomId(VampireWizardAction.SetChronicle, draft.CharacterId),
                        ButtonStyle.Secondary, disabled: FieldDisabled("chronicle"), row: 0);

                // Ряд 1 (1-2 кнопки): Сир (+ «Очистить сира», если задан).
        // Логика как у текстовых полей: нажатие кнопки ВСЕГДА открывает ввод;
        // старое значение в draft'е лежит, пока игрок не введёт новое.
        // Очистка — отдельной кнопкой, чтобы случайно не стереть введённое.
        var sireDone = !string.IsNullOrWhiteSpace(draft.Sire);
        var sirePreview = sireDone
            ? $"✓ Сир: {TruncateLabel(draft.Sire, 18)}"
            : "Указать сира";
        if (FieldDisabled("sire"))
        {
            sirePreview = "Указать сира (ввод ниже)";
        }
        cb.WithButton(sirePreview, BuildCustomId(VampireWizardAction.SetSire, draft.CharacterId),
            ButtonStyle.Secondary, disabled: FieldDisabled("sire"), row: 1);
        if (sireDone && !FieldDisabled("sire"))
        {
            cb.WithButton("Очистить сира", BuildCustomId(VampireWizardAction.ClearSire, draft.CharacterId), ButtonStyle.Secondary, row: 1);
        }

        // Ряд 2 (1-2 кнопки): Поколение (+ «Сбросить поколение (13)», если не 13).
        // Поколение по умолчанию = 13 (стандарт для новообращённого). Любое
        // другое значение считается «заполненным» (например, 12 у старейшин).
        var genDone = draft.Generation != 13;
        var genLabel = genDone
            ? $"✓ Поколение: {draft.Generation}"
            : $"Поколение: {draft.Generation}";
        if (FieldDisabled("generation"))
        {
            genLabel = "Поколение (ввод ниже)";
        }
        cb.WithButton(genLabel,
            BuildCustomId(VampireWizardAction.SetGeneration, draft.CharacterId),
            ButtonStyle.Secondary, disabled: FieldDisabled("generation"), row: 2);
        if (genDone && !FieldDisabled("generation"))
        {
            cb.WithButton("Сбросить поколение (13)", BuildCustomId(VampireWizardAction.ResetGeneration, draft.CharacterId), ButtonStyle.Secondary, row: 2);
        }

        // Ряд 3 (1-2 кнопки): Описание (+ «Очистить описание», если задано).
        var bioDone = !string.IsNullOrWhiteSpace(draft.Bio);
        var bioPreview = bioDone
            ? $"✓ Описание: {TruncateLabel(draft.Bio, 18)}"
            : "Описание";
        if (FieldDisabled("bio"))
        {
            bioPreview = "Описание (ввод ниже)";
        }
        cb.WithButton(bioPreview, BuildCustomId(VampireWizardAction.SetBio, draft.CharacterId),
            ButtonStyle.Secondary, disabled: FieldDisabled("bio"), row: 3);
        if (bioDone && !FieldDisabled("bio"))
        {
            cb.WithButton("Очистить описание", BuildCustomId(VampireWizardAction.ClearBio, draft.CharacterId), ButtonStyle.Secondary, row: 3);
        }

        // Ряд 4 (1-2 кнопки): «Отмена» (Danger) — первая в ряду, «Далее» (Success) — последняя при завершении.
        // Нажатие «Отмена» открывает ephemeral-диалог подтверждения (см. VampireWizardAction.Cancel).
        cb.WithButton("Отмена", BuildCustomId(VampireWizardAction.Cancel, draft.CharacterId), ButtonStyle.Danger, row: 4)
          .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 4);
        if (VampireCreateResolver.IsConceptComplete(draft))
        {
            cb.WithButton("Далее → Шаг 2 (характеристики)", BuildCustomId(VampireWizardAction.Next, draft.CharacterId), ButtonStyle.Success, row: 4);
        }

        return cb.Build();
    }

            /// <summary>
            /// Собрать компоненты для Шага 2 «Характеристики 7/5/3».
            ///
            /// <para>Структура UI (5 рядов максимум по лимиту Discord):</para>
            /// <list type="number">
            /// <item>Ряд 1: SelectMenu «Приоритет групп 7/5/3».</item>
            /// <item>Ряд 2: SelectMenu «Атрибут для изменения» (3 опции — текущая группа).</item>
            /// <item>Ряд 3: кнопки «− Атрибут / + Атрибут» (по выбранному атрибуту).</item>
            /// <item>Ряд 4: навигация по группам: «◀ Группа / Группа ▶».</item>
            /// <item>Ряд 5: единый ряд «⬅ Шаг 1 / Сбросить группу / Сбросить всё / Далее» (последняя — только при завершении).</item>
            /// </list>
            /// <para>Идея: одна группа = одна «страница», переключаемая
            /// кнопками «◀ Группа» / «Группа ▶» (цикл 0=Физ → 1=Соц → 2=Мент → 0=Физ).
            /// На странице 3 опции атрибута; «+» и «−» действуют на выбранный
            /// атрибут. Пока ни один атрибут не выбран, ряд «±» — плейсхолдер
            /// с подсказкой «выберите атрибут выше».</para>
            /// </summary>
            public static MessageComponent BuildForAttributesStep(VampireCharacter draft)
            {
                if (draft == null) throw new ArgumentNullException(nameof(draft));
                if (draft.CharacterId == Guid.Empty)
                    throw new ArgumentException("CharacterId обязателен", nameof(draft));

                return BuildForAttributesStep(draft, 0, null);
            }

            /// <summary>
            /// Шаг «Подтверждение отмены»: две кнопки — «Продолжить визард» (нейтральная)
            /// и «Подтвердить отмену» (опасная). Показывается вместо обычного UI шага,
            /// когда игрок нажал «Отмена». draft не должен быть пустым — characterId
            /// нужен для customId кнопок.
            /// </summary>
            public static MessageComponent BuildForCancelConfirm(VampireCharacter draft)
            {
                if (draft == null) throw new ArgumentNullException(nameof(draft));
                if (draft.CharacterId == Guid.Empty)
                    throw new ArgumentException("CharacterId обязателен", nameof(draft));
                var cb = new ComponentBuilder();
                // Диалог отмены — две кнопки в одном ряду (лимит 5 кнопок/ряд, 5 рядов).
                cb.WithButton("✅ Продолжить визард",
                    BuildCustomId(VampireWizardAction.ResumeWizard, draft.CharacterId),
                    ButtonStyle.Primary,
                    row: 0);
                cb.WithButton("❌ Подтвердить отмену",
                    BuildCustomId(VampireWizardAction.ConfirmCancel, draft.CharacterId),
                    ButtonStyle.Danger,
                    row: 0);
                return cb.Build();
            }

            /// <summary>Шаг «Подтверждение сброса всего Шага 2» реализован
            /// inline в обработчике ResetAttrAll (VtMCommands): ephemeral-диалог
            /// «Отмена / ✅ Сбросить» строится на месте нажатия кнопки.</summary>

            /// <summary>
            /// Собрать UI Шага 2 на конкретной странице (группе) с уже выбранным
            /// атрибутом (опционально).
            /// </summary>
            /// <param name="draft">Черновик персонажа.</param>
            /// <param name="pageIndex">0=Физ, 1=Соц, 2=Мент.</param>
            /// <param name="selectedAttribute">Имя атрибута, который сейчас «выбран»
            /// (например, из сессии). Если null — ни одна кнопка ± не активна.</param>
            public static MessageComponent BuildForAttributesStep(
                VampireCharacter draft,
                int pageIndex,
                string? selectedAttribute)
            {
                if (draft == null) throw new ArgumentNullException(nameof(draft));
                if (draft.CharacterId == Guid.Empty)
                    throw new ArgumentException("CharacterId обязателен", nameof(draft));

                // Нормализуем pageIndex.
                if (pageIndex < 0) pageIndex = 0;
                if (pageIndex > 2) pageIndex = 2;
                var group = (VampireAttributeGroup)pageIndex;
                var groupNames = VampireAttributeCatalog.NamesInGroup(group);

                var cb = new ComponentBuilder();

                // Discord лимит — 5 ActionRow, до 5 элементов в каждом.
                // Шаг 2 имеет 5 логических рядов, задаём row явно.
                // Ряд 0: SelectMenu «Приоритет групп 7/5/3».
                var priorityMenu = new SelectMenuBuilder()
                    .WithCustomId(BuildCustomId(VampireWizardAction.AttrPriority, draft.CharacterId))
                    .WithPlaceholder(!HasPriority(draft)
                        ? "Выберите приоритет групп (7/5/3)…"
                        // Плейсхолдер — человеческое имя приоритета, а не сырой enum:
                        // игрок видел «PhysicalPrim ...» вместо «Физические первичны».
                        : $"Приоритет: {HumanPriority(draft.AttributesPriority)} (по группам)");
                foreach (var p in VampireAttributePriorityExtensions.All)
                {
                    priorityMenu.AddOption(p.HumanName(), p.ToString());
                }
                cb.WithSelectMenu(priorityMenu, row: 0);

                // Ряд 1: SelectMenu «Группа» — единый стиль с Шагом 3 (группа
                // выбирается в меню, одна группа = одна «страница»; бывшие
                // кнопки «◀ Группа / Группа ▶» удалены как дублирующий механизм).
                var groupMenu = new SelectMenuBuilder()
                    .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.AttrGroupSelect, draft.CharacterId, group.ToString()))
                    .WithPlaceholder(HasPriority(draft)
                        ? $"Группа: {GroupFullLabel(group)} (выберите)…"
                        : "Группа: приоритет ещё не выбран");
                foreach (var g in new[] { VampireAttributeGroup.Physical, VampireAttributeGroup.Social, VampireAttributeGroup.Mental })
                {
                    groupMenu.AddOption(new SelectMenuOptionBuilder()
                        .WithLabel(GroupFullLabel(g))
                        .WithValue(g.ToString())
                        .WithDescription(g == group ? "активная группа" : "переключить на эту группу"));
                }
                cb.WithSelectMenu(groupMenu, row: 1);

                // Ряд 2: SelectMenu «Атрибут для изменения».
                // Плейсхолдер показывает выбранный атрибут и его значение —
                // чтобы после ± игрок видел в закрытом меню, что выбор
                // сохранён (раньше приходилось заново открывать меню, чтобы
                // найти ★ Сила среди опций).
                var menu = new SelectMenuBuilder()
                    .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.AttrSelect, draft.CharacterId, group.ToString()))
                    .WithPlaceholder(!string.IsNullOrEmpty(selectedAttribute) && groupNames.Contains(selectedAttribute)
                        ? $"Активный: ★ {selectedAttribute}: {GetAttrValue(draft, selectedAttribute)} (изменить)…"
                        : $"Атрибут для изменения ({GroupLabel(group)})…");
                foreach (var name in groupNames)
                {
                    var cur = GetAttrValue(draft, name);
                    var baseVal = GetBaseValue(draft, name);
                    var max = GroupMaxForAttribute(draft, group, name);
                    // «было→макс» — показываем, каким может стать атрибут, если
                    // поднять до потолка группы (не до общего V20-капа 5).
                    var desc = $"({cur}→{max})";
                    var label = $"{(name == selectedAttribute ? "★ " : "")}{name}: {cur}";
                    menu.AddOption(new SelectMenuOptionBuilder()
                        .WithLabel(label)
                        .WithValue(name)
                        .WithDescription(desc));
                }
                cb.WithSelectMenu(menu, row: 2);

                // Ряд 3: кнопки −/+. Активны только если selectedAttribute != null и
                // он в текущей группе. Если приоритет не выбран — обе кнопки
                // заблокированы, и показываем подсказку «сначала выберите
                // приоритет» (защита от случайных кликов и интуитивный сигнал,
                // что сначала нужно выбрать приоритет в SelectMenu выше).
                var selInGroup = !string.IsNullOrEmpty(selectedAttribute) &&
                                 groupNames.Contains(selectedAttribute);
                if (selInGroup && HasPriority(draft))
                {
                    var cur = GetAttrValue(draft, selectedAttribute!);
                    var baseVal = GetBaseValue(draft, selectedAttribute!);
                    var max = GroupMaxForAttribute(draft, group, selectedAttribute!);
                    var clanStriked = baseVal == 0 && cur == 0;

                    var decDisabled = cur <= baseVal;
                    // «+» блокируется, если у группы закончился бюджет
                    // (например, Mental = 0 при приоритете 7/5/3) или атрибут
                    // уже на максимуме, или он зачёркнут изъяном клана.
                    var groupRemaining = VampireAttributesResolver.RemainingInGroup(draft, group);
                    var incDisabled = clanStriked || cur >= max || groupRemaining <= 0;

                                        // В скобках показываем значение ПОСЛЕ нажатия (как в Шаге 3),
                                        // чтобы игрок сразу видел, к чему приведёт клик.
                                        var decShown = decDisabled ? cur : cur - 1;
                                        var incShown = incDisabled ? cur : cur + 1;
                                        cb.WithButton($"− {selectedAttribute} ({decShown})",
                                            BuildCustomIdWithArg(VampireWizardAction.AttrDec, draft.CharacterId, selectedAttribute!),
                                            ButtonStyle.Secondary, disabled: decDisabled, row: 3);
                                        cb.WithButton($"+ {selectedAttribute} ({incShown})",
                                            BuildCustomIdWithArg(VampireWizardAction.AttrInc, draft.CharacterId, selectedAttribute!),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 3);
                                        // П.11 фидбека: «⏫ Макс.» — сразу влить максимум
                                        // возможного (учитывает потолок шага и бюджет группы).
                                        cb.WithButton("⏫ Макс.",
                                            BuildCustomIdWithArg(VampireWizardAction.AttrMax, draft.CharacterId, selectedAttribute!),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 3);
                }
                else if (selInGroup && !HasPriority(draft))
                {
                    // Атрибут выбран, но приоритет групп ещё не задан — кнопки
                    // −/+ выключены, показываем noop с подсказкой.
                    cb.WithButton("− …", BuildNoopCustomId(draft.CharacterId, "attr-row3a"),
                        ButtonStyle.Secondary, disabled: true, row: 3);
                    cb.WithButton("Сначала выберите приоритет (меню выше)",
                        BuildNoopCustomId(draft.CharacterId, "attr-row3b"),
                        ButtonStyle.Secondary, disabled: true, row: 3);
                }
                else
                {
                    cb.WithButton("Выберите атрибут (меню выше)",
                        BuildNoopCustomId(draft.CharacterId, "attr-row3"),
                        ButtonStyle.Secondary, disabled: true, row: 3);
                }

                // Ряд 4: единый ряд «⬅ Назад / Сбросить группу / Сбросить всё / Далее» (только при завершении).
                // «Сбросить группу» — Primary (синий), «Сбросить всё» — Danger (красный).
                // Discord не имеет жёлтого; Success (зелёный) семантически означает
                // «подтверждение», поэтому для деструктивных действий он не подходит.
                cb.WithButton("⬅ Шаг 1", BuildCustomId(VampireWizardAction.BackToConcept, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                  .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                  .WithButton("Сбросить группу", BuildCustomId(VampireWizardAction.ResetAttrGroup, draft.CharacterId), ButtonStyle.Primary, row: 4)
                  .WithButton("Сбросить всё", BuildCustomId(VampireWizardAction.ResetAttrAll, draft.CharacterId), ButtonStyle.Danger, row: 4);
                if (VampireAttributesResolver.IsAttributesComplete(draft))
                {
                    cb.WithButton("Далее → Шаг 3 (способности)", BuildCustomId(VampireWizardAction.Next, draft.CharacterId), ButtonStyle.Success, row: 4);
                }

                return cb.Build();
            }

            /// <summary>Краткий лейбл группы для UI.</summary>
            private static string GroupLabel(VampireAttributeGroup g) => g switch
            {
                VampireAttributeGroup.Physical => "Физ",
                VampireAttributeGroup.Social   => "Соц",
                VampireAttributeGroup.Mental   => "Мент",
                _ => g.ToString()
            };

            /// <summary>Полный лейбл группы (меню групп Шага 2, стиль Шага 3).</summary>
            private static string GroupFullLabel(VampireAttributeGroup g) => g switch
            {
                VampireAttributeGroup.Physical => "Физические",
                VampireAttributeGroup.Social   => "Социальные",
                VampireAttributeGroup.Mental   => "Ментальные",
                _ => g.ToString()
            };

                            /// <summary>
                            /// Максимум атрибута: хардкап V20 = 5.
                            /// Бюджет группы (7/5/3) — отдельная вещь, проверяется
                            /// через <c>RemainingInGroup</c>; не надо класть его
                            /// в хардкап, иначе атрибут в третичной группе
                            /// (Mental = 3 поинта) нельзя поднять выше 3,
                            /// хотя V20 разрешает до 5.
                            /// Если приоритет не выбран — 1 (минимум; VtM V20, стр. 84).
                            /// </summary>
                            private static int GroupMaxForAttribute(VampireCharacter draft, VampireAttributeGroup group, string attrName)
                            {
                                const int HardCapV20 = 5;
                                if (string.IsNullOrEmpty(draft.AttributesPriority))
                                    return 1;
                                if (!System.Enum.TryParse<VampireAttributePriority>(draft.AttributesPriority, out var p))
                                    return 1;
                                // Хардкап по V20: ни один атрибут не может быть выше 5.
                                return HardCapV20;
                            }

                            private static bool HasPriority(VampireCharacter d)
                            {
                                return !string.IsNullOrEmpty(d.AttributesPriority);
                            }

                            /// <summary>
                            /// Человекочитаемое имя приоритета атрибутов: из сырой строки
                            /// draft.AttributesPriority (она хранит enum как string).
                            /// Фолбэк — сама строка (не должна случиться).
                            /// </summary>
                            private static string HumanPriority(string? raw)
                                => System.Enum.TryParse<VampireAttributePriority>(raw, out var p)
                                    ? p.HumanName()
                                    : raw ?? "";

                            /// <summary>Аналогично для приоритета способностей.</summary>
                            private static string HumanAbilityPriority(string? raw)
                                => System.Enum.TryParse<VampireAbilityPriority>(raw, out var p)
                                    ? p.HumanName()
                                    : raw ?? "";

                                // ── Шаг 3 «Способности 13/9/5» ─────────────────────────────────────

                                /// <summary>
                                /// UI Шага 3 (вариант E — единообразно с Шагом 2): 5 рядов.
                                ///   1) SelectMenu выбора приоритета 13/9/5.
                                ///   2) SelectMenu выбора активной группы способностей (3 опции: Таланты/Навыки/Знания).
                                ///   3) SelectMenu выбора способности в активной группе (10 опций).
                                ///   4) Кнопки − / + (активны только если приоритет выбран и способность выбрана).
                                ///   5) Единый ряд «⬅ Назад (Шаг 2) / Сбросить группу / Сбросить всё / Далее → Шаг 4» (последняя — только при завершении).
                                /// </summary>
                                public static MessageComponent BuildForAbilitiesStep(
                                    VampireCharacter draft,
                                    int groupIndex = 0,
                                    string? selectedAbility = null)
                                {
                                    if (draft == null) throw new ArgumentNullException(nameof(draft));
                                    if (draft.CharacterId == Guid.Empty)
                                        throw new ArgumentException("CharacterId обязателен", nameof(draft));
                                    if (groupIndex < 0 || groupIndex > 2)
                                        groupIndex = 0;

                                    var activeGroup = (VampireAbilityGroup)groupIndex;
                                    var groupNames = VampireAbilitiesCatalog.NamesInGroup(activeGroup);

                                    var cb = new ComponentBuilder();

                                    // Discord лимит — 5 ActionRow, до 5 элементов в каждом.
                                    // Шаг 3 имеет 5 логических рядов, задаём row явно.
                                    // Ряд 0: SelectMenu с приоритетами 13/9/5.
                                    var priorityMenu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomId(VampireWizardAction.AbilityPriority, draft.CharacterId))
                                        .WithPlaceholder(!HasAbilityPriority(draft)
                                            ? "Выберите приоритет групп (13/9/5)…"
                                            : $"Приоритет: {HumanAbilityPriority(draft.AbilitiesPriority)} (по группам)");
                                    foreach (var p in VampireAbilityPriorityExtensions.All)
                                    {
                                        priorityMenu.AddOption(p.HumanName(), p.ToString());
                                    }
                                    cb.WithSelectMenu(priorityMenu, row: 0);

                                    // Ряд 1: SelectMenu «Группа способностей». Активен всегда — даже до выбора
                                    // приоритета, потому что переключение группы ничего не стоит и помогает
                                    // игроку сориентироваться в Шаге 3. Если приоритет не выбран — плейсхолдер
                                    // показывает это явно.
                                    var groupMenu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.AbilityGroupSelect, draft.CharacterId, activeGroup.ToString()))
                                        .WithPlaceholder(HasAbilityPriority(draft)
                                            ? $"Группа: {AbilGroupLabel(activeGroup)} (выберите)…"
                                            : "Группа: приоритет ещё не выбран");
                                    foreach (var g in new[] { VampireAbilityGroup.Talents, VampireAbilityGroup.Skills, VampireAbilityGroup.Knowledges })
                                    {
                                        groupMenu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel(AbilGroupLabel(g))
                                            .WithValue(g.ToString())
                                            .WithDescription(g == activeGroup ? "активная группа" : "переключить на эту группу"));
                                    }
                                    cb.WithSelectMenu(groupMenu, row: 1);

                                    // Ряд 3: SelectMenu «Способность для изменения» (10 опций в активной группе).
                                    // До выбора приоритета меню показывает единственную неактивную опцию —
                                    // чтобы игрок не мог тратить клики впустую (бюджет всё равно
                                    // неизвестен). Иначе можно выбрать способность, нажать ± и удивиться,
                                    // что они заблокированы.
                                    var abilityMenu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.AbilitySelect, draft.CharacterId, activeGroup.ToString()))
                                        .WithPlaceholder(string.IsNullOrEmpty(selectedAbility)
                                            ? (HasAbilityPriority(draft)
                                                ? $"Способность ({AbilGroupLabel(activeGroup)}) для изменения…"
                                                : "Сначала выберите приоритет (меню выше)")
                                            : $"Способность: {selectedAbility} — выберите другую…");
                                    if (HasAbilityPriority(draft))
                                    {
                                        foreach (var name in groupNames)
                                        {
                                            var cur = GetAbilityValue(draft, name);
                                            var label = $"{(name == selectedAbility ? "★ " : "")}{name}: {cur}";
                                            var max = 3;
                                            var desc = $"({cur}→{max})";
                                            abilityMenu.AddOption(new SelectMenuOptionBuilder()
                                                .WithLabel(label)
                                                .WithValue(name)
                                                .WithDescription(desc));
                                        }
                                    }
                                    else
                                    {
                                        // Единственная noop-опция — игрок видит, что меню заблокировано,
                                        // и ему нужно сначала выбрать приоритет.
                                        abilityMenu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel("Сначала выберите приоритет")
                                            .WithValue("noop")
                                            .WithDescription("выберите приоритет в меню выше")
                                            .WithDefault(true));
                                    }
                                    cb.WithSelectMenu(abilityMenu, row: 2);

                                    // Ряд 3: кнопки −/+. Активны только если способность выбрана,
                                    // она в активной группе, и приоритет задан.
                                    var selInGroup = !string.IsNullOrEmpty(selectedAbility) &&
                                                     groupNames.Contains(selectedAbility);
                                    if (selInGroup && HasAbilityPriority(draft))
                                    {
                                        var cur = GetAbilityValue(draft, selectedAbility!);
                                        var max = 3;
                                        var decDisabled = cur <= 0;
                                        // «+» блокируется, если у группы закончился бюджет
                                        // (например, Knowledges = 0 при приоритете 13/9/5)
                                        // или способность уже на максимуме шага.
                                        var groupRemaining = VampireAbilitiesResolver.RemainingInGroup(draft, activeGroup);
                                        var incDisabled = cur >= max || groupRemaining <= 0;

                                        // В скобках у кнопок показываем ЗНАЧЕНИЕ, которое получится
                                        // после нажатия, а не текущее. По краям: «− X (0)» при cur=1
                                        // (после − станет 0), «+ X (1)» при cur=0, и т.п. Если
                                        // кнопка заблокирована — показываем текущее значение, чтобы
                                        // было понятно, почему она неактивна.
                                        var decShown = decDisabled ? cur : cur - 1;
                                        var incShown = incDisabled ? cur : cur + 1;
                                        cb.WithButton($"− {selectedAbility} ({decShown})",
                                            BuildCustomId(VampireWizardAction.AbilityDec, draft.CharacterId),
                                            ButtonStyle.Secondary, disabled: decDisabled, row: 3);
                                        cb.WithButton($"+ {selectedAbility} ({incShown})",
                                            BuildCustomId(VampireWizardAction.AbilityInc, draft.CharacterId),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 3);
                                        // П.11 фидбека: «⏫ Макс.» — сразу влить максимум возможного.
                                        cb.WithButton("⏫ Макс.",
                                            BuildCustomId(VampireWizardAction.AbilityMax, draft.CharacterId),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 3);
                                    }
                                    else if (selInGroup && !HasAbilityPriority(draft))
                                    {
                                        cb.WithButton("− …", BuildNoopCustomId(draft.CharacterId, "ab-row3a"),
                                            ButtonStyle.Secondary, disabled: true, row: 3);
                                        cb.WithButton("Сначала выберите приоритет (меню выше)",
                                            BuildNoopCustomId(draft.CharacterId, "ab-row3b"),
                                            ButtonStyle.Secondary, disabled: true, row: 3);
                                    }
                                    else
                                    {
                                        cb.WithButton("Выберите способность (меню выше)",
                                            BuildNoopCustomId(draft.CharacterId, "ab-row3"),
                                            ButtonStyle.Secondary, disabled: true, row: 3);
                                    }

                                    // Ряд 4: единый ряд «⬅ Назад / Сбросить группу / Сбросить всё / Далее» (только при завершении).
                                    cb.WithButton("⬅ Назад (Шаг 2)", BuildCustomId(VampireWizardAction.BackToAttributes, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                      .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                      .WithButton("Сбросить группу", BuildCustomId(VampireWizardAction.ResetAbilityProgress, draft.CharacterId), ButtonStyle.Primary, row: 4)
                                      .WithButton("Сбросить всё", BuildCustomId(VampireWizardAction.ResetAbilityAll, draft.CharacterId), ButtonStyle.Danger, row: 4);
                                    if (VampireAbilitiesResolver.IsAbilitiesComplete(draft))
                                    {
                                        cb.WithButton("Далее → Шаг 4 (преимущества)", BuildCustomId(VampireWizardAction.Next, draft.CharacterId), ButtonStyle.Success, row: 4);
                                    }

                                    return cb.Build();
                                }

                                /// <summary>Краткий лейбл группы для UI Шага 3.</summary>
                                private static string AbilGroupLabel(VampireAbilityGroup g) => g switch
                                {
                                    VampireAbilityGroup.Talents => "Таланты",
                                    VampireAbilityGroup.Skills => "Навыки",
                                    VampireAbilityGroup.Knowledges => "Знания",
                                    _ => g.ToString()
                                };

                                // ── Шаг 4 «Преимущества» — 3 экрана ────────────────────────────────

                                /// <summary>
                                /// UI Шага 4.1 «Дисциплины»: 4 ряда.
                                ///   1) SelectMenu со списком дисциплин (только имена).
                                ///   2) Кнопки − / + для активной дисциплины (по выбору).
                                /// <summary>
                                /// Перегрузка для тестов: только selected, без pendingRename.
                                /// </summary>
                                public static MessageComponent BuildForDisciplinesStep(
                                    VampireCharacter draft,
                                    string? selectedDiscipline)
                                    => BuildForDisciplinesStep(draft, selectedDiscipline, pendingRename: null);

                                ///   3) Для Каитифа — «✎ Переименовать активную».
                                ///   4) Единый ряд «⬅ Назад (Шаг 3) / Сбросить группу / Сбросить всё / Далее → 4.2» (последняя — только при завершении).
                                /// Для Каитифа каждый слот можно переименовать.
                                /// </summary>
                                public static MessageComponent BuildForDisciplinesStep(
                                    VampireCharacter draft,
                                    string? selectedDiscipline = null,
                                    string? pendingRename = null)
                                {
                                    if (draft == null) throw new ArgumentNullException(nameof(draft));
                                    if (draft.CharacterId == Guid.Empty)
                                        throw new ArgumentException("CharacterId обязателен", nameof(draft));

                                    var cb = new ComponentBuilder();
                                    // Показываем ВСЕ слоты (включая «Дисциплина N» для Каитифа)
                                    // и в SelectMenu, и в статусе. По требованию пользователя
                                    // это единообразно: видим весь набор, но для непереименованных
                                    // слотов Каитифа кнопки −/+ заблокированы — начислять
                                    // очки можно только после переименования. До переименования
                                    // доступна только кнопка «Переименовать».
                                    var slots = VampireAdvantagesResolver.EffectiveDisciplineSlots(draft);
                                    var isCaitiff = VampireAdvantagesCatalog.IsCaitiff(draft.Clan);

                                    if (slots.Count == 0)
                                    {
                                        // Клан ещё не выбран — даём подсказку.
                                        cb.WithButton("⬅ Назад (Шаг 3)", BuildCustomId(VampireWizardAction.BackToAbilities, draft.CharacterId), ButtonStyle.Secondary, row: 0);
                                    }
                                    else
                                    {
                                        // Ряд 0: SelectMenu со списком дисциплин
                                        // (только имена, без пар ± — как в Шагах 2 и 3).
                                        cb.WithSelectMenu(BuildDisciplineSelect(draft, selectedDiscipline), row: 0);

                                        // Ряд 1: кнопки −/+ для активной дисциплины
                                        // (как в Шагах 2 и 3). Без выбора — кнопки disabled.
                                        int? selectedRank = null;
                                        if (!string.IsNullOrWhiteSpace(selectedDiscipline)
                                            && slots.Contains(selectedDiscipline!))
                                        {
                                            selectedRank = VampireAdvantagesResolver.GetDisciplineValue(draft, selectedDiscipline!);
                                        }
                                        var selArg = selectedDiscipline ?? string.Empty;
                                        // Для Каитифа ± заблокированы, если выбранная дисциплина —
                                        // это непереименованный каталожный слот («Дисциплина N»).
                                        // До переименования у Каитифа нет клановой дисциплины,
                                        // поэтому начислять очки нельзя — только переименовать.
                                        var isUnrenamedCatalogSlot = isCaitiff
                                            && !string.IsNullOrWhiteSpace(selectedDiscipline)
                                            && VampireAdvantagesCatalog.CaitiffDisciplineSlots.Contains(selectedDiscipline);
                                        var decDisabled = !selectedRank.HasValue
                                            || selectedRank.Value <= 0
                                            || isUnrenamedCatalogSlot;
                                        // «+» блокируется, если у пула дисциплин закончились очки
                                        // (например, общая сумма уже = DisciplinePool), или
                                        // дисциплина уже на максимуме PerFieldCap, или это
                                        // непереименованный слот Каитифа.
                                        var poolRemaining = VampireAdvantagesResolver.RemainingDisciplinePool(draft);
                                        var incDisabled = !selectedRank.HasValue
                                            || selectedRank.Value >= VampireAdvantagesCatalog.PerFieldCap
                                            || poolRemaining <= 0
                                            || isUnrenamedCatalogSlot;

                                        // В скобках у кнопок показываем ЗНАЧЕНИЕ, которое получится
                                        // после нажатия (как в Шаге 3). Если кнопка заблокирована
                                        // — показываем текущее, чтобы было понятно, почему она неактивна.
                                        var decShown = decDisabled ? (selectedRank ?? 0) : (selectedRank!.Value - 1);
                                        var incShown = incDisabled ? (selectedRank ?? 0) : (selectedRank!.Value + 1);
                                        // Подпись чуть длиннее обычной, чтобы влезло объяснение
                                        // «не переименовано».
                                        string decLabel = isUnrenamedCatalogSlot
                                            ? $"− {Truncate(selectedDiscipline ?? "—", 12)} (нужно переименовать)"
                                            : $"− {Truncate(selectedDiscipline ?? "—", 14)} ({decShown})";
                                        string incLabel = isUnrenamedCatalogSlot
                                            ? $"+ {Truncate(selectedDiscipline ?? "—", 12)} (нужно переименовать)"
                                            : $"+ {Truncate(selectedDiscipline ?? "—", 14)} ({incShown})";
                                        cb.WithButton(decLabel,
                                                BuildCustomIdWithArg(VampireWizardAction.DisciplineDec, draft.CharacterId, selArg),
                                                ButtonStyle.Secondary, disabled: decDisabled, row: 1)
                                          .WithButton(incLabel,
                                                BuildCustomIdWithArg(VampireWizardAction.DisciplineInc, draft.CharacterId, selArg),
                                                ButtonStyle.Primary, disabled: incDisabled, row: 1)
                                          .WithButton("⏫ Макс.",
                                               BuildCustomIdWithArg(VampireWizardAction.DisciplineMax, draft.CharacterId, selArg),
                                               incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 1);

                                        // Ряд 2: для Каитифа — «✎ Переименовать активную».
                                        if (isCaitiff)
                                        {
                                            var renameActive = !string.IsNullOrEmpty(pendingRename);
                                            var renameDisabled = string.IsNullOrWhiteSpace(selectedDiscipline) || renameActive;
                                            string renameLabel = renameActive
                                                ? $"✎ Введите новое имя «{Truncate(pendingRename!, 14)}»"
                                                : $"✎ Переименовать «{Truncate(selectedDiscipline ?? "—", 14)}»";
                                            cb.WithButton(
                                                renameLabel,
                                                BuildCustomIdWithArg(VampireWizardAction.DisciplineRename, draft.CharacterId, selArg),
                                                ButtonStyle.Secondary, disabled: renameDisabled, row: 2);
                                        }
                                    }

                                    // Ряд 3: единый ряд «⬅ Назад / Сбросить группу / Сбросить всё / Далее» (только при завершении).
                                    // «Сбросить группу» — Primary (синий), «Сбросить всё» — Danger (красный).
                                    cb.WithButton("⬅ Назад (Шаг 3)", BuildCustomId(VampireWizardAction.BackToAbilities, draft.CharacterId), ButtonStyle.Secondary, row: 3)
                                      .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 3)
                                      .WithButton("Сбросить группу", BuildCustomId(VampireWizardAction.ResetAdvDisciplines, draft.CharacterId), ButtonStyle.Primary, row: 3)
                                      .WithButton("Сбросить весь шаг 4", BuildCustomId(VampireWizardAction.ResetAdvAll, draft.CharacterId), ButtonStyle.Danger, row: 3);
                                    if (VampireAdvantagesResolver.IsDisciplinesComplete(draft))
                                    {
                                        cb.WithButton("Далее → 4.2 (факты)", BuildCustomId(VampireWizardAction.NextAdvToBackgrounds, draft.CharacterId), ButtonStyle.Success, row: 3);
                                    }

                                    return cb.Build();
                                }

                                /// <summary>
                                /// UI Шага 4.2 «Факты биографии»: кнопка «Добавить факт» + SelectMenu
                                /// выбора активного факта + 4 кнопки действий (− ранг, + ранг, ✎ переименовать, 🗑 удалить),
                                /// аналогично Шагам 2 и 3.
                                /// </summary>
                                /// <remarks>
                                /// Кнопки действий рендерятся только если <paramref name="selectedBackground"/> непуст
                                /// и факт существует; иначе выводится «выберите факт выше».
                                /// Если <paramref name="pendingAdd"/> или <paramref name="pendingRename"/> истинно —
                                /// соответствующие кнопки блокируются и подписываются как «уже открыт ввод»,
                                /// чтобы игрок не нажимал их второй раз, пока бот ждёт текстового ответа.
                                /// <summary>
                                /// Перегрузка для тестов: только selectedBackground.
                                /// </summary>
                                public static MessageComponent BuildForBackgroundsStep(
                                    VampireCharacter draft,
                                    string? selectedBackground)
                                    => BuildForBackgroundsStep(draft, selectedBackground, pendingAdd: false, pendingRename: null);

                                /// </remarks>
                                public static MessageComponent BuildForBackgroundsStep(
                                    VampireCharacter draft,
                                    string? selectedBackground = null,
                                    bool pendingAdd = false,
                                    string? pendingRename = null)
                                {
                                    if (draft == null) throw new ArgumentNullException(nameof(draft));
                                    if (draft.CharacterId == Guid.Empty)
                                        throw new ArgumentException("CharacterId обязателен", nameof(draft));

                                    var cb = new ComponentBuilder();

                                    // Discord лимит — 5 ActionRow, до 5 элементов в каждом.
                                    // Шаг 4.2 имеет 5 логических рядов, задаём row явно.
                                    // Ряд 0: «Добавить факт» (открывает текстовый ввод).
                                    // Если уже открыт ввод имени нового факта — блокируем кнопку
                                    // и показываем текст «Введите имя (ввод ниже)».
                                    // Кнопка также блокируется, когда:
                                    //   — исчерпан лимит количества фактов (MaxBackgroundsPerCharacter);
                                    //   — ИСЧЕРПАН ПУЛ ПУНКТОВ (BackgroundPool): даже если < MaxBackgrounds,
                                    //     новый факт с рангом 1 не влезет в пул.
                                    // До этой правки при RemainingBackgroundPool == 0 кнопка оставалась
                                    // активной и игрок успевал отправить имя, но получал «❌ Пул исчерпан»,
                                    // а ask-сообщение оставалось висеть в DM (см. баг bg-add-when-pool-empty).
                                    var addFactLimitReached = draft.Backgrounds != null
                                        && draft.Backgrounds.Count >= VampireAdvantagesCatalog.MaxBackgroundsPerCharacter;
                                    var poolExhausted = VampireAdvantagesResolver.RemainingBackgroundPool(draft) <= 0;
                                    var addFactDisabled = pendingAdd || addFactLimitReached || poolExhausted;
                                    string addFactLabel;
                                    if (pendingAdd)
                                    {
                                        addFactLabel = "✏️ Введите имя факта (ввод ниже)";
                                    }
                                    else if (addFactLimitReached)
                                    {
                                        addFactLabel = $"Добавить факт (лимит {VampireAdvantagesCatalog.MaxBackgroundsPerCharacter})";
                                    }
                                    else if (poolExhausted)
                                    {
                                        addFactLabel = "Добавить факт (пул исчерпан)";
                                    }
                                    else
                                    {
                                        addFactLabel = "Добавить факт";
                                    }
                                    cb.WithButton(
                                        addFactLabel,
                                        BuildCustomId(VampireWizardAction.BackgroundAdd, draft.CharacterId),
                                        ButtonStyle.Secondary,
                                        disabled: addFactDisabled,
                                        row: 0);

                                    // Ряд 1: SelectMenu выбора активного факта (если есть хоть один).
                                    if (draft.Backgrounds != null && draft.Backgrounds.Count > 0)
                                    {
                                        var allMenu = BuildBackgroundSelect(draft, selectedBackground);
                                        if (allMenu != null) cb.WithSelectMenu(allMenu, row: 1);
                                    }

                                    // Ряд 2: 4 кнопки действий над активным фактом (−, +, ✎, 🗑).
                                    // Все кнопки несут имя факта в arg — иначе обработчик
                                    // падает в «Внутренняя ошибка визарда (adv без аргумента)».
                                    int? selectedRank = null;
                                    if (!string.IsNullOrWhiteSpace(selectedBackground)
                                        && draft.Backgrounds != null
                                        && draft.Backgrounds.TryGetValue(selectedBackground!, out var r))
                                    {
                                        selectedRank = r;
                                    }
                                    var hasSelection = selectedRank.HasValue;
                                    // Авт-факт «Поколение» — управляется Шагом 1: все кнопки редактирования блокируем.
                                    var selectedIsGeneration = !string.IsNullOrWhiteSpace(selectedBackground)
                                        && VampireAdvantagesResolver.IsGenerationBackground(selectedBackground!);
                                    var decDisabled = !hasSelection || selectedRank!.Value <= 1 || selectedIsGeneration;
                                    var incDisabled = !hasSelection || selectedRank!.Value >= VampireAdvantagesCatalog.PerFieldCap || selectedIsGeneration;
                                    // «✎ Переименовать» блокируется, если уже открыт ввод переименования
                                    // ИЛИ не выбран активный факт.
                                    var renameActive = !string.IsNullOrEmpty(pendingRename);
                                    var renameDisabled = !hasSelection || renameActive || selectedIsGeneration;
                                    string renameLabel = renameActive
                                        ? $"✎ Введите новое имя «{Truncate(pendingRename!, 14)}»"
                                        : "✎ Переименовать";
                                    var removeDisabled = !hasSelection || selectedIsGeneration;
                                    // В кнопках −/+ авт-факта поясняем, почему они мертвы.
                                    string decLabel = selectedIsGeneration ? "− авто" : "− ранг";
                                    string incLabel = selectedIsGeneration ? "+ авто" : "+ ранг";

                                    var selArg = selectedBackground ?? string.Empty;
                                    cb.WithButton(decLabel,
                                        BuildCustomIdWithArg(VampireWizardAction.BackgroundDec, draft.CharacterId, selArg),
                                        ButtonStyle.Secondary, disabled: decDisabled, row: 2)
                                      .WithButton(incLabel,
                                        BuildCustomIdWithArg(VampireWizardAction.BackgroundInc, draft.CharacterId, selArg),
                                        ButtonStyle.Secondary, disabled: incDisabled, row: 2)
                                      .WithButton("⏫ Макс.",
                                       BuildCustomIdWithArg(VampireWizardAction.BackgroundMax, draft.CharacterId, selArg),
                                       ButtonStyle.Secondary, disabled: incDisabled, row: 2)
                                      .WithButton(renameLabel,
                                        BuildCustomIdWithArg(VampireWizardAction.BackgroundRename, draft.CharacterId, selArg),
                                        ButtonStyle.Secondary, disabled: renameDisabled, row: 2)
                                      .WithButton("🗑 Удалить",
                                        BuildCustomIdWithArg(VampireWizardAction.BackgroundRemove, draft.CharacterId, selArg),
                                        ButtonStyle.Danger, disabled: removeDisabled, row: 2);

                                    // Ряд 4: единый ряд «⬅ Назад / Сбросить группу / Сбросить всё / Далее» (только при завершении).
                                    // Шаг 4.2 — 5 рядов: 0=Добавить, 1=SelectMenu, 2=±/✎/🗑, 3=пусто, 4=навигация.
                                    // Ряд 3 оставляем пустым по логике Шагов 2/3 (SelectMenu + ± = 2 ряда; у нас + 2 кнопки = 3 ряда).
                                    cb.WithButton("⬅ Назад (4.1)", BuildCustomId(VampireWizardAction.BackToDisciplines, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                      .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                      .WithButton("Сбросить группу", BuildCustomId(VampireWizardAction.ResetAdvBackgrounds, draft.CharacterId), ButtonStyle.Primary, row: 4)
                                      .WithButton("Сбросить весь шаг 4", BuildCustomId(VampireWizardAction.ResetAdvAll, draft.CharacterId), ButtonStyle.Danger, row: 4);
                                    if (VampireAdvantagesResolver.IsBackgroundsComplete(draft))
                                    {
                                        cb.WithButton("Далее → 4.3 (добродетели)", BuildCustomId(VampireWizardAction.NextAdvToVirtues, draft.CharacterId), ButtonStyle.Success, row: 4);
                                    }

                                    return cb.Build();
                                }

                                /// <summary>
                                /// UI Шага 4.3 «Добродетели»: 1 SelectMenu с 3 фиксированными добродетелями (± по 1).
                                /// </summary>
                                public static MessageComponent BuildForVirtuesStep(
                                    VampireCharacter draft,
                                    string? selectedVirtue = null)
                                {
                                    if (draft == null) throw new ArgumentNullException(nameof(draft));
                                    if (draft.CharacterId == Guid.Empty)
                                        throw new ArgumentException("CharacterId обязателен", nameof(draft));

                                    var cb = new ComponentBuilder();

                                    // Discord лимит — 5 ActionRow, до 5 элементов в каждом.
                                    // Шаг 4.3 имеет 4 логических ряда, задаём row явно.
                                    // Ряд 0: SelectMenu с 3 фиксированными добродетелями (± по 1).
                                    cb.WithSelectMenu(BuildVirtueChoiceSelect(draft, selectedVirtue), row: 0);

                                    // Ряд 1: кнопки −/+. Активны только если выбрана добродетель.
                                    var selInList = !string.IsNullOrEmpty(selectedVirtue) &&
                                                     VampireParameterCatalog.Virtues.Contains(selectedVirtue);
                                    if (selInList)
                                    {
                                        var cur = VampireAdvantagesResolver.GetVirtueValue(draft, selectedVirtue!);
                                        var remaining = VampireAdvantagesResolver.RemainingVirtuePool(draft);
                                        var decDisabled = cur <= VampireAdvantagesCatalog.MinVirtue;
                                        var incDisabled = cur >= VampireAdvantagesCatalog.PerFieldCap || remaining <= 0;

                                        // Показываем ЗНАЧЕНИЕ после нажатия (как в Шаге 3).
                                        var decShown = decDisabled ? cur : cur - 1;
                                        var incShown = incDisabled ? cur : cur + 1;
                                        cb.WithButton($"− {selectedVirtue} ({decShown})",
                                            BuildCustomIdWithArg(VampireWizardAction.VirtueDec, draft.CharacterId, selectedVirtue!),
                                            ButtonStyle.Secondary, disabled: decDisabled, row: 1);
                                        cb.WithButton($"+ {selectedVirtue} ({incShown})",
                                            BuildCustomIdWithArg(VampireWizardAction.VirtueInc, draft.CharacterId, selectedVirtue!),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 1);
                                        // П.11 фидбека: «⏫ Макс.» — сразу поднять до максимума.
                                        cb.WithButton("⏫ Макс.",
                                            BuildCustomIdWithArg(VampireWizardAction.VirtueMax, draft.CharacterId, selectedVirtue!),
                                            incDisabled ? ButtonStyle.Secondary : ButtonStyle.Primary, disabled: incDisabled, row: 1);
                                    }
                                    else
                                    {
                                        cb.WithButton("Выберите добродетель (меню выше)",
                                            BuildNoopCustomId(draft.CharacterId, "virtue-row1"),
                                            ButtonStyle.Secondary, disabled: true, row: 1);
                                    }

                                    // Ряд 3: единый ряд «⬅ Назад / Сбросить группу / Сбросить всё / Далее» (только при завершении).
                                    cb.WithButton("⬅ Назад (4.2)", BuildCustomId(VampireWizardAction.BackToBackgrounds, draft.CharacterId), ButtonStyle.Secondary, row: 3)
                                      .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 3)
                                      .WithButton("Сбросить группу", BuildCustomId(VampireWizardAction.ResetAdvVirtues, draft.CharacterId), ButtonStyle.Primary, row: 3)
                                      .WithButton("Сбросить весь шаг 4", BuildCustomId(VampireWizardAction.ResetAdvAll, draft.CharacterId), ButtonStyle.Danger, row: 3);
                                    if (VampireAdvantagesResolver.IsVirtuesComplete(draft))
                                    {
                                        // Шаг 5 «Последние штрихи» разделён на 5.1 (Достоинства/Недостатки) и
                                        // 5.2 (свободные поинты). NextAdvToFinishing ведёт на 5.1.
                                        cb.WithButton("Далее → Шаг 5.1", BuildCustomId(VampireWizardAction.NextAdvToFinishing, draft.CharacterId), ButtonStyle.Success, row: 3);
                                    }

                                    return cb.Build();
                                }

                                                                    /// <summary>
                                                                    /// UI Шага 5 «Последние штрихи» в виде 3-шагового каскада:
                                                                    /// (1) категория → (2) подгруппа (для Attribute/Ability) → (3) поле.
                                                                    /// </summary>
                                                                    /// <param name="draft">Текущий черновик.</param>
                                                                    /// <param name="step">Текущий шаг каскада.</param>
                                                                    /// <param name="target">Выбранный target (если step = Subgroup или Field).</param>
                                                                    /// <param name="subgroup">Выбранная подгруппа (если step = Field).</param>
                                                                    public static MessageComponent BuildForFinishingStep(
                                                                        VampireCharacter draft,
                                                                        VampireFreebieCascadeStep step = VampireFreebieCascadeStep.Target,
                                                                        VampireFinishingResolver.FreebieTarget? target = null,
                                                                        string? subgroup = null)
                                                                    {
                                                                        if (draft == null) throw new ArgumentNullException(nameof(draft));
                                                                        if (draft.CharacterId == Guid.Empty)
                                                                            throw new ArgumentException("CharacterId обязателен", nameof(draft));

                                                                        var cb = new ComponentBuilder();

                                                                        // Step 1 (Target) и Step 2 (Subgroup) — в любом случае
                                                                        // показываем SelectMenu с 7 категориями.
                                                                        // Step 3 (Field) — показываем поля выбранной подгруппы.
                                                                                                                                                // Пункт 21: после заморозки Шага 5 (ConfirmStep5) SelectMenu
                                                                                                                                                // трат НЕ показываем: пункты уже зафиксированы. Только
                                                                                                                                                // специализации.
                                                                                                                                                var finalizedNow = VampireFinishingResolver.IsStep5Finalized(draft);
                                                                                                                                                if (!finalizedNow)
                                                                                                                                                {
                                                                                                                                                    switch (step)
                                                                                                                                                    {
                                                                                                                                                        case VampireFreebieCascadeStep.None:
                                                                                                                                                        case VampireFreebieCascadeStep.Target:
                                                                                    BuildFinishingTargetSelect(cb, draft);
                                                                                                                                                            break;
                                                                                                                                                        case VampireFreebieCascadeStep.Subgroup:
                                                                                                                                                            if (target.HasValue && !BuildFinishingSubgroupSelect(cb, draft, target.Value))
                                                                                                                                                                BuildFinishingTargetSelect(cb, draft);
                                                                                                                                                            else if (!target.HasValue)
                                                                                                                                                                BuildFinishingTargetSelect(cb, draft);
                                                                                                                                                            break;
                                                                                                                                                        case VampireFreebieCascadeStep.Field:
                                                                                                                                                            if (target.HasValue)
                                                                                                                                                                BuildFinishingFieldSelect(cb, draft, target.Value, subgroup);
                                                                                                                                                            else
                                                                                                                                                                BuildFinishingTargetSelect(cb, draft);
                                                                                                                                                            break;
                                                                                                                                                    }
                                                                                                                                                }

                                                                        // Специализации доступны только после завершения Шага 5.
                                                                        // V20 стр. 101: специализация требуется при значении ≥ 4; Шаг 2/3 дают
                                                                        // максимум 3, поэтому ждём Шаг 5. Завершение = либо пул = 0,
                                                                        // либо явное подтверждение игрока через диалог.
                                                                        // Дополнительно: пока игрок ещё на Step = Target (не сделал первый
                                                                        // выбор в каскаде), специализации прячем — иначе игрок может случайно
                                                                        // выставить специализацию, не разобравшись с freebie.
                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var finalized = VampireFinishingResolver.IsStep5Finalized(draft);
                                                                        var allowSpecMenu = (finalized || remaining == 0) && step != VampireFreebieCascadeStep.Target;
                                                                        if (allowSpecMenu)
                                                                        {
                                                                            var specMenu = BuildSpecializationSelect(draft);
                                                                            if (specMenu != null) cb.WithSelectMenu(specMenu, row: 1);
                                                                        }
                                                                        else if (remaining > 0 && !finalized)
                                                                        {
                                                                            // Пул ещё не пуст и Шаг 5 не подтверждён — предлагаем подтвердить.
                                                                            cb.WithButton(
                                                                                $"⚠ Подтвердить и заморозить (ост. {remaining})",
                                                                                BuildCustomId(VampireWizardAction.FinishingFinalize, draft.CharacterId),
                                                                                ButtonStyle.Danger,
                                                                                row: 1);
                                                                        }

                                                                        // Кнопка «⬅ Назад к предыдущему шагу каскада» (только на Step 2/3).
                                                                        if (step == VampireFreebieCascadeStep.Subgroup)
                                                                        {
                                                                            cb.WithButton("⬅ Назад к категориям",
                                                                                BuildCustomId(VampireWizardAction.FinishingBackFromSubgroup, draft.CharacterId),
                                                                                ButtonStyle.Secondary,
                                                                                row: 2);
                                                                        }
                                                                        else if (step == VampireFreebieCascadeStep.Field)
                                                                        {
                                                                            cb.WithButton("⬅ Назад к подгруппам",
                                                                                BuildCustomId(VampireWizardAction.FinishingBackFromField, draft.CharacterId),
                                                                                ButtonStyle.Secondary,
                                                                                row: 2);
                                                                        }

                                                                        // Ряд 4: единый ряд навигации Шага 5 (аналогично Шагам 2–4.3).
                                                                        // Шаг 5.2 — это подшаг внутри Шага 5, поэтому возврат идёт на Шаг 5.1
                                                                        // (Merits/Flaws), а не сразу на 4.3. Иначе игрок теряет состояние
                                                                        // каскада без возможности вернуться на 5.1.
                                                                        cb.WithButton("⬅ Назад (5.1)", BuildCustomId(VampireWizardAction.FinishingBackToMfStep, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                                                          .WithButton(VampireWizardStepHelp.ButtonLabel, BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId), ButtonStyle.Secondary, row: 4)
                                                                          .WithButton("Сбросить всё", BuildCustomId(VampireWizardAction.FinishingReset, draft.CharacterId), ButtonStyle.Danger, row: 4);

                                                                        // Пункт 19: кнопка «Готово → лист» доступна только когда Шаг 5
                                                                        // действительно завершён — все freebie распределены (или подтверждены)
                                                                        // И нет пропущенных специализаций (≥4 без специализации).
                                                                        var finishingComplete = VampireFinishingResolver.IsFinishingComplete(draft);
                                                                        var finishingTrulyComplete = VampireFinishingResolver.IsFinishingTrulyComplete(draft);
                                                                        var missingSpecs = VampireFinishingResolver.CountMissingSpecializations(draft);
                                                                        var doneButton = new ButtonBuilder()
                                                                            .WithLabel(finishingTrulyComplete
                                                                                ? "Готово → лист"
                                                                                : finishingComplete
                                                                                    ? $"Готово → лист (сначала задайте специализации: {missingSpecs})"
                                                                                    : $"Готово → лист (сначала распределите или подтвердите, ост. {remaining})")
                                                                            .WithCustomId(BuildCustomId(VampireWizardAction.FinishingDone, draft.CharacterId))
                                                                            .WithStyle(ButtonStyle.Success)
                                                                            .WithDisabled(!finishingTrulyComplete);
                                                                        cb.WithButton(doneButton, row: 4);

                                                                        return cb.Build();
                                                                    }

                                                                    /// <summary>
                                                                    /// Step 1 каскада Шага 5: 6 категорий свободных пунктов.
                                                                    /// В лейбле — категория и цена одного пункта. Текущие вложения НЕ показываем.
                                                                    /// </summary>
                                                                    private static void BuildFinishingTargetSelect(
                                                                        ComponentBuilder cb,
                                                                        VampireCharacter draft)
                                                                    {
                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var menu = new SelectMenuBuilder()
                                                                            .WithCustomId(BuildCustomId(VampireWizardAction.FinishingPickTarget, draft.CharacterId))
                                                                            .WithPlaceholder($"Куда потратить? (ост. {remaining} свободных)");

                                                                        // 7 категорий: Attribute, Ability, Discipline, Background, Virtue, Humanity, Willpower.
                                                                        // Для Attribute и Ability после выбора покажем подгруппу.
                                                                        var targets = new (VampireFinishingResolver.FreebieTarget Target, string Label, bool HasSubgroup)[]
                                                                        {
                                                                            (VampireFinishingResolver.FreebieTarget.Attribute,  "Характеристика", true),
                                                                            (VampireFinishingResolver.FreebieTarget.Ability,    "Способность",    true),
                                                                            (VampireFinishingResolver.FreebieTarget.Discipline, "Дисциплина",     false),
                                                                            (VampireFinishingResolver.FreebieTarget.Background, "Факт",           false),
                                                                            (VampireFinishingResolver.FreebieTarget.Virtue,     "Добродетель",    false),
                                                                            (VampireFinishingResolver.FreebieTarget.Humanity,   "Человечность",   false),
                                                                            (VampireFinishingResolver.FreebieTarget.Willpower,  "Воля",           false),
                                                                        };

                                                                        foreach (var t in targets)
                                                                        {
                                                                            var cost = VampireFinishingResolver.CostOf(t.Target);
                                                                            // Неразрывный пробел в начале лейбла — визуальный отступ от рамки SelectMenu.
                                                                            var label = $"\u00A0{t.Label} (-{cost})";
                                                                            // Человечность/Воля — кнопка-начисление сразу. Подгруппа не нужна:
                                                                                                                                                    // это атомарные поля.
                                                                                                                                                    var desc = (t.Target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                                                                                                                || t.Target == VampireFinishingResolver.FreebieTarget.Willpower)
                                                                                                                                                        ? "одно нажатие — +1 или −1"
                                                                                                                                                        : t.HasSubgroup
                                                                                                                                                            ? "выбрать подгруппу (Физ/Соц/Мент или Таланты/Навыки/Знания)"
                                                                                                                                                            : "выбрать поле";
                                                                                                                                                    menu.AddOption(new SelectMenuOptionBuilder()
                                                                                                                                                        .WithLabel(TruncateLabel(label, 25))
                                                                                                                                                        .WithValue(((int)t.Target).ToString())
                                                                                                                                                        .WithDescription(TruncateLabel(desc, 50)));
                                                                                                                                                }

                                                                        cb.WithSelectMenu(menu, row: 0);
                                                                    }

                                                                    /// <summary>
                                                                    /// Step 2 каскада Шага 5: подгруппы для Attribute (Physical/Social/Mental)
                                                                    /// и Ability (Talents/Skills/Knowledges). Для остальных категорий возвращает false —
                                                                    /// вызывающий код должен показать Step 1.
                                                                    /// </summary>
                                                                    /// <returns>true, если SelectMenu добавлен; false, если для target нет подгрупп.</returns>
                                                                    private static bool BuildFinishingSubgroupSelect(
                                                                        ComponentBuilder cb,
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target)
                                                                    {
                                                                        if (target != VampireFinishingResolver.FreebieTarget.Attribute
                                                                            && target != VampireFinishingResolver.FreebieTarget.Ability)
                                                                        {
                                                                            return false;
                                                                        }

                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var menu = new SelectMenuBuilder()
                                                                            .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.FinishingPickSubgroup, draft.CharacterId, ((int)target).ToString()))
                                                                            .WithPlaceholder($"Подгруппа? (ост. {remaining} свободных)");

                                                                        if (target == VampireFinishingResolver.FreebieTarget.Attribute)
                                                                        {
                                                                            foreach (var group in new[] { "Physical", "Social", "Mental" })
                                                                            {
                                                                                menu.AddOption(new SelectMenuOptionBuilder()
                                                                                    .WithLabel(TruncateLabel(GroupLabel(group), 25))
                                                                                    .WithValue(group)
                                                                                    .WithDescription("3 характеристики этой группы"));
                                                                            }
                                                                        }
                                                                        else // Ability
                                                                        {
                                                                            foreach (var group in new[] { "Talents", "Skills", "Knowledges" })
                                                                            {
                                                                                menu.AddOption(new SelectMenuOptionBuilder()
                                                                                    .WithLabel(TruncateLabel(GroupLabel(group), 25))
                                                                                    .WithValue(group)
                                                                                    .WithDescription("10 способностей этой группы"));
                                                                            }
                                                                        }

                                                                        cb.WithSelectMenu(menu, row: 0);
                                                                        return true;
                                                                    }

                                                                    /// <summary>
                                                                    /// Step 3 каскада Шага 5: поля выбранной подгруппы с текущими значениями и ценой.
                                                                    /// </summary>
                                                                    private static void BuildFinishingFieldSelect(
                                                                        ComponentBuilder cb,
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target,
                                                                        string? subgroup)
                                                                    {
                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var cost = VampireFinishingResolver.CostOf(target);
                                                                                                                                            // Плейсхолдер: для Humanity/Willpower пишем «±1» — это атомарное
                                                                                                                                            // действие, а не выбор поля из списка.
                                                                                                                                            var placeholder = (target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                                                                                                               || target == VampireFinishingResolver.FreebieTarget.Willpower)
                                                                                                                                                ? $"Человечность/Воля ±1? (ост. {remaining}, цена -{cost})"
                                                                                                                                                : $"Поле? (ост. {remaining}, цена -{cost})";
                                                                                                                                            var menu = new SelectMenuBuilder()
                                                                                                                                                .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.FinishingApplyField, draft.CharacterId, ((int)target).ToString()))
                                                                                                                                                .WithPlaceholder(placeholder);

                                                                        if (target == VampireFinishingResolver.FreebieTarget.Humanity)
                                                                        {
                                                                            AppendHumanityWillpowerOptions(menu, draft, target);
                                                                        }
                                                                        else if (target == VampireFinishingResolver.FreebieTarget.Willpower)
                                                                        {
                                                                            AppendHumanityWillpowerOptions(menu, draft, target);
                                                                        }
                                                                        else
                                                                        {
                                                                            // Список полей зависит от target и subgroup.
                                                                            var fields = ResolveFinishingFields(draft, target, subgroup);
                                                                            foreach (var field in fields)
                                                                            {
                                                                                // Пункт 15: «cur» в плейсхолдере — итог (база + freebie),
                                                                                // а canDec зависит только от freebie-бонуса, иначе на новом
                                                                                // драфте (база=1) у каждого поля появлялось бы лишнее «−».
                                                                                var cur = ReadFinishingFieldValue(draft, target, field);
                                                                                var curFreebie = VampireFinishingResolver.ReadFieldValue(draft, target, field);
                                                                                var hardCap = TargetHardCap(target);
                                                                                var canAdd = remaining >= cost && cur + 1 <= hardCap;
                                                                                var canDec = curFreebie > 0;
                                                                                if (canAdd)
                                                                                {
                                                                                    var incValue = $"+:{target}:{field}";
                                                                                    menu.AddOption(new SelectMenuOptionBuilder()
                                                                                        .WithLabel($"+ {Truncate(field, 18)} ({cur}→{cur + 1})")
                                                                                        .WithValue(incValue)
                                                                                        .WithDescription($"-{cost} свободных"));
                                                                                }
                                                                                if (canDec)
                                                                                {
                                                                                    var decValue = $"−:{target}:{field}";
                                                                                    menu.AddOption(new SelectMenuOptionBuilder()
                                                                                        .WithLabel($"− {Truncate(field, 18)} ({cur}→{cur - 1})")
                                                                                        .WithValue(decValue)
                                                                                        .WithDescription($"+{cost} свободных"));
                                                                                }
                                                                            }

                                                                            // Пункт 17: «+ Новый факт» — открывает текстовый ввод имени,
                                                                            // не начисляет уровень. Доступно пока < MaxBackgroundsPerCharacter.
                                                                            if (target == VampireFinishingResolver.FreebieTarget.Background
                                                                                && (draft.Backgrounds == null
                                                                                    || draft.Backgrounds.Count < VampireAdvantagesCatalog.MaxBackgroundsPerCharacter))
                                                                            {
                                                                                menu.AddOption(new SelectMenuOptionBuilder()
                                                                                    .WithLabel("+ Новый факт")
                                                                                    .WithValue("+:new_background")
                                                                                    .WithDescription($"ввести имя нового факта (-{cost})"));
                                                                            }
                                                                        }

                                                                        // Защита от BASE_TYPE_BAD_LENGTH: Discord не принимает SelectMenu с 0 опций.
                                                                        // Если все опции отфильтровались (например, все поля уже на кэпе и нет
                                                                        // freebie-бонуса для −), не добавляем меню — вместо него кнопка «⬅ Назад»
                                                                        // и текст-предупреждение показываются в BuildForFinishingStep.
                                                                        if (menu.Options.Count == 0)
                                                                            return;
                                                                        cb.WithSelectMenu(menu, row: 0);
                                                                    }

                                                                    /// <summary>
                                                                    /// Публичный счётчик опций, которые будут показаны в SelectMenu
                                                                    /// Шага 5 для выбранной категории (target) и подгруппы (subgroup).
                                                                    /// Нужен <c>ModifyFinishingStepAsync</c>, чтобы показать текст-предупреждение
                                                                    /// ДО сборки компонентов: «⚠ Для дисциплин нужно 7 очков, у вас 5» — иначе
                                                                    /// игрок видел пустой экран без SelectMenu и не понимал, что делать.
                                                                    /// </summary>
                                                                    public static int CountFinishingFieldOptions(
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target,
                                                                        string? subgroup)
                                                                    {
                                                                        if (draft == null) return 0;
                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var cost = VampireFinishingResolver.CostOf(target);

                                                                        if (target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                            || target == VampireFinishingResolver.FreebieTarget.Willpower)
                                                                        {
                                                                            var cur = target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                                ? Math.Max(0, draft.HumanityBonus)
                                                                                : Math.Max(0, draft.WillpowerBonus);
                                                                            var (hardCap, _) = VampireFinishingResolver.GetCaps(target, draft);
                                                                            int n = 0;
                                                                            if (remaining >= cost && cur + 1 <= hardCap) n++;
                                                                            if (cur > 0) n++;
                                                                            return n;
                                                                        }

                                                                        var fields = ResolveFinishingFields(draft, target, subgroup);
                                                                        var hardCapField = TargetHardCap(target);
                                                                        int count = 0;
                                                                        foreach (var field in fields)
                                                                        {
                                                                            var cur = ReadFinishingFieldValue(draft, target, field);
                                                                            var curFreebie = VampireFinishingResolver.ReadFieldValue(draft, target, field);
                                                                            if (remaining >= cost && cur + 1 <= hardCapField) count++;
                                                                            if (curFreebie > 0) count++;
                                                                        }
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Background
                                                                            && (draft.Backgrounds == null
                                                                                || draft.Backgrounds.Count < VampireAdvantagesCatalog.MaxBackgroundsPerCharacter))
                                                                        {
                                                                            count++; // "+ Новый факт"
                                                                        }
                                                                        return count;
                                                                    }

                                                                    private static void AppendHumanityWillpowerOptions(
                                                                        SelectMenuBuilder menu,
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target)
                                                                    {
                                                                        if (target != VampireFinishingResolver.FreebieTarget.Humanity
                                                                            && target != VampireFinishingResolver.FreebieTarget.Willpower)
                                                                        {
                                                                            return;
                                                                        }

                                                                        var label = target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                            ? "Человечность"
                                                                            : "Воля";
                                                                        var remaining = VampireFinishingResolver.RemainingFreebies(draft);
                                                                        var cost = VampireFinishingResolver.CostOf(target);
                                                                        var cur = target == VampireFinishingResolver.FreebieTarget.Humanity
                                                                            ? Math.Max(0, draft.HumanityBonus)
                                                                            : Math.Max(0, draft.WillpowerBonus);
                                                                        var (hardCap, _) = VampireFinishingResolver.GetCaps(target, draft);
                                                                        var canAdd = remaining >= cost && cur + 1 <= hardCap;
                                                                        var canDec = cur > 0;
                                                                        if (canAdd)
                                                                        {
                                                                            menu.AddOption(new SelectMenuOptionBuilder()
                                                                                .WithLabel($"+ {Truncate(label, 18)} ({cur}→{cur + 1})")
                                                                                .WithValue($"+:{target}:{label}")
                                                                                .WithDescription($"-{cost} свободных"));
                                                                        }
                                                                        if (canDec)
                                                                        {
                                                                            menu.AddOption(new SelectMenuOptionBuilder()
                                                                                .WithLabel($"− {Truncate(label, 18)} ({cur}→{cur - 1})")
                                                                                .WithValue($"−:{target}:{label}")
                                                                                .WithDescription($"+{cost} свободных"));
                                                                        }
                                                                    }

                                                                    /// <summary>Получить список имён полей для target+subgroup.</summary>
                                                                    private static IEnumerable<string> ResolveFinishingFields(
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target,
                                                                        string? subgroup)
                                                                    {
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Attribute)
                                                                        {
                                                                            if (subgroup == "Physical") return new[] { "Сила", "Ловкость", "Выносливость" };
                                                                            if (subgroup == "Social")   return new[] { "Обаяние", "Манипуляция", "Привлекательность" };
                                                                            if (subgroup == "Mental")   return new[] { "Восприятие", "Интеллект", "Смекалка" };
                                                                            return AttributeFieldNames();
                                                                        }
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Ability)
                                                                        {
                                                                            if (subgroup == "Talents")    return FilterAbilityGroup(VampireAbilityGroup.Talents);
                                                                            if (subgroup == "Skills")     return FilterAbilityGroup(VampireAbilityGroup.Skills);
                                                                            if (subgroup == "Knowledges") return FilterAbilityGroup(VampireAbilityGroup.Knowledges);
                                                                            return AbilityFieldNames();
                                                                        }
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Discipline)
                                                                            return VampireAdvantagesResolver.EffectiveDisciplineSlots(draft);
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Background)
                                                                                                                                                    return draft.Backgrounds?.Keys.ToList() ?? new List<string>();
                                                                        if (target == VampireFinishingResolver.FreebieTarget.Virtue)
                                                                            return VampireParameterCatalog.Virtues;
                                                                        return System.Array.Empty<string>();
                                                                    }

                                                                    private static string[] FilterAbilityGroup(VampireAbilityGroup group)
                                                                        => VampireAbilitiesCatalog.NamesInGroup(group).ToArray();

                                                                    private static int ReadFinishingFieldValue(
                                                                        VampireCharacter draft,
                                                                        VampireFinishingResolver.FreebieTarget target,
                                                                        string field)
                                                                    {
                                                                        return target switch
                                                                        {
                                                                            // Пункт 15: показываем итог (база + freebie), а не только freebie-бонус,
                                                                            // чтобы плейсхолдер «+ Сила (X→X+1)» отражал реальное значение.
                                                                            VampireFinishingResolver.FreebieTarget.Attribute  => VampireFinishingResolver.ReadAttributeValue(draft, field),
                                                                            VampireFinishingResolver.FreebieTarget.Ability    => VampireFinishingResolver.ReadAbilityValue(draft,   field),
                                                                            VampireFinishingResolver.FreebieTarget.Discipline => VampireAdvantagesResolver.GetDisciplineValue(draft, field),
                                                                            VampireFinishingResolver.FreebieTarget.Background => VampireAdvantagesResolver.GetBackgroundRank(draft, field),
                                                                            VampireFinishingResolver.FreebieTarget.Virtue     => VampireAdvantagesResolver.GetVirtueValue(draft, field),
                                                                            _ => 0,
                                                                        };
                                                                    }

                                                                    private static int TargetHardCap(VampireFinishingResolver.FreebieTarget target) => target switch
                                                                    {
                                                                        VampireFinishingResolver.FreebieTarget.Attribute  => 5,
                                                                        VampireFinishingResolver.FreebieTarget.Ability    => 5,
                                                                        VampireFinishingResolver.FreebieTarget.Discipline => 5,
                                                                        VampireFinishingResolver.FreebieTarget.Background => 5,
                                                                        VampireFinishingResolver.FreebieTarget.Virtue     => 5,
                                                                        VampireFinishingResolver.FreebieTarget.Humanity   => 10,
                                                                        VampireFinishingResolver.FreebieTarget.Willpower  => 10,
                                                                        _ => 5,
                                                                    };

                                                                    private static string GroupLabel(string en) => en switch
                                                                    {
                                                                        "Physical"   => "Физические (Сила/Лов/Вын)",
                                                                        "Social"     => "Социальные (Обаяние/Манип/Привл)",
                                                                        "Mental"     => "Ментальные (Восп/Инт/Смек)",
                                                                        "Talents"    => "Таланты",
                                                                        "Skills"     => "Навыки",
                                                                        "Knowledges" => "Знания",
                                                                        _ => en,
                                                                    };

                                                                    /// <summary>
                                                                    /// SelectMenu специализаций Шага 5: показывает характеристики и способности
                                                                    /// с итоговым значением ≥ 4. Возвращает null, если ни одна не подходит
                                                                    /// (тогда ряд не добавляется в UI).
                                                                    /// </summary>
                                                                    internal static SelectMenuBuilder? BuildSpecializationSelect(VampireCharacter draft)
                                                                    {
                                                                        var eligible = new List<(string Name, int Cur, string Spec)>();

                                                                        // Характеристики.
                                                                        foreach (var name in new[] {
                                                                            VampireAttributeCatalog.Physical, VampireAttributeCatalog.Social, VampireAttributeCatalog.Mental
                                                                        }.SelectMany(g => g))
                                                                        {
                                                                            // Skip база = 0 (Носферату/Последователь Сета — Привлекательность).
                                                                            if (GetBaseValue(draft, name) == 0 && GetAttrValue(draft, name) == 0) continue;
                                                                            var cur = draft.GetAttributeValue(name);
                                                                            if (cur < 4) continue;
                                                                            var spec = VampireAbilitiesResolver.GetSpecialization(draft, name);
                                                                            eligible.Add((name, cur, spec));
                                                                        }

                                                                        // Способности.
                                                                        foreach (var group in new[] { VampireAbilityGroup.Talents, VampireAbilityGroup.Skills, VampireAbilityGroup.Knowledges })
                                                                        {
                                                                            foreach (var name in VampireAbilitiesCatalog.NamesInGroup(group))
                                                                            {
                                                                                var cur = draft.GetAbilityValue(name);
                                                                                if (cur < 4) continue;
                                                                                var spec = VampireAbilitiesResolver.GetSpecialization(draft, name);
                                                                                eligible.Add((name, cur, spec));
                                                                            }
                                                                        }

                                                                        if (eligible.Count == 0) return null;

                                                                        var menu = new SelectMenuBuilder()
                                                                            .WithCustomId(BuildCustomId(VampireWizardAction.SpecChoice, draft.CharacterId))
                                                                                                                                                    .WithPlaceholder($"Специализация ({eligible.Count} пригодны)");

                                                                        foreach (var (name, cur, spec) in eligible)
                                                                        {
                                                                            var hasSpec = !string.IsNullOrEmpty(spec);
                                                                            var label = hasSpec ? $"{Truncate(name, 20)} ★" : name;
                                                                            var desc = hasSpec
                                                                                ? $"сейчас: {spec} — задать новую"
                                                                                : $"значение {cur} — задать";
                                                                            menu.AddOption(new SelectMenuOptionBuilder()
                                                                                .WithLabel(TruncateLabel(label, 25))
                                                                                .WithValue(name)
                                                                                .WithDescription(TruncateLabel(desc, 50)));
                                                                        }
                                                                        return menu;
                                                                    }

                                                                    private static IEnumerable<string> AttributeFieldNames() => new[]
                                                                    {
                                                                        "Сила", "Ловкость", "Выносливость",
                                                                        "Обаяние", "Манипуляция", "Привлекательность",
                                                                        "Восприятие", "Интеллект", "Смекалка",
                                                                    };

                                                                    private static IEnumerable<string> AbilityFieldNames() => new[]
                                                                    {
                                                                        "Атлетика", "Бдительность", "Драка", "Запугивание", "Красноречие",
                                                                        "Лидерство", "Уличное чутьё", "Хитрость", "Шестое чувство", "Эмпатия",
                                                                        "Вождение", "Воровство", "Выживание", "Исполнение", "Обращение с животными",
                                                                        "Ремесло", "Скрытность", "Стрельба", "Фехтование", "Этикет",
                                                                        "Гуманитарные науки", "Естественные науки", "Информатика", "Медицина", "Оккультизм",
                                                                        "Политика", "Расследование", "Финансы", "Электроника", "Юриспруденция",
                                                                    };

                                /// <summary>
                                /// SelectMenu Шага 4.1: список доступных дисциплин (только имена,
                                /// без пар ± — паттерн как в Шагах 2 и 3). После выбора
                                /// игрок жмёт −/+ под меню. Если передан
                                /// <paramref name="selectedDiscipline"/>, соответствующая опция
                                /// подсвечивается как «по умолчанию» (Discord ★).
                                /// </summary>
                                private static SelectMenuBuilder BuildDisciplineSelect(
                                    VampireCharacter draft,
                                    string? selectedDiscipline = null)
                                {
                                    // SelectMenu Шага 4.1 показывает ВСЕ доступные слоты
                                    // (включая непереименованные «Дисциплина N» для Каитифа).
                                    // Для непереименованных кнопки −/+ заблокированы отдельно —
                                    // их видимость в меню нужна игроку, чтобы понимать полный
                                    // набор слотов и инициировать переименование.
                                    var slots = VampireAdvantagesResolver.EffectiveDisciplineSlots(draft);
                                    var remaining = VampireAdvantagesResolver.RemainingDisciplinePool(draft);
                                    var menu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomId(VampireWizardAction.DisciplineSelect, draft.CharacterId))
                                        .WithPlaceholder($"Дисциплины: осталось {remaining} очков — выберите для −/+");

                                    foreach (var name in slots)
                                    {
                                        var cur = VampireAdvantagesResolver.GetDisciplineValue(draft, name);
                                        var isActive = !string.IsNullOrEmpty(selectedDiscipline) && name == selectedDiscipline;
                                        var isDefaultName = VampireAdvantagesResolver.IsDefaultCaitiffDisciplineSlot(draft, name);
                                        var label = isActive
                                            ? $"★ {Truncate(name, 22)} ({cur})"
                                            : $"{Truncate(name, 24)} ({cur})";

                                        // Для «Дисциплина N» (default Caitiff slot) −/+ заблокированы —
                                        // нужно сначала переименовать. Подсказка должна явно
                                        // об этом говорить, чтобы игрок не кликал в пустоту.
                                        string description = isDefaultName
                                            ? "сначала переименуйте — нажмите ✎ Переименовать"
                                            : isActive
                                                ? $"активная — нажмите −/+ ниже (сейчас {cur})"
                                                : $"текущее: {cur}; выбрать для −/+";

                                        menu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel(label)
                                            .WithValue(name)
                                            .WithDescription(description)
                                            .WithDefault(isActive));
                                    }

                                    return menu;
                                }

                                /// <summary>
                                /// SelectMenu Шага 4.2: выбор активного факта для редактирования кнопками
                                /// −/+ / Переименовать / Удалить (как в Шаге 2 и 3).
                                /// Каждая опция: <c>value = "{name}"</c>.
                                /// Если передан <paramref name="selectedBackground"/>, соответствующая опция
                                /// подсвечивается как «по умолчанию» (Discord префикс ★ в списке).
                                /// </summary>
                                private static SelectMenuBuilder? BuildBackgroundSelect(
                                    VampireCharacter draft,
                                    string? selectedBackground = null)
                                {
                                    if (draft.Backgrounds == null || draft.Backgrounds.Count == 0) return null;

                                    var menu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomId(VampireWizardAction.BackgroundSelect, draft.CharacterId))
                                        .WithPlaceholder($"Факты биографии ({draft.Backgrounds.Count} шт.) — выберите активный");

                                    foreach (var kv in draft.Backgrounds)
                                    {
                                        var name = kv.Key;
                                        var rank = kv.Value;
                                        var nameShort = Truncate(name, 32);
                                        var isActive = !string.IsNullOrEmpty(selectedBackground) && name == selectedBackground;
                                        // Авт-факт «Поколение»: редактирование запрещено — кнопки
                                        // ниже заблокированы, поэтому в описании предупреждаем.
                                        var isAutoGen = VampireAdvantagesResolver.IsGenerationBackground(name);

                                        menu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel($"{(isActive ? "★ " : "")}«{nameShort}» (ранг {rank})")
                                            .WithValue(name)
                                            .WithDescription(isAutoGen
                                                ? "авто: задаётся поколением на Шаге 1"
                                                : isActive
                                                    ? $"активный факт — нажмите −/+ / ✎ / 🗑 ниже"
                                                    : $"выбрать «{nameShort}» для редактирования")
                                            .WithDefault(isActive));
                                    }

                                    return menu;
                                }

                                /// <summary>
                                /// SelectMenu Шага 4.3 (новый формат): выбор одной добродетели,
                                /// после чего игрок нажимает −/+ под ним.
                                /// </summary>
                                private static SelectMenuBuilder BuildVirtueChoiceSelect(
                                    VampireCharacter draft,
                                    string? selected)
                                {
                                    var remaining = VampireAdvantagesResolver.RemainingVirtuePool(draft);
                                    var menu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomId(VampireWizardAction.VirtueSelect, draft.CharacterId))
                                        .WithPlaceholder(string.IsNullOrEmpty(selected)
                                            ? $"Добродетель для изменения… (пул: {remaining})"
                                            : $"Добродетель: {selected} (выберите другую)");

                                    foreach (var name in VampireParameterCatalog.Virtues)
                                    {
                                        var cur = VampireAdvantagesResolver.GetVirtueValue(draft, name);
                                        var label = $"{(name == selected ? "★ " : "")}{name}: {cur}";
                                        menu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel(label)
                                            .WithValue(name)
                                            .WithDescription($"текущее: {cur}"));
                                    }

                                    return menu;
                                }


                                /// <summary>
                                /// SelectMenu выбора специализации для конкретного параметра
                                /// (характеристики или способности). Опции: 3 подсказки из каталога
                                /// + «Своя…» (открывает текстовый ввод).
                                /// </summary>
                                /// <param name="paramName">Имя параметра (русское, как в каталоге).</param>
                                /// <param name="actionPrefix">Какой action использовать (SpecSet).</param>
                                public static SelectMenuBuilder BuildSpecChoiceSelect(
                                    VampireCharacter draft,
                                    string paramName)
                                {
                                    var menu = new SelectMenuBuilder()
                                        .WithCustomId(BuildCustomIdWithArg(VampireWizardAction.SpecChoice, draft.CharacterId, paramName))
                                        .WithPlaceholder($"Специализация «{paramName}»");

                                    var suggestions = VampireAbilitiesCatalog.GetSpecializationSuggestions(paramName);
                                    if (suggestions.Count == 0)
                                    {
                                        // Для параметров без справочника подсказок (например, характеристик) — сразу «Своя».
                                        menu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel("Своя…")
                                            .WithValue("__custom__")
                                            .WithDescription("ввести произвольный текст в ЛС"));
                                    }
                                    else
                                    {
                                        foreach (var s in suggestions)
                                        {
                                            menu.AddOption(new SelectMenuOptionBuilder()
                                                .WithLabel(Truncate(s, 28))
                                                .WithValue(s)
                                                .WithDescription("выбрать готовый вариант"));
                                        }
                                        menu.AddOption(new SelectMenuOptionBuilder()
                                            .WithLabel("Своя…")
                                            .WithValue("__custom__")
                                            .WithDescription("ввести произвольный текст в ЛС"));
                                    }

                                    return menu;
                                }

                                private static bool HasAbilityPriority(VampireCharacter d)
                                {
                                    return !string.IsNullOrEmpty(d.AbilitiesPriority);
                                }

                                private static int GetAbilityValue(VampireCharacter draft, string name) => name switch
                                {
                                    "Атлетика"                 => draft.AbilitiesStruct.Атлетика,
                                    "Бдительность"             => draft.AbilitiesStruct.Бдительность,
                                    "Драка"                    => draft.AbilitiesStruct.Драка,
                                    "Запугивание"              => draft.AbilitiesStruct.Запугивание,
                                    "Красноречие"              => draft.AbilitiesStruct.Красноречие,
                                    "Лидерство"                => draft.AbilitiesStruct.Лидерство,
                                    "Уличное чутьё"            => draft.AbilitiesStruct.УличноеЧутьё,
                                    "Хитрость"                 => draft.AbilitiesStruct.Хитрость,
                                    "Шестое чувство"           => draft.AbilitiesStruct.ШестоеЧувство,
                                    "Эмпатия"                  => draft.AbilitiesStruct.Эмпатия,
                                    "Вождение"                 => draft.AbilitiesStruct.Вождение,
                                    "Воровство"                => draft.AbilitiesStruct.Воровство,
                                    "Выживание"                => draft.AbilitiesStruct.Выживание,
                                    "Исполнение"               => draft.AbilitiesStruct.Исполнение,
                                    "Обращение с животными"    => draft.AbilitiesStruct.ОбращениеСЖивотными,
                                    "Ремесло"                  => draft.AbilitiesStruct.Ремесло,
                                    "Скрытность"               => draft.AbilitiesStruct.Скрытность,
                                    "Стрельба"                 => draft.AbilitiesStruct.Стрельба,
                                    "Фехтование"               => draft.AbilitiesStruct.Фехтование,
                                    "Этикет"                   => draft.AbilitiesStruct.Этикет,
                                    "Гуманитарные науки"       => draft.AbilitiesStruct.ГуманитарныеНауки,
                                    "Естественные науки"       => draft.AbilitiesStruct.ЕстественныеНауки,
                                    "Информатика"              => draft.AbilitiesStruct.Информатика,
                                    "Медицина"                 => draft.AbilitiesStruct.Медицина,
                                    "Оккультизм"               => draft.AbilitiesStruct.Оккультизм,
                                    "Политика"                 => draft.AbilitiesStruct.Политика,
                                    "Расследование"            => draft.AbilitiesStruct.Расследование,
                                    "Финансы"                  => draft.AbilitiesStruct.Финансы,
                                    "Электроника"              => draft.AbilitiesStruct.Электроника,
                                    "Юриспруденция"            => draft.AbilitiesStruct.Юриспруденция,
                                    _ => 0,
                                };

                                private static string Truncate(string s, int max)
                                {
                                    if (string.IsNullOrEmpty(s)) return "";
                                    if (s.Length <= max) return s;
                                    return s.Substring(0, max - 1) + "…";
                                }

            private static int GetAttrValue(VampireCharacter draft, string name) => name switch
            {
                "Сила"              => draft.AttributesStruct.Strength,
                "Ловкость"          => draft.AttributesStruct.Dexterity,
                "Выносливость"      => draft.AttributesStruct.Stamina,
                "Обаяние"           => draft.AttributesStruct.Charisma,
                "Манипуляция"       => draft.AttributesStruct.Manipulation,
                "Привлекательность" => draft.AttributesStruct.Appearance,
                "Восприятие"        => draft.AttributesStruct.Perception,
                "Интеллект"         => draft.AttributesStruct.Intelligence,
                "Смекалка"          => draft.AttributesStruct.Wits,
                _ => 0,
            };

            private static int GetBaseValue(VampireCharacter draft, string name)
            {
                if (name == "Привлекательность"
                    && VampireParameterCatalog.NormalizeClan(draft.Clan) is "Носферату" or "Последователи Сета")
                {
                    return 0;
                }
                return 1;
            }

            private static string TruncateLabel(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Length <= max) return s;
        return s.Substring(0, max - 1) + "…";
    }

    /// <summary>
    /// Кнопки чернового листа после Шага 5: «Сохранить» и «Изменить».
    /// </summary>
    public static MessageComponent BuildForDraftSheetPreview(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (draft.CharacterId == Guid.Empty)
            throw new ArgumentException("CharacterId обязателен", nameof(draft));

        return new ComponentBuilder()
            .WithButton("💾 Сохранить",
                BuildCustomId(VampireWizardAction.SaveSheet, draft.CharacterId),
                ButtonStyle.Success)
            .WithButton("✏ Изменить",
                BuildCustomId(VampireWizardAction.EditSheet, draft.CharacterId),
                ButtonStyle.Secondary)
            .Build();
    }

    /// <summary>
    /// UI Шага 5.1 — выбор Достоинств и Недостатков (Merits/Flaws) по каталогу V20.
    /// </summary>
    /// <remarks>
    /// <para>Структура рядов (по согласованию с игроком):</para>
    /// <list type="number">
    /// <item>Ряд 1 — SelectMenu «Раздел: Достоинства / Недостатки» (открывает каталог).</item>
    /// <item>Ряд 2 — SelectMenu с пунктами выбранного раздела (для добавления).</item>
    /// <item>Ряд 3 — SelectMenu «Мои ДиН» (список уже выбранных — для последующего удаления).</item>
    /// <item>Ряд 4 — кнопка «❌ Удалить выбранный».</item>
    /// <item>Ряд 5 — навигация: «⬅ Назад (4.3)», «Сбросить этот шаг», «Далее → (5.2)».</item>
    /// </list>
    /// <para>Если Шаг 5 уже заморожен (<c>Step5Finalized == true</c>), ряды 1–4
    /// блокируются (<c>IsDisabled = true</c>) с placeholder «🔒 Свободные очки были
    /// заморожены». Доступна только навигация (ряд 5).</para>
    /// </remarks>
    public static MessageComponent BuildForMeritsFlawsStep(
        VampireCharacter draft,
            string? selectedMfKey = null,
            VampireMfKind? selectedKind = null,
            int page = 0)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (draft.CharacterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(draft));

            bool frozen = VampireFinishingResolver.IsStep5Finalized(draft);

            var cb = new ComponentBuilder();

            // Ряд 1: SelectMenu выбора раздела.
            // Эмодзи убраны — в Discord SelectMenu они разной ширины (✅ vs ⚠), и текст
            // «Достоинства» / «Недостатки» визуально сдвигается от края по-разному.
            // Одинаковые префиксы дают ровный отступ.
            var sectionMenu = new SelectMenuBuilder()
                .WithCustomId(BuildCustomId(VampireWizardAction.FinishingOpenMeritsCatalog, draft.CharacterId))
                .WithPlaceholder(frozen
                    ? "🔒 Свободные очки были заморожены"
                    : selectedKind.HasValue
                        ? (selectedKind == VampireMfKind.Merit
                            ? "📂 Раздел: Достоинства (сменить)"
                            : "📂 Раздел: Недостатки (сменить)")
                        : "📋 Выберите раздел")
                .AddOption("[+] Достоинства", "merits")
                .AddOption("[-] Недостатки",   "flaws")
                .WithDisabled(frozen);
            cb.WithSelectMenu(sectionMenu, row: 0);

            // Ряд 2: SelectMenu с пунктами выбранного раздела.
            // По умолчанию (до явного выбора раздела) — disabled, чтобы игрок
            // сначала определился с «Достоинствами» или «Недостатками».
            bool meritSection = selectedKind switch
            {
                VampireMfKind.Merit => true,
                VampireMfKind.Flaw => false,
                _ => false
            };
            bool itemsMenuEnabled = !frozen && selectedKind.HasValue;
            var itemsMenu = new SelectMenuBuilder()
                .WithCustomId(BuildCustomIdWithArg(
                    meritSection ? VampireWizardAction.FinishingAddMerit : VampireWizardAction.FinishingAddFlaw,
                    draft.CharacterId, ""))
                .WithDisabled(!itemsMenuEnabled);
        if (itemsMenuEnabled)
        {
            // Пагинация плоскими блоками по 22 пункта (лимит Discord SelectMenu —
            // 25 опций; 22 пункта + 2 навигационные опции «◀/▶» — с запасом).
            // Прежний фильтр «стоимость 1–2 / 3–4 / 5–6» не работал: блок «1–2»
            // содержит 42–58 пунктов — в лимит не влезает, а клики по band-опциям
            // падали в обработчик добавления («band:1-2 нет в каталоге»). Навигация —
            // опции "page:prev"/"page:next" внутри этого же меню (page — 0-based).
            var entries = (meritSection
                ? VampireMeritsFlawsCatalog.Merits.Select(m => (m.Name, m.Cost))
                : VampireMeritsFlawsCatalog.Flaws.Select(f => (f.Name, f.Cost)))
                .ToList();
            const int mfPageSize = 22;
            int totalPages = Math.Max(1, (int)Math.Ceiling(entries.Count / (double)mfPageSize));
            page = Math.Clamp(page, 0, totalPages - 1);
            int nextPage = page;
            string sectionTitle = meritSection ? "Достоинства" : "Недостатки";

            itemsMenu.WithPlaceholder(
                $"{sectionTitle} · блок {page + 1} из {totalPages}: выберите пункт");
            foreach (var (name, cost) in entries.Skip(page * mfPageSize).Take(mfPageSize))
            {
                var label = $"{name} — {cost}";
                if (label.Length > 100) label = label.Substring(0, 99) + "…";
                itemsMenu.AddOption(label, name);
            }
            if (page > 0)
                itemsMenu.AddOption(new SelectMenuOptionBuilder()
                    .WithLabel("◀ Пред. блок").WithValue("page:prev")
                .WithDescription($"К блоку {page}"));
            if (page < totalPages - 1)
                itemsMenu.AddOption(new SelectMenuOptionBuilder()
                    .WithLabel("▶ След. блок").WithValue("page:next")
                    .WithDescription($"К блоку {nextPage + 2}"));
        }
        else
        {
            itemsMenu.WithPlaceholder(frozen
                ? "🔒 Выбор заблокирован"
                : "Сначала выберите раздел выше");
            // Discord принимает SelectMenu только с 1..25 опциями — пустое
            // (даже заблокированное) меню роняет ModifyAsync с 50035
            // BASE_TYPE_BAD_LENGTH. Ставим нейтральную заглушку: меню
            // disabled и не кликабельно, а значение фильтрует обработчик.
            itemsMenu.AddOption(frozen ? "🔒" : "— Сначала выберите раздел —", "__placeholder__");
        }
        cb.WithSelectMenu(itemsMenu, row: 1);

        // Ряд 3: SelectMenu «Мои ДиН» (для последующего удаления).
        var myMenu = new SelectMenuBuilder()
            .WithCustomId(BuildCustomId(VampireWizardAction.FinishingPickMfToRemove, draft.CharacterId))
            .WithPlaceholder(CountSelectedMf(draft) == 0
                ? "Нет выбранных"
                : "Выберите для удаления")
            .WithDisabled(frozen || CountSelectedMf(draft) == 0);
        int added = 0;
        if (draft.Merits != null)
            foreach (var kv in draft.Merits)
            {
                var label = $"Достоинство: {kv.Key} ({kv.Value})";
                if (label.Length > 100) label = label.Substring(0, 99) + "…";
                myMenu.AddOption(label, "merit:" + kv.Key);
                added++;
            }
        if (draft.Flaws != null)
            foreach (var kv in draft.Flaws)
            {
                var isAutoWeakBlood = kv.Key == VampireMeritsFlawsResolver.WeakBloodFlawName
                    && VampireMeritsFlawsResolver.AutoWeakBloodActive(draft);
                var label = $"Недостаток: {kv.Key} ({kv.Value})" + (isAutoWeakBlood ? " [авто]" : "");
                if (label.Length > 100) label = label.Substring(0, 99) + "…";
                myMenu.AddOption(label, "flaw:" + kv.Key);
                added++;
            }
        // При выбранном для удаления пункте — показываем его в плейсхолдере
        // в «человеческом» виде («Достоинство «X»»), а не сырым ключом
        // «merit:X», который раньше путал игроков.
        if (selectedMfKey != null)
        {
            myMenu.WithPlaceholder($"Выбрано для удаления: {HumanizeMfKey(selectedMfKey)}");
        }
        if (added > 0) cb.WithSelectMenu(myMenu, row: 2);

        // Ряд 4: кнопка удаления (рядом с меню — не помещаются, поэтому отдельный ряд)
        // и кнопка поиска по каталогу ДиН (п.7 фидбека 2026-10-24 — не листать
        // все страницы блоками, искать по запросу).
        bool canRemove = !frozen && !string.IsNullOrEmpty(selectedMfKey);
        cb.WithButton("❌ Удалить выбранный",
            BuildCustomId(VampireWizardAction.FinishingRemoveMf, draft.CharacterId),
            ButtonStyle.Danger,
            disabled: !canRemove,
            row: 3)
          .WithButton("🔍 Поиск",
            VampireMfSearchComponents.BuildButtonCustomId(draft.CharacterId),
            ButtonStyle.Secondary,
            disabled: frozen,
            row: 3);

        // Ряд 5: навигация.
        cb.WithButton("⬅ Назад (4.3)",
            BuildCustomId(VampireWizardAction.BackToAdvantages, draft.CharacterId),
            ButtonStyle.Secondary,
            row: 4)
          .WithButton(VampireWizardStepHelp.ButtonLabel,
            BuildCustomId(VampireWizardAction.StepHelp, draft.CharacterId),
            ButtonStyle.Secondary,
            row: 4)
          .WithButton("Сбросить этот шаг",
            BuildCustomId(VampireWizardAction.FinishingResetMfStep, draft.CharacterId),
            ButtonStyle.Danger,
              disabled: frozen || (CountSelectedMf(draft) == 0),
              row: 4)
          .WithButton("Далее → (5.2)",
              BuildCustomId(VampireWizardAction.FinishingGoToFinishingStep, draft.CharacterId),
              ButtonStyle.Success,
              row: 4);

        return cb.Build();
    }

    /// <summary>
    /// Embed Шага 5.1: статус, выбор, остаток свободных пунктов с учётом ДиН.
    /// </summary>
    public static Embed BuildMeritsFlawsEmbed(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));

        bool frozen = VampireFinishingResolver.IsStep5Finalized(draft);
        int meritsSum = VampireMeritsFlawsResolver.MeritsCost(draft);
        int flawsSum = VampireMeritsFlawsResolver.FlawsCost(draft);
        int basePool = VampireFinishingResolver.BaseFreebiePool;
        int effective = VampireFinishingResolver.EffectiveFreebiePool(draft);
        bool overflow = VampireMeritsFlawsResolver.MeritsCost(draft) >
                        basePool + VampireMeritsFlawsResolver.FlawsCost(draft);

        var eb = new EmbedBuilder()
            .WithTitle("Шаг 5.1 — Достоинства и Недостатки")
            .WithColor(Discord.Color.DarkPurple)
            .WithDescription(
                "По правилам V20 стр. 86:\n" +
                "• Достоинства — без ограничений.\n" +
                "• Недостатки — сумма цен не более 7 пунктов.\n" +
                (VampireMeritsFlawsResolver.AutoWeakBloodActive(draft)
                    ? $"• Авто-недостаток «{VampireMeritsFlawsResolver.WeakBloodFlawName}» (поколение {draft.Generation}, Шаг 1) добавлен вне лимита и не удаляется вручную.\n"
                    : "") +
                "Достоинства уменьшают свободные пункты Шага 5.2, Недостатки их увеличивают.");

        // Блок «Что выбрано».
        var sb = new System.Text.StringBuilder();
        int mCount = draft.Merits?.Count ?? 0;
        int fCount = draft.Flaws?.Count ?? 0;
        if (mCount > 0)
        {
            sb.AppendLine($"**Достоинства** ({mCount} шт., сумма −{meritsSum}):");
            foreach (var kv in draft.Merits!)
                sb.AppendLine($"  • {kv.Key} ({kv.Value})");
        }
        if (fCount > 0)
        {
            sb.AppendLine($"**Недостатки** ({fCount} шт., сумма +{flawsSum}):");
            foreach (var kv in draft.Flaws!)
            {
                var isAutoWeakBlood = kv.Key == VampireMeritsFlawsResolver.WeakBloodFlawName
                    && VampireMeritsFlawsResolver.AutoWeakBloodActive(draft);
                sb.AppendLine($"  • {kv.Key} ({kv.Value}){(isAutoWeakBlood ? " — авто (Шаг 1)" : "")}");
            }
        }
        if (mCount == 0 && fCount == 0)
            sb.AppendLine("Пока ничего не выбрано.");
        eb.AddField("Что выбрано", VampireEmbeds.TruncateField(sb.ToString()), inline: false);

        // Блок остатка.
        string remainingLine = frozen
            ? "🔒 Свободные очки были заморожены"
            : $"Базовый пул: **{basePool}**" +
              (flawsSum > 0 ? $"  +  Недостатки: **+{flawsSum}**" : "") +
              (meritsSum > 0 ? $"  −  Достоинства: **−{meritsSum}**" : "") +
              $"\n**Свободных пунктов для Шага 5.2: {effective}**";
        if (overflow && !frozen)
            remainingLine += "\n⚠ Сумма стоимости Достоинств превышает базовый пул — сначала добавьте Недостатки.";
        eb.AddField("Свободные пункты", VampireEmbeds.TruncateField(remainingLine), inline: false);

        if (frozen)
            eb.WithFooter("🔒 Шаг 5.2 заморожен. Выбор Достоинств и Недостатков заблокирован.");

        return eb.Build();
    }

    private static int CountSelectedMf(VampireCharacter c)
        => (c.Merits?.Count ?? 0) + (c.Flaws?.Count ?? 0);

    /// <summary>
    /// «merit:Имя» → «Достоинство «Имя»», «flaw:Имя» → «Недостаток «Имя»».
    /// Для плейсхолдера меню удаления (иначе игрок видел сырой ключ).
    /// </summary>
    private static string HumanizeMfKey(string key)
    {
        var idx = key.IndexOf(':');
        if (idx <= 0) return key;
        var kind = key[..idx];
        var name = key[(idx + 1)..];
        return kind switch
        {
            "merit" => $"Достоинство «{name}»",
            "flaw"  => $"Недостаток «{name}»",
            _ => key
        };
    }

    public static string BuildCustomId(VampireWizardAction action, Guid characterId)
        => $"{Prefix}:{ActionToString(action)}:{characterId:N}";

        /// <summary>
        /// Собрать customId с дополнительным аргументом (например, имя атрибута).
        /// Формат: <c>vtm_wiz:{action_str}:{characterId}:{arg}</c>.
        /// </summary>
        public static string BuildCustomIdWithArg(VampireWizardAction action, Guid characterId, string arg)
            => $"{Prefix}:{ActionToString(action)}:{characterId:N}:{(arg ?? "")}";

    public static bool TryParse(string customId, out VampireWizardAction action, out Guid characterId)
    {
        action = default;
        characterId = Guid.Empty;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":")) return false;
        var parts = customId.Split(':');
        if (parts.Length != 3) return false;
        if (!TryParseAction(parts[1], out action)) return false;
        if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
        return characterId != Guid.Empty;
    }

        /// <summary>
        /// Распарсить customId с дополнительным аргументом (например, имя атрибута).
        /// Формат: <c>vtm_wiz:{action}:{characterId:N}:{arg}</c>.
        /// </summary>
        public static bool TryParseWithArg(
            string customId,
            out VampireWizardAction action,
            out Guid characterId,
            out string arg)
        {
            action = default;
            characterId = Guid.Empty;
            arg = "";
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":")) return false;
            var parts = customId.Split(':', 4);
            if (parts.Length != 4) return false;
            if (!TryParseAction(parts[1], out action)) return false;
            if (!Guid.TryParseExact(parts[2], "N", out characterId)) return false;
            if (characterId == Guid.Empty) return false;
            arg = parts[3] ?? "";
            return true;
        }

    public static bool IsOurButton(string customId)
        => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

    private static string ActionToString(VampireWizardAction action) => action switch
        {
            VampireWizardAction.SetConcept  => "set_concept",
        VampireWizardAction.SetClan     => "set_clan",
        VampireWizardAction.SetNature   => "set_nature",
        VampireWizardAction.SetDemeanor => "set_demeanor",
        VampireWizardAction.SetBio      => "set_bio",
        VampireWizardAction.ClearBio    => "clear_bio",
        VampireWizardAction.SetSire      => "set_sire",
        VampireWizardAction.ClearSire    => "clear_sire",
        VampireWizardAction.SetChronicle => "set_chronicle",
        VampireWizardAction.SetGeneration => "set_generation",
        VampireWizardAction.ResetGeneration => "reset_generation",
        VampireWizardAction.Next        => "next",
        VampireWizardAction.Cancel      => "cancel",
        VampireWizardAction.ConfirmCancel => "confirm_cancel",
        VampireWizardAction.ResumeWizard  => "resume_wizard",
        VampireWizardAction.StepHelp       => "step_help",
        VampireWizardAction.StepHelpClose  => "step_help_close",
                VampireWizardAction.AttrInc     => "attr_inc",
                VampireWizardAction.AttrDec     => "attr_dec",
                VampireWizardAction.AttrMax     => "attr_max",
                                VampireWizardAction.AttrPriority => "attr_priority",
                                VampireWizardAction.AttrSelect   => "attr_select",
                                VampireWizardAction.AttrGroupSelect => "attr_group_select",
                VampireWizardAction.ResetAttrProgress => "reset_attr_progress",
                VampireWizardAction.ResetAttrGroup    => "reset_attr_group",
                VampireWizardAction.ResetAttrAll      => "reset_attr_all",
                VampireWizardAction.ConfirmResetAttrAll => "confirm_reset_attr_all",
                VampireWizardAction.CancelResetAttrAll  => "cancel_reset_attr_all",
                VampireWizardAction.BackToConcept     => "back_to_concept",
            VampireWizardAction.AbilityPriority     => "ability_priority",
            VampireWizardAction.AbilityGroupSelect  => "ability_group_select",
            VampireWizardAction.AbilitySelect       => "ability_select",
            VampireWizardAction.AbilityInc          => "ability_inc",
            VampireWizardAction.AbilityDec          => "ability_dec",
            VampireWizardAction.AbilityMax          => "ability_max",
            VampireWizardAction.SpecChoice          => "spec_choice",
            VampireWizardAction.SpecSet             => "spec_set",
            VampireWizardAction.ResetAbilityProgress => "reset_ability_progress",
            VampireWizardAction.ResetAbilityAll      => "reset_ability_all",
            VampireWizardAction.ConfirmResetAbilityAll => "confirm_reset_ability_all",
            VampireWizardAction.CancelResetAbilityAll  => "cancel_reset_ability_all",
            VampireWizardAction.BackToAttributes     => "back_to_attributes",
            VampireWizardAction.DisciplineSelect     => "discipline_select",
            VampireWizardAction.DisciplineInc        => "discipline_inc",
            VampireWizardAction.DisciplineDec        => "discipline_dec",
            VampireWizardAction.DisciplineMax        => "discipline_max",
            VampireWizardAction.DisciplineRename     => "discipline_rename",
            VampireWizardAction.BackgroundAdd        => "background_add",
            VampireWizardAction.BackgroundSelect     => "background_select",
            VampireWizardAction.BackgroundRemove     => "background_remove",
            VampireWizardAction.BackgroundRename     => "background_rename",
            VampireWizardAction.BackgroundInc        => "background_inc",
            VampireWizardAction.BackgroundDec        => "background_dec",
            VampireWizardAction.BackgroundMax        => "background_max",
            VampireWizardAction.VirtueInc            => "virtue_inc",
            VampireWizardAction.VirtueDec            => "virtue_dec",
            VampireWizardAction.VirtueMax            => "virtue_max",
            VampireWizardAction.VirtueSelect         => "virtue_select",
            VampireWizardAction.ResetAdvDisciplines  => "reset_adv_disciplines",
            VampireWizardAction.ResetAdvBackgrounds  => "reset_adv_backgrounds",
            VampireWizardAction.ResetAdvVirtues      => "reset_adv_virtues",
            VampireWizardAction.ResetAdvProgress     => "reset_adv_progress",
            VampireWizardAction.ResetAdvAll          => "reset_adv_all",
            VampireWizardAction.ConfirmResetAdvAll   => "confirm_reset_adv_all",
            VampireWizardAction.CancelResetAdvAll    => "cancel_reset_adv_all",
            VampireWizardAction.ConfirmResetFinishing => "confirm_reset_finishing",
            VampireWizardAction.CancelResetFinishing  => "cancel_reset_finishing",
            VampireWizardAction.BackToAbilities      => "back_to_abilities",
            VampireWizardAction.BackToDisciplines    => "back_to_disciplines",
            VampireWizardAction.BackToBackgrounds    => "back_to_backgrounds",
            VampireWizardAction.NextAdvToBackgrounds => "next_adv_to_backgrounds",
            VampireWizardAction.NextAdvToVirtues     => "next_adv_to_virtues",
            VampireWizardAction.NextAdvToFinishing   => "next_adv_to_finishing",
            VampireWizardAction.FinishingInc         => "finishing_inc",
            VampireWizardAction.FinishingReset       => "finishing_reset",
            VampireWizardAction.FinishingDone        => "finishing_done",
            VampireWizardAction.FinishingFinalize    => "finishing_finalize",
            VampireWizardAction.FinishingPickTarget   => "finishing_pick_target",
            VampireWizardAction.FinishingPickSubgroup => "finishing_pick_subgroup",
            VampireWizardAction.FinishingApplyField   => "finishing_apply_field",
            VampireWizardAction.FinishingBackFromSubgroup => "finishing_back_from_subgroup",
            VampireWizardAction.FinishingBackFromField   => "finishing_back_from_field",
            VampireWizardAction.BackToAdvantages     => "back_to_advantages",
            VampireWizardAction.FinishingOpenMeritsCatalog => "finishing_open_merits",
            VampireWizardAction.FinishingOpenFlawsCatalog  => "finishing_open_flaws",
            VampireWizardAction.FinishingAddMerit     => "finishing_add_merit",
            VampireWizardAction.FinishingAddFlaw      => "finishing_add_flaw",
            VampireWizardAction.FinishingPickMfToRemove => "finishing_pick_mf_to_remove",
            VampireWizardAction.FinishingRemoveMf     => "finishing_remove_mf",
            VampireWizardAction.FinishingResetMfStep  => "finishing_reset_mf",
            VampireWizardAction.ConfirmResetMfStep  => "confirm_reset_mf",
            VampireWizardAction.CancelResetMfStep   => "cancel_reset_mf",
            VampireWizardAction.FinishingGoToFinishingStep => "finishing_go_to_finishing",
            VampireWizardAction.FinishingBackToMfStep => "finishing_back_to_mf",
            VampireWizardAction.FinishingConfirmFinalize => "finishing_confirm_finalize",
            VampireWizardAction.FinishingApplyFinalize   => "finishing_apply_finalize",
            VampireWizardAction.SaveSheet             => "save_sheet",
            VampireWizardAction.EditSheet            => "edit_sheet",
            _ => throw new InvalidEnumArgumentException(nameof(action), (int)action, typeof(VampireWizardAction)),
    };

    private static bool TryParseAction(string s, out VampireWizardAction action)
    {
        switch (s)
        {
            case "set_concept":    action = VampireWizardAction.SetConcept;   return true;
                        case "set_clan":       action = VampireWizardAction.SetClan;      return true;
            case "set_nature":     action = VampireWizardAction.SetNature;    return true;
            case "set_demeanor":   action = VampireWizardAction.SetDemeanor;  return true;
            case "set_bio":        action = VampireWizardAction.SetBio;       return true;
            case "clear_bio":      action = VampireWizardAction.ClearBio;     return true;
            case "set_sire":       action = VampireWizardAction.SetSire;      return true;
            case "clear_sire":     action = VampireWizardAction.ClearSire;    return true;
                        case "set_chronicle":  action = VampireWizardAction.SetChronicle; return true;
                        case "set_generation": action = VampireWizardAction.SetGeneration; return true;
            case "reset_generation": action = VampireWizardAction.ResetGeneration; return true;
            case "next":           action = VampireWizardAction.Next;         return true;
            case "cancel":         action = VampireWizardAction.Cancel;       return true;
            case "confirm_cancel": action = VampireWizardAction.ConfirmCancel; return true;
            case "resume_wizard":  action = VampireWizardAction.ResumeWizard;  return true;
            case "step_help":      action = VampireWizardAction.StepHelp;      return true;
            case "step_help_close": action = VampireWizardAction.StepHelpClose; return true;
            case "attr_inc":       action = VampireWizardAction.AttrInc;       return true;
            case "attr_dec":       action = VampireWizardAction.AttrDec;       return true;
            case "attr_max":       action = VampireWizardAction.AttrMax;       return true;
            case "attr_priority":  action = VampireWizardAction.AttrPriority;  return true;
            case "attr_select":    action = VampireWizardAction.AttrSelect;    return true;
            case "attr_group_select": action = VampireWizardAction.AttrGroupSelect; return true;
            case "reset_attr_progress": action = VampireWizardAction.ResetAttrProgress; return true;
            case "reset_attr_group":    action = VampireWizardAction.ResetAttrGroup;    return true;
            case "reset_attr_all":      action = VampireWizardAction.ResetAttrAll;      return true;
            case "confirm_reset_attr_all": action = VampireWizardAction.ConfirmResetAttrAll; return true;
            case "cancel_reset_attr_all":  action = VampireWizardAction.CancelResetAttrAll;  return true;
            case "back_to_concept": action = VampireWizardAction.BackToConcept; return true;
            case "ability_priority":      action = VampireWizardAction.AbilityPriority;      return true;
            case "ability_group_select":  action = VampireWizardAction.AbilityGroupSelect;  return true;
            case "ability_select":        action = VampireWizardAction.AbilitySelect;        return true;
            case "ability_inc":           action = VampireWizardAction.AbilityInc;           return true;
            case "ability_dec":           action = VampireWizardAction.AbilityDec;           return true;
            case "ability_max":           action = VampireWizardAction.AbilityMax;           return true;
            case "spec_choice":           action = VampireWizardAction.SpecChoice;           return true;
            case "spec_set":              action = VampireWizardAction.SpecSet;              return true;
            case "reset_ability_progress": action = VampireWizardAction.ResetAbilityProgress; return true;
            case "reset_ability_all":     action = VampireWizardAction.ResetAbilityAll;     return true;
            case "confirm_reset_ability_all": action = VampireWizardAction.ConfirmResetAbilityAll; return true;
            case "cancel_reset_ability_all":  action = VampireWizardAction.CancelResetAbilityAll;  return true;
            case "back_to_attributes":    action = VampireWizardAction.BackToAttributes;    return true;
            case "discipline_select":     action = VampireWizardAction.DisciplineSelect;     return true;
            case "discipline_inc":        action = VampireWizardAction.DisciplineInc;        return true;
            case "discipline_dec":        action = VampireWizardAction.DisciplineDec;        return true;
            case "discipline_max":        action = VampireWizardAction.DisciplineMax;        return true;
            case "discipline_rename":     action = VampireWizardAction.DisciplineRename;     return true;
            case "background_add":        action = VampireWizardAction.BackgroundAdd;        return true;
            case "background_select":     action = VampireWizardAction.BackgroundSelect;     return true;
            case "background_remove":     action = VampireWizardAction.BackgroundRemove;     return true;
            case "background_rename":     action = VampireWizardAction.BackgroundRename;     return true;
            case "background_inc":        action = VampireWizardAction.BackgroundInc;        return true;
            case "background_dec":        action = VampireWizardAction.BackgroundDec;        return true;
            case "background_max":        action = VampireWizardAction.BackgroundMax;        return true;
            case "virtue_inc":            action = VampireWizardAction.VirtueInc;            return true;
            case "virtue_dec":            action = VampireWizardAction.VirtueDec;            return true;
            case "virtue_max":            action = VampireWizardAction.VirtueMax;            return true;
            case "virtue_select":         action = VampireWizardAction.VirtueSelect;         return true;
            case "reset_adv_disciplines": action = VampireWizardAction.ResetAdvDisciplines; return true;
            case "reset_adv_backgrounds": action = VampireWizardAction.ResetAdvBackgrounds; return true;
            case "reset_adv_virtues":     action = VampireWizardAction.ResetAdvVirtues;     return true;
            case "reset_adv_progress":    action = VampireWizardAction.ResetAdvProgress;    return true;
            case "reset_adv_all":         action = VampireWizardAction.ResetAdvAll;         return true;
            case "confirm_reset_adv_all": action = VampireWizardAction.ConfirmResetAdvAll; return true;
            case "cancel_reset_adv_all":  action = VampireWizardAction.CancelResetAdvAll;  return true;
            case "confirm_reset_finishing": action = VampireWizardAction.ConfirmResetFinishing; return true;
            case "cancel_reset_finishing":  action = VampireWizardAction.CancelResetFinishing;  return true;
            case "back_to_abilities":     action = VampireWizardAction.BackToAbilities;     return true;
            case "back_to_disciplines":   action = VampireWizardAction.BackToDisciplines;   return true;
            case "back_to_backgrounds":   action = VampireWizardAction.BackToBackgrounds;   return true;
            case "next_adv_to_backgrounds": action = VampireWizardAction.NextAdvToBackgrounds; return true;
            case "next_adv_to_virtues":   action = VampireWizardAction.NextAdvToVirtues;     return true;
            case "next_adv_to_finishing": action = VampireWizardAction.NextAdvToFinishing;   return true;
            case "finishing_inc":          action = VampireWizardAction.FinishingInc;          return true;
            case "finishing_reset":        action = VampireWizardAction.FinishingReset;        return true;
            case "finishing_done":         action = VampireWizardAction.FinishingDone;         return true;
            case "finishing_finalize":     action = VampireWizardAction.FinishingFinalize;     return true;
            case "finishing_pick_target":   action = VampireWizardAction.FinishingPickTarget;   return true;
            case "finishing_pick_subgroup": action = VampireWizardAction.FinishingPickSubgroup; return true;
            case "finishing_apply_field":   action = VampireWizardAction.FinishingApplyField;   return true;
            case "finishing_back_from_subgroup": action = VampireWizardAction.FinishingBackFromSubgroup; return true;
            case "finishing_back_from_field":   action = VampireWizardAction.FinishingBackFromField;   return true;
            case "back_to_advantages":     action = VampireWizardAction.BackToAdvantages;     return true;
            case "finishing_open_merits":  action = VampireWizardAction.FinishingOpenMeritsCatalog; return true;
            case "finishing_open_flaws":   action = VampireWizardAction.FinishingOpenFlawsCatalog;  return true;
            case "finishing_add_merit":    action = VampireWizardAction.FinishingAddMerit;    return true;
            case "finishing_add_flaw":     action = VampireWizardAction.FinishingAddFlaw;     return true;
            case "finishing_pick_mf_to_remove": action = VampireWizardAction.FinishingPickMfToRemove; return true;
            case "finishing_remove_mf":    action = VampireWizardAction.FinishingRemoveMf;    return true;
            case "finishing_reset_mf":     action = VampireWizardAction.FinishingResetMfStep; return true;
            case "confirm_reset_mf":       action = VampireWizardAction.ConfirmResetMfStep; return true;
            case "cancel_reset_mf":        action = VampireWizardAction.CancelResetMfStep; return true;
            case "finishing_go_to_finishing": action = VampireWizardAction.FinishingGoToFinishingStep; return true;
            case "finishing_back_to_mf":   action = VampireWizardAction.FinishingBackToMfStep; return true;
            case "finishing_confirm_finalize": action = VampireWizardAction.FinishingConfirmFinalize; return true;
            case "finishing_apply_finalize":   action = VampireWizardAction.FinishingApplyFinalize;   return true;
            case "save_sheet":             action = VampireWizardAction.SaveSheet;            return true;
            case "edit_sheet":             action = VampireWizardAction.EditSheet;            return true;
            default:               action = default;                         return false;
        }
    }
}
