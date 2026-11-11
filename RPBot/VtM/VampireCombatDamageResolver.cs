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
