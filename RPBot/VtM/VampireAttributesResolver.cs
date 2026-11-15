using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RPBot.VtM;

/// <summary>
/// Результат операции на Шаге 2 «Характеристики».
/// </summary>
public enum VampireAttributesFailure
{
    None,
    /// <summary>Не выбран приоритет.</summary>
    PriorityRequired,
    /// <summary>Атрибут не найден в каталоге.</summary>
    UnknownAttribute,
    /// <summary>Уменьшение ниже базы (1; для Привлекательности у Носферату — 0).</summary>
    BelowBase,
    /// <summary>Превышен групповой бюджет (7/5/3).</summary>
    GroupBudgetExceeded,
    /// <summary>Превышен хардкап V20 (5 для атрибутов).</summary>
    AboveCap,
    /// <summary>Приоритет не входит в 6 стандартных 7/5/3.</summary>
    InvalidPriority,
}

/// <summary>
/// Решение резолвера Шага 2: статус, ошибка, обновлённый черновик, готовность шага.
/// </summary>
/// <remarks>
/// Поле <see cref="RemovedSpecialization"/> заполняется, когда декремент параметра
/// опустил его итог ниже 4 — вместе с этим автоматически удаляется связанная
/// специализация из черновика (правило V20 стр. 101). UI-обработчики используют
/// это поле, чтобы сообщить игроку «Специализация параметра X была удалена».
/// </remarks>
public sealed record VampireAttributesDecision(
    VampireAttributesFailure Failure,
    string Message,
    VampireCharacter Draft,
    bool StepComplete,
    string? RemovedSpecialization = null)
{
    public bool IsSuccess => Failure == VampireAttributesFailure.None;

    /// <summary>Создать копию с другим Message (для обновления статуса без потери Draft/StepComplete).</summary>
    public VampireAttributesDecision WithMessage(string message)
        => new VampireAttributesDecision(Failure, message, Draft, StepComplete, RemovedSpecialization);
}

/// <summary>
/// Чистая логика Шага 2 «Характеристики 7/5/3» (V20, стр. 84).
/// </summary>
public static class VampireAttributesResolver
{
    /// <summary>
    /// Установить приоритет групп (одна из 6 стандартных перестановок 7/5/3).
    /// </summary>
    /// <remarks>
    /// Если уменьшение приоритета оставляет уже поднятые атрибуты сверх
    /// нового бюджета (например, было 7/5/3 → Physical=7, Social=5, Mental=3,
    /// а стало Physical=3/Social=5/Mental=7), лишние очки автоматически
    /// списываются с конца группы (с атрибутов, чьё итоговое значение выше
    /// базового 1). Это лечит баг 4: раньше игрок получал «требуется -2,
    /// осталось -1», потому что приоритет менялся, а старая раскладка — нет.
    /// </remarks>
    public static VampireAttributesDecision SetPriority(
        VampireCharacter draft,
        VampireAttributePriority priority)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        if (!VampireAttributePriorityExtensions.All.Contains(priority))
            return Fail(draft, VampireAttributesFailure.InvalidPriority,
                "Приоритет должен быть одной из 6 стандартных перестановок 7/5/3.");

