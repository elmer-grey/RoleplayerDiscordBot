using System;

namespace RPBot.VtM
{
    /// <summary>
    /// Чистая логика проверки совести (Roadmap #37, V20 стр. 333).
    /// </summary>
    /// <remarks>
    /// <para>Проверка совести — рефлекторное действие, кидается при моральной дилемме.
    /// Рассказчик назначает её, когда персонаж собирается совершить поступок, противоречащий
    /// его Человечности (или Пути). Пул формируется из текущей Человечности (или
    /// <see cref="VampireCharacter.PathRating"/>, если задана), без модификаторов.
    /// Пункт Воли не тратится для автоуспеха — никакое эго не спасёт от чувства вины.</para>
    ///
    /// <para>Исход (V20 стр. 333):
    /// <list type="bullet">
    /// <item>≥ 1 успех → показатель Человечности не меняется;</item>
    /// <item>0 успехов (неудача) → −1 к Человечности;</item>
    /// <item>провал (botch, ноль успехов и хотя бы одна единица) → −1 к Человечности
    /// И −1 к совести И подходящее психическое расстройство.</item>
    /// </list></para>
    ///
    /// <para>Этот класс — чистая логика без побочных эффектов; применять потери должен вызывающий код.</para>
    /// </remarks>
    public static class VampireConscienceResolver
    {
        /// <summary>Базовая сложность проверки совести (V20 стр. 333).</summary>
        public const int DefaultDifficulty = 8;

        /// <summary>Исход проверки совести.</summary>
        public enum ConscienceRollOutcome
        {
            /// <summary>Хотя бы один успех — Человечность не снижается.</summary>
            Success,

            /// <summary>Ноль успехов, но не провал — −1 к Человечности.</summary>
            Failure,

            /// <summary>Ноль успехов при единицах на кубиках — −1 к Человечности,
            /// −1 к Совести, плюс подходящее расстройство.</summary>
            Botch,
        }

        /// <summary>
        /// Сформировать пул проверки совести — текущая Человечность или PathRating.
        /// Кэп = 10 (V20 стр. 270: «параметры с максимумом 10 не усиливаются другими»).
        /// </summary>
        /// <param name="character">Персонаж.</param>
        /// <param name="currentHumanity">Текущая Человечность (берётся из <see cref="VampireFinishingResolver.ComputeHumanity"/>,
        /// если передан <c>computeHumanity</c>, иначе значение из аргумента).</param>
        public static int ConscienceDicePool(VampireCharacter character, int currentHumanity)
        {
            if (character == null) return 0;
            if (!string.IsNullOrEmpty(character.Path) && character.PathRating > 0)
            {
                return ClampPool(character.PathRating);
            }
            return ClampPool(currentHumanity);
        }

        private static int ClampPool(int value)
            => value < 0 ? 0 : (value > 10 ? 10 : value);

        /// <summary>
        /// Полный результат проверки совести с подсчётом успехов и определением исхода.
        /// </summary>
                /// <remarks>
                /// <para>Последствия (V20 стр. 331-332):
                /// <list type="bullet">
                /// <item>≥ 1 успех — Success;</item>
                /// <item>0 успехов — Failure;</item>
                /// <item>провал (botch) — Botch: −1 Человечности, −1 Совести и расстройство.</item>
                /// </list></para>
                /// <para>Критерий провала — общее правило V20 (гл. 5 «Правила», стр. 262-263):
                /// «Единиц больше, чем успехов, но успехи есть — проверка считается
                /// просто неудачной»; «успехов нет, но есть единица, а это означает провал».
                /// То есть при нуле успехов провалом считается бросок, в котором выпала
                /// хотя бы одна единица. Порог вида «все кубики ниже 6» для провала
                /// не применяется.</para>
                /// </remarks>
                /// <param name="diceRolls">Массив граней кубиков из пула (1..10).</param>
                /// <param name="difficulty">Сложность проверки (по умолчанию 8).</param>
                public static ConscienceRollResult Roll(int[] diceRolls,
                    int difficulty = DefaultDifficulty)
                {
                    // Пустой/нулевый пул бросить нельзя — трактуем как катастрофический провал.
                    if (diceRolls == null || diceRolls.Length == 0)
                        return new ConscienceRollResult(0, ConscienceRollOutcome.Botch, difficulty);

                    int successes = 0;
                    int ones = 0;
                    foreach (var d in diceRolls)
                    {
                        if (d < 1 || d > 10)
                            throw new ArgumentOutOfRangeException(nameof(diceRolls),
                                $"Грань кубика вне диапазона 1..10: {d}");
                        if (d >= difficulty) successes++;
                        if (d == 1) ones++;
                    }
                    var outcome = successes switch
                    {
                        >= 1 => ConscienceRollOutcome.Success,
                        // V20 стр. 262-263: ноль успехов + хотя бы одна единица = провал.
                        0 when ones > 0 => ConscienceRollOutcome.Botch,
                        _ => ConscienceRollOutcome.Failure,
                    };
                    return new ConscienceRollResult(successes, outcome, difficulty);
                }

        /// <summary>Применить последствия исхода к персонажу.</summary>
        /// <remarks>
        /// Не уменьшает показатели ниже 0. Не модифицирует <see cref="VampireCharacter"/> —
        /// только возвращает рекомендуемые изменения. Это позволяет вызывающему коду
        /// самостоятельно решить, нужны ли оговорки (например, при Humanity=0 персонаж
        /// становится NPC).
        /// </remarks>
        public static ConscienceApplyResult Apply(ConscienceRollOutcome outcome)
        {
            return outcome switch
            {
                ConscienceRollOutcome.Success => new ConscienceApplyResult(
                    HumanityDelta: 0,
                    ConscienceDelta: 0,
                    AddDerangement: false),
                ConscienceRollOutcome.Failure => new ConscienceApplyResult(
                    HumanityDelta: -1,
                    ConscienceDelta: 0,
                    AddDerangement: false),
                ConscienceRollOutcome.Botch => new ConscienceApplyResult(
                    HumanityDelta: -1,
                    ConscienceDelta: -1,
                    AddDerangement: true),
                _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
            };
        }

        /// <summary>Текстовое описание исхода для embed (без окраски, для логов).</summary>
        public static string Describe(ConscienceRollOutcome outcome) => outcome switch
        {
            ConscienceRollOutcome.Success => "Успех — показатель Человечности не меняется.",
            ConscienceRollOutcome.Failure => "Неудача — −1 к Человечности.",
            ConscienceRollOutcome.Botch => "Провал — −1 к Человечности, −1 к Совести, новое расстройство.",
            _ => "",
        };
    }

    /// <summary>Результат броска кубов: сколько успехов и общий исход.</summary>
    /// <param name="Successes">Число успехов (≥ 0).</param>
    /// <param name="Outcome">Исход проверки.</param>
    /// <param name="Difficulty">Использованная сложность.</param>
    public sealed record ConscienceRollResult(
        int Successes,
        VampireConscienceResolver.ConscienceRollOutcome Outcome,
        int Difficulty);

    /// <summary>Рекомендуемые изменения показателей после проверки совести.</summary>
    /// <param name="HumanityDelta">Изменение Человечности (отрицательное — потеря).</param>
    /// <param name="ConscienceDelta">Изменение добродетели «Совесть» (отрицательное — потеря).</param>
    /// <param name="AddDerangement">true — нужно подобрать подходящее расстройство.</param>
    public sealed record ConscienceApplyResult(
        int HumanityDelta,
        int ConscienceDelta,
        bool AddDerangement);
}
