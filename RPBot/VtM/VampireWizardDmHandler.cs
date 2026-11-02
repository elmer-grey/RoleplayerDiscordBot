using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Отвечает за рендер DM-сообщения визарда в текущем шаге.
/// </summary>
/// <remarks>
/// <para>Это тонкий слой: вся логика состояния — в
/// <see cref="VampireWizardSession"/>, вся валидация — в
/// <see cref="VampireCreateResolver"/>. хэндлер только:</para>
/// <list type="bullet">
/// <item>строит текст + кнопки по текущему шагу;</item>
/// <item>отправляет / редактирует DM-сообщение;</item>
/// <item>запоминает id DM-сообщения в сессии (для последующих правок).</item>
/// </list>
/// </remarks>
public static class VampireWizardDmHandler
{
    /// <summary>
    /// Структурированный лог перехода/действия в визарде VtM. Пишется в
    /// отдельный файл <c>VtM.log</c> (категория <see cref="LogCategory.VtM"/>)
    /// и не дублируется в общий run.log. Формат: единая строка с префиксом
    /// <c>[Wizard]</c>, временная метка ставится автоматически логгером.
    ///
    /// <para>В лог попадают: вход в шаг, изменение пула (дисциплины/фоны/
    /// добродетели/свободные очки), сохранение черновика и финализация
    /// персонажа. Этого хватает, чтобы по логу понять, на каком шаге и
    /// сколько очков потратил игрок — то, чего раньше не хватало для
    /// разбора крашей и регрессий визарда.</para>
    /// </summary>
    internal static void LogWizard(
        VampireWizardSession session,
        string action,
        string details)
    {
        if (session == null) return;
        var draft = session.Draft;
        var player = draft != null ? $"{draft.PlayerName}#{draft.PlayerId}" : "?";
        var clan = draft?.Clan ?? "?";
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] {action} | player={player} clan={clan} char={draft?.CharacterId} | {details}");
    }

        /// <summary>
        /// Шаг 1 «Концепция» — единый построитель (text+components).
        /// Используется и для Render (delete+send), и для Modify (in-place).
        /// </summary>
        private static (string text, MessageComponent components) BuildConceptRender(
            VampireWizardSession session)
        {
            var text = VampireCreateResolver.BuildConceptStatusMessage(session.Draft);
            // Прокидываем состояние текстового ввода в UI: если сейчас открыт
            // ввод имени поля — соответствующая кнопка блокируется с подписью
            // «(ввод ниже)». Защищает от двойного нажатия одной и той же кнопки.
            string? pendingField;
            lock (session.Gate) { pendingField = session.PendingField; }
            var components = VampireWizardComponents.BuildForConceptStep(session.Draft, pendingField);
            return (text, components);
        }

        /// <summary>
        /// Шаг 1 «Концепция» — рендер/правка DM-сообщения.
        /// </summary>
        public static async Task RenderConceptStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Concept;
            session.DmChannelId = dmChannel.Id;

            LogWizard(session, "Step→Concept", $"name='{session.Draft?.CharacterName}'");

            var (text, components) = BuildConceptRender(session);
            await ReplaceAsync(dmChannel, session, text, components);
        }

    /// <summary>
    /// Сообщение об успешной отправке черновика на следующий шаг.
    /// </summary>
    public static string BuildAdvancedMessage() =>
        "✅ Шаг 1 (Концепция) сохранён. Продолжаем — Шаг 2: Характеристики.";

        /// <summary>
        /// Шаг 2 «Характеристики 7/5/3» — рендер/правка DM-сообщения.
        /// </summary>
        public static async Task RenderAttributesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Attributes;
            session.DmChannelId = dmChannel.Id;

            LogWizard(session, "Step→Attributes", $"priority={session.Draft?.AttributesPriority}");

            var text = VampireAttributesResolver.BuildAttributesStatusMessage(session.Draft);
            var components = VampireWizardComponents.BuildForAttributesStep(session.Draft);
            await ReplaceAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Отобразить Шаг 3 «Способности 13/9/5» в DM.
        /// Удаляет старое DM-сообщение визарда и шлёт новое (свежий
        /// статус — вверху DM, не надо скроллить после длинных вводов).
        /// </summary>
        public static async Task RenderAbilitiesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Abilities;
            session.DmChannelId = dmChannel.Id;

            LogWizard(session, "Step→Abilities", $"priority={session.Draft?.AbilitiesPriority}");

            var text = VampireAbilitiesResolver.BuildAbilitiesStatusMessage(session.Draft);
            var components = VampireWizardComponents.BuildForAbilitiesStep(session.Draft);
            await ReplaceAsync(dmChannel, session, text, components);
        }

                        /// <summary>
                        /// Сообщение об отмене визарда.
                        /// </summary>
    public static string BuildCancelledMessage() =>
        "❌ Создание персонажа отменено. Все введённые данные сброшены. " +
        "Чтобы начать заново — вызовите `/v_create` в канале.";

                        /// <summary>
                        /// Сводка draft, показываемая при нажатии «Отмена».
                        /// Содержит то, что игрок уже ввёл (concept, clan, generation, атрибуты
                        /// и т. п.), чтобы он мог убедиться, что отменяет не случайно.
                        /// </summary>
                        public static EmbedBuilder BuildCancelSummary(VampireCharacter c)
                        {
                            if (c == null) throw new ArgumentNullException(nameof(c));
                            var eb = new EmbedBuilder
                            {
                                Title = "⚠️ Вы уверены, что хотите отменить визард?",
                                Description = "Ниже — всё, что вы уже ввели. " +
                                    "Если нажмёте «❌ Подтвердить отмену», **эти данные будут удалены безвозвратно**. " +
                                    "Если передумали — нажмите «✅ Продолжить визард».",
                                Color = new Color(0xE6, 0x7E, 0x22), // оранжевый — предупреждение
                            };
                            // Имя.
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Имя",
                                Value = string.IsNullOrWhiteSpace(c.CharacterName) ? "_(не задано)_" : c.CharacterName,
                                IsInline = true,
                            });
                            // Клан.
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Клан",
                                Value = string.IsNullOrWhiteSpace(c.Clan) ? "_(не задан)_" : c.Clan,
                                IsInline = true,
                            });
                            // Поколение.
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Поколение",
                                Value = c.Generation > 0 ? c.Generation.ToString() : "_(по умолчанию)_",
                                IsInline = true,
                            });
                            // Амплуа / натура / маска.
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Амплуа",
                                Value = string.IsNullOrWhiteSpace(c.Concept) ? "_(не задано)_" : c.Concept,
                                IsInline = true,
                            });
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Натура",
                                Value = string.IsNullOrWhiteSpace(c.Nature) ? "_(не задана)_" : c.Nature,
                                IsInline = true,
                            });
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Маска",
                                Value = string.IsNullOrWhiteSpace(c.Demeanor) ? "_(не задана)_" : c.Demeanor,
                                IsInline = true,
                            });
                            // Приоритеты.
                            var prio = string.IsNullOrWhiteSpace(c.AttributesPriority) ? "_(не задан)_" : c.AttributesPriority;
                            var abPrio = string.IsNullOrWhiteSpace(c.AbilitiesPriority) ? "_(не задан)_" : c.AbilitiesPriority;
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Приоритет характеристик (7/5/3)",
                                Value = prio,
                                IsInline = true,
                            });
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Приоритет способностей (13/9/5)",
                                Value = abPrio,
                                IsInline = true,
                            });
                            // Очки/свободные.
                            int bgCount = (c.Backgrounds?.Count ?? 0) + (c.FreebieBackgrounds?.Count ?? 0);
                            int discCount = (c.Disciplines?.Count ?? 0) + (c.FreebieDisciplines?.Count ?? 0);
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Дисциплины / Факты",
                                Value = $"Дисциплин: {discCount} · Фактов: {bgCount}",
                                IsInline = true,
                            });
                            eb.AddField(new EmbedFieldBuilder
                            {
                                Name = "Голод",
                                Value = c.Hunger > 0 ? c.Hunger.ToString() : "_(не задан)_",
                                IsInline = true,
                            });
                            return eb;
                        }

        /// <summary>
        /// Шаг 4.1 «Дисциплины» — единый построитель (text+components).
        /// Используется и для Render (delete+send), и для Modify (in-place).
        /// </summary>
        private static (string text, MessageComponent components) BuildDisciplinesRender(
            VampireWizardSession session)
        {
            var text = VampireAdvantagesResolver.BuildDisciplinesStatusMessage(session.Draft);
            // Прокидываем состояние текстового ввода в UI: если уже открыт
            // ввод нового имени дисциплины Каитифа — кнопка «✎ Переименовать»
            // блокируется с подписью «Введите новое имя «...»». Защита от
            // двойного нажатия.
            string? pendingRename;
            lock (session.Gate) { pendingRename = session.PendingDisciplineRename; }
            var components = VampireWizardComponents.BuildForDisciplinesStep(
                session.Draft, session.DisciplineSelected, pendingRename);
            return (text, components);
        }

        /// <summary>
        /// Шаг 4.1 «Дисциплины» — рендер/правка DM-сообщения.
        /// </summary>
        public static async Task RenderDisciplinesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Advantages;
            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Disciplines;
            session.DmChannelId = dmChannel.Id;
            // При входе на подшаг 4.1 чистим текстовые ожидания от 4.2 (на случай,
            // если игрок нажал «Добавить факт» и ушёл на 4.1 — раньше ввод имени
            // факта ловился веткой `PendingDisciplineRename` от прошлой сессии
            // или наоборот — и приводил к «пул дисциплин исчерпан» при попытке
            // ввести имя факта). Также удаляем висящий ask-message, чтобы он
            // не мозолил глаза и не блокировал ввод.
            await TryClearPendingTextAsync(session);

            LogWizard(session, "Step→4.1 Disciplines",
                $"selected='{session.DisciplineSelected}' spent={VampireAdvantagesResolver.TotalDisciplineSpent(session.Draft)}/{VampireAdvantagesCatalog.DisciplinePool}");

            var (text, components) = BuildDisciplinesRender(session);
            await ReplaceAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Шаг 4.2 «Факты биографии» — единый построитель (text+components).
        /// Используется и для Render (delete+send), и для Modify (in-place).
        /// </summary>
        private static (string text, MessageComponent components) BuildBackgroundsRender(
            VampireWizardSession session)
        {
            var text = VampireAdvantagesResolver.BuildBackgroundsStatusMessage(session.Draft);
            // Прокидываем состояние текстового ввода в UI: если уже открыт
            // ввод имени или переименования — кнопки «Добавить» / «✎ Переименовать»
            // блокируются с подписью «ввод выше». Защищает от двойного нажатия.
            string? pendingRename = null;
            bool pendingAdd = false;
            lock (session.Gate)
            {
                var op = session.PendingBackgroundOp;
                if (op == "add") pendingAdd = true;
                else if (!string.IsNullOrEmpty(op) && op.StartsWith("rename:", StringComparison.Ordinal))
                    pendingRename = op.Substring("rename:".Length);
            }
            var components = VampireWizardComponents.BuildForBackgroundsStep(
                session.Draft,
                session.BackgroundSelected,
                pendingAdd,
                pendingRename);
            return (text, components);
        }

        /// <summary>
        /// Шаг 4.2 «Факты биографии» — рендер/правка DM-сообщения.
        /// </summary>
        public static async Task RenderBackgroundsStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Advantages;
            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Backgrounds;
            session.DmChannelId = dmChannel.Id;
            // Тот же фикс — на 4.2 не должно быть открытого ввода от 4.1.
            await TryClearPendingTextAsync(session);

            LogWizard(session, "Step→4.2 Backgrounds",
                $"selected='{session.BackgroundSelected}' spent={VampireAdvantagesResolver.TotalBackgroundSpent(session.Draft)}/{VampireAdvantagesCatalog.BackgroundPool}");

            var (text, components) = BuildBackgroundsRender(session);
            await ReplaceAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Шаг 4.3 «Добродетели» — единый построитель (text+components).
        /// Используется и для Render (delete+send), и для Modify (in-place).
        /// </summary>
        private static (string text, MessageComponent components) BuildVirtuesRender(
            VampireWizardSession session)
        {
            var text = VampireAdvantagesResolver.BuildVirtuesStatusMessage(session.Draft);
            var components = VampireWizardComponents.BuildForVirtuesStep(session.Draft, session.VirtueSelected);
            return (text, components);
        }

        /// <summary>
        /// Шаг 4.3 «Добродетели» — рендер/правка DM-сообщения.
        /// </summary>
        public static async Task RenderVirtuesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.Advantages;
            session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Virtues;
            session.DmChannelId = dmChannel.Id;
            // 4.3 — добродетели. Текстового ввода здесь нет, чистим все хвосты.
            await TryClearPendingTextAsync(session);

            LogWizard(session, "Step→4.3 Virtues",
                $"selected='{session.VirtueSelected}' spent={VampireAdvantagesResolver.TotalVirtueSpent(session.Draft)}/{VampireAdvantagesCatalog.VirtuePool}");

            var (text, components) = BuildVirtuesRender(session);
            await ReplaceAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Сбросить все ожидания текстового ввода для Шага 4
        /// (PendingDisciplineRename / PendingBackgroundOp / PendingAskMessageId).
        /// Вызывается при каждом входе на подшаг 4.1/4.2/4.3 — иначе при
        /// переходе между подшагами кнопки остаются в режиме ожидания, и
        /// введённый текст идёт не в то поле (например, имя факта уходит
        /// в RenameCaitiffDiscipline).
        /// </summary>
        /// <remarks>
        /// Не удаляем висящий ask-message здесь напрямую: для этого нужен
        /// доступ к DiscordSocketClient, который instance-level в Program.
        /// Само сообщение перестанет быть «активным» благодаря сброшенному
        /// Pending-полю — введённый текст больше не привязан к нему. Очистка
        /// канала от старых ask-msg выполняется при следующем ModifyAsync
        /// или ReplaceAsync, которые тоже убирают устаревшие подсказки.
        /// </remarks>
        private static Task TryClearPendingTextAsync(VampireWizardSession session)
        {
            if (session == null) return Task.CompletedTask;
            lock (session.Gate)
            {
                session.PendingDisciplineRename = null;
                session.PendingBackgroundOp = null;
                session.PendingFinishingBackgroundName = false;
                session.PendingAskMessageId = null;
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// Перерисовать текущий под-шаг Шага 4 (Render — delete+send).
        /// Используется для возврата на нужный экран из любого места
        /// (например, после «Сбросить весь шаг 4» → всегда на 4.1).
        /// </summary>
        public static Task RenderAdvantagesBySubStepAsync(
            IMessageChannel dm,
            VampireWizardSession session,
            VampireWizardAdvantagesSubStep? targetSub = null)
        {
            if (dm == null) throw new ArgumentNullException(nameof(dm));
            if (session == null) throw new ArgumentNullException(nameof(session));
            var sub = targetSub ?? session.AdvantagesSubStep;
            switch (sub)
            {
                case VampireWizardAdvantagesSubStep.Disciplines:
                    return RenderDisciplinesStepAsync(dm, session);
                case VampireWizardAdvantagesSubStep.Backgrounds:
                    return RenderBackgroundsStepAsync(dm, session);
                case VampireWizardAdvantagesSubStep.Virtues:
                    return RenderVirtuesStepAsync(dm, session);
            }
            return RenderDisciplinesStepAsync(dm, session);
        }

        /// <summary>
        /// Шаг 5 «Последние штрихи» — рендер/правка DM-сообщения.
        /// Пул freebie = 15, цены по V20 стр. 86 (хар 5 / спос 2 / диск 7 / факт 1 / доброд 2).
        /// Чел и Воля рассчитываются автоматически из добродетелей — не редактируются свободно.
        /// </summary>
        public static async Task RenderFinishingStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.FinishingTouches;
            // Шаг 5 не относится к Advantages: оставляем AdvantagesSubStep без изменений.
            session.DmChannelId = dmChannel.Id;

            LogWizard(session, "Step→5 Finishing",
                $"freebie_left={VampireFinishingResolver.RemainingFreebies(session.Draft)}");

                    var statusText = VampireFinishingResolver.BuildStatusMessage(session.Draft);

                    // Пункт 18: явная подсказка про специализации — появляется, если
                    // Шаг 5 «свободен» для них (пул = 0 или заморожен). Без подсказки
                    // пользователь не замечает SelectMenu, появившийся в нижнем ряду.
                    var specHint = string.Empty;
                    if (VampireFinishingResolver.SpecializationsAllowed(session.Draft))
                    {
                        var eligibleCount = CountEligibleSpecializations(session.Draft);
                        if (eligibleCount > 0)
                        {
                            specHint = "\n\n📚 **Доступен ввод специализаций** — внизу раскрывающееся меню «Специализация». Выберите нужный пункт, чтобы задать ему фокусировку.";
                        }
                    }

                    var text = statusText + specHint;
                    var components = VampireWizardComponents.BuildForFinishingStep(
                        session.Draft,
                        session.FreebieCascadeStep,
                        session.FinishingTarget,
                        session.FinishingSubgroup);
                    await ReplaceAsync(dmChannel, session, text, components);
                }

                /// <summary>
                /// Считает количество атрибутов и способностей со значением ≥ 4
                /// (т.е. тех, для которых можно задать специализацию).
                /// </summary>
                private static int CountEligibleSpecializations(VampireCharacter draft)
                {
                    int n = 0;
                    foreach (var grp in new[] { VampireAttributeCatalog.Physical, VampireAttributeCatalog.Social, VampireAttributeCatalog.Mental }.SelectMany(g => g))
                    {
                        if (draft.GetAttributeValue(grp) >= 4) n++;
                    }
                    foreach (var grp in new[] { VampireAbilityGroup.Talents, VampireAbilityGroup.Skills, VampireAbilityGroup.Knowledges })
                    {
                        foreach (var name in VampireAbilitiesCatalog.NamesInGroup(grp))
                        {
                            if (draft.GetAbilityValue(name) >= 4) n++;
                        }
                    }
                    return n;
                }

        /// <summary>
        /// Универсальный helper: удалить старое DM-сообщение визарда и отправить
        /// свежее (с тем же id-кнопками, но новым текстом/компонентами).
        /// </summary>
        /// <remarks>
        /// <para>Почему delete + send, а не ModifyAsync: после длинных текстовых
        /// вводов игроку не надо скролтить вверх — каждый следующий шаг
        /// автоматически появляется на вершине DM.</para>
        /// <para>Подводные камни:</para>
        /// <list type="bullet">
        /// <item>Delete может кинуть 404 (сообщение уже удалено клиентом) —
        /// игнорируем, шлём новое.</item>
        /// <item>Между delete и send теоретически возможен race, но
        /// сериализация через <c>session.Gate</c> вокруг пары id+delete
        /// гарантирует, что параллельные вызовы не начнут писать в одно и то же
        /// DM-сообщение.</item>
        /// <item>На 1 перерисовку — лишний HTTP DELETE. Незначительно.</item>
        /// </list>
        /// </remarks>
        private static async Task ReplaceAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session,
            string text,
            MessageComponent components)
            => await ReplaceAsync(dmChannel, session, text, components, embed: null);

        private static async Task ReplaceAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session,
            string text,
            MessageComponent components,
            Embed? embed)
        {
            // 1) Берём id старого сообщения под локом (короткая синхронная часть).
            ulong? oldId;
            lock (session.Gate) { oldId = session.DmMessageId; }

            // 2) Пытаемся удалить старое (вне лока — это сетевой await).
            if (oldId.HasValue)
            {
                try
                {
                    var oldMsg = await dmChannel.GetMessageAsync(oldId.Value);
                    if (oldMsg is IUserMessage oldUm)
                    {
                        try { await oldUm.DeleteAsync(); }
                        catch { /* 404 — уже удалили, не критично */ }
                    }
                }
                catch { /* сообщение недоступно — идём дальше */ }
            }

            // 3) Шлём свежее сообщение и обновляем id под локом.
            var sent = await dmChannel.SendMessageAsync(text, embed: embed, components: components);
            lock (session.Gate) { session.DmMessageId = sent.Id; }

            // 4) Авто-закрытие контекстной справки («ℹ️ Справка»), если она была
            //    открыта на ДРУГОМ шаге (или другом подшаге Шага 4): справка
            //    описывает конкретный экран, после перехода она вводит в
            //    заблуждение. Перерисовка того же шага справку не закрывает.
            await CloseStaleStepHelpAsync(dmChannel, session);
        }

        /// <summary>
        /// Удалить сообщение контекстной справки, если оно относится к другому
        /// шагу/подшагу, чем текущий экран визарда. Вызывается после каждой
        /// перерисовки через <see cref="ReplaceAsync"/> (переходы шагов,
        /// навигация 4.1→4.2→4.3, возврат «Назад»).
        /// </summary>
        private static async Task CloseStaleStepHelpAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            ulong? helpId;
            VampireWizardStep helpStep;
            VampireWizardAdvantagesSubStep helpSub;
            lock (session.Gate)
            {
                helpId = session.StepHelpMessageId;
                if (helpId == null) return;
                helpStep = session.StepHelpStep;
                helpSub = session.StepHelpSubStep;
                if (helpStep == session.Step && helpSub == session.AdvantagesSubStep) return;
                session.StepHelpMessageId = null;
            }
            try
            {
                await dmChannel.DeleteMessageAsync(helpId.Value);
            }
            catch
            {
                // Сообщение уже удалено (автоудаление / ручное закрытие) — не критично.
            }
            BotLogger.Info(LogCategory.VtM,
                $"[WizardStepHelp] Авто-закрыта справка по шагу {(int)helpStep}/{helpSub} — переход на шаг {(int)session.Step}/{session.AdvantagesSubStep}.");
        }

        /// <summary>
        /// Универсальный helper для локальных правок: обновить текст и кнопки
        /// текущего DM-сообщения визарда на месте через <c>ModifyAsync</c>,
        /// НЕ удаляя его. Используется для ± атрибутов, ± способностей,
        /// выборов из SelectMenu, переключения страниц и т.п. — то есть когда
        /// шаг визарда НЕ меняется.
        /// </summary>
        /// <remarks>
        /// <para>Почему ModifyAsync вместо delete+send: при локальной правке
        /// внутри одного шага DM не должен «прыгать» вверх — игрок теряет
        /// контекст (например, открытое меню SelectMenu сбрасывается,
        /// приходится снова скроллить к кнопкам). ModifyAsync обновляет
        /// сообщение in-place, и Discord НЕ сбрасывает состояние компонентов.</para>
        /// <para>Если сообщение недоступно (404/timeout) или его id не
        /// сохранён — fallback на <see cref="ReplaceAsync"/>: шлём новое,
        /// чтобы игрок не застрял на пустом экране.</para>
        /// <para>Блокировка через <c>session.Gate</c> гарантирует, что два
        /// обработчика не будут одновременно править одно DM-сообщение.</para>
        /// </remarks>
        private static async Task ModifyAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session,
            string text,
            MessageComponent components)
            => await ModifyAsync(dmChannel, session, text, components, embed: null);

        private static async Task ModifyAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session,
            string text,
            MessageComponent components,
            Embed? embed)
        {
            // 1) Берём id DM-сообщения под локом (короткая синхронная часть).
            ulong? msgId;
            lock (session.Gate) { msgId = session.DmMessageId; }

            // 2) Если id нет — fallback на полный ререндер.
            if (!msgId.HasValue)
            {
                await ReplaceAsync(dmChannel, session, text, components, embed);
                return;
            }

            // 3) Пытаемся обновить существующее сообщение.
            try
            {
                var msg = await dmChannel.GetMessageAsync(msgId.Value);
                if (msg is IUserMessage um)
                {
                    await um.ModifyAsync(m =>
                    {
                        m.Content = text;
                        m.Components = components;
                        // Embed всегда сбрасываем, даже если новый null — иначе при
                        // возврате с Шага 5.1/5.2 (где embed есть) на Шаг 4.3
                        // (где embed нет) старый embed Шага 5 «прилипает» к
                        // сообщению и игрок видит оба стака друг под другом.
                        m.Embed = embed;
                    });
                    return;
                }
            }
            catch (Exception ex)
            {
                // Сообщение недоступно (404, timeout, нет прав) — fallback.
                BotLogger.Warn(
                    LogCategory.VtM,
                    $"[WizardModify] ModifyAsync failed for msg={msgId}: {ex.GetType().Name}: {ex.Message}. " +
                    $"Fallback to ReplaceAsync.");
            }

            // 4) Fallback: пересоздаём сообщение (delete + send).
            //
            // ВАЖНО: ReplaceAsync удаляет старое сообщение ПЕРЕД отправкой
            // нового. Если новое сообщение тоже не отправится (например,
            // невалидные компоненты — пустой SelectMenu, превышение лимита
            // Discord в 25 опций / 5 рядов и т.п.), DM-сообщение пропадёт
            // безвозвратно. До этой защиты игрок, выбравший недопустимое
            // поле на Шаге 5 (например, дисциплину за 7 при remaining 6),
            // терял весь экран визарда и не мог продолжить.
            //
            // Чтобы не потерять данные, шлём новое сообщение СНАЧАЛА и
            // удаляем старое только при успехе. Если что-то пошло не так —
            // старое сообщение остаётся, новое логируется как ошибка.
            try
            {
                var newMsg = await dmChannel.SendMessageAsync(text, embed: embed, components: components);
                // Успех: удаляем старое и обновляем DmMessageId.
                try
                {
                    var oldMsg = await dmChannel.GetMessageAsync(msgId.Value);
                    if (oldMsg != null) await oldMsg.DeleteAsync();
                }
                catch (Exception delEx)
                {
                    BotLogger.Warn(LogCategory.VtM,
                        $"[WizardModify] ReplaceAsync: не удалось удалить старое msg={msgId}: {delEx.Message}");
                }
                lock (session.Gate)
                {
                    session.DmMessageId = newMsg.Id;
                    session.DmChannelId = dmChannel.Id;
                }
            }
            catch (Exception sendEx)
            {
                BotLogger.Error(LogCategory.VtM,
                    $"[WizardModify] ReplaceAsync: SendMessageAsync упал — старое DM-сообщение сохранено, новое не отправлено: " +
                    $"{sendEx.GetType().Name}: {sendEx.Message}");
                // Не бросаем дальше — ModifyAsync не должен валить UI-обработчик.
            }
        }

        /// <summary>
        /// Локальная правка Шага 1 «Концепция» на месте (ModifyAsync).
        /// Используется при Clear*/Reset*/Skip* и при ApplyConceptField
        /// (текстовый ввод). При вызове из обработчика НЕ происходит
        /// delete+send — DM остаётся на месте.
        /// </summary>
        public static async Task ModifyConceptStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var (text, components) = BuildConceptRender(session);
            await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 2 «Характеристики 7/5/3» на месте.
        /// </summary>
        public static async Task ModifyAttributesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var text = VampireAttributesResolver.BuildAttributesStatusMessage(session.Draft);
                        // ВАЖНО: передаём session.AttrPageIndex и session.AttrSelected, иначе
                        // после ModifyAsync «прыгнет» в первую группу и сбросит выбор атрибута
                        // (раньше из-за этого при нажатии ± исчезали кнопки −/+, потому что
                        // BuildForAttributesStep по умолчанию считал, что атрибут не выбран).
                        var components = VampireWizardComponents.BuildForAttributesStep(
                            session.Draft, session.AttrPageIndex, session.AttrSelected);
                        await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 3 «Способности 13/9/5» на месте.
        /// </summary>
        public static async Task ModifyAbilitiesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var text = VampireAbilitiesResolver.BuildAbilitiesStatusMessage(session.Draft);
                        // ВАЖНО: передаём session.AbilityGroupIndex и session.AbilitySelected,
                        // иначе после ModifyAsync «прыгнет» в первую группу и сбросит выбор
                        // способности.
                        var components = VampireWizardComponents.BuildForAbilitiesStep(
                            session.Draft, session.AbilityGroupIndex, session.AbilitySelected);
                        await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 4.1 «Дисциплины» на месте.
        /// </summary>
        public static async Task ModifyDisciplinesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var (text, components) = BuildDisciplinesRender(session);
            await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 4.2 «Факты биографии» на месте.
        /// </summary>
        public static async Task ModifyBackgroundsStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var (text, components) = BuildBackgroundsRender(session);
            await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 4.3 «Добродетели» на месте.
        /// </summary>
        public static async Task ModifyVirtuesStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var (text, components) = BuildVirtuesRender(session);
            await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Локальная правка Шага 5 «Свободные пункты» на месте.
        /// </summary>
        public static async Task ModifyFinishingStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            var statusText = VampireFinishingResolver.BuildStatusMessage(session.Draft);

            // Подсказка про специализации — появляется, если Шаг 5 «свободен»
            // для них (пул = 0 или заморожен). Без подсказки пользователь
            // не замечает SelectMenu, появившийся в нижнем ряду.
            var specHint = string.Empty;
            if (VampireFinishingResolver.SpecializationsAllowed(session.Draft))
            {
                var eligibleCount = CountEligibleSpecializations(session.Draft);
                if (eligibleCount > 0)
                {
                    specHint = "\n\n📚 **Доступен ввод специализаций** — внизу раскрывающееся меню «Специализация». Выберите нужный пункт, чтобы задать ему фокусировку.";
                }
            }

            // Пункт 10 (продолжение): если для выбранного target/subgroup нет ни одной
            // доступной опции (например, осталось 5 очков, а цена дисциплины = 7,
            // и все freebie-бонусы на − уже откатили) — SelectMenu не покажется.
            // Discord без опций не принимает, BASE_TYPE_BAD_LENGTH. Поэтому заранее
            // выводим предупреждение и подсказку «куда вернуться».
            var fieldWarning = string.Empty;
            if (!VampireFinishingResolver.IsStep5Finalized(session.Draft)
                && session.FreebieCascadeStep == VampireFreebieCascadeStep.Field
                && session.FinishingTarget.HasValue)
            {
                var optionCount = VampireWizardComponents.CountFinishingFieldOptions(
                    session.Draft, session.FinishingTarget.Value, session.FinishingSubgroup);
                if (optionCount == 0)
                {
                    var remaining = VampireFinishingResolver.RemainingFreebies(session.Draft);
                    var cost = VampireFinishingResolver.CostOf(session.FinishingTarget.Value);
                    var targetName = VampireFinishingResolver.TargetName(
                        session.FinishingTarget.Value, session.Draft);
                    fieldWarning = $"\n\n⚠ **Нет доступных действий для «{targetName}».** " +
                        $"Свободных очков: {remaining}, цена «{targetName}»: {cost}. " +
                        "Вернитесь к подгруппам или категориям и потратьте очки на другое, " +
                        "либо нажмите «⚠ Подтвердить и заморозить», чтобы перейти к специализациям.";
                }
            }

            var text = statusText + specHint + fieldWarning;
            var components = VampireWizardComponents.BuildForFinishingStep(
                session.Draft,
                session.FreebieCascadeStep,
                session.FinishingTarget,
                session.FinishingSubgroup);

            // Cleanup устаревших ephemeral-followup про подтверждение заморозки —
            // они шлются через FollowupEphemeralAsync с delay=30s, и без cleanup
            // висят в DM до истечения таймера. После ModifyAsync Шага 5.2
            // (особенно после успешной заморозки) они уже не нужны.
            _ = Task.Run(async () =>
            {
                try
                {
                    if (dmChannel is IDMChannel dm)
                    {
                        await CleanupStaleFinishingConfirmEphemeralAsync(dm).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Любая ошибка cleanup — не критично, основной экран уже отрисован.
                }
            });

            await ModifyAsync(dmChannel, session, text, components);
        }

        /// <summary>
        /// Удалить ephemeral-followup с подтверждением заморозки Шага 5.2 —
        /// «⚠ Вы уверены? Тогда нераспределённые очки будут утеряны…».
        /// После ModifyAsync Шага 5.2 (любого — успешная заморозка или просто
        /// перерисовка) это сообщение уже неактуально: либо Шаг 5 заморожен,
        /// либо пользователь вернулся к каскаду.
        /// </summary>
        private static async Task CleanupStaleFinishingConfirmEphemeralAsync(IDMChannel dm)
        {
            System.Collections.Generic.IEnumerable<IMessage> recent;
            try
            {
                recent = await dm.GetMessagesAsync(limit: 20).FlattenAsync().ConfigureAwait(false);
            }
            catch
            {
                return;
            }
            int removed = 0;
            foreach (var msg in recent)
            {
                try
                {
                    if (msg.Author.IsBot != true) continue;
                    if (msg is not IUserMessage um) continue;
                    if (string.IsNullOrEmpty(um.Content)) continue;
                    // «⚠ Вы уверены?» — первый маркер. Учитываем оба варианта
                    // («будут утеряны» и возможные будущие правки формулировки).
                    if (!um.Content.Contains("нераспределённые очки будут утеряны", StringComparison.Ordinal)
                        && !um.Content.Contains("нераспределенные очки будут утеряны", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    await um.DeleteAsync().ConfigureAwait(false);
                    removed++;
                }
                catch
                {
                    // Уже удалено или нет прав — пропускаем.
                }
            }
            if (removed > 0)
                BotLogger.Info(LogCategory.VtM,
                    $"[Step 5.2] Очищено {removed} устаревших ephemeral-сообщений про подтверждение заморозки.");
        }

        /// <summary>
        /// Шаг 5.1 — Достоинства и Недостатки (Merits/Flaws).
        /// Идёт ПЕРЕД Шагом 5.2 и формирует эффективный пул свободных пунктов.
        /// </summary>
        public static async Task RenderMeritsFlawsStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.Step = VampireWizardStep.MeritsFlaws;
            session.DmChannelId = dmChannel.Id;

            LogWizard(session, "Step→5.1 Merits/Flaws",
                $"merits={session.Draft?.Merits?.Count ?? 0} flaws={session.Draft?.Flaws?.Count ?? 0}");

            var embed = VampireWizardComponents.BuildMeritsFlawsEmbed(session.Draft);
            var components = VampireWizardComponents.BuildForMeritsFlawsStep(
                session.Draft,
                            session.MfSelectedForRemoval,
                            session.MfSelectedKind,
                            session.MfPage);

                        await ReplaceAsync(dmChannel, session, "", components, embed);
                    }

        /// <summary>
        /// Диспетчер: отрендерить тот шаг визарда, на котором сейчас находится сессия.
        /// Используется при повторном вызове <c>/v_create</c> после рестарта бота
        /// или ручного <c>/v_create</c> посреди визарда — нужно восстановить
        /// экран, не сбрасывая прогресс.
        /// </summary>
        /// <remarks>
        /// НЕ меняет <c>session.Step</c> (в отличие от <c>RenderXxxStepAsync</c>):
        /// диспетчер выбирает уже установленный шаг. Если шаг неизвестен или
        /// выходит за ожидаемый диапазон — фоллбэк на Concept (без потери Draft).
        /// </remarks>
        public static async Task RenderCurrentStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            session.DmChannelId = dmChannel.Id;
            LogWizard(session, "StepRender",
                $"step={session.Step} sub={session.AdvantagesSubStep} " +
                $"pendingField={session.PendingField ?? "-"}");
            switch (session.Step)
            {
                case VampireWizardStep.Concept:
                    var (conceptText, conceptComponents) = BuildConceptRender(session);
                    await ReplaceAsync(dmChannel, session, conceptText, conceptComponents);
                    break;
                case VampireWizardStep.Attributes:
                    var attrsText = VampireAttributesResolver.BuildAttributesStatusMessage(session.Draft);
                    var attrsComponents = VampireWizardComponents.BuildForAttributesStep(session.Draft);
                    await ReplaceAsync(dmChannel, session, attrsText, attrsComponents);
                    break;
                case VampireWizardStep.Abilities:
                    var abilText = VampireAbilitiesResolver.BuildAbilitiesStatusMessage(session.Draft);
                    var abilComponents = VampireWizardComponents.BuildForAbilitiesStep(session.Draft);
                    await ReplaceAsync(dmChannel, session, abilText, abilComponents);
                    break;
                case VampireWizardStep.Advantages:
                    await RenderAdvantagesSubStepAsync(dmChannel, session);
                    break;
                case VampireWizardStep.MeritsFlaws:
                    await RenderMeritsFlawsStepAsync(dmChannel, session);
                    break;
                case VampireWizardStep.FinishingTouches:
                    await RenderFinishingStepAsync(dmChannel, session);
                    break;
                // M4: case Completed убран — по дизайну VampireWizardStep.Completed
                // никогда не попадает в RenderCurrentStepAsync (сессия удаляется
                // из реестра в PublishFinalSheetAsync до того, как возможен
                // следующий рендер). Если каким-то образом Completed сюда
                // дошёл — default-ветка откатит к Concept, как и раньше.
                default:
                    // Сессия в неизвестном состоянии — откатываемся к Concept,
                    // но НЕ сбрасываем Draft (игрок может продолжить вручную).
                    session.Step = VampireWizardStep.Concept;
                    var (fbText, fbComponents) = BuildConceptRender(session);
                    await ReplaceAsync(dmChannel, session, fbText, fbComponents);
                    break;
            }
        }

        /// <summary>
        /// Внутренний диспетчер Шага 4 по текущему под-шагу.
        /// </summary>
        private static async Task RenderAdvantagesSubStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            switch (session.AdvantagesSubStep)
            {
                case VampireWizardAdvantagesSubStep.Disciplines:
                    await RenderDisciplinesStepAsync(dmChannel, session);
                    break;
                case VampireWizardAdvantagesSubStep.Backgrounds:
                    await RenderBackgroundsStepAsync(dmChannel, session);
                    break;
                case VampireWizardAdvantagesSubStep.Virtues:
                    await RenderVirtuesStepAsync(dmChannel, session);
                    break;
                default:
                    session.AdvantagesSubStep = VampireWizardAdvantagesSubStep.Disciplines;
                    await RenderDisciplinesStepAsync(dmChannel, session);
                    break;
            }
        }

        /// <summary>
        /// Локальная правка Шага 5.1 на месте (без delete+send).
        /// </summary>
        /// <remarks>
        /// Параллельно чистим ephemeral-followup про удаление/добавление ДиН — они
        /// не самоудаляются (delaySeconds большой), а после изменения состояния
        /// их содержимое уже неактуально. Делаем fire-and-forget, чтобы не
        /// блокировать основной ModifyAsync.
        /// </remarks>
        public static async Task ModifyMeritsFlawsStepAsync(
            IMessageChannel dmChannel,
            VampireWizardSession session)
        {
            if (dmChannel == null) throw new ArgumentNullException(nameof(dmChannel));
            if (session == null) throw new ArgumentNullException(nameof(session));

            // Cleanup устаревших ephemeral-followup про ДиН — fire-and-forget,
            // чтобы ModifyAsync не ждал сетевых операций.
            _ = Task.Run(async () =>
            {
                try
                {
                    if (dmChannel is IDMChannel dm)
                    {
                        await CleanupStaleMfEphemeralAsync(dm).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Любая ошибка cleanup — не критично, основной экран уже отрисован.
                }
            });

            var embed = VampireWizardComponents.BuildMeritsFlawsEmbed(session.Draft);
            var components = VampireWizardComponents.BuildForMeritsFlawsStep(
                session.Draft,
                            session.MfSelectedForRemoval,
                            session.MfSelectedKind,
                            session.MfPage);

                        await ModifyAsync(dmChannel, session, "", components, embed);
                    }

        /// <summary>
        /// Удалить ephemeral-followup-сообщения бота, относящиеся к Шагу 5.1:
        /// «Выбрано для удаления: ...» и «✅ «X» добавлено (цена N)».
        /// Вызывается при любом изменении состояния Шага 5.1 — добавление,
        /// удаление, смена раздела — чтобы DM не обрастал устаревшими
        /// подсказками.
        /// </summary>
        private static async Task CleanupStaleMfEphemeralAsync(IDMChannel dm)
        {
            System.Collections.Generic.IEnumerable<IMessage> recent;
            try
            {
                recent = await dm.GetMessagesAsync(limit: 20).FlattenAsync().ConfigureAwait(false);
            }
            catch
            {
                return;
            }
            int removed = 0;
            foreach (var msg in recent)
            {
                try
                {
                    if (msg.Author.IsBot != true) continue;
                    if (msg is not IUserMessage um) continue;
                    if (string.IsNullOrEmpty(um.Content)) continue;
                    // Ephemeral-followup видны как обычные сообщения бота, пока не истёк delay.
                    bool isStaleMfHint =
                        um.Content.StartsWith("Выбрано для удаления:", StringComparison.Ordinal)
                        || um.Content.Contains("добавлено (цена", StringComparison.Ordinal);
                    if (!isStaleMfHint) continue;
                    await um.DeleteAsync().ConfigureAwait(false);
                    removed++;
                }
                catch
                {
                    // Уже удалено или нет прав — пропускаем.
                }
            }
            if (removed > 0)
                BotLogger.Info(LogCategory.VtM,
                    $"[Step 5.1] Очищено {removed} устаревших ephemeral-сообщений про ДиН.");
        }
}