        draft.AttributesPriority = priority.ToString();
        NormalizeAppearanceToClanBase(draft);
        TrimGroupsToBudget(draft);
        return CompleteCheck(draft);
    }

    /// <summary>
    /// Обрезать значения атрибутов в каждой группе так, чтобы они не
    /// превышали новый бюджет приоритета. Если итоговое значение атрибута
    /// выше (база + бюджет), оно опускается до базы — иначе сумма очков
    /// группы выйдет за бюджет.
    /// </summary>
    internal static void TrimGroupsToBudget(VampireCharacter draft)
    {
        if (draft == null) return;
        if (!TryParsePriority(draft.AttributesPriority, out var priority)) return;

        // Базовые значения атрибутов по правилам V20: 1 для всех, кроме
        // Привлекательности у Носферату (0; клановый изъян — clan_flaws.v20.json).
        bool appearanceZero = IsAppearanceClanZero(draft.Clan);
        int GetBase(string attr) => (appearanceZero && attr == "Привлекательность") ? 0 : 1;

        foreach (VampireAttributeGroup group in System.Enum.GetValues(typeof(VampireAttributeGroup)))
        {
            int budget = priority.PointsFor(group);
            int spent = GetGroupSpent(draft, group, appearanceZero);
            int excess = spent - budget;
            if (excess <= 0) continue;

            // Сортируем атрибуты группы по убыванию (текущее − база) и режем
            // с конца, уменьшая до базы. Это безопаснее, чем обнулять всё.
            var attrs = VampireAttributeCatalog.NamesInGroup(group)
                .OrderByDescending(a => GetRaw(draft, a) - GetBase(a))
                .ToList();
            foreach (var attr in attrs)
            {
                if (excess <= 0) break;
                int cur = GetRaw(draft, attr);
                int baseV = GetBase(attr);
                int canRemove = cur - baseV;
                if (canRemove <= 0) continue;
                int remove = System.Math.Min(canRemove, excess);
                SetRaw(draft, attr, cur - remove);
                excess -= remove;
            }
        }
    }

    private static int GetRaw(VampireCharacter draft, string attr) => attr switch
    {
        "Сила"            => draft.AttributesStruct.Strength,
        "Ловкость"        => draft.AttributesStruct.Dexterity,
        "Выносливость"    => draft.AttributesStruct.Stamina,
        "Обаяние"         => draft.AttributesStruct.Charisma,
        "Манипуляция"     => draft.AttributesStruct.Manipulation,
        "Привлекательность" => draft.AttributesStruct.Appearance,
        "Восприятие"      => draft.AttributesStruct.Perception,
        "Интеллект"       => draft.AttributesStruct.Intelligence,
        "Смекалка"        => draft.AttributesStruct.Wits,
        _ => 0,
    };

    private static void SetRaw(VampireCharacter draft, string attr, int value)
    {
        switch (attr)
        {
            case "Сила":            draft.AttributesStruct.Strength      = value; break;
            case "Ловкость":        draft.AttributesStruct.Dexterity     = value; break;
            case "Выносливость":    draft.AttributesStruct.Stamina       = value; break;
            case "Обаяние":         draft.AttributesStruct.Charisma      = value; break;
            case "Манипуляция":     draft.AttributesStruct.Manipulation  = value; break;
            case "Привлекательность": draft.AttributesStruct.Appearance  = value; break;
            case "Восприятие":      draft.AttributesStruct.Perception    = value; break;
            case "Интеллект":       draft.AttributesStruct.Intelligence  = value; break;
            case "Смекалка":        draft.AttributesStruct.Wits          = value; break;
        }
    }

    private static bool TryParsePriority(string? s, out VampireAttributePriority priority)
    {
        priority = default;
        return !string.IsNullOrWhiteSpace(s)
            && System.Enum.TryParse(s, ignoreCase: true, out priority)
            && VampireAttributePriorityExtensions.All.Contains(priority);
    }

    private static int GetGroupSpent(VampireCharacter draft, VampireAttributeGroup group, bool appearanceZero)
    {
        int total = 0;
        foreach (var attr in VampireAttributeCatalog.NamesInGroup(group))
        {
            int cur = GetRaw(draft, attr);
            int baseV = (appearanceZero && attr == "Привлекательность") ? 0 : 1;
            total += System.Math.Max(0, cur - baseV);
        }
        return total;
    }

        /// <summary>
        /// Применить клановые правила к базе привлекательности (V20).
        /// Вызывается при выборе/смене клана (VampireCreateResolver.ApplyConceptField «clan»);
        /// тесты применяют вручную. Делегирует <see cref="NormalizeAppearanceToClanBase"/>
        /// (0 у Носферату, минимум 1 в остальных случаях).
        /// </summary>
        public static void ApplyClanRules(VampireCharacter draft)
        {
            if (draft == null) throw new System.ArgumentNullException(nameof(draft));
            NormalizeAppearanceToClanBase(draft);
        }

    /// <summary>
    /// Инкрементировать атрибут на 1 (не выше группового бюджета).
    /// </summary>
    public static VampireAttributesDecision Increment(
        VampireCharacter draft,
            VampireAttributeGroup group,
            string attributeName)
        {
            return SetAttributeDelta(draft, attributeName, +1, group);
        }

        /// <summary>Инкрементировать — обратная совместимость: найти группу по имени атрибута.</summary>
        public static VampireAttributesDecision Increment(
            VampireCharacter draft,
            string attributeName)
        {
            var group = VampireAttributeCatalog.FindGroup(attributeName);
            if (!group.HasValue)
            {
                return Fail(new VampireCharacter(), VampireAttributesFailure.UnknownAttribute,
                    $"Неизвестный атрибут: {attributeName}");
            }
            return Increment(draft, group.Value, attributeName);
        }

        /// <summary>Декрементировать атрибут на 1 (не ниже базы — 1, или 0 для Привлекательности Носферату).</summary>
        public static VampireAttributesDecision Decrement(
            VampireCharacter draft,
            VampireAttributeGroup group,
            string attributeName)
        {
            return SetAttributeDelta(draft, attributeName, -1, group);
        }

        /// <summary>Декрементировать — обратная совместимость: найти группу по имени атрибута.</summary>
        public static VampireAttributesDecision Decrement(
            VampireCharacter draft,
            string attributeName)
        {
            var group = VampireAttributeCatalog.FindGroup(attributeName);
            if (!group.HasValue)
            {
                return Fail(new VampireCharacter(), VampireAttributesFailure.UnknownAttribute,
                    $"Неизвестный атрибут: {attributeName}");
            }
            return Decrement(draft, group.Value, attributeName);
        }

    /// <summary>Сбросить все атрибуты к базе (для кнопки «Сбросить прогресс»).</summary>
    public static VampireAttributesDecision ResetProgress(VampireCharacter draft)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        draft.AttributesStruct = new VampireAttributes();
        NormalizeAppearanceToClanBase(draft);
        return CompleteCheck(draft);
    }

    /// <summary>Сбросить атрибуты только в одной группе (для кнопки «Сбросить группу» на Шаге 2).
    /// Приоритет и атрибуты остальных групп сохраняются. Атрибуты возвращаются в базу
    /// (1 для всех, кроме Привлекательности = 0 у Носферату), а не в 0 —
    /// иначе GetGroupSpent (sum - 3) даст отрицательное значение.</summary>
    public static VampireAttributesDecision ResetGroup(VampireCharacter draft, VampireAttributeGroup group)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        var groupNames = VampireAttributeCatalog.NamesInGroup(group);
        if (groupNames == null || groupNames.Count == 0)
        {
            return Fail(draft, VampireAttributesFailure.UnknownAttribute,
                $"Неизвестная группа: {group}");
        }
        foreach (var name in groupNames)
        {
            SetAttributeValue(draft.AttributesStruct, name, GetBaseValue(draft, name));
        }
        ClearAttributeSpecializationsForGroup(draft, group);
        return CompleteCheck(draft);
    }

    /// <summary>
    /// Сбросить и приоритет, и атрибуты (для кнопки «Сбросить всё»).
    /// </summary>
    /// <remarks>
    /// <see cref="VampireAttributes"/> хранит ИТОГОВОЕ значение характеристики
    /// (1 = база + 0 потрачено). После сброса все поля возвращаются к базовому
    /// значению 1 (или 0 для Привлекательности Носферату) — это поведение
    /// идентично конструктору по умолчанию и согласовано с
    /// <see cref="ResetProgress"/>.
    /// </remarks>
    public static VampireAttributesResetAllResult ResetAll(VampireCharacter draft)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        draft.AttributesStruct = new VampireAttributes();
        draft.AttributesPriority = "";
        NormalizeAppearanceToClanBase(draft);
        return new VampireAttributesResetAllResult(draft);
    }

    /// <summary>Проверить, что шаг 2 завершён (приоритет выбран и все очки распределены).</summary>
    public static bool IsAttributesComplete(VampireCharacter draft)
    {
        if (draft == null) return false;
        if (!TryParsePriority(draft.AttributesPriority, out var priority))
            return false;

        var totalSpent = GetTotalSpent(draft);
        if (totalSpent != 15) return false;

        // Все очки каждой группы должны быть истрачены полностью.
        foreach (var group in new[] { VampireAttributeGroup.Physical, VampireAttributeGroup.Social, VampireAttributeGroup.Mental })
        {
            var budget = priority.PointsFor(group);
            var spent = GetGroupSpent(draft.AttributesStruct, group, draft.Clan);
            if (spent != budget) return false;
        }
        return true;
    }

    /// <summary>
    /// Сколько очков осталось в группе (бюджет − потрачено).
    /// </summary>
    public static int RemainingInGroup(VampireCharacter draft, VampireAttributeGroup group)
    {
        if (draft == null) return 0;
        if (!TryParsePriority(draft.AttributesPriority, out var priority)) return 0;
        return priority.PointsFor(group) - GetGroupSpent(draft.AttributesStruct, group, draft.Clan);
    }

        /// <summary>
        /// Установить специализацию для характеристики (вызывается из UI или текстового ввода).
        /// Специализация требуется при итоговом значении 4 и более (V20 стр. 101).
        /// </summary>
        /// <remarks>
        /// Хранится в общем словаре VampireCharacter.Specializations вместе со
        /// специализациями способностей (по имени параметра).
        /// </remarks>
        public static VampireAttributesDecision SetAttributeSpecialization(
            VampireCharacter draft, string attributeName, string specialization)
        {
            if (draft == null) throw new System.ArgumentNullException(nameof(draft));
            if (string.IsNullOrWhiteSpace(attributeName))
                return Fail(draft, VampireAttributesFailure.UnknownAttribute,
                    "Не указана характеристика для специализации.");

            if (string.IsNullOrWhiteSpace(specialization))
            {
                draft.Specializations.Remove(attributeName);
                return CompleteCheck(draft).WithMessage("Специализация очищена.");
            }

            var group = VampireAttributeCatalog.FindGroup(attributeName);
            if (!group.HasValue)
                return Fail(draft, VampireAttributesFailure.UnknownAttribute,
                    "Не является валидной характеристикой.");

            // Итоговое значение = AttributesStruct + freebie-бонус из Attributes.
            var value = draft.GetAttributeValue(attributeName);
            if (value < 4)
            {
                var msg = attributeName == "Привлекательность" && IsAppearanceClanZero(draft.Clan)
                    ? "Специализация недоступна: «Привлекательность» изъято кланом (значение = 0)."
                    : "Специализация доступна при значении 4 и более. Сейчас " + value + ".";
                return Fail(draft, VampireAttributesFailure.BelowBase, msg);
            }

            // Специализация разрешена только после завершения Шага 5
            // (либо все freebie потрачены, либо игрок явно подтвердил диалогом).
            // V20 стр. 101: специализация при value ≥ 4. Для характеристик это может быть
            // достигнуто уже на Шаге 2, но общий сценарий визарда требует закрытия Шага 5,
            // прежде чем фиксировать специализации (UI и валидация листа едины).
            if (!VampireFinishingResolver.SpecializationsAllowed(draft))
                return Fail(draft, VampireAttributesFailure.BelowBase,
                    "Специализации доступны только после завершения Шага 5 (потратьте все freebie или подтвердите завершение через диалог).");

            draft.Specializations[attributeName] = specialization.Trim();
            return CompleteCheck(draft).WithMessage(
                "Специализация записана.");
        }

        /// <summary>
        /// Получить специализацию характеристики (или пустую строку).
        /// </summary>
        public static string GetAttributeSpecialization(VampireCharacter draft, string attributeName)
        {
            if (draft == null) throw new System.ArgumentNullException(nameof(draft));
            return draft.Specializations.TryGetValue(attributeName, out var s) ? s : "";
        }

    /// <summary>
    /// Текст текущего состояния Шага 2 для DM.
    /// </summary>
    public static string BuildAttributesStatusMessage(VampireCharacter draft)
    {
        if (draft == null) throw new System.ArgumentNullException(nameof(draft));
        // Идемпотентная нормализация база/клан — лечит фантомное «+1 потрачено»
        // у Носферату (драфт хранит Appearance=1 до первой нормализации).
        NormalizeAppearanceToClanBase(draft);
        var sb = new StringBuilder();
        sb.AppendLine("**Шаг 2 — Характеристики**");
        sb.AppendLine();
        sb.AppendLine("Выберите приоритет групп и распределите очки (7/5/3). Каждая характеристика стартует с 1 пункта. Исключение: Носферату имеют Привлекательность = 0 (клановый изъян).");
        sb.AppendLine();

        if (TryParsePriority(draft.AttributesPriority, out var priority))
        {
            sb.AppendLine($"**Приоритет:** {priority.HumanName()}");
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("_Приоритет не выбран. Используйте выпадающее меню ниже._");
            sb.AppendLine();
        }

        foreach (var group in new[]
                 { VampireAttributeGroup.Physical, VampireAttributeGroup.Social, VampireAttributeGroup.Mental })
        {
            var groupNames = group switch
            {
                VampireAttributeGroup.Physical => "Физические",
                VampireAttributeGroup.Social => "Социальные",
                VampireAttributeGroup.Mental => "Ментальные",
                _ => group.ToString(),
            };

            var budget = TryParsePriority(draft.AttributesPriority, out var p) ? p.PointsFor(group) : 0;
            var spent = GetGroupSpent(draft.AttributesStruct, group, draft.Clan);
            if (budget > 0)
                sb.AppendLine($"**{groupNames}** (потрачено {spent}/{budget}):");
            else
                sb.AppendLine($"**{groupNames}** (бюджет неизвестен — выберите приоритет ниже):");

            foreach (var name in VampireAttributeCatalog.NamesInGroup(group))
            {
                var value = GetAttributeValue(draft.AttributesStruct, name);
                var baseVal = GetBaseValue(draft, name);
                var added = value - baseVal;
                var addStr = added > 0 ? $" (+{added})" : "";
                            var spec = GetAttributeSpecialization(draft, name);
                            var specStr = string.IsNullOrEmpty(spec) ? "" : $", спец: {spec}";
                            // Экранируем "-": иначе Discord рендерит маркер как маркер списка (вложенный список).
                            sb.AppendLine($"\\- {name}: **{value}**{addStr}{specStr}");
                        }
                        sb.AppendLine();
        }

        var totalSpent = GetTotalSpent(draft);
        var priorityPicked = TryParsePriority(draft.AttributesPriority, out _);
        if (priorityPicked)
            sb.AppendLine($"**Итого потрачено:** {totalSpent}/15");
        else
            sb.AppendLine("**Итого потрачено:** 0/15 _(после выбора приоритета бюджеты по группам появятся)_");
        sb.AppendLine();

        if (!priorityPicked)
        {
            sb.AppendLine("⚠️ Сначала выберите приоритет групп 7/5/3 в выпадающем меню ниже. " +
                "Кнопки ± атрибутов включатся только после этого.");
        }
        else if (IsAttributesComplete(draft))
        {
            sb.AppendLine("✅ Все 15 пунктов распределены по приоритету. Нажмите «Далее», чтобы перейти к Шагу 3 (способности).");
        }
        else
        {
            sb.AppendLine("⏳ Распределите все пункты. Когда все группы будут потрачены полностью — появится кнопка «Далее».");
        }
        return sb.ToString();
    }

    // ── Внутренние хелперы ───────────────────────────────────────────────

    private static VampireAttributesDecision SetAttributeDelta(
        VampireCharacter draft,
        string attributeName,
            int delta,
            VampireAttributeGroup? groupArg = null)
        {
            if (draft == null) throw new System.ArgumentNullException(nameof(draft));
            var group = groupArg ?? VampireAttributeCatalog.FindGroup(attributeName);
            if (!group.HasValue)
                return Fail(draft, VampireAttributesFailure.UnknownAttribute,
                    $"«{attributeName}» не является валидной характеристикой. Допустимые: {string.Join(", ", AllAttributesFlat())}.");

        if (!TryParsePriority(draft.AttributesPriority, out var priority))
            return Fail(draft, VampireAttributesFailure.PriorityRequired,
                "Сначала выберите приоритет (выпадающее меню выше).");

        var baseVal = GetBaseValue(draft, attributeName);
        var current = GetAttributeValue(draft.AttributesStruct, attributeName);
        var newValue = current + delta;

        // Если база = 0 (Привлекательность Носферату) — атрибут всегда 0,
        // никакие операции изменения недопустимы (V20 стр. 91 + изъян клана).
        if (baseVal == 0 && current == 0)
            return Fail(draft, VampireAttributesFailure.BelowBase,
                $"«{attributeName}» зачёркнута изъяном клана «{draft.Clan}» и всегда равна 0.");

        if (newValue < baseVal)
            return Fail(draft, VampireAttributesFailure.BelowBase,
                $"Нельзя уменьшить «{attributeName}» ниже базового значения {baseVal}.");

        // Пункты 3/5: хардкап V20 — ни один атрибут не может быть выше 5
        // даже если бюджет группы позволяет (V20 стр. 91).
        if (newValue > 5)
            return Fail(draft, VampireAttributesFailure.AboveCap,
                $"«{attributeName}» уже на хардкапе 5 (V20).");

            var g = group.Value;
            var budget = priority.PointsFor(g);
            var spent = GetGroupSpent(draft.AttributesStruct, g, draft.Clan);
            var newSpent = spent + delta;
            if (newSpent > budget)
                return Fail(draft, VampireAttributesFailure.GroupBudgetExceeded,
                    $"Превышен бюджет группы {g}. Доступно: {budget - spent} (нужно {delta}).");

            SetAttributeValue(draft.AttributesStruct, attributeName, newValue);

                        // Согласно правилу V20 стр. 101, специализация требуется при итоге 4+.
                        // Если декремент опустил параметр ниже 4 — связанная специализация
                        // становится невалидной и должна быть удалена из draft. Без этого
                        // UI Шага 5 продолжает предлагать ввести специализацию, а лист
                        // показывает призрак невозможной спец-ции.
                        //
                        // ВАЖНО: специализации для атрибутов и способностей лежат в одном
                        // словаре draft.Specializations по имени параметра. Когда имя
                        // совпадает с уже существующей специализацией — удаляем тихо.
                        // UI-обработчик сигнализирует игроку через RemovedSpecialization.
                        string? removed = null;
                        if (delta < 0
                            && newValue < 4
                            && draft.Specializations != null
                            && draft.Specializations.TryGetValue(attributeName, out var existingSpec)
                            && !string.IsNullOrEmpty(existingSpec))
                        {
                            draft.Specializations.Remove(attributeName);
                            removed = attributeName;
                        }

                        var result = CompleteCheck(draft);
                        return removed == null
                            ? result
                            : new VampireAttributesDecision(result.Failure, result.Message, result.Draft, result.StepComplete, removed);
                    }

    private static List<string> AllAttributesFlat()
    {
        var list = new List<string>(9);
        list.AddRange(VampireAttributeCatalog.Physical);
        list.AddRange(VampireAttributeCatalog.Social);
        list.AddRange(VampireAttributeCatalog.Mental);
        return list;
    }

    /// <summary>База: для Привлекательности у Носферату = 0 (клановый изъян), иначе 1.</summary>
    private static int GetBaseValue(VampireCharacter draft, string attributeName)
    {
        if (attributeName == "Привлекательность" && IsAppearanceClanZero(draft.Clan))
        {
            return 0;
        }
        return 1;
    }

    /// <summary>
    /// Привести Привлекательность к клановой базе: 0 у Носферату (изъян клана —
    /// вложить очки нельзя), иначе минимум 1. Драфт по умолчанию хранит 1 —
    /// без нормализации Шаг 2 у Носферату начинался с фантомного «+1 потрачено».
    /// Вызывается при выборе/смене клана, сбросах и на входе Шага 2 (идемпотентно).
    /// </summary>
    internal static void NormalizeAppearanceToClanBase(VampireCharacter draft)
    {
        if (draft == null) return;
        draft.AttributesStruct.Appearance = IsAppearanceClanZero(draft.Clan)
            ? 0
            : System.Math.Max(1, draft.AttributesStruct.Appearance);
    }

    /// <summary>Получить значение атрибута по русскому имени (например, «Обаяние» → Charisma).</summary>
    public static int GetAttributeValue(VampireAttributes attrs, string name) => name switch
    {
        "Сила"              => attrs.Strength,
        "Ловкость"          => attrs.Dexterity,
        "Выносливость"      => attrs.Stamina,
        "Обаяние"           => attrs.Charisma,
        "Манипуляция"       => attrs.Manipulation,
        "Привлекательность" => attrs.Appearance,
        "Восприятие"        => attrs.Perception,
        "Интеллект"         => attrs.Intelligence,
        "Смекалка"          => attrs.Wits,
        _ => 0,
    };

    /// <summary>Установить значение атрибута по русскому имени (используется визардом и резолвером опыта).</summary>
    public static void SetAttributeValue(VampireAttributes attrs, string name, int value)
    {
        if (value < 0) value = 0;
        switch (name)
        {
            case "Сила":              attrs.Strength = value; break;
            case "Ловкость":          attrs.Dexterity = value; break;
            case "Выносливость":      attrs.Stamina = value; break;
            case "Обаяние":           attrs.Charisma = value; break;
            case "Манипуляция":       attrs.Manipulation = value; break;
            case "Привлекательность": attrs.Appearance = value; break;
            case "Восприятие":        attrs.Perception = value; break;
            case "Интеллект":         attrs.Intelligence = value; break;
            case "Смекалка":          attrs.Wits = value; break;
        }
    }

    /// <summary>
    /// Удалить специализации только в одной группе атрибутов
    /// (для <see cref="ResetGroup"/>). Специализации способностей не трогаем.
    /// </summary>
    private static void ClearAttributeSpecializationsForGroup(VampireCharacter draft, VampireAttributeGroup group)
    {
        var names = VampireAttributeCatalog.NamesInGroup(group);
        if (names == null) return;
        var nameSet = new System.Collections.Generic.HashSet<string>(names);
        var keysToRemove = new System.Collections.Generic.List<string>();
        foreach (var kv in draft.Specializations)
        {
            if (nameSet.Contains(kv.Key))
                keysToRemove.Add(kv.Key);
        }
        foreach (var k in keysToRemove) draft.Specializations.Remove(k);
    }

    private static int GetGroupSpent(VampireAttributes attrs, VampireAttributeGroup group) => GetGroupSpent(attrs, group, clan: null);

    /// <summary>
    /// Потрачено очков в группе. Для Социальных у Носферату база Привлекательности = 0,
    /// значит «− 3» нужно заменить на «− 2» (базы двух нетривиальных характеристик).
    /// <paramref name="clan"/> может быть null — в этом случае используется обычная формула
    /// (вызывающий код, который знает клан, передаст его явно).
    /// </summary>
    private static int GetGroupSpent(VampireAttributes attrs, VampireAttributeGroup group, string? clan)
    {
        return group switch
        {
            VampireAttributeGroup.Physical => attrs.Strength + attrs.Dexterity + attrs.Stamina - 3,
            VampireAttributeGroup.Mental   => attrs.Perception + attrs.Intelligence + attrs.Wits - 3,
            VampireAttributeGroup.Social   => IsAppearanceClanZero(clan)
                ? attrs.Charisma + attrs.Manipulation + attrs.Appearance - 2
                : attrs.Charisma + attrs.Manipulation + attrs.Appearance - 3,
            _ => 0,
        };
    }

    private static bool IsAppearanceClanZero(string? clan)
        // По канону V20 (clan_flaws.v20.json) изъян «привлекательность = 0» есть
        // только у Носферату; у Последователей Сета изъян — яркость/солнечный свет.
        => VampireParameterCatalog.NormalizeClan(clan) is "Носферату";

    private static int GetTotalSpent(VampireCharacter draft)
    {
        var attrs = draft.AttributesStruct;
        var sum = attrs.Strength + attrs.Dexterity + attrs.Stamina
                + attrs.Charisma + attrs.Manipulation + attrs.Appearance
                + attrs.Perception + attrs.Intelligence + attrs.Wits;
        // База: 9 характеристик по 1. У Носферату Привлекательность = 0 → база 8.
        var baseSum = IsAppearanceClanZero(draft.Clan) ? 8 : 9;
        return sum - baseSum;
    }

    private static VampireAttributesDecision Fail(
        VampireCharacter draft,
        VampireAttributesFailure failure,
        string message)
        => new VampireAttributesDecision(failure, message, draft, IsAttributesComplete(draft));

    private static VampireAttributesDecision CompleteCheck(VampireCharacter draft)
        => new VampireAttributesDecision(
            VampireAttributesFailure.None,
            "",
            draft,
            IsAttributesComplete(draft));
}

/// <summary>Возврат ResetAll — отделён, т.к. у DM-обработчика может быть своя логика.</summary>
public sealed record VampireAttributesResetAllResult(VampireCharacter Draft);
