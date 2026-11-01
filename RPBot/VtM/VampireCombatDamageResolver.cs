using System;
using System.Collections.Generic;
using System.Linq;

namespace RPBot.VtM;

/// <summary>
/// Чистая логика расчёта урона VtM V20 (combat).
/// Не делает сетевых вызовов.
/// </summary>
/// <remarks>
/// <para>Источник правил: <c>v20_p280-320.txt</c>, печатные стр. 291–292.</para>
/// <list type="bullet">
/// <item>База урона = база манёвра/оружия (например, нож = Сила+1,
/// меч = Сила+2, револьвер .38 = 4).</item>
/// <item>Каждый доп. успех проверки атаки <em>сверх первого</em>
/// увеличивает пул урона на 1d10
/// («каждый дополнительный успех при проверке атаки увеличивает пул проверки
/// урона от этой атаки на один d10» — V20, стр. 291).</item>
/// <item>Пул урона не может быть меньше базы манёвра — попадание
/// гарантирует хотя бы базовый пул.</item>
/// <item>Сложность проверки урона = 6. Каждый успех = одно повреждение.</item>
/// <item>Проверка урона не может закончиться провалом —
/// только неудачей (= «по касательной», 0 повреждений).</item>
/// </list>
/// </remarks>
public static class VampireCombatDamageResolver
{
    /// <summary>Сложность проверки урона (V20, стр. 291).</summary>
    public const int DamageRollDifficulty = 6;

    /// <summary>Максимальное количество кубов урона (предохранитель).</summary>
    public const int MaxDamagePool = 30;

    /// <summary>
    /// Результат расчёта пула урона по формуле V20.
    /// </summary>
    /// <param name="BaseManeuver">База манёвра/оружия. Уже включает Силу,
    /// если база её требует (например, «Сила + 1» для ножа).</param>
    /// <param name="ExcessSuccesses">Количество успехов атаки сверх первого
    /// (т.е. <c>max(0, attackerSuccesses − 1)</c>). Это именно то, что
    /// добавляется к пулу урона.</param>
    /// <param name="DamagePoolSize">Итоговый пул урона, ограниченный
    /// <see cref="MaxDamagePool"/>. Не бывает меньше <c>BaseManeuver</c>.</param>
    public sealed record Pool(
        int BaseManeuver,
        int ExcessSuccesses,
            int DamagePoolSize,
            int DamagePoolBonus = 0)
        {
            /// <summary>Сумма «база + бонус манёвра» (без учёта успехов атаки и кэпа).</summary>
            public int EffectiveBase => BaseManeuver + DamagePoolBonus;

            /// <summary>Сумма «база + бонус + дополнительные успехи атаки» (без кэпа).</summary>
            public int RawTotal => EffectiveBase + ExcessSuccesses;
        }

    /// <summary>
    /// Посчитать пул урона по формуле V20 (стр. 291):
        /// <c>pool = max(BaseManeuver + DamagePoolBonus, BaseManeuver + DamagePoolBonus + max(0, attackerSuccesses − 1))</c>.
    /// </summary>
    /// <param name="baseManeuver">База манёвра/оружия (≥ 0).</param>
    /// <param name="attackerSuccesses">Успехи проверки атаки (≥ 0).</param>
        /// <param name="damagePoolBonus">Фиксированная добавка манёвра к пулу
        /// урона (напр. «Короткая очередь» = +2d10, V20 стр. 291 + 299). По умолчанию 0.</param>
        public static Pool ComputePool(int baseManeuver, int attackerSuccesses, int damagePoolBonus = 0)
        {
            ValidateNonNegative(baseManeuver, nameof(baseManeuver));
            ValidateNonNegative(attackerSuccesses, nameof(attackerSuccesses));
            ValidateNonNegative(damagePoolBonus, nameof(damagePoolBonus));

            var baseWithBonus = baseManeuver + damagePoolBonus;
            // Первый успех не прибавляется к пулу; каждый последующий — +1d10.
            var excess = Math.Max(0, attackerSuccesses - 1);
            var raw = baseWithBonus + excess;
            // Пул урона не может быть меньше базы+бонуса манёвра — попадание есть попадание.
            var floored = Math.Max(raw, baseWithBonus);
            var capped = Math.Min(floored, MaxDamagePool);

            return new Pool(baseManeuver, excess, capped, damagePoolBonus);
        }

