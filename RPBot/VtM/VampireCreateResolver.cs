using System.Collections.Generic;
using System.Linq;

namespace RPBot.VtM;

/// <summary>
/// Результат проверки ввода на шаге 1 (концепция) визарда создания персонажа.
/// </summary>
public enum VampireCreateConceptFailure
{
    None,
    ConceptRequired,
    ClanRequired,
    ClanInvalid,
    NatureRequired,
    NatureInvalid,
    DemeanorRequired,
    DemeanorInvalid,
    GenerationOutOfRange,
    UnknownField,
}

/// <summary>
/// Решение о состоянии шага 1 «Концепция» визарда.
///
/// <para>Используется в <c>VampireWizardDmHandler</c> для обновления сообщения DM.
/// Чистая логика — без побочных эффектов; легко тестируется.</para>
/// </summary>
/// <remarks>
/// <para>Шаг 1 — концепция персонажа по VtM V20 (книга, стр. 84):
/// амплуа (Concept), клан, натура (Nature), маска (Demeanor). Все поля задаются,
/// кроме «описания персонажа» (свободное Bio) — оно может быть пропущено.</para>
/// </remarks>
public sealed record VampireCreateConceptDecision(
    VampireCreateConceptFailure Failure,
    string Message,
    VampireCharacter Draft,
    bool ConceptComplete,
    // Bug 2026-10-01 (clan-change-discipline-name): сигнализирует вызывающему
    // коду, что клан только что изменился и нужно сбросить «залипший» выбор
    // дисциплины в session.DisciplineSelected. Без этого флага Шаг 4.1
    // продолжает показывать кнопки «−/+ Тауматургия», хотя в новом клане
    // этой дисциплины нет (баг репро в сессии domen_ 01.10).
    bool ClanChanged = false)
{
    public bool IsSuccess => Failure == VampireCreateConceptFailure.None && ConceptComplete;
}

/// <summary>
/// Резолвер шага 1 визарда (концепция персонажа). Чистая логика — без I/O.
/// </summary>
public static class VampireCreateResolver
{
    /// <summary>
    /// Применить ввод пользователя к черновику на шаге 1 «Концепция».
    /// </summary>
    /// <param name="draft">Текущий черновик (мутируется ссылочно, но в тестах мы передаём копию).</param>
    /// <param name="field">Поле, которое обновляет пользователь: "concept"/"clan"/"nature"/"demeanor"/"bio".</param>
    /// <param name="value">Новое значение (для клана — название из <see cref="VampireParameterCatalog.Clans"/>).</param>
    /// <returns>Решение с результатом валидации и обновлённым черновиком.</returns>
    public static VampireCreateConceptDecision ApplyConceptField(
        VampireCharacter draft,
        string field,
        string? value)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        field = (field ?? "").ToLowerInvariant().Trim();
        value = (value ?? "").Trim();

