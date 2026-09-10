using System;
using System.Text;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Embed шкалы здоровья, отображаемый в DM под листом по кнопке «Здоровье».
    /// </summary>
    /// <remarks>
    /// <para>Содержит: имя персонажа, таблицу здоровья V20 (стр. 92) в три столбца
    /// (статус, штраф, квадратик), под ней — блоки «Изъян» (слабость) и «Опыт»,
    /// если они заданы. Штраф по таблице показывается только если в шкале есть
    /// хотя бы одна X/A.</para>
    /// <para>Если <see cref="VampireCharacter.Health"/> = null — возвращает
    /// пустую шкалу из 7 ячеек (V20 шкала фиксирована).</para>
    /// </remarks>
    public static class VampireHealthEmbed
    {
        /// <summary>Длина строки рендера шкалы.</summary>
        public const int MaxTrackLength = 64;

        /// <summary>
        /// Собрать embed шкалы здоровья вместе с кнопками блока.
        /// </summary>
        public static Embed Build(VampireCharacter c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));

            var health = c.Health ?? new HealthState(HealthTable.Size);
            var eb = new EmbedBuilder
            {
                Title = string.IsNullOrWhiteSpace(c.CharacterName)
                    ? "Безымянный вампир"
                    : c.CharacterName,
                Color = VampireSheetEmbed.DefaultColor,
                Description = "Шкала здоровья (V20 стр. 92)",
            };

            eb.AddField(new EmbedFieldBuilder
            {
                Name = "**Здоровье**",
                Value = BuildHealthTableRows(health),
                IsInline = false,
            });

            // Доп. блоки: Изъян (он же слабость) + Опыт — по требованию
            // макета «как на реальном листе».
            var extra = BuildExtrasBlock(c);
            if (extra != null)
            {
                eb.AddField(new EmbedFieldBuilder
                {
                    Name = "**Изъян и опыт**",
                    Value = extra,
                    IsInline = false,
                });
            }

            eb.Footer = new EmbedFooterBuilder
            {
                Text = "VtM V20 · блок «Здоровье»",
            };

            return eb.Build();
        }

        /// <summary>
        /// Три столбца: статус, штраф, квадратик-ячейка. По одному ряду
        /// на каждый уровень шкалы V20. Статусы выровнены по левому краю,
        /// штрафы и ячейки — по фиксированным колонкам моноширинной строки.
        /// </summary>
        public static string BuildHealthTableRows(HealthState h)
        {
            if (h == null) return "_шкала не задана_";
            var sb = new StringBuilder();
            sb.Append("```\n");
            // Шапка таблицы — три колонки фиксированной ширины.
            sb.Append("Статус              Штраф   Ячейка\n");
            sb.Append("──────────────────  ──────  ──────\n");
            for (int i = 0; i < HealthTable.Size; i++)
            {
                var row = HealthTable.Rows[i];
                string name = row.Name.PadRight(18);
                string penalty = (row.Penalty == 0 ? "  —  " : row.Penalty.ToString("+#;-#;0")).PadRight(7);
                string cell = HealthTable.CellGlyph(h, i).PadRight(6);
                sb.Append(name).Append(' ').Append(penalty).Append(' ').AppendLine(cell);
            }
            sb.Append("```");
            if (h.TablePenalty.HasValue && h.TablePenalty.Value != 0)
                sb.Append("\n**Итого штраф по таблице:** ").Append(h.TablePenalty.Value.ToString("+#;-#;0"));
            if (h.IsIncapacitated) sb.Append("\n⚠ *Небоеспособен*");
            if (h.IsTorpor) sb.Append("\n⚠ *Торпор*");
            if (h.IsDestroyed) sb.Append("\n☠ *Уничтожен*");
            if (h.IsDead) sb.Append("\n☠ *Финальная смерть*");
            return sb.ToString();
        }

        private static string? BuildExtrasBlock(VampireCharacter c)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(c.Weakness))
                sb.Append("**Изъян:** ").AppendLine(c.Weakness);
            sb.Append("**Опыт:** ")
              .Append(c.ExperienceCurrent)
              .Append(" / ")
              .Append(c.ExperienceTotal);
            return sb.ToString();
        }

        /// <summary>
        /// Кнопки управления шкалой под блоком. Действия:
        /// нелетальный урон, летальный урон, агравированный урон,
        /// лечение на 1, закрытие блока.
        /// </summary>
        public static MessageComponent Components(VampireCharacter c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            if (c.CharacterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(c));

            return VampireHealthComponents.Build(c.CharacterId);
        }
    }
}
