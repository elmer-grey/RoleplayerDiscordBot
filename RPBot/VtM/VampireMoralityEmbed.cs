using System.Linq;
using System.Text;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Текстовая отрисовка блока «Мораль» (V20 стр. 92, 313+, 333).
    /// </summary>
    public static class VampireMoralityEmbed
    {
        /// <summary>
        /// Сформировать описание морального состояния для блока листа.
        /// </summary>
        public static string BuildBlock(VampireCharacter c)
        {
            if (c == null) return "Персонажа нет.";

            var sb = new StringBuilder();

            // Число Человечности/Пути — один источник истины (V20 стр. 333:
            // Чел. = Совесть + Самоконтроль + freebie). Раньше значение
            // показывалось только в ветке Path (c.PathRating > 0), а для
            // чистой Человечности блок оставался пустым — игрок не видел
            // актуальное число и рассинхрон с основным листом (баг 13).
            var humanity = VampireFinishingResolver.ComputeHumanity(c);

            if (string.IsNullOrEmpty(c.Path))
            {
                sb.Append("**Человечность:** ").Append(humanity).AppendLine();
            }
            else
            {
                sb.Append("**Человечность/Путь:** _").Append(c.Path).AppendLine("_");
                sb.Append("**Значение:** ").Append(humanity)
                  .Append(" / ").Append(c.PathRating > 0 ? c.PathRating : 10)
                  .AppendLine();
            }

            var derangements = c.Derangements?
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct()
                .ToList() ?? new();

            sb.Append("**Расстройства:** ");
            if (derangements.Count == 0)
            {
                sb.AppendLine("_нет_");
            }
            else
            {
                sb.AppendLine();
                foreach (var d in derangements)
                {
                    sb.Append("• ").Append(d);
                    var hint = VampireDerangementCatalog.Describe(d);
                    if (!string.IsNullOrEmpty(hint))
                        sb.Append(" — ").Append(hint);
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Полный embed для кнопки «Мораль» (открывается ephemeral-сообщением из листа).
        /// </summary>
        public static Embed BuildEmbed(VampireCharacter c)
        {
            return new EmbedBuilder()
                .WithTitle($"Мораль — {c.CharacterName}")
                .WithColor(VampireSheetEmbed.DefaultColor)
                .WithDescription(BuildBlock(c))
                .WithFooter("V20 стр. 313-317, 333")
                .Build();
        }
    }
}
