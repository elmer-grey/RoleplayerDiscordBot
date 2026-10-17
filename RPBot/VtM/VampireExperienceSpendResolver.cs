using System;
using System.Collections.Generic;
using System.Globalization;
using RPBot.VtM;

namespace RPBot.VtM;

/// <summary>
/// Категория покупки за опыт по таблице V20 стр. 141.
/// </summary>
public enum ExperienceSpendKind
{
    /// <summary>Новая способность (ранее не было в списке). Цена 3 XP.</summary>
    NewAbility,
    /// <summary>Новая Дисциплина (ранее не было в списке). Цена 10 XP.</summary>
    NewDiscipline,
    /// <summary>Новый путь Некромантии/Тауматургии. Цена 7 XP.</summary>
    NewThaumaturgyPath,
    /// <summary>Повышение характеристики на 1. Цена current×4.</summary>
    AttributeIncrease,
    /// <summary>Повышение способности на 1. Цена current×2.</summary>
    AbilityIncrease,
    /// <summary>Повышение существующей Дисциплины на 1. Цена зависит от
    /// <see cref="DisciplineSpendOrigin"/>.</summary>
    DisciplineIncrease,
    /// <summary>Вторичный путь Некромантии/Тауматургии. Цена current×4.</summary>
    SecondaryThaumaturgyPath,
    /// <summary>Повышение добродетели на 1. Цена current×2.</summary>
    VirtueIncrease,
    /// <summary>Повышение Человечности/Пути на 1. Цена current×2.</summary>
    HumanityOrPath,
    /// <summary>Повышение Воли на 1. Цена current×1.</summary>
    WillpowerIncrease,
}

/// <summary>Источник покупки Дисциплины (только для DisciplineIncrease).</summary>
public enum DisciplineSpendOrigin
{
    /// <summary>Клановая Дисциплина — current×5.</summary>
    Clan,
    /// <summary>Сторонняя Дисциплина — current×7.</summary>
    Outsider,
    /// <summary>Каитиф (без клана) — current×6.</summary>
    Caitiff,
}

/// <summary>
/// Применение траты опыта по таблице V20 стр. 141 к <see cref="VampireCharacter"/>.
/// Чистая логика, без Discord — тестируемая.
/// </summary>
/// <remarks>
/// <para><b>Таблица цен V20 стр. 141:</b></para>
/// <code>
/// Новая способность                             3
/// Новая Дисциплина                              10
/// Новый путь Некромантии или Тауматургии         7
/// Характеристика                                current × 4
/// Способность                                   current × 2
/// Клановая Дисциплина                           current × 5
/// Сторонняя Дисциплина                          current × 7
/// Вторичный путь Некр./Таум.                    current × 4
/// Добродетель                                   current × 2
/// Человечность / Путь Просветления              current × 2
/// Воля                                          current × 1
/// </code>
/// <para>Каитифы покупают любую Дисциплину за ×6.</para>
/// <para>Ограничение V20: ни один параметр нельзя увеличить более чем на 1 за раз.
/// Резолвер всегда повышает на +1.</para>
/// <para><b>Применимость:</b> категории <c>DisciplineIncrease</c>,
/// <c>VirtueIncrease</c>, <c>HumanityOrPath</c>, <c>WillpowerIncrease</c>,
/// <c>NewThaumaturgyPath</c>, <c>SecondaryThaumaturgyPath</c> применяются
/// сразу. Категории <c>AttributeIncrease</c>, <c>NewAbility</c>,
/// <c>AbilityIncrease</c> используют wizard-уровень мутации, который
/// недоступен через единичные сеттеры — резолвер возвращает
/// <see cref="SpendOutcome.ErrorKey"/> = «needs_wizard_step» с указанием
/// нужного шага визарда.</para>
/// </remarks>
public static class VampireExperienceSpendResolver
{
    /// <summary>Фиксированные цены для разовых покупок, когда формула
    /// <c>current×N</c> выдаёт 0 (например, current=0 при повышении).</summary>
    public const int NewDisciplineCost = 10;
    public const int NewAbilityCost = 3;
    public const int NewThaumPathCost = 7;
    /// <summary>Результат применения траты.</summary>
    /// <param name="Ok">true, если покупка применена.</param>
    /// <param name="Cost">Рассчитанная цена.</param>
    /// <param name="AppliedKind">Категория.</param>
    /// <param name="TargetFieldName">Имя поля в Embed'е (например, «Сила»,
    /// или «Путь: Свет»).</param>
    /// <param name="PreviousValue">Предыдущее значение.</param>
    /// <param name="NewValue">Новое значение (после повышения).</param>
    /// <param name="ErrorKey">Ключ ошибки (локализация на стороне UI).
    /// Возможные значения: target_required, ability_unknown,
    /// virtue_unknown, not_enough_xp, needs_wizard_step, write_failed,
    /// free_purchase, above_max.</param>
    /// <param name="ErrorParams">Доп. параметры для сообщения об ошибке.</param>
    /// <param name="NoteMessage">Свободное примечание (например, имя пути).</param>
    public sealed record SpendOutcome(
        bool Ok,
        int Cost,
        ExperienceSpendKind AppliedKind,
        string? TargetFieldName,
        int PreviousValue,
        int NewValue,
        string? ErrorKey,
        IReadOnlyList<string>? ErrorParams,
        string? NoteMessage = null);

