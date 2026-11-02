using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RPBot.VtM;

/// <summary>
/// Результат разбора списка «Имя число» (характеристики / способности /
/// дисциплины / достоинства / изъяны).
/// </summary>
public sealed class VampireNpcParsedList
{
    /// <summary>Каноническое имя → значение.</summary>
    public List<(string Name, int Value)> Items { get; } = new();

    /// <summary>Тексты ошибок по проблемным токенам (имена, диапазоны).</summary>
    public List<string> Errors { get; } = new();

    public bool HasErrors => Errors.Count > 0;
}

/// <summary>
/// Результат разбора шага «Состояние» (Воля/Точки воли/Голод/Человечность/
/// Опыт/Добродетели/Здоровье).
/// </summary>
public sealed class VampireNpcParsedState
{
    public int? Willpower { get; set; }
    public int? WillpowerPoints { get; set; }
    public int? Hunger { get; set; }
    public int? Humanity { get; set; }
    public int? Experience { get; set; }
    public int? Conscience { get; set; }
    public int? SelfControl { get; set; }
    public int? Courage { get; set; }
    /// <summary>Отметки здоровья по типам (сколько ячеек записать).</summary>
    public int? HealthNonLethal { get; set; }
    public int? HealthLethal { get; set; }
    public int? HealthAggravated { get; set; }

    public List<string> Errors { get; } = new();

    public bool HasErrors => Errors.Count > 0;
}

/// <summary>
/// Разбор текстовых ответов NPC-визарда (блок G ST-инструментария).
/// </summary>
/// <remarks>
/// <para>Упрощённый визард намеренно БЕЗ капов и минимальных порогов
/// (решение владельца): характеристикам/способностям/дисциплинам можно
/// ставить значения выше книжных 5 (шкала книги — 1..5, потолок
/// sanity-валидации — 10). Разбор строго по каталогам
/// <see cref="VampireParameterCatalog"/>; неизвестное имя → ошибка и
/// перезапрос, а не молчаливый пропуск.</para>
/// </remarks>
public static class VampireNpcWizardParser
{
    /// <summary>Sanity-потолок точек (книжная шкала 1..5; выше — старейшины/boss-NPC).</summary>
    public const int MaxDots = 10;

    /// <summary>Sanity-потолок ранга Достоинства/Изъяна.</summary>
    public const int MaxMfRank = 10;

    /// <summary>Максимум ячеек урона одним токеном (трек 7 ячеек, перелив — статусы).</summary>
    public const int MaxHealthMarks = 20;

    /// <summary>Максимум символов имени персонажа.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Максимум символов био (как поле Bio листа).</summary>
    public const int MaxBioLength = 4000;