    /// <summary>
    /// Записать результат проверки урона в лог бросков: каждый куб ≥6 даёт 1 успех,
    /// сложность = <see cref="DamageRollDifficulty"/>.
    /// </summary>
    /// <param name="dice">Значения кубов (1..10).</param>
    /// <returns>Количество успехов (0..<c>damagePool</c>).</returns>
    public static int CountDamageSuccesses(IReadOnlyList<int> dice)
    {
        if (dice == null) throw new ArgumentNullException(nameof(dice));
        if (dice.Count == 0) throw new ArgumentException("Пул урона пуст.", nameof(dice));
        if (dice.Any(d => d < 1 || d > 10))
        {
            throw new ArgumentOutOfRangeException(
                nameof(dice),
                "Кубы должны быть в диапазоне 1..10.");
        }
        return dice.Count(d => d >= DamageRollDifficulty);
    }

    /// <summary>
    /// Краткая текстовая справка по боевой формуле V20 для команды <c>/v_combat_help</c>.
    /// </summary>
    /// <remarks>
    /// Возвращает полный список строк (обратная совместимость со старыми тестами).
    /// Реальная команда разбивает справку на страницы через <see cref="BuildHelpPage"/>.
    /// </remarks>
    public static IReadOnlyList<string> BuildHelpLines()
    {
        var lines = new List<string>();
        for (int p = 1; p <= HelpPageCount; p++)
        {
            lines.AddRange(BuildHelpPage(p));
        }
        return lines;
    }

    /// <summary>Сколько страниц в справке (для пагинации в slash-команде).</summary>
    public const int HelpPageCount = 3;

    /// <summary>
    /// Построить страницу справки по боевой механике V20.
    /// page ∈ [1, <see cref="HelpPageCount"/>]; значения вне диапазона
    /// клампятся.
    /// </summary>
    public static IReadOnlyList<string> BuildHelpPage(int page)
    {
        if (page < 1) page = 1;
        if (page > HelpPageCount) page = HelpPageCount;
        var lines = new List<string>();
        switch (page)
        {
            case 1:
                lines.Add("**Бой в V20 проходит в три фазы:**");
                lines.Add("• *Инициатива* — Ловкость + Смекалка (или 6 + Лов + Смек).");
                lines.Add("• *Атака* — характеристика + навык. Сложность 6 (по умолчанию).");
                lines.Add("• *Результат* — пул урона и проверка на прочность.");
                lines.Add("");
                lines.Add("**Формула урона (стр. 291):** `pool = база_оружия + бонус_манёвра_к_пулу + max(0, успехи_атаки − 1)`.");
                lines.Add("  Первый успех не прибавляется. Каждый последующий — +1d10.");
                                lines.Add("  Пул не может быть меньше базы+бонуса манёвра. Проверка урона — только неудача, не провал.");
                lines.Add("  Сложность проверки урона = 6. Каждый успех = 1 повреждение.");
                lines.Add("");
                lines.Add("**Параметры /v_damage:**");
                lines.Add("• `attack` — количество успехов проверки атаки (≥0). Не путай с числом кубиков.");
                lines.Add("  Пример: 3 успеха → к базе прибавится max(0, 3−1) = +2d10 урона.");
                lines.Add("• `манёвр` — название манёвра из каталога (напр. «Короткая очередь»). Бот подставит");
                                lines.Add("  базу манёвра и тип урона автоматически. У манёвра есть два разных поля:");
                                lines.Add("  • **«Точность» (Accuracy)** — модификатор к броскам **атаки** (кубикам), не к урону.");
                                lines.Add("  • **«Бонус к пулу» (DamagePoolBonus)** — фиксированная добавка к пулу урона");
                                lines.Add("    в d10 (напр. «Короткая очередь» = +2d10, «Длинная очередь» = +10d10, V20 стр. 291 + 299).");
                                lines.Add("  Это РАЗНЫЕ числа, и они действуют на РАЗНЫЕ броски.");
                                lines.Add("• `оружие` — ключ оружия из каталога (напр. «автомат», «автомат_7.62»). Бот проверит,");
                                lines.Add("  что манёвр требует оружия, и подставит базу/тип оружия.");
                lines.Add("• `base` + `damage_type` — ручной ввод, если манёвр не указан.");
                lines.Add("• `label` — необязательная подпись для истории.");
                lines.Add("");
                lines.Add("**Типы повреждений:**");
                lines.Add("• `/` лёгкое — Выносливость + Стойкость на прочность.");
                lines.Add("• `Х` тяжёлое — то же; смертным не проходится.");
                lines.Add("• `Ж` губительное — прочность только Стойкость (огонь/солнце/клыки/когти).");
                lines.Add("");
                lines.Add("**Здоровье (стр. 302) — модификаторы пула:**");
                lines.Add("  • `помят` +0 · `легко ранен` −1 · `ранен` −1 · `серьёзно ранен` −2");
                lines.Add("                  • `тяжело ранен` −2 · `едва жив` −5 · `при смерти` — без сознания.");
                break;

            case 2:
                lines.Add("**Ближний бой — манёвры (стр. 295–297):**");
                foreach (var m in VampireManeuverCatalog.Melee)
                {
                    lines.Add($"  • *{m.Name}* — `{m.Stat}`, точность `{m.Accuracy:+#;-#;0}`, урон `{m.DamageFormula}`" +
                              (m.DamageKind != DamageType.None ? $" ({DamageTag(m.DamageKind)})" : "") +
                              (m.Notes != null ? $". {m.Notes}" : ""));
                }
                lines.Add("");
                lines.Add("**Дистанционный бой — манёвры (стр. 297–299):**");
                foreach (var m in VampireManeuverCatalog.Ranged)
                {
                    lines.Add($"  • *{m.Name}* — `{m.Stat}`, точность `{m.Accuracy:+#;-#;0}`, урон `{m.DamageFormula}`" +
                              (m.Notes != null ? $". {m.Notes}" : ""));
                }
                lines.Add("");
                lines.Add("**Общие модификаторы (стр. 293–294):**");
                foreach (var g in VampireManeuverCatalog.General)
                {
                    lines.Add($"  • *{g.Name}* — {g.Effect}");
                }
                break;

            case 3:
                lines.Add("**Таблица брони (стр. 300):**");
                foreach (var a in VampireManeuverCatalog.Armor)
                {
                    lines.Add($"  • *{a.Name}* — показатель {a.Protection:+#;-#;0}, удобство {a.ComfortModifier:+#;-#;0}");
                }
                lines.Add("");
                lines.Add("**Холодное оружие (стр. 300):**");
                foreach (var w in VampireManeuverCatalog.MeleeWeapons)
                {
                    lines.Add($"  • *{w.Name}* — `{w.DamageFormula}` ({DamageTag(w.DamageType)})");
                }
                lines.Add("");
                lines.Add("**Огнестрельное оружие (стр. 301):**");
                foreach (var w in VampireManeuverCatalog.RangedWeapons)
                {
                    lines.Add($"  • *{w.Name}* — база {w.DamageBase}, дист. {w.Range}/{w.MaxRange} м, скоростр. {w.RateOfFire}, боезапас {w.Magazine}" +
                              (w.Notes != null ? $". {w.Notes}" : ""));
                }
                break;
        }
        return lines;
    }

    /// <summary>Заголовок страницы справки.</summary>
    public static string HelpPageTitle(int page)
        => $"📖 Боевая механика VtM V20 — стр. {page}/{HelpPageCount}";

    private static string DamageTag(DamageType kind) => kind switch
    {
        DamageType.Bashing => "лёгкие (/)",
        DamageType.Lethal => "тяжёлые (Х)",
        DamageType.Aggravated => "губительные (Ж)",
        _ => "без урона",
    };

    private static void ValidateNonNegative(int value, string paramName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                value,
                "Значение не может быть отрицательным.");
        }
    }
}