    /// <summary>
    /// Подсчитать цену покупки. Чистая, без побочных эффектов.
    /// </summary>
    public static int CalculateCost(ExperienceSpendKind kind, int currentValue,
        DisciplineSpendOrigin origin = DisciplineSpendOrigin.Clan)
    {
        switch (kind)
        {
            case ExperienceSpendKind.NewAbility:           return 3;
            case ExperienceSpendKind.NewDiscipline:        return 10;
            case ExperienceSpendKind.NewThaumaturgyPath:   return 7;
            case ExperienceSpendKind.AttributeIncrease:    return Math.Max(0, currentValue) * 4;
            case ExperienceSpendKind.AbilityIncrease:      return Math.Max(0, currentValue) * 2;
            case ExperienceSpendKind.DisciplineIncrease:
                return origin switch
                {
                    DisciplineSpendOrigin.Caitiff  => Math.Max(0, currentValue) * 6,
                    DisciplineSpendOrigin.Outsider => Math.Max(0, currentValue) * 7,
                    _                              => Math.Max(0, currentValue) * 5,
                };
            case ExperienceSpendKind.SecondaryThaumaturgyPath:
                // V20 стр. 141: «Вторичный путь Некромантии или Тауматургии —
                // текущее значение ×4». Путь с current=0 = «новый путь», цена 7.
                // (Ранее здесь была домашняя надстройка (current+1)×4 — противоречила книге.)
                return currentValue == 0 ? NewThaumPathCost : currentValue * 4;
            case ExperienceSpendKind.VirtueIncrease:      return Math.Max(0, currentValue) * 2;
            case ExperienceSpendKind.HumanityOrPath:      return Math.Max(0, currentValue) * 2;
            case ExperienceSpendKind.WillpowerIncrease:   return Math.Max(0, currentValue) * 1;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind,
                    "Неизвестная категория траты опыта.");
        }
    }

    /// <summary>
    /// Посчитать цену без мутации. Удобно для dry-run и UI-превью.
    /// </summary>
    public static int Quote(VampireCharacter character, ExperienceSpendKind kind,
        string targetName, DisciplineSpendOrigin origin)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));
        if (TryReadCurrent(character, kind, targetName, out _, out var current,
                out _, out _))
        {
            return CalculateCost(kind, current, origin);
        }
        return 0;
    }

    /// <summary>
    /// Применить покупку. Списывает опыт и поднимает значение там, где
    /// есть публичный доступ. См. <see cref="SpendOutcome.Ok"/> и
    /// <see cref="SpendOutcome.ErrorKey"/>.
    /// </summary>
    public static SpendOutcome Apply(
        VampireCharacter character,
        ExperienceSpendKind kind,
        string targetName,
        DisciplineSpendOrigin origin)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));

        var trimmed = (targetName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return Result(false, kind, null, 0, 0, "target_required", null);

        if (!TryReadCurrent(character, kind, trimmed, out var fieldName,
                out var currentValue, out var errorKey, out var errorParams))
        {
            return Result(false, kind, fieldName, 0, 0, errorKey, errorParams);
        }

        var cost = CalculateCost(kind, currentValue, origin);
        if (cost <= 0)
                {
                    // Для категорий, чья формула — current×N, current=0 даёт цену 0
                    // (покупка как бы бесплатная). В книге такого нет: «новая»
                    // (current=0) дисциплина/путь стоят своими фиксированными ценами.
                    if (kind == ExperienceSpendKind.DisciplineIncrease)
                        cost = NewDisciplineCost;
                    else if (kind == ExperienceSpendKind.SecondaryThaumaturgyPath)
                        cost = NewThaumPathCost;
                    else
                        return Result(false, kind, fieldName, currentValue, currentValue,
                            "free_purchase", null);
                }

        if (character.ExperienceCurrent < cost)
            return Result(false, kind, fieldName, currentValue, currentValue, "not_enough_xp",
                new[] { cost.ToString(CultureInfo.InvariantCulture),
                        character.ExperienceCurrent.ToString(CultureInfo.InvariantCulture) });

        var newValue = currentValue + 1;

        switch (kind)
        {
            case ExperienceSpendKind.NewDiscipline:
            case ExperienceSpendKind.DisciplineIncrease:
            {
                var dec = VampireAdvantagesResolver.SetDisciplineValue(character,
                    trimmed, newValue);
                            if (!dec.IsSuccess)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "write_failed",
                                                        new[] { dec.Message ?? "не удалось применить" },
                                                        costOverride: cost);
                }
                break;
            }
            case ExperienceSpendKind.VirtueIncrease:
            {
                // Книжный кэп добродетели 5 (V20: шкала добродетелей 1..5).
                if (newValue > 5)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "above_max", new[] { "5" });
                }
                character.Virtues[trimmed] = newValue;
                // Сноска ‡ V20 стр. 131: «Развитие добродетелей за пункты опыта
                // не влияет на значение привязанных к ним параметров
                // Человечности, Пути и воли». Связь осталась в модели
                // (Человечность = Совесть+Самоконтроль+HumanityBonus,
                // Воля = Смелость+WillpowerBonus) — компенсируем бонусом,
                // чтобы покупка не подняла Чел/Волю.
                if (trimmed.Equals(VampireParameterCatalog.VirtueConscience, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals(VampireParameterCatalog.VirtueSelfControl, StringComparison.OrdinalIgnoreCase))
                {
                    character.HumanityBonus -= 1;
                }
                else if (trimmed.Equals(VampireParameterCatalog.VirtueCourage, StringComparison.OrdinalIgnoreCase))
                {
                    character.WillpowerBonus -= 1;
                }
                break;
            }
            case ExperienceSpendKind.HumanityOrPath:
            {
                // Человечность = Совесть + Самоконтроль + HumanityBonus, кэп 1..10.
                // Повышение на +1 в листе даётся через бамп HumanityBonus.
                var isHumanity = trimmed.Equals("Человечность", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.Equals("Humanity", StringComparison.OrdinalIgnoreCase);
                if (isHumanity)
                {
                    // Книжный кэп В20: шкала 1..10.
                    if (currentValue + 1 > 10)
                    {
                        return Result(false, kind, fieldName, currentValue, currentValue,
                            "above_max", new[] { "10" });
                    }
                    character.HumanityBonus += 1;
                }
                else
                {
                    // Путь Просветления — та же шкала 0..10.
                    if (character.PathRating + 1 > 10)
                    {
                        return Result(false, kind, fieldName, currentValue, currentValue,
                            "above_max", new[] { "10" });
                    }
                    character.PathRating = Math.Max(0, character.PathRating + 1);
                }
                break;
            }
                        case ExperienceSpendKind.WillpowerIncrease:
                        {
                            // Воля = Смелость + WillpowerBonus (кэп 1..10), расчёт в FinishingResolver.
                            if (currentValue + 1 > 10)
                            {
                                return Result(false, kind, fieldName, currentValue, currentValue,
                                    "above_max", new[] { "10" });
                            }
                            character.WillpowerBonus += 1;
                            break;
                        }
            case ExperienceSpendKind.NewThaumaturgyPath:
            case ExperienceSpendKind.SecondaryThaumaturgyPath:
            {
                // Имена путей живут в свободных notes персонажа; трата
                // засчитывается, а имя пути рассказчик/игрок дописывает в
                // поле заметок/в листе, как это принято в V20.
                break;
            }
            case ExperienceSpendKind.AttributeIncrease:
            {
                if (character.AttributesStruct == null)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "no_attributes_struct", null);
                }
                // Книжный кэп по поколению (V20 стр. 289): 3-е→10, 4-е→9, 5-е→8,
                // 6-е→7, 7-е→6, 8-е и младше→5. Итог = Шаг 2 + freebie-бонус Шага 5,
                // поэтому суммируем оба источника.
                int freebie = 0;
                if (character.Attributes != null && character.Attributes.TryGetValue(trimmed, out var fb))
                    freebie = Math.Max(0, fb);
                var cap = ResolveAttributeCap(character.Generation);
                if (currentValue + freebie + 1 > cap)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "above_max", new[] { cap.ToString(CultureInfo.InvariantCulture) });
                }
                VampireAttributesResolver.SetAttributeValue(
                    character.AttributesStruct, trimmed, newValue);
                break;
            }
            case ExperienceSpendKind.NewAbility:
            case ExperienceSpendKind.AbilityIncrease:
            {
                if (character.AbilitiesStruct == null)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "no_abilities_struct", null);
                }
                // Предел параметра по поколению (V20 стр. 289) применяется и к
                // способностям: «любого отдельно взятого параметра (кроме
                // Человечности/Пути и воли)». На генерации максимум 5, но за
                // опыт способности растут до предела поколения.
                var cap = ResolveAttributeCap(character.Generation);
                if (newValue > cap)
                {
                    return Result(false, kind, fieldName, currentValue, currentValue,
                        "above_max", new[] { cap.ToString(CultureInfo.InvariantCulture) });
                }
                VampireAbilitiesResolver.SetAbilityValue(
                    character.AbilitiesStruct, trimmed, newValue);
                break;
            }
            default:
            {
                return Result(false, kind, fieldName, currentValue, currentValue,
                    "unsupported_kind", new[] { kind.ToString() });
            }
        }

        character.ExperienceCurrent -= cost;

        BotLogger.Info(LogCategory.VtM,
            $"[Experience] {kind} '{trimmed}' {currentValue}→{newValue} " +
            $"(origin={origin}) cost={cost} xp={character.ExperienceCurrent} " +
            $"for {character.PlayerName}#{character.PlayerId}");

                return Result(true, kind, fieldName, currentValue, newValue, null, null,
                              costOverride: cost);
    }

    private static SpendOutcome Result(bool ok, ExperienceSpendKind kind,
                string? fieldName, int prev, int next, string? err,
                IReadOnlyList<string>? errParams, int costOverride = 0, string? note = null)
            {
                var cost = ok ? costOverride : 0;
                return new SpendOutcome(ok, cost, kind, fieldName, prev, next, err, errParams, note);
            }

    private static bool TryReadCurrent(VampireCharacter c, ExperienceSpendKind kind,
        string targetName, out string? fieldName, out int currentValue,
        out string? errorKey, out IReadOnlyList<string>? errorParams)
    {
        fieldName = null;
        currentValue = 0;
        errorKey = null;
        errorParams = null;

        switch (kind)
        {
            case ExperienceSpendKind.NewAbility:
            case ExperienceSpendKind.AbilityIncrease:
            {
                if (!VampireParameterCatalog.IsValid(targetName) ||
                    VampireParameterCatalog.IsCharacteristic(targetName))
                {
                    errorKey = "ability_unknown";
                    errorParams = new[] { targetName };
                    return false;
                }
                fieldName = targetName; // каноническое имя из каталога
                currentValue = c.GetAbilityValue(targetName);
                return true;
            }
            case ExperienceSpendKind.NewDiscipline:
            case ExperienceSpendKind.DisciplineIncrease:
            {
                // Дисциплина может быть «новой» (current=0).
                fieldName = targetName;
                currentValue = VampireAdvantagesResolver.GetDisciplineValue(c, targetName);
                return true;
            }
            case ExperienceSpendKind.NewThaumaturgyPath:
            case ExperienceSpendKind.SecondaryThaumaturgyPath:
            {
                fieldName = "Путь: " + targetName;
                currentValue = 0;
                return true;
            }
            case ExperienceSpendKind.AttributeIncrease:
            {
                if (!VampireParameterCatalog.IsCharacteristic(targetName))
                {
                    errorKey = "attribute_unknown";
                    errorParams = new[] { targetName };
                    return false;
                }
                fieldName = targetName;
                currentValue = c.AttributesStruct != null
                    ? VampireAttributesResolver.GetAttributeValue(c.AttributesStruct, targetName)
                    : 0;
                return true;
            }
            case ExperienceSpendKind.VirtueIncrease:
            {
                var norm = NormalizeVirtue(targetName);
                if (norm == null)
                {
                    errorKey = "virtue_unknown";
                    errorParams = new[] { targetName };
                    return false;
                }
                fieldName = norm;
                currentValue = VampireAdvantagesResolver.GetVirtueValue(c, norm);
                return true;
            }
            case ExperienceSpendKind.HumanityOrPath:
            {
                fieldName = "Человечность/Путь";
                currentValue = VampireFinishingResolver.ComputeHumanity(c);
                return true;
            }
            case ExperienceSpendKind.WillpowerIncrease:
            {
                fieldName = "Воля";
                            currentValue = VampireFinishingResolver.ComputeWillpower(c);
                return true;
            }
            default:
                errorKey = "unsupported_kind";
                errorParams = new[] { kind.ToString() };
                return false;
        }
    }

    /// <summary>Предел характеристик по поколению (V20 стр. 289).
    /// По умолчанию поколение 13 → кэп 5.</summary>
    private static int ResolveAttributeCap(int generation)
    {
        if (generation <= 0) return 5; // поколение не заполнено — считаем обычным (13-м)
        if (generation <= 3) return 10;
        if (generation == 4) return 9;
        if (generation == 5) return 8;
        if (generation == 6) return 7;
        if (generation == 7) return 6;
        return 5;
    }

    private static string? NormalizeVirtue(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var trim = input.Trim();
        foreach (var v in VampireParameterCatalog.Virtues)
        {
            if (string.Equals(v, trim, StringComparison.OrdinalIgnoreCase)) return v;
        }
        return null;
    }

    /// <summary>
    /// Парсер пользовательского ввода категории.
    /// Поддерживает русский и английский (lowercased). Допустимы алиасы.
    /// </summary>
    public static bool TryParseKind(string? raw, out ExperienceSpendKind kind)
    {
        kind = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "new_ability":
            case "новая_способность":
            case "ability_new":
                kind = ExperienceSpendKind.NewAbility; return true;
            case "new_discipline":
                    case "new_disc":
                    case "новая_дисциплина":
                    case "disc_new":
                    case "discipline_new":
                        kind = ExperienceSpendKind.NewDiscipline; return true;
                    case "new_thaum":
                    case "new_thaumaturgy_path":
                    case "new_thaum_path":
                    case "new_path":
                        kind = ExperienceSpendKind.NewThaumaturgyPath; return true;
                    case "secondary_thaum":
                    case "secondary_path":
                    case "вторичный_путь":
                        kind = ExperienceSpendKind.SecondaryThaumaturgyPath; return true;
                    case "attribute":
                    case "характеристика":
                    case "attr":
                        kind = ExperienceSpendKind.AttributeIncrease; return true;
                    case "ability":
                    case "способность":
                        kind = ExperienceSpendKind.AbilityIncrease; return true;
                    case "discipline":
                    case "discipline_inc":
                    case "disc":
                    case "дисциплина":
                        kind = ExperienceSpendKind.DisciplineIncrease; return true;
                    case "virtue":
                    case "virt":
                    case "добродетель":
                        kind = ExperienceSpendKind.VirtueIncrease; return true;
                    case "humanity":
                    case "humanity_or_path":
                    case "hum":
                    case "path":
                    case "путь":
                    case "человечность":
                        kind = ExperienceSpendKind.HumanityOrPath; return true;
                    case "wp":
                    case "willpower":
                    case "воля":
                        kind = ExperienceSpendKind.WillpowerIncrease; return true;
                    default:
                        return false;
                }
    }

    /// <summary>
    /// Парсер происхождения Дисциплины. По умолчанию — клан.
    /// </summary>
    public static bool TryParseDisciplineOrigin(string? raw, out DisciplineSpendOrigin origin)
    {
        origin = DisciplineSpendOrigin.Clan;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "clan":
            case "клан":
            case "клановая":
                origin = DisciplineSpendOrigin.Clan; return true;
            case "outsider":
            case "сторонняя":
            case "сторонняя_дисциплина":
                origin = DisciplineSpendOrigin.Outsider; return true;
            case "caitiff":
            case "каитиф":
            case "без_клана":
                origin = DisciplineSpendOrigin.Caitiff; return true;
            default:
                return false;
        }
    }
}