        switch (field)
        {
            case "concept":
                if (string.IsNullOrEmpty(value))
                    return Fail(draft, VampireCreateConceptFailure.ConceptRequired,
                        "Амплуа не может быть пустым.");
                // TitleCase: «хиппи» → «Хиппи». Bio ниже не трогаем.
                draft.Concept = NormalizeTitleCase(value);
                break;

            case "clan":
                if (string.IsNullOrEmpty(value))
                    return Fail(draft, VampireCreateConceptFailure.ClanRequired,
                        "Укажите клан (см. /v_create — там подсказка со списком).");
                // Принимаем любой регистр («вентру» = «Вентру») и подставляем в лист
                // каноническое написание, чтобы в Discord-сообщениях и сохранении
                // было «Вентру», а не «вентру». Если клана нет в каталоге — ошибка.
                var normalizedClan = VampireParameterCatalog.NormalizeClan(value);
                if (normalizedClan == null)
                    return Fail(draft, VampireCreateConceptFailure.ClanInvalid,
                        $"«{value}» — не валидный клан. Допустимые: {string.Join(", ", VampireParameterCatalog.Clans)}.");
                // Если клан менялся — сбрасываем ранее выбранные дисциплины
                // Шага 4.1, потому что клановые дисциплины у кланов разные.
                // Без этого фикса игрок получал состояние «3/3 уже распределено»,
                // хотя у нового клана в списке выбранной дисциплины уже нет.
                bool clanChanged = false;
                if (!string.Equals(draft.Clan, normalizedClan, System.StringComparison.Ordinal))
                {
                    ResetDisciplinesOnClanChange(draft, normalizedClan);
                    clanChanged = true;
                }
                draft.Clan = normalizedClan;
                // Клановый изъян сохраняем в Weakness сразу — чтобы не вводить отдельно.
                draft.Weakness = VampireParameterCatalog.GetClanFlawShort(normalizedClan);
                // Привлекательность к клановой базе: у Носферату — 0 (изъян), иначе минимум 1.
                // Драфт дефолтит Appearance=1, что у Носферату до фикс давало фантомное +1 потрачено.
                VampireAttributesResolver.NormalizeAppearanceToClanBase(draft);
                return CompleteCheck(draft, clanChanged);

            case "nature":
                if (string.IsNullOrEmpty(value))
                    return Fail(draft, VampireCreateConceptFailure.NatureRequired,
                        "Натура не может быть пустой.");
                // Натура: строго книжный список архетипов V20 (стр. 92). Имена, которых
                // в книге нет (включая устаревшие «Калека», «Мудрец», «Консерватор»),
                // отвергаются с подсказкой книжного названия — лист больше не молчит.
                var canonicalNature = VampireParameterCatalog.NormalizeArchetype(value);
                if (canonicalNature == null)
                    return Fail(draft, VampireCreateConceptFailure.NatureInvalid,
                        BuildArchetypeBookError("натура", value));
                draft.Nature = canonicalNature;
                break;

            case "demeanor":
                if (string.IsNullOrEmpty(value))
                    return Fail(draft, VampireCreateConceptFailure.DemeanorRequired,
                        "Маска не может быть пустой.");
                // Маска: та же строгая книжная валидация, что и для натуры.
                var canonicalDemeanor = VampireParameterCatalog.NormalizeArchetype(value);
                if (canonicalDemeanor == null)
                    return Fail(draft, VampireCreateConceptFailure.DemeanorInvalid,
                        BuildArchetypeBookError("маска", value));
                draft.Demeanor = canonicalDemeanor;
                break;

            case "bio":
                // Bio можно пропустить (пустая строка = «без описания»).
                // Намеренно НЕ нормализуем регистр — описание остаётся as-is.
                draft.Bio = value;
                break;

                        case "sire":
                            // Sire опционален. Пустое значение трактуется как «очистить».
                            // Используем NormalizeNameTitleCase (только первая буква
                            // заглавная, остальное — as-is), а не NormalizeTitleCase,
                            // который съедает регистр всего остального. Иначе
                            // «Америн Яковлевич Мерин» превращается в
                            // «Америн яковлевич мерин», что раздражает игрока.
                            draft.Sire = NormalizeNameTitleCase(value);
                            break;

                                                case "chronicle":
                                                    // Chronicle опциональна. Пустое значение трактуется как «очистить».
                                                    // В prompt'е написано «напишите «нет» или «-»» — трактуем эти токены как пусто.
                                                    if (string.IsNullOrEmpty(value)
                                                        || value.Trim().Equals("нет", System.StringComparison.OrdinalIgnoreCase)
                                                        || value.Trim().Equals("-", System.StringComparison.OrdinalIgnoreCase)
                                                        || value.Trim().Equals("skip", System.StringComparison.OrdinalIgnoreCase))
                                                    {
                                                        draft.Chronicle = "";
                                                    }
                                                    else
                                                    {
                                                        // Только первая буква заглавная, остальное as-is.
                                                        draft.Chronicle = NormalizeNameTitleCase(value);
                                                    }
                                                    break;

                        case "generation":
                            if (!int.TryParse(value, out var gen))
                                return Fail(draft, VampireCreateConceptFailure.GenerationOutOfRange,
                                    "Поколение должно быть числом от 8 до 15.");
                            if (gen < 8 || gen > 15)
                                return Fail(draft, VampireCreateConceptFailure.GenerationOutOfRange,
                                    $"Поколение должно быть от 8 до 15 (получено {gen}).");
                            // Авт-факт «Поколение» (V20): при gen < 13 занимает пул фактов.
                            var genSyncError = VampireAdvantagesResolver.ValidateGenerationBackgroundChange(draft, gen);
                            if (genSyncError != null)
                                return Fail(draft, VampireCreateConceptFailure.GenerationOutOfRange, genSyncError);
                            // Поколенческий авто-недостаток (gen 14/15): проверяем перерасход до мутации.
                            var autoGenFlawError = VampireMeritsFlawsResolver.ValidateAutoGenerationFlawChange(draft, gen);
                            if (autoGenFlawError != null)
                                return Fail(draft, VampireCreateConceptFailure.GenerationOutOfRange, autoGenFlawError);
                            draft.Generation = gen;
                            VampireAdvantagesResolver.SyncGenerationBackground(draft);
                            VampireMeritsFlawsResolver.SyncAutoGenerationFlaw(draft);
                            break;

                        default:
                            return Fail(draft, VampireCreateConceptFailure.UnknownField,
                                $"Неизвестное поле «{field}». Допустимые: concept, clan, nature, demeanor, bio, sire, generation.");
                    }

                    return CompleteCheck(draft);
                }

    /// <summary>
    /// Очистить поле (для команды «отмена ввода»). Полезно в UI визарда.
    /// </summary>
    public static VampireCreateConceptDecision ClearConceptField(
        VampireCharacter draft,
        string field)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        field = (field ?? "").ToLowerInvariant().Trim();
        switch (field)
        {
            case "concept": draft.Concept = ""; break;
            case "clan":    draft.Clan = ""; draft.Weakness = ""; break;
            case "nature":  draft.Nature = ""; break;
            case "demeanor": draft.Demeanor = ""; break;
            case "bio":     draft.Bio = ""; break;
                        case "sire":    draft.Sire = ""; break;
                        case "generation":
                            // Возврат к дефолту 13: авт-факт «Поколение» пересчитывается (удаляется при gen >= 13),
                            // поколенческий авто-недостаток снимается. При перерасходе — отказ без мутации.
                            var autoGenClearError = VampireMeritsFlawsResolver.ValidateAutoGenerationFlawChange(draft, 13);
                            if (autoGenClearError != null)
                                return Fail(draft, VampireCreateConceptFailure.GenerationOutOfRange, autoGenClearError);
                            draft.Generation = 13;
                            VampireAdvantagesResolver.SyncGenerationBackground(draft);
                            VampireMeritsFlawsResolver.SyncAutoGenerationFlaw(draft);
                            break;
                        default:
                            return Fail(draft, VampireCreateConceptFailure.UnknownField,
                                $"Неизвестное поле «{field}».");
        }
        return CompleteCheck(draft);
    }

    /// <summary>Проверить, что шаг 1 завершён (все 4 обязательных поля заданы).</summary>
    public static bool IsConceptComplete(VampireCharacter draft)
    {
        if (draft == null) return false;
        return !string.IsNullOrWhiteSpace(draft.Concept)
            && !string.IsNullOrWhiteSpace(draft.Clan)
            && !string.IsNullOrWhiteSpace(draft.Nature)
            && !string.IsNullOrWhiteSpace(draft.Demeanor);
    }

    /// <summary>
    /// Сбросить дисциплины Шага 4.1 при смене клана.
    /// </summary>
    /// <remarks>
    /// V20: клановые дисциплины привязаны к клану. Если игрок сменил клан
    /// после того как уже распределил пункты Шага 4.1, его выбор мог
    /// включать дисциплины, недоступные новому клану — UI продолжал бы
    /// показывать «3/3 распределено», хотя выбранных дисциплин в списке
    /// нового клана уже нет (баг 5). Фикс: чистим словарь дисциплин и
    /// сбрасываем freebie-бонус, если он вложен в дисциплины. Также
    /// чистим специальные клановые особенности (аутавизм у Гангрела и т.п.).
    /// Дополнительно (форензика 29.10.2026) чистим хвосты переименований
    /// Каитифа — они привязаны к прежнему клану и иначе переживают смену
    /// клана призраками {Анимализм, Затмение} (история Армаделла).
    /// </remarks>
    internal static void ResetDisciplinesOnClanChange(VampireCharacter draft, string newClan)
    {
        if (draft == null) return;
        var oldClan = draft.Clan;
        draft.Disciplines.Clear();
        draft.FreebieDisciplines.Clear();
        draft.CaitiffHiddenCatalogSlots?.Clear();
        draft.CaitiffDisciplineRenames?.Clear();
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Clan change '{oldClan}'→'{newClan}' — дисциплины, freebie и каитиф-хвосты сброшены for {draft.PlayerName}#{draft.PlayerId}");
    }

    /// <summary>
    /// Текст текущего состояния шага 1 для вывода в DM.
    /// Показывает, какие поля уже заданы, а какие требуются.
    /// </summary>
    public static string BuildConceptStatusMessage(VampireCharacter draft)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("**Шаг 1 — Концепция персонажа**");
        sb.AppendLine();
        sb.AppendLine("Заполните 4 обязательных поля (амплуа, клан, натура, маска). Описание — опционально.");
        sb.AppendLine();
        sb.AppendLine("Имя персонажа здесь не вводится — оно вводится в конце создания, после нажатия «Сохранить» (Шаг 5.2).");
        sb.AppendLine();

        AppendFieldStatus(sb, "Амплуа (concept)", draft.Concept);
        AppendFieldStatus(sb, "Клан (clan)",     draft.Clan);
        AppendFieldStatus(sb, "Натура (nature)",  draft.Nature);
        AppendFieldStatus(sb, "Маска (demeanor)", draft.Demeanor);
        AppendFieldStatus(sb, "Хроника (chronicle)", draft.Chronicle, optional: true);
        AppendFieldStatus(sb, "Сир (sire)",      draft.Sire, optional: true);
        sb.AppendLine($"• Поколение (generation): **{draft.Generation}**  _(можно изменить кнопкой ниже; 8–15)_");
        sb.AppendLine("  " + FormatGenerationPoolHint(draft.Generation));
        AppendFieldStatus(sb, "Описание (bio)",   draft.Bio, optional: true);

                if (!string.IsNullOrEmpty(draft.Clan))
        {
            var discs = VampireParameterCatalog.GetClanDisciplines(draft.Clan);
            if (discs.Count > 0)
                sb.AppendLine($"\n**Клановые дисциплины {draft.Clan}:** {string.Join(", ", discs)}");
        }

        sb.AppendLine();
        sb.AppendLine(IsConceptComplete(draft)
            ? "✅ Все обязательные поля заполнены. Нажмите «Далее», чтобы перейти к шагу 2 (характеристики)."
            : "⏳ Заполните оставшиеся поля. Когда все 4 обязательных поля будут готовы, появится кнопка «Далее».");
        return sb.ToString();
    }

    /// <summary>
    /// Приписка про авт-факт «Поколение» рядом с полем поколения на Шаге 1:
    /// показывает, сколько очков из пула фактов 5 уйдёт на факт (ранг = 13 − поколение)
    /// и сколько останется на остальные факты. По V20 фоновый раздел.
    /// </summary>
    public static string FormatGenerationPoolHint(int generation)
    {
        var pool = VampireAdvantagesCatalog.BackgroundPool;
        var rank = VampireAdvantagesResolver.GenerationBackgroundRankFor(generation);
        if (rank == 0)
        {
            string weakBloodNote;
            if (generation >= VampireMeritsFlawsResolver.AutoWeakBloodMinGeneration)
            {
                var autoName = generation == 14
                    ? VampireMeritsFlawsResolver.FourteenthGenerationFlawName
                    : VampireMeritsFlawsResolver.FifteenthGenerationFlawName;
                var autoCost = VampireMeritsFlawsCatalog.FindFlaw(autoName)?.Cost
                               ?? VampireMeritsFlawsResolver.AutoWeakBloodFlawCost(autoName);
                weakBloodNote = $"; недостаток «{autoName}» [{autoCost} пт] назначается автоматически и добавит +{autoCost} к пулу Шага 5.2";
            }
            else
                weakBloodNote = "";
            return $"_(авт-факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» не создаётся — все {pool} очков фактов свободны{weakBloodNote})_";
        }
        if (rank >= pool)
            return $"_(авт-факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» займёт ранг {rank} — весь пул фактов ({pool}/{pool}) уйдёт на него; на остальные факты очков не останется)_";
        return $"_(авт-факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» займёт ранг {rank} — на остальные факты останется {pool - rank} из {pool} очков)_";
    }

    /// <summary>Список подсказок для каждого клана (для UI выбора).</summary>
    public static IReadOnlyList<string> ClanSuggestions()
        => VampireParameterCatalog.Clans;

    // ── Внутренние хелперы ───────────────────────────────────────────────

    private static void AppendFieldStatus(
        System.Text.StringBuilder sb,
        string label,
        string value,
        bool optional = false)
    {
        var mark = optional ? "○" : "•";
        if (string.IsNullOrWhiteSpace(value))
        {
            sb.AppendLine($"{mark} {label}: _не задано_ {(optional ? "(опционально)" : "")}");
        }
        else
        {
            sb.AppendLine($"{mark} {label}: **{value}**");
        }
    }

    private static VampireCreateConceptDecision Fail(
        VampireCharacter draft,
        VampireCreateConceptFailure code,
        string message)
        => new(code, message, draft, IsConceptComplete(draft));

    private static VampireCreateConceptDecision CompleteCheck(
        VampireCharacter draft,
        bool clanChanged = false)
        => new(
            VampireCreateConceptFailure.None,
            IsConceptComplete(draft) ? "Поля обновлены. Все обязательные заполнены." : "Поля обновлены.",
            draft,
            IsConceptComplete(draft),
            clanChanged);

    /// <summary>
    /// Единое сообщение об ошибке для любого ввода, не совпадающего с книжным
    /// списком архетипов V20 (стр. 92). Особых веток нет: и устаревшие имена
    /// («Калека» и т.п.), и произвольные слова отвергаются одинаково.
    /// </summary>
    private static string BuildArchetypeBookError(string fieldLabel, string value)
        => $"«{value}» не соответствует книжному архетипу V20 (стр. 92). " +
           $"Введите книжное название из списка 42 архетипов для {fieldLabel}, " +
           $"например «Мученик», «Махинатор», «Одиночка». Полный список — /v_help.";

    /// <summary>
    /// Нормализовать пользовательский ввод в TitleCase: первая буква заглавная,
    /// остальные строчные. Применяется к коротким полям Шага 1 (Амплуа, Сир, Хроника),
    /// чтобы «хиппи» автоматически становилось «Хиппи» без ошибки валидации.
    /// К Bio НЕ применяется — описание персонажа остаётся as-is.
    /// </summary>
    /// <remarks>
    /// <para>Если строка пустая — возвращается как есть. Нормализуется только
    /// первая буква строки: «граф владимир ромашков» → «Граф владимир ромашков».
    /// Остальные слова сохраняют свой регистр как ввёл пользователь — иначе
    /// теряются намеренные капитализации («деревня Озерная», «граф владимир»).</para>
    /// </remarks>
    internal static string NormalizeTitleCase(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return trimmed;
        return char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1).ToLowerInvariant();
    }

    /// <summary>
    /// Заглавная только в первом слове имени, остальное — как ввёл пользователь.
    /// </summary>
    /// <remarks>
    /// <para>Используется для финального имени персонажа (Шаг 5). Раньше
    /// применялся <see cref="NormalizeTitleCase"/>, который превращал
    /// «Имя Фамилия V» в «Имя фамилия v» (всё, кроме первого символа,
    /// в нижний регистр). Это раздражало: пользователь специально ставил
    /// заглавные в фамилии или клановой букве, а бот их съедал.</para>
    /// <para>Решение: оставляем всё в покое, кроме самой первой буквы —
    /// её делаем заглавной. Так «имя фамилия» превратится в «Имя фамилия»,
    /// а «Имя Фамилия» останется неизменным.</para>
    /// </remarks>
    internal static string NormalizeNameTitleCase(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return trimmed;
        return char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }
}