    /// <summary>
    /// Разбить текст на пары «имя значение» (разделители: перевод строки,
    /// запятая, точка с запятой). Поддерживаются формы «Имя 4», «Имя: 4»,
    /// «Имя=4».
    /// </summary>
    public static void SplitPairs(string text, List<string> tokens, List<string> errors)
    {
        var parts = (text ?? "").Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            var token = part.Trim();
            if (token.Length == 0) continue;
            if (!TrySplitPair(token, out var name, out var value, out var err))
            {
                errors.Add($"«{token}» — не понял. Формат: «Имя число», например «Сила 4».");
                continue;
            }
            (name, value) = (name, value);
            tokens.Add(TokensPacked(name, value));
        }
    }

    // ─── Имя+клан+био (шаг 1) ──────────────────────────────────────────

    /// <summary>
    /// Разобрать первый шаг: первое непустое слово-строка — имя, вторая —
    /// клан (если узнаётся каталогом или это «—»/«без клана»), весь
    /// оставшийся текст — био. В режиме «человек» клана нет: имя — первая
    /// строка, весь остальной текст — био.
    /// </summary>
    public static string? ParseConcept(
        string text, out string? name, out string? clan, out string? bio,
        bool isHuman = false)
    {
        name = null; clan = null; bio = null;

        var lines = (text ?? "")
            .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count == 0)
            return "Пришли имя NPC первым сообщением (можно одной строкой: имя, а со следующей строки — клан).";

        var firstName = lines[0].Trim();
        if (firstName.Length > MaxNameLength)
            return $"Имя — не длиннее {MaxNameLength} символов.";

        name = firstName;

        if (isHuman)
        {
            // Смертному клан не нужен: первая строка — имя, остальное — био.
            clan = "";
            if (lines.Count >= 2)
                bio = string.Join("\n", lines.Skip(1));
            if (bio != null && bio.Length > MaxBioLength)
                bio = bio.Substring(0, MaxBioLength);
            return null;
        }

        if (lines.Count >= 2)
        {
            var second = lines[1].Trim();
            var canon = VampireParameterCatalog.NormalizeClan(second);
            if (canon != null)
            {
                clan = canon;
            }
            else if (second == "—" || second == "-" ||
                     string.Equals(second, "без клана", StringComparison.OrdinalIgnoreCase))
            {
                clan = "";
            }
            else
            {
                // Вторая строка не похожа на клан — считаем её началом био.
                clan = "";
                bio = string.Join("\n", lines.Skip(1));
                return null;
            }
        }

        if (lines.Count >= 3)
            bio = string.Join("\n", lines.Skip(2));
        if (bio != null && bio.Length > MaxBioLength)
            bio = bio.Substring(0, MaxBioLength);
        return null;
    }

    // ─── Характеристики / способности / дисциплины ─────────────────────

    /// <summary>
    /// Разобрать список пар по каталогу. Неизвестное имя или плохое значение
    /// → текст ошибки (визард переспросит весь шаг целиком).
    /// </summary>
    public static void ParseIntoList(
        string text, IReadOnlyList<string> catalog, bool allowUnknownNames,
        VampireNpcParsedList parsed)
    {
        var tokens = new List<string>();
        var errors = new List<string>();
        SplitPairs(text, tokens, errors);
        parsed.Errors.AddRange(errors);

        foreach (var packed in tokens)
        {
            var (name, value) = TokensUnpacked(packed);
            var canon = TryCanon(catalog, name);
            if (canon == null)
            {
                if (!allowUnknownNames)
                {
                    parsed.Errors.Add(
                        $"«{name}» — имя не из каталога. Проверь написание " +
                        "(оно должно совпадать с листом персонажа).");
                    continue;
                }
                canon = name.Trim();
            }
            if (value < 0 || value > MaxDots)
            {
                parsed.Errors.Add($"{canon}: значение {value} — принимаю от 0 до {MaxDots}.");
                continue;
            }
            parsed.Items.Add((canon, value));
        }
    }

    // ─── Достоинства / изъяны ───────────────────────────────────────────

    /// <summary>Разобрать список «Название ранг» (имя произвольное).</summary>
    public static void ParseMeritsFlaws(string text, VampireNpcParsedList parsed)
    {
        var tokens = new List<string>();
        var errors = new List<string>();
        SplitPairs(text, tokens, errors);
        parsed.Errors.AddRange(errors);

        foreach (var packed in tokens)
        {
            var (name, value) = TokensUnpacked(packed);
            if (name.Length > MaxNameLength)
            {
                parsed.Errors.Add($"Название «{name}» — не длиннее {MaxNameLength} символов.");
                continue;
            }
            if (value < 0 || value > MaxMfRank)
            {
                parsed.Errors.Add($"«{name}»: ранг {value} — принимаю от 0 до {MaxMfRank}.");
                continue;
            }
            parsed.Items.Add((name, value));
        }
    }

    // ─── Состояние ──────────────────────────────────────────────────────

    /// <summary>
    /// Токены шага «Состояние» → поля. Имена (без учёта регистра):
    /// воля, точки воли, голод, человечность, опыт, совесть, самоконтроль,
    /// смелость, здоровье лёгкий/тяжёлый/губительный.
    /// </summary>
    public static void ParseState(string text, VampireNpcParsedState parsed, bool isHuman = false)
    {
        var tokens = new List<string>();
        var errors = new List<string>();
        SplitPairs(text, tokens, errors);
        parsed.Errors.AddRange(errors);

        foreach (var packed in tokens)
        {
            var (name, value) = TokensUnpacked(packed);
            var key = TryCanon(
                new[]
                {
                    "воля", "точки воли", "голод", "человечность", "опыт",
                    "совесть", "самоконтроль", "смелость",
                },
                name);

            if (key == null)
            {
                // Здоровье: «здоровье лёгкий 3» и варианты «Здоровье: тяжёлый 1».
                var healthKind = TryHealthKind(name);
                if (healthKind != null)
                {
                    if (value < 1 || value > MaxHealthMarks)
                    {
                        parsed.Errors.Add($"Здоровье {healthKind}: отметок {value} слишком много — принимаю от 1 до {MaxHealthMarks}.");
                        continue;
                    }
                    switch (healthKind)
                    {
                        case "лёгкий": parsed.HealthNonLethal = value; break;
                        case "тяжёлый": parsed.HealthLethal = value; break;
                        case "губительный": parsed.HealthAggravated = value; break;
                    }
                    continue;
                }
                parsed.Errors.Add($"«{name}» — не поле состояния. Понимаю: воля, точки воли, голод, человечность, опыт, совесть, самоконтроль, смелость, здоровье лёгкий/тяжёлый/губительный.");
                continue;
            }

            switch (key)
            {
                case "воля":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Воля: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.Willpower = value;
                    break;
                case "точки воли":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Точки воли: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.WillpowerPoints = value;
                    break;
                case "голод":
                    if (isHuman)
                        parsed.Errors.Add("У смертного нет Голода. Голод — механика Зверя, доступна только вампирам.");
                    else if (value is < 0 or > 5)
                        parsed.Errors.Add("Голод — от 0 до 5 (0 = без голода: кровавых пометок нет, как в /v_stroll с hunger:0).");
                    else parsed.Hunger = value;
                    break;
                case "человечность":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Человечность: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.Humanity = value;
                    break;
                case "опыт":
                    if (value < 0 || value > 100000) parsed.Errors.Add($"Опыт: {value} — принимаю от 0 до 100000.");
                    else parsed.Experience = value;
                    break;
                case "совесть":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Совесть: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.Conscience = value;
                    break;
                case "самоконтроль":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Самоконтроль: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.SelfControl = value;
                    break;
                case "смелость":
                    if (value is < 0 or > MaxDots) parsed.Errors.Add($"Смелость: {value} — принимаю от 0 до {MaxDots}.");
                    else parsed.Courage = value;
                    break;
            }
        }
    }

    /// <summary>Канонический токен вида "имя" → значение; null, если не поле состояния.</summary>
    private static string? TryCanon(IReadOnlyList<string> catalog, string name)
    {
        foreach (var c in catalog)
            if (string.Equals(c, name, StringComparison.OrdinalIgnoreCase))
                return c;
        return null;
    }

    private static string? TryHealthKind(string name)
    {
        var n = (name ?? "").Trim().TrimEnd(':').Trim();
        if (!n.StartsWith("здоровье", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = n.Substring("здоровье".Length).TrimStart(':', ' ', '—', '-').Trim();
        foreach (var kind in new[] { "лёгкий", "тяжёлый", "губительный" })
            if (string.Equals(rest, kind, StringComparison.OrdinalIgnoreCase))
                return kind;
        return null;
    }

    // ─── Применение к черновику ─────────────────────────────────────────

    /// <summary>
    /// Применить список атрибутов/способностей (полное значение → словарь надбавок).
    /// Словарь Attributes хранит freebie-НАДБАВКУ к базовому значению структуры
    /// (как /v_stedit), поэтому пишем «полное − базис». Капов нет —
    /// надбавка может быть отрицательной (полное значение ниже базиса).
    /// </summary>
    public static void ApplyNameValueList(VampireNpcParsedList parsed, VampireCharacter draft)
    {
        foreach (var (name, value) in parsed.Items)
        {
            var basis = VampireParameterCatalog.IsCharacteristic(name)
                ? (draft.AttributesStruct != null
                    ? VampireAttributesResolver.GetAttributeValue(draft.AttributesStruct, name)
                    : 0)
                : (draft.AbilitiesStruct != null
                    ? VampireAbilitiesResolver.GetAbilityValue(draft.AbilitiesStruct, name)
                    : 0);
            draft.Attributes[name] = value - basis;
        }
    }

    /// <summary>Дисциплины: полное значение в словарь; 0 — удалить.</summary>
    public static void ApplyDisciplines(VampireNpcParsedList parsed, VampireCharacter draft)
    {
        foreach (var (name, value) in parsed.Items)
        {
            if (value == 0) draft.Disciplines.Remove(name);
            else draft.Disciplines[name] = value;
        }
    }

    /// <summary>Достоинства/изъяны: ранг в словарь; 0 — удалить.</summary>
    public static void ApplyMeritsFlaws(VampireNpcParsedList parsed, VampireCharacter draft, bool isMerit)
    {
        var dict = isMerit ? draft.Merits : draft.Flaws;
        foreach (var (name, value) in parsed.Items)
        {
            if (value == 0) dict.Remove(name);
            else dict[name] = value;
        }
    }

    /// <summary>
    /// Применить состояние к черновику. Воля пишется как бонус над Смелостью,
    /// Человечность — как бонус над Совесть+Самоконтроль; добродетели пишутся
    /// напрямую. Отметки здоровья применяются в книжном порядке:
    /// губительный → тяжёлый → лёгкий (более опасное рисуется сверху).
    /// </summary>
    public static void ApplyState(VampireNpcParsedState parsed, VampireCharacter draft)
    {
        if (parsed.Conscience is { } con) draft.Virtues[VampireParameterCatalog.VirtueConscience] = con;
        if (parsed.SelfControl is { } scl) draft.Virtues[VampireParameterCatalog.VirtueSelfControl] = scl;
        if (parsed.Courage is { } cour) draft.Virtues[VampireParameterCatalog.VirtueCourage] = cour;

        if (parsed.Willpower is { } wp)
        {
            var courage = GetVirtue(draft, VampireParameterCatalog.VirtueCourage);
            draft.WillpowerBonus = wp - courage;
        }
        if (parsed.Humanity is { } hum)
        {
            var raw = GetVirtue(draft, VampireParameterCatalog.VirtueConscience)
                      + GetVirtue(draft, VampireParameterCatalog.VirtueSelfControl);
            draft.HumanityBonus = hum - raw;
        }
        if (parsed.Hunger is { } hunger) draft.Hunger = hunger;
        if (parsed.Experience is { } exp)
        {
            draft.ExperienceCurrent = exp;
            draft.ExperienceTotal = exp;
        }
        if (parsed.WillpowerPoints is { } pts)
        {
#pragma warning disable CS0618 // WillpowerPoints — актуальный runtime-запас, поле устарело для листа.
            draft.WillpowerPoints = pts;
#pragma warning restore CS0618
        }
        if (parsed.HealthAggravated is not null || parsed.HealthLethal is not null
            || parsed.HealthNonLethal is not null)
            draft.Health ??= new HealthState(HealthTable.Size);
        if (parsed.HealthAggravated is { } agg) draft.Health?.ApplyAggravated(agg);
        if (parsed.HealthLethal is { } leth) draft.Health?.ApplyLethal(leth);
        if (parsed.HealthNonLethal is { } non) draft.Health?.ApplyNonLethal(non);
    }

    /// <summary>
    /// Поля «Состояния», заданные явно (canonical ключи для session.StateSet).
    /// </summary>
    public static List<string> ExplicitStateKeys(VampireNpcParsedState parsed)
    {
        var keys = new List<string>();
        if (parsed.Conscience is not null) keys.Add("совесть");
        if (parsed.SelfControl is not null) keys.Add("самоконтроль");
        if (parsed.Courage is not null) keys.Add("смелость");
        if (parsed.Willpower is not null) keys.Add("воля");
        if (parsed.WillpowerPoints is not null) keys.Add("точки воли");
        if (parsed.Hunger is not null) keys.Add("голод");
        if (parsed.Humanity is not null) keys.Add("человечность");
        if (parsed.Experience is not null) keys.Add("опыт");
        if (parsed.HealthAggravated is not null || parsed.HealthLethal is not null
            || parsed.HealthNonLethal is not null) keys.Add("здоровье");
        return keys;
    }

    /// <summary>
    /// Дефолты «Состояния» при сохранении: нетронутые Воля → 5,
    /// Человечность → 7 (книжный старт свежего вампира), Точки воли =
    /// отображаемой Воле. Явно заданные поля не трогаются. Для человека:
    /// Голода нет — 0 («Кровь не втягивается»), флаг IsHuman фиксируется
    /// по выбранному режиму визарда.
    /// </summary>
    public static void FinalizeStateDefaults(VampireNpcWizardSession session)
    {
        var draft = session.Draft;
        var set = session.StateSet;

        draft.IsHuman = session.IsHuman;

        var courage = GetVirtue(draft, VampireParameterCatalog.VirtueCourage);
        if (!set.Contains("воля"))
            draft.WillpowerBonus = 5 - courage;

        var con = GetVirtue(draft, VampireParameterCatalog.VirtueConscience);
        var scl = GetVirtue(draft, VampireParameterCatalog.VirtueSelfControl);
        if (!set.Contains("человечность") && !set.Contains("совесть") && !set.Contains("самоконтроль"))
            draft.HumanityBonus = 7 - (con + scl);

        // Запас пунктов = отображаемая Воля (свежий NPC полон сил);
        // явно заданный запас прижимается к отображаемой Воле.
        {
#pragma warning disable CS0618 // WillpowerPoints — актуальный runtime-запас, поле устарело для листа.
            var ceiling = VampireFinishingResolver.ComputeWillpower(draft);
            draft.WillpowerPoints = Math.Min(draft.WillpowerPoints, ceiling);
#pragma warning restore CS0618
        }

        // Здоровье: у NPC без отметок создаётся пустая шкала, чтобы лист
        // показывал «□□□□□□□» вместо нуля.
        draft.Health ??= new HealthState(HealthTable.Size);

        draft.Step5Finalized = true;

        // Голод: у вампира — книжный дефолт 1 (в конструкторе), явно
        // заданное значение не трогается; у смертного голода нет — 0.
        if (session.IsHuman)
        {
            draft.Hunger = 0;
            // Смертному не принадлежат: клан и дисциплины.
            if (!set.Contains("клан")) draft.Clan = "";
            draft.Disciplines.Clear();
        }
    }

    private static int GetVirtue(VampireCharacter draft, string key)
        => draft.Virtues.TryGetValue(key, out var v) ? v : 0;

    // ─── Служебное: пары «имя число» ────────────────────────────────────

    private static readonly Regex PairRegex =
        new(@"^(?<name>.+?)[\s=:]+(?<value>-?\d+)$", RegexOptions.Compiled);

    private static bool TrySplitPair(string token, out string name, out int value, out string? error)
    {
        name = token; value = 0; error = null;
        var m = PairRegex.Match(token);
        if (!m.Success)
        {
            error = "нет числа";
            return false;
        }
        name = m.Groups["name"].Value.Trim();
        if (name.Length == 0)
        {
            error = "нет имени";
            return false;
        }
        if (!int.TryParse(m.Groups["value"].Value, out value))
        {
            error = "число не разобрано";
            return false;
        }
        return true;
    }

    // Промежуточный «упакованный» токен «имя\x1fчисло», чтобы SplitPairs
    // мог вернуть и ошибки, и пары одним списком без кортежей в API.
    private const char PackSep = '\u001f';

    private static string TokensPacked(string name, int value) => name + PackSep + value.ToString();

    private static (string Name, int Value) TokensUnpacked(string packed)
    {
        var idx = packed.IndexOf(PackSep);
        if (idx < 0) return (packed, 0);
        return (packed.Substring(0, idx), int.TryParse(packed.Substring(idx + 1), out var v) ? v : 0);
    }
}