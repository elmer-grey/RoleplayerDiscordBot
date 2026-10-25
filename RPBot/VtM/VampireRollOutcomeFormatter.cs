using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Единый формат «Итога» и поля «Специализация» для embed'ов бросков.
/// <para>Используется одновременно обычным броском
/// (<c>VampireRollSlashModule</c>, /vampire_roll), перебросом за волю и
/// повторной попыткой (<c>VampireRollButtonHandler</c>) — чтобы после
/// переброса/повтора текст подсчёта был идентичен обычному броску
/// (фидбек владельца 2026-10-28: «надо чтобы это было идентично тому, что
/// пишется при обычном броске»).</para>
/// </summary>
public static class VampireRollOutcomeFormatter
{
    /// <summary>
    /// Строка поля «Специализация» (««X» — удвоено N (десяток в обычных: M)») —
    /// как в обычном броске. <c>null</c>, если специализация не задана или
    /// задана маркером «без специализации» (пустая строка).
    /// </summary>
    public static string? SpecializationLine(string? specialization, int[] regularDice)
    {
        if (string.IsNullOrWhiteSpace(specialization))
            return null;

        // V20 стр. 101: «10» при специализации считается за два успеха.
        int tens = 0;
        int doubles = 0;
        if (regularDice != null)
        {
            foreach (var d in regularDice)
            {
                if (d == 10)
                {
                    tens++;
                    doubles++;
                }
            }
        }

        var specSuffix = doubles > 0
            ? $" — удвоено {doubles} (десяток в обычных: {tens})"
            : " — десяток в обычных не выпало, специализация не дала бонуса";
        return $"«{specialization}»{specSuffix}";
    }

    /// <summary>
    /// Строки поля «Итог» для гибридного V20+V5 (v2) броска: «Сложность: …»,
    /// «Успехи: …», «Специализация: +N …» и строка исхода (9 ветвей —
    /// <see cref="HybridOutcome"/>). Файл-эталон: files/hybrid-roll-v20v5-v2.md.
    /// </summary>
    public static List<string> OutcomeLines(HybridRollResult hybrid, int difficulty)
    {
        var outcome = new List<string>
        {
            $"Сложность: **{difficulty}**",
            $"Успехи: **{hybrid.Total}**",
        };
        if (hybrid.SpecBonus > 0)
        {
            outcome.Add($"Специализация: +{hybrid.SpecBonus} (за {hybrid.SpecBonus} «10»)");
        }

        // Кровавый триумф/провал v2 — по HybridOutcome, который учитывает все
        // правила (приоритет «свой→чужой» для отмен, специализация после).
        switch (hybrid.Outcome)
        {
            case HybridOutcome.MessyTriumph:
                outcome.Add("🩸 **Кровавый триумф** — успехи в обычных + «10» на голоде: Зверь внутри получил своё");
                break;
            case HybridOutcome.MessyFailure:
                outcome.Add("🩸 **Кровавый провал** — успехов в обычных нет + «1» на голоде: Зверь помешал или навлёк гнев");
                break;
            case HybridOutcome.Botch:
                outcome.Add($"⚫ **Провал** — 0 успехов, «{hybrid.RegOnes + hybrid.HunOnes}» единиц перевесили {hybrid.RegRaw + hybrid.HunRaw} успехов");
                break;
            case HybridOutcome.Failure:
                outcome.Add("❌ **Неудача** — успехов не набрано, но единиц хватило ровно на отмену");
                break;
            case HybridOutcome.Conditional:
                outcome.Add("✅ **Условный успех** (1 успех) — минимум для прохождения проверки");
                break;
            case HybridOutcome.Moderate:
                outcome.Add("✅ **Умеренный успех** (2 успеха) — заметный результат");
                break;
            case HybridOutcome.Unconditional:
                outcome.Add("✅ **Безусловный успех** (3 успехов) — превосходный результат");
                break;
            case HybridOutcome.Exceptional:
                outcome.Add("✅ **Исключительный успех** (4 успеха) — выдающееся достижение");
                break;
            case HybridOutcome.Phenomenal:
                outcome.Add($"✅ **Феноменальный успех** ({hybrid.Total} успехов) — легендарный результат");
                break;
        }

        return outcome;
    }
}