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
    /// (статус, штраф, квадратик), поле «Голод» (текущее значение; при Голоде 5 —
    /// «Зверь в ярости»), под ними — блоки «Изъян» (слабость) и «Опыт»,
    /// если они заданы. Штраф по таблице показывается только если в шкале есть
    /// хотя бы одна X/A. Кнопки третьего ряда: «Пробуждение» и «Охота».</para>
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

            // Текущий Голод рядом со шкалой: пробуждение/охота меняют его при
            // нажатии кнопок третьего ряда, и игрок должен видеть результат
            // сразу в этом блоке (V5 печатная 214: Голод колеблется 0..5).
            eb.AddField(new EmbedFieldBuilder
            {
                Name = "**Голод**",
                Value = BuildHungerLine(c),
                IsInline = false,
            });

            // Доп. блок: Изъян (он же слабость). Опыт сюда НЕ выводим —
            // он живёт в отдельном блоке «Опыт» под листом персонажа.
            var extra = BuildExtrasBlock(c);
            if (extra != null)
            {
                eb.AddField(new EmbedFieldBuilder
                {
                    Name = "**Изъян**",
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
            // Простой ASCII-разделитель: длинная юникодная линия из «─» ломала
            // рендер в Discord-код-блоке (репорт 2026-10-29).
            sb.Append("----------------\n");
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
            if (h.IsDead) sb.Append("\n☠ *Окончательная смерть*");
            else
            {
                if (h.IsTorpor) sb.Append("\n🛏 *Торпор*");
                if (h.IsIncapacitated) sb.Append("\n⚠ *При смерти*");
            }
            return sb.ToString();
        }

        private static string? BuildExtrasBlock(VampireCharacter c)
        {
            if (string.IsNullOrWhiteSpace(c.Weakness)) return null;
            return "**Изъян:** " + c.Weakness;
        }

        /// <summary>
        /// Строка блока «Голод»: точки (0..5) числом; при Голоде 5 —
        /// предупреждение «Зверь в ярости» (как в колонке «Суть» листа).
        /// </summary>
        public static string BuildHungerLine(VampireCharacter c)
        {
            var hunger = Math.Clamp(c?.Hunger ?? 0, 0, 5);
            var sb = new StringBuilder();
            sb.Append(VampireSheetEmbed.DotsString(hunger, 5)).Append(" (**").Append(hunger).AppendLine("**)");
            if (hunger >= 5) sb.AppendLine("**⚠ Зверь в ярости**");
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
