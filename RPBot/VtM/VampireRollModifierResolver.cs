using System;
using System.Collections.Generic;
using System.Linq;

namespace RPBot.VtM;

/// <summary>
/// Резолвер модификаторов пула/сложности для <c>/v_roll</c> по правилам V20.
/// </summary>
/// <remarks>
/// Источники правил:
/// <list type="bullet">
/// <item>Дисциплины: только Стремительность (пул Ловкости) и Мощь (пул Силы) дают
/// пассивные кубики — по формулировке V20 «уровень добавляется к пулам
/// соответствующих проверок». Стойкость работает только в поглощении,
/// прочие дисциплины не дают пассивных модификаторов к броскам.</item>
/// <item>Достоинства/недостатки — по текстам <c>help_merits_flaws.v20.json</c>
/// (V20, печатные стр. 515–535). Однозначные правила применяются автоматически,
/// ситуативные выводятся как подсказки для рассказчика.</item>
/// <item>Боевые модификаторы — <see cref="VampireManeuverCatalog.General"/>
/// (печатные стр. 293–294), броня — <see cref="VampireManeuverCatalog.Armor"/>
/// (печатные стр. 300, столбец «неудобство»).</item>
/// </list>
/// </remarks>
public static class VampireRollModifierResolver
{
    /// <summary>
    /// Дисциплины с пассивными кубиками: имя дисциплины → характеристика,
    /// к пулам которой добавляется уровень (V20).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> DisciplinePoolPairs
        = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Стремительность"] = "Ловкость",
            ["Мощь"] = "Сила",
        };

    /// <summary>
    /// Значение дисциплины с точки зрения броска. <c>Value</c> — уровень из листа
    /// (Шаг 4.1 + freebie), либо запрошенный уровень «Имя (ур. K)», если он ниже
    /// изученного; <c>PoolBonus</c> — сколько из них реально идёт в пул
    /// (положительно только для книжно прописанных пар);
    /// <c>Note</c> — пояснение для embed (null, если в добавке нет смысла).
    /// </summary>
    /// <param name="requestedLevel">
    /// Запрошенный уровень K из суффикса «(ур. K)» автокомплита /v_roll —
    /// кубики дисциплины в пуле ограничиваются K (K ≤ изученного; требование
    /// владельца 2026-11-02). Проверка K > изученного — на вызывающей стороне
    /// (см. RollContext.BuildPool); здесь только кламп вниз.
    /// </param>
    public static (int Value, int PoolBonus, string? Note) ResolveDiscipline(
        VampireCharacter character, string disciplineName, string characteristic,
        int? requestedLevel = null)
    {
        if (character == null || string.IsNullOrWhiteSpace(disciplineName))
            return (0, 0, null);

        var value = VampireAdvantagesResolver.GetDisciplineValue(character, disciplineName);
        if (requestedLevel.HasValue && requestedLevel.Value < value)
            value = requestedLevel.Value;
        if (value <= 0)
            return (0, 0, null); // не изучена — вызывающий решает (ошибка пула)

        if (DisciplinePoolPairs.TryGetValue(disciplineName, out var pairChar))
        {
            if (string.Equals(characteristic, pairChar, StringComparison.Ordinal))
                return (value, value, null); // пара подходит — кубики применены
            return (value, 0,
                $"Стремительность/Мощь дают кубы только в паре со своей характеристикой " +
                $"(для «{disciplineName}» — «{pairChar}»); в этом броске ({characteristic}) не применены");
        }

        if (string.Equals(disciplineName, "Стойкость", StringComparison.Ordinal))
            return (value, 0,
                "Стойкость не добавляет кубиков в броски — её уровень работает в поглощении (/v_soak)");

        return (value, 0,
            $@"«{disciplineName}» не даёт пассивных кубиков к проверкам — силы дисциплины " +
            "активируются по своим правилам");
    }

    /// <summary>Результат авто-применения достоинств/недостатков.</summary>
    /// <param name="Modifiers">Однозначно применённые модификаторы (auto).</param>
    /// <param name="ConditionalHints">
    /// Ситуативные подсказки для рассказчика — правила существуют, но их
    /// применимость зависит от сцены.
    /// </param>
    public sealed record AdvantagesResolution(
        IReadOnlyList<VampireRollModifier> Modifiers,
        IReadOnlyList<string> ConditionalHints);

    /// <summary>
    /// Авто-модификаторы от достоинств/недостатков активного листа (+ подсказки).
    /// </summary>
    public static AdvantagesResolution ResolveAdvantages(
        VampireCharacter character,
        string characteristic,
        string? ability,
        int effectiveDifficulty)
    {
        var mods = new List<VampireRollModifier>();
        var hints = new List<string>();
        if (character == null) return new AdvantagesResolution(mods, hints);

        void Hint(string name, string text) => hints.Add($"«{name}»: {text} (решает рассказчик)");

        // ── Автоматы ────────────────────────────────────────────────────
        if (character.Merits.ContainsKey("Прирождённый лидер")
            && string.Equals(ability, "Лидерство", StringComparison.Ordinal))
        {
            mods.Add(new VampireRollModifier(
                "Прирождённый лидер", +2, 0, true,
                "V20: пул проверок лидерства увеличен на 2 d10"));
        }

        if (character.Merits.ContainsKey("Компьютерщик")
            && string.Equals(ability, "Информатика", StringComparison.Ordinal))
        {
            mods.Add(new VampireRollModifier(
                "Компьютерщик", 0, -2, true,
                "V20: проверки с компьютерами — сложность снижена на 2"));
        }

        if (character.Merits.ContainsKey("Мордоворот")
            && string.Equals(ability, "Запугивание", StringComparison.Ordinal))
        {
            mods.Add(new VampireRollModifier(
                "Мордоворот", 0, -1, true,
                "V20: запугивание тех, кто не показал физического превосходства"));
        }

        if (VampireParameterCatalog.Social.Contains(characteristic, StringComparer.Ordinal)
            && character.Flaws.ContainsKey("Уродство"))
        {
            mods.Add(new VampireRollModifier(
                "Уродство", 0, +2, true,
                "V20: социальные проверки — сложность повышена на 2"));
        }

        // Паранойя (расстройство, V20 стр. 313–317): авто-часть — социальные
        // проверки сложнее на 1; ярость-по-подозрению — СТ-строка ниже.
        if (VampireParameterCatalog.Social.Contains(characteristic, StringComparer.Ordinal)
            && VampireDerangementMechanics.HasParanoia(character))
        {
            mods.Add(new VampireRollModifier(
                "Паранойя", 0, +1, true,
                "V20: социальные проверки — сложность повышена на 1"));
        }

        if (string.Equals(ability, "Стрельба", StringComparison.Ordinal))
        {
            if (character.Flaws.ContainsKey("Одноглазый"))
            {
                mods.Add(new VampireRollModifier(
                    "Одноглазый", 0, +1, true,
                    "V20: проверка требует хорошего глазомера — сложность +1"));
            }
            if (character.Flaws.ContainsKey("Светящиеся глаза"))
            {
                mods.Add(new VampireRollModifier(
                    "Светящиеся глаза", 0, +1, true,
                    "V20: свечение глаз мешает при стрельбе из дистанционного оружия — сложность +1"));
            }
        }

        // ── Ситуативные подсказки ───────────────────────────────────────
        // V20: только для записей, реально присутствующих на листе.
        if (VampireParameterCatalog.Social.Contains(characteristic, StringComparer.Ordinal))
        {
            if (character.Flaws.ContainsKey("Могильный запах"))
                Hint("Могильный запах", "+1 к сложности социальных проверок со смертными");
            if (character.Flaws.ContainsKey("Робость"))
                Hint("Робость", "+2 к сложности с незнакомцами (+3, если в центре внимания)");
            if (character.Flaws.ContainsKey("Зловещее присутствие"))
                Hint("Зловещее присутствие", "+2 к сложности социальных проверок со смертными");
            if (character.Flaws.ContainsKey("Повелитель мух"))
                Hint("Повелитель мух", "+1 к сложности социальных проверок (рой мух)");
            if (character.Flaws.ContainsKey("Посмешище"))
                Hint("Посмешище", "+2 к сложности в Элизиуме (+1 вне Элизиума)");
            if (character.Flaws.ContainsKey("Дефект речи"))
                Hint("Дефект речи", "+2 к сложности проверок устной речи");
            if (character.Flaws.ContainsKey("Ходячий стереотип"))
                Hint("Ходячий стереотип", "+2 к сложности с Сородичами, не разделяющими эпатаж");
            if (character.Merits.ContainsKey("Бывший гуль"))
                Hint("Бывший гуль", "−1 к сложности с неонатами и в проверках знания вампирских реалий");
            if (character.Merits.ContainsKey("Знакомое лицо"))
                Hint("Знакомое лицо", "−1 к сложности при первой встрече с незнакомцами");
            if (character.Merits.ContainsKey("Чарующий голос"))
                Hint("Чарующий голос", "−2 к сложности, если действует голосом");
            if (character.Merits.ContainsKey("Восходящая звезда"))
                Hint("Восходящая звезда", "−1 к сложности с представителями своей фракции");
            if (character.Flaws.ContainsKey("Светящиеся глаза")
                && string.Equals(ability, "Запугивание", StringComparison.Ordinal))
                Hint("Светящиеся глаза", "−1 к сложности запугивания смертных");
        }

        if (string.Equals(characteristic, "Восприятие", StringComparison.Ordinal))
        {
            if (character.Merits.ContainsKey("Чуткое восприятие"))
                Hint("Чуткое восприятие", "−2 к сложности проверок одного из пяти чувств");
            if (character.Merits.ContainsKey("Знаток Шабаша"))
                Hint("Знаток Шабаша", "−1 к сложности восприятия деятельности Шабаша");
            if (character.Merits.ContainsKey("Знаток врагов"))
                Hint("Знаток врагов", "−2 к сложности для изученной группы врагов");
            if (character.Merits.ContainsKey("Знаток иных"))
                Hint("Знаток иных", "−2 к сложности при оценке иных существ");
            if (character.Merits.ContainsKey("Рефлексия"))
                Hint("Рефлексия", "+2 d10 против того, у кого та же натура или маска");
            if (character.Merits.ContainsKey("Медиум"))
                Hint("Медиум", "−2 к сложности при восприятии духов");
            if (character.Flaws.ContainsKey("Одноглазый"))
                Hint("Одноглазый", "+2 к сложности проверки, связанной со зрением");
            if (character.Flaws.ContainsKey("Плохое зрение"))
                Hint("Плохое зрение", "+2 к сложности проверки со зрением (очки/линзы за 1 пункт компенсируют)");
            if (character.Flaws.ContainsKey("Светящиеся глаза"))
                Hint("Светящиеся глаза", "+1 к сложности проверки, связанной со зрением");
            if (character.Flaws.ContainsKey("Тугоухость"))
                Hint("Тугоухость", "+2 к сложности проверки, связанной со слухом");
            if (character.Flaws.ContainsKey("Глухота"))
                Hint("Глухота", "+3 к сложности проверки, связанной со слухом");
        }

        if (string.Equals(characteristic, "Ловкость", StringComparison.Ordinal)
            && character.Merits.ContainsKey("Кошачья грация"))
        {
            Hint("Кошачья грация", "−2 к сложности проверок равновесия");
        }

        if (character.Flaws.ContainsKey("Светящиеся глаза")
            && string.Equals(ability, "Скрытность", StringComparison.Ordinal))
        {
            Hint("Светящиеся глаза", "+2 к сложности скрытности в тени или темноте (глаза светятся)");
        }

        // V20: «очень рискованная» — сложность не ниже 8.
        if (effectiveDifficulty >= 8 && character.Merits.ContainsKey("Каскадёр"))
        {
            Hint("Каскадёр", "+3 d10 к пулу за очень рискованное небоевое действие (одну «1» можно игнорировать)");
        }

        // Расстройства с СТ-триггером: строки «решение мастера» (V20 стр. 313–317).
        hints.AddRange(VampireDerangementMechanics.StDescriptionLines(character));

        return new AdvantagesResolution(mods, hints);
    }

    /// <summary>
    /// Боевые модификаторы с однозначной механикой: slug → d10 к пулу.
    /// Прочие записи каталога («засада», «прицеливание»…) требуют
    /// противодействия/диапазона и сюда не попадают.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (int Dice, string Name)> CombatDice
        = new Dictionary<string, (int, string)>(StringComparer.Ordinal)
        {
            ["атака_с_фланга"] = (1, "Атака с фланга"),
            ["атака_с_тыла"] = (2, "Атака с тыла"),
            ["обездвижен_противник"] = (2, "Обездвиженный противник"),
            ["ослепленный_противник"] = (2, "Ослеплённый противник"),
        };

    /// <summary>Модификатор боевого преимущества; null — ключ неизвестен или передан не выбран.</summary>
    public static VampireRollModifier? ResolveCombatModifier(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (CombatDice.TryGetValue(key.Trim(), out var m))
            return new VampireRollModifier(
                m.Name, +m.Dice, 0, true, "V20 печатные стр. 293–294: боевой модификатор атаки");
        return null;
    }

    /// <summary>
    /// Неудобство брони (V20 печатные стр. 300, столбец «штраф за неудобство»):
    /// применяется к проверкам с Ловкостью; Protection в броски не идёт (только поглощение).
    /// </summary>
    public static VampireRollModifier? ResolveArmorComfort(string? key, string characteristic)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var armor = VampireManeuverCatalog.Armor
            .FirstOrDefault(a => string.Equals(a.Key, key.Trim(), StringComparison.Ordinal));
        if (armor == null) return null;

        var comfort = armor.ComfortModifier;
        if (string.Equals(characteristic, "Ловкость", StringComparison.Ordinal) && comfort != 0)
            return new VampireRollModifier(
                armor.Name, comfort, 0, true,
                "V20: штраф за неудобство брони к проверкам с Ловкостью");

        return new VampireRollModifier(
            armor.Name, 0, 0, true,
            string.Equals(characteristic, "Ловкость", StringComparison.Ordinal)
                ? "Неудобства нет (штраф брони 0)"
                : $"Штраф за неудобство брони применяется только к проверкам с Ловкостью — в броске ({characteristic}) не применён");
    }
}