using System;
using System.Linq;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Контекстная справка по шагам визарда создания персонажа.
/// Показывается по кнопке «ℹ️ Справка» на любом шаге: бот отправляет в личку
/// отдельное сообщение-embed с правилами и нюансами именно этого шага
/// (V20-цифры сверены с резолверами: <see cref="VampireAttributesResolver"/>,
/// <see cref="VampireAbilitiesResolver"/>, <see cref="VampireAdvantagesResolver"/>,
/// <see cref="VampireAdvantagesCatalog"/>, <see cref="VampireFinishingResolver"/>).
/// </summary>
/// <remarks>
/// <para>Справка НЕ меняет сообщение визарда — уходит отдельным DM-сообщением с
/// кнопкой «✕ Закрыть» (<see cref="VampireWizardAction.StepHelpClose"/>) и
/// автоудалением через <see cref="WizardMessageCleaner"/>. Это работает и во время
/// текстового ввода поля (action добавлен в белый список
/// <c>IsAllowedWhilePendingField</c>).</para>
/// <para>Это справка ВИЗАРДА, отдельная от серверных секций
/// <see cref="VampireHelpCatalog"/>: тут нюансы именно текущего шага.</para>
/// </remarks>
public static class VampireWizardStepHelp
{
    /// <summary>Подпись кнопки справки на каждом шаге.</summary>
    public const string ButtonLabel = "ℹ️ Справка";

    /// <summary>
    /// Собрать embed справки по шагу. Возвращает <c>null</c>, если для шага
    /// справки нет (зарезервировано: Completed и неизвестные шаги).
    /// Для Шага 4 контент зависит от текущего подшага
    /// (<paramref name="advgSub"/>), а для справки 4.1 по
    /// <paramref name="draft"/> выводится блок «Ваши дисциплины»
    /// с описанием уровней 1–3.
    /// </summary>
    public static Embed? BuildStepHelpEmbed(
        VampireWizardStep step,
        VampireCharacter? draft = null,
        VampireWizardAdvantagesSubStep advSub = VampireWizardAdvantagesSubStep.Disciplines)
    {
        StepHelpContent? content = step switch
        {
            VampireWizardStep.Concept => BuildConceptHelp(),
            VampireWizardStep.Attributes => BuildAttributesHelp(),
            VampireWizardStep.Abilities => BuildAbilitiesHelp(),
            VampireWizardStep.Advantages => advSub switch
            {
                VampireWizardAdvantagesSubStep.Disciplines => BuildAdvantagesDisciplinesHelp(draft),
                VampireWizardAdvantagesSubStep.Backgrounds => BuildAdvantagesBackgroundsHelp(),
                VampireWizardAdvantagesSubStep.Virtues => BuildAdvantagesVirtuesHelp(),
                _ => BuildAdvantagesDisciplinesHelp(draft),
            },
            VampireWizardStep.MeritsFlaws => BuildMeritsFlawsHelp(),
            VampireWizardStep.FinishingTouches => BuildFinishingHelp(),
            _ => null,
        };
        if (content == null) return null;

        // Embed description в Discord не больше 4096 символов; в блоке
        // дисциплин тексты уровней берутся из каталога справки — подстраховка
        // на случай расширения каталога.
        var description = content.Value.Description;
        if (description.Length > 4096)
        {
            description = description[..4093] + "…";
        }

        var eb = new EmbedBuilder
        {
            Title = content.Value.Title,
            Description = description,
            Color = VampireSheetEmbed.DefaultColor,
        };
        eb.Footer = new EmbedFooterBuilder
        {
            Text = $"Справка визарда · шаг {StepNumber(step, advSub)} · VtM V20 Anniversary",
        };
        return eb.Build();
    }

    /// <summary>Кнопка «✕ Закрыть» для сообщения справки (удаляет само сообщение).</summary>
    public static MessageComponent BuildCloseComponents(Guid characterId)
        => new ComponentBuilder()
            .WithButton("✕ Закрыть",
                VampireWizardComponents.BuildCustomId(VampireWizardAction.StepHelpClose, characterId),
                ButtonStyle.Secondary)
            .Build();

    private static string StepNumber(VampireWizardStep step, VampireWizardAdvantagesSubStep advSub) => step switch
    {
        VampireWizardStep.Concept => "1",
        VampireWizardStep.Attributes => "2",
        VampireWizardStep.Abilities => "3",
        VampireWizardStep.Advantages => advSub switch
        {
            VampireWizardAdvantagesSubStep.Disciplines => "4.1",
            VampireWizardAdvantagesSubStep.Backgrounds => "4.2",
            VampireWizardAdvantagesSubStep.Virtues => "4.3",
            _ => "4",
        },
        VampireWizardStep.MeritsFlaws => "5.1",
        VampireWizardStep.FinishingTouches => "5.2",
        _ => "?",
    };

    private readonly record struct StepHelpContent(string Title, string Description);

    private static StepHelpContent BuildConceptHelp() => new(
        "Шаг 1 — Концепция персонажа",
        """
        **Обязательные поля** (без них кнопка «Далее» недоступна):
        • **Амплуа** — кем персонаж был до Становления, одно-два слова («уличный мститель», «стареющий актёр»).
        • **Клан** — один из канонических кланов V20 или «каитиф». Клан определяет клановые дисциплины (Шаг 4.1) и клановый изъян.
        • **Натура** и **Маска** — архетипы из списка V20 (стр. 92–101). Натура — истинное «я» и способ восстановления Воли, Маска — «личина», которую персонаж показывает окружающим.
        **Опциональные поля:**
        • **Хроника** — название сюжета/кампании.
        • **Сир** — тот, кто обратил персонажа.
        • **Поколение** — по умолчанию 13 (стандарт для новообращённого); меньшее число = старше и могущественнее.
        • **Описание** — внешность и предыстория; позже доступно в DM по кнопке «Описание».
        **Нюанс (ввод текста):** кнопка открытого поля помечена «(ввод ниже)» и заблокирована; остальные кнопки полей работают — нажатие переключает ввод на другое поле; «Отмена» закрывает ввод без сохранения. Кнопка «Далее» не сработает, пока открытое поле не заполнено или не отменено (бот ответит подсказкой).
        📖 Подробнее на сервере: /vampire_help section: «Кланы» · /vampire_help section: «Архетипы / Натура / Маска»
        """);

    private static StepHelpContent BuildAttributesHelp() => new(
        "Шаг 2 — Характеристики 7/5/3",
        """
        **Правило V20 (стр. 84):** 9 характеристик в трёх группах (Физические, Социальные, Ментальные). Распределяете очки приоритета **7 / 5 / 3** по группам — доступен только один из 6 стандартных вариантов приоритета.
        Каждая характеристика стартует с **1**, максимум на этом шаге — **5** (хардкап V20).
        **Как устроен интерфейс:** одна группа = один экран. Группа выбирается в меню «Группа: …» (ряд 1), характеристика — в меню под ним (ряд 2), в ряду 3 кнопки «−/+» меняют значение выбранного; очки тратятся из бюджета активной группы.
        **Нюансы:**
        • При смене приоритета лишние очки снимаются автоматически — ничего вручную снимать не нужно.
        • У кланов Носферату и Самеди Привлекательность зачёркнута клановым изъяном: она всегда 0, вложить в неё очки нельзя.
        • Специализация: по канону V20 (стр. 101) она доступна при значении 4+; в визарде при 4+ она обязательна, но выбирается позже — на Шаге 5.2 (дополнительных очков не требует). На текущем шаге её задать нельзя — это не баг.
        • «Сбросить группу» очищает только текущую группу, «Сбросить всё» — весь шаг.
        📖 Подробнее на сервере: /vampire_help section: «Атрибуты»
        """);

    private static StepHelpContent BuildAbilitiesHelp() => new(
        "Шаг 3 — Способности 13/9/5",
        """
        **Правило V20 (стр. 84):** 30 способностей в трёх группах — Таланты, Навыки, Знания. Распределяете очки приоритета **13 / 9 / 5** по группам.
        Каждая способность стартует с **0** (= «не обучен»), максимум на этом шаге — **3** в любой способности (V20 стр. 84). Поднять выше 3 можно позже — свободными пунктами на Шаге 5.2.
        **Как устроен интерфейс:** одна группа = один экран. Группа выбирается в меню «Группа: …» (ряд 1), способность — в меню под ним (ряд 2), в ряду 3 кнопки «−/+» меняют значение выбранной; очки тратятся из бюджета активной группы.
        **Нюансы:**
        • Специализации задаются на Шаге 5.2 (только для параметров со значением 4+, дополнительных очков не требуют). Если после этого вернуться на Шаг 3 и уменьшить способность 4+ так, что её значение упадёт ниже 4, специализация снимется автоматически — бот сообщит об этом в чате.
        • «Сбросить группу» очищает только текущую группу, «Сбросить всё» — весь шаг.
        📖 Подробнее на сервере: /vampire_help section: «Способности»
        """);

    /// <summary>Блок «Дисциплины» для справки 4.1: для клана — все клановые с уровнями 1–3;
    /// для Каитифа — динамический список по выбранным дисциплинам.</summary>
    private static string BuildDisciplineLevelsBlock(VampireCharacter? draft)
    {
        var caitiff = draft == null || VampireAdvantagesCatalog.IsCaitiff(draft.Clan);
        var sb = new System.Text.StringBuilder();

        if (!caitiff)
        {
            var slots = VampireAdvantagesCatalog.GetDisciplineSlots(draft!.Clan);
            if (slots.Count == 0)
            {
                return "\n**Дисциплины клана:** для этого клана дисциплины уточняются у рассказчика.";
            }
            sb.Append("\n**Дисциплины клана и уровни прокачки:**");
            foreach (var name in slots)
            {
                var own = draft.Disciplines != null && draft.Disciplines.TryGetValue(name, out var a) ? Math.Max(0, a) : 0;
                var free = draft.FreebieDisciplines != null && draft.FreebieDisciplines.TryGetValue(name, out var b) ? Math.Max(0, b) : 0;
                AppendDisciplineWithLevels(sb, name, own + free);
            }
            sb.Append('\n');
            return sb.ToString();
        }

        // Каитиф: список формируется по ходу выбора — сначала переименование слота,
        // затем начисление очков; показываем только уже выбранные.
        if (draft == null || (draft.Disciplines.Count == 0 && draft.FreebieDisciplines.Count == 0))
        {
            return "\n**Ваши дисциплины (Каитиф):** пока ничего не выбрано — сначала переименуйте слот кнопкой «✎ Переименовать», затем выберите его в меню и расходуйте 3 очка.";
        }
        sb.Append("\n**Ваши дисциплины (Каитиф) и уровни прокачки:**");
        var names = draft.Disciplines.Keys
            .Union(draft.FreebieDisciplines.Keys)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var own = draft.Disciplines.TryGetValue(name, out var a) ? Math.Max(0, a) : 0;
            var free = draft.FreebieDisciplines.TryGetValue(name, out var b) ? Math.Max(0, b) : 0;
            AppendDisciplineWithLevels(sb, name, own + free);
        }
        sb.Append('\n');
        return sb.ToString();
    }

    /// <summary>Одна дисциплина: имя (+ текущий уровень, если вложены очки) и пункты прокачки уровней 1–3 из каталога.</summary>
    private static void AppendDisciplineWithLevels(System.Text.StringBuilder sb, string name, int currentLevel)
    {
        var entry = VampireHelpDisciplinesCatalog.FindByName(name);
        var levels = entry?.Levels;
        sb.Append($"\n• **{name}**");
        if (currentLevel > 0)
        {
            sb.Append($" — уровень {currentLevel}/5");
        }
        var hasAny = false;
        for (var lvl = 1; lvl <= 3; lvl++)
        {
            if (levels == null || !levels.TryGetValue(lvl, out var desc) || string.IsNullOrWhiteSpace(desc)) continue;
            sb.Append($"\n   {lvl}: {desc}");
            hasAny = true;
        }
        if (!hasAny)
        {
            sb.Append(" (уровни — в /vampire_help section: «Дисциплины»)");
        }
    }

    private static StepHelpContent BuildAdvantagesDisciplinesHelp(VampireCharacter? draft) => new(
        "Шаг 4.1 — Дисциплины",
        """
        **Пул:** 3 очка уровня. Набор дисциплин зависит от клана; у Каитифа — свободный выбор, но слоты «Дисциплина N» нужно сначала переименовать (кнопка «✎ Переименовать»). Максимум **6** разных дисциплин (лимит визарда), кэп одного уровня — **5**.
        """ + BuildDisciplineLevelsBlock(draft) + """
        **Нюансы:**
        • Очки тратятся только на клановые дисциплины вашего клана; у Каитифа — на переименованные слоты.
        • «Сбросить группу» очищает только текущий подшаг (уровни дисциплин), «Сбросить весь шаг 4» — все три подшага разом (с подтверждением).
        • «−» снимает последний потраченный в дисциплину уровень; удаление самой дисциплины — когда её уровень вернулся к 0.
        📖 Подробнее на сервере: /vampire_help section: «Дисциплины»
        """);

    private static StepHelpContent BuildAdvantagesBackgroundsHelp() => new(
        "Шаг 4.2 — Факты биографии (фоны)",
        """
        **Пул:** 5 очков. У каждого выбранного факта минимум **1** ранг; максимум **5** разных фактов (лимит визарда), кэп одного уровня — **5**.
        **Как устроен интерфейс:** ряд 1 — кнопка «Добавить факт» (текстовый ввод в сообщении ниже), ряд 2 — выпадающее меню уже добавленных фактов, ряд 3 — кнопки «− ранг / + ранг / ✎ Переименовать / 🗑 Удалить» для факта, выбранного в меню. Плейсхолдер меню показывает активный факт.
        **Нюансы:**
        • «Сбросить группу» очищает только текущий подшаг (все ранги фактов), «Сбросить весь шаг 4» — все три подшага разом (с подтверждением).
        • Факты биографии влияют на стартовые ресурсы, связи и влияние персонажа — подробное описание каждого есть в серверной справке.
        📖 Подробнее на сервере: /vampire_help section: «Фоны»
        """);

    private static StepHelpContent BuildAdvantagesVirtuesHelp() => new(
        "Шаг 4.3 — Добродетели",
        """
        **База:** Совесть / Самоконтроль / Смелость — по **1** каждой. Сверху дополнительно **7** очков распределяете сами; минимум каждой добродетели — 1, кэп одного уровня — 5.
        **Производные** (посчитаются на Шаге 5):
        • Человечность = Совесть + Самоконтроль (+ купленное свободными пунктами), кэп 1..10.
        • Воля = Смелость (+ купленное свободными пунктами), кэп 1..10.
        **Нюансы:**
        • «Сбросить группу» очищает только текущий подшаг (добродетели), «Сбросить весь шаг 4» — все три подшага разом (с подтверждением).
        • После подтверждения этого подшага шаг 4 закрыт, сообщение шага 4 удаляется и открывается Шаг 5.1.
        📖 Подробнее на сервере: /vampire_help section: «Добродетели»
        """);

    private static StepHelpContent BuildMeritsFlawsHelp() => new(
        "Шаг 5.1 — Достоинства и Недостатки",
        """
        **Суть (V20 стр. 91):** Недостатки (Flaws) **добавляют** свободные пункты к пулу Шага 5.2 (по цене недостатка), Достоинства (Merits) — **тратят** их из пула. Цены от 1 до 7 за позицию, задаёт рассказчик (каталог модуля).
        **Лимит:** сумма цен всех недостатков не больше **7** — максимальный бонус к пулу +7.
        **Интерфейс (5 рядов):** ряд 1 — выпадающее меню «Раздел: Достоинства / Недостатки»; ряд 2 — каталог выбранного раздела, разбитый на блоки по 22 позиции: блок листается опциями «◀ Пред. блок» / «▶ След. блок» внутри самого меню, плейсхолдер показывает «Достоинства · блок N из M»; ряд 3 — выпадающее меню «Мои ДиН» — уже выбранные позиции; ряд 4 — кнопка «❌ Удалить выбранный» (снимает позицию, выбранную в «Мои ДиН»); ряд 5 — навигация. Если ничего не выбрано, «Мои ДиН» пусто и заблокировано (серое) — это норма.
        **Нюансы:**
        • «Сбросить этот шаг» снимает сразу все выбранные ДиН (с подтверждением).
        • Список ДиН фиксируется кнопкой «Заморозить» на Шаге 5.2 (второе подтверждение): свободные пункты больше недоступны; после заморозки ряды 1–4 на 5.1 серые с пометкой «🔒 Свободные очки были заморожены». До заморозки список правится свободно, навигация работает.
        📖 Подробнее на сервере: /vampire_help section: «Достоинства и Недостатки»
        """);

    private static StepHelpContent BuildFinishingHelp() => new(
        "Шаг 5.2 — Свободные пункты и финализация",
        """
        **Пул:** база **15** свободных пунктов. Недостатки из Шага 5.1 добавляют свои цены, достоинства вычитают — актуальный остаток всегда виден в сообщении шага.
        **Расценки за +1 (V20 стр. 86):** характеристика **5**, способность **2**, дисциплина **7**, факт биографии **1**, добродетель **2**, Человечность **2**, Воля **1**.
        **Производные добродетели:**
        • Человечность = Совесть + Самоконтроль (+ купленное), кэп 1..10.
        • Воля = Смелость (+ купленное), кэп 1..10. «Докинуть» Волю выше Смелости можно именно свободными пунктами.
        **Заморозка:** кнопка «Заморозить» на этом шаге (с двойным подтверждением) фиксирует пул и списки ДиН 5.1 — это нужно, если вы хотите задать специализации, не израсходовав все свободные пункты.
        **Специализации:** обязательны для характеристик и способностей со значением **4+** (V20 стр. 101) — выбираются в меню специализаций (доступно, когда пул израсходован или Шаг 5 заморожен). Пока они не заданы, «Готово → лист» будет заблокировано с подсказкой, сколько их осталось.
        **Финализация:** «Готово → лист» завершает создание — визард закрывается и посылает готовый лист персонажа; это последнее сообщение в личке.
        📖 Подробнее на сервере: /vampire_help section: «Воля и Здоровье»
        """);
}