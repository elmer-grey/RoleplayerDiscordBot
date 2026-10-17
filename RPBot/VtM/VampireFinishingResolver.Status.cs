using System.Text;

namespace RPBot.VtM;

/// <summary>
/// Сборка статус-сообщения Шага 5 для DM-рендера.
/// </summary>
public static partial class VampireFinishingResolver
{
    /// <summary>Полный текстовый статус Шага 5 для DM-рендера.</summary>
    public static string BuildStatusMessage(VampireCharacter draft)
    {
        if (draft == null) draft = new VampireCharacter();
        var sb = new StringBuilder();
        sb.AppendLine("**Шаг 5.2 — Свободные пункты**");
        sb.AppendLine("База пула — 15 свободных пунктов по ценам V20 (хар 5 / спос 2 / диск 7 / факт 1 / доброд 2 / Чел 2 / Воля 1). С учётом купленных Достоинств и Недостатков итог может отличаться — см. строку ниже.");
        sb.AppendLine();
        sb.Append("Человечность: **").Append(ComputeHumanity(draft)).AppendLine("**");
        sb.Append("Воля:         **").Append(ComputeWillpower(draft)).AppendLine("**");
        sb.Append("Голод:        **").Append(draft.Hunger).AppendLine("**");
        sb.Append("Слабость:     ").AppendLine(
            string.IsNullOrEmpty(draft.Weakness)
                ? "(пусто — задаётся автоматически кланом)"
                : draft.Weakness);
        // Шкала здоровья не показывается — итоговое состояние отображается
        // в сгенерированном листе персонажа (Шаг 6), а в визарде здоровье
        // сейчас не редактируется и упоминать о нём незачем.

        sb.AppendLine();
        var consumed = ConsumedFreebies(draft);
        var effective = EffectiveFreebiePool(draft);
        var remaining = Math.Max(0, effective - consumed);
        var flawsCost = VampireMeritsFlawsResolver.FlawsCost(draft);
        var meritsCost = VampireMeritsFlawsResolver.MeritsCost(draft);
        var finalized = IsStep5Finalized(draft);
        sb.Append("**");
        if (finalized)
            sb.Append("Свободные пункты распределены и/или заморожены**");
        else
            sb.Append("Свободные пункты: осталось ").Append(remaining)
              .Append(" / ").Append(effective)
              .Append("** (потрачено ").Append(consumed).Append(")");
        if (flawsCost > 0 || meritsCost > 0)
        {
            sb.Append(" [база ").Append(BaseFreebiePool);
            if (flawsCost > 0) sb.Append(" +Недост. ").Append(flawsCost);
            if (meritsCost > 0) sb.Append(" −Дост. ").Append(meritsCost);
            sb.Append("]");
        }
        sb.AppendLine(".");
        var spent = DescribeSpent(draft);
        if (spent.Count == 0)
        {
            sb.AppendLine(" Пока ничего не потрачено.");
        }
        else
        {
            sb.AppendLine();
            foreach (var line in spent) sb.Append("  • ").AppendLine(line);
        }
        if (VampireMeritsFlawsResolver.MeritsCount(draft) > 0 ||
            VampireMeritsFlawsResolver.FlawsCount(draft) > 0)
        {
            sb.Append("Учтено: ");
            if (VampireMeritsFlawsResolver.MeritsCount(draft) > 0)
                sb.Append("Дост.×").Append(VampireMeritsFlawsResolver.MeritsCount(draft));
            if (VampireMeritsFlawsResolver.MeritsCount(draft) > 0 &&
                VampireMeritsFlawsResolver.FlawsCount(draft) > 0) sb.Append(", ");
            if (VampireMeritsFlawsResolver.FlawsCount(draft) > 0)
                sb.Append("Недост.×").Append(VampireMeritsFlawsResolver.FlawsCount(draft));
            sb.AppendLine(".");
        }

        return sb.ToString();
    }
}
