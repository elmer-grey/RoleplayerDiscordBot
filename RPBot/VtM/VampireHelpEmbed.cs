using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Строит embed-карточку справки для одной <see cref="VampireHelpSection"/>.
    /// При наличии персонажа подмешивает <c>HelpNotes</c> в первый абзац.
    /// </summary>
    public static class VampireHelpEmbed
    {
        /// <summary>Embed одной секции (с личной подсветкой, если draft != null).</summary>
        public static Embed Build(string sectionKey, VampireCharacter? draft = null)
        {
            var section = VampireHelpCatalog.FindSection(sectionKey)
                ?? VampireHelpCatalog.AllSections()[0];

            var eb = new EmbedBuilder()
                .WithTitle($"📖 {section.Title}")
                .WithColor(Discord.Color.Purple)
                .WithDescription(string.IsNullOrEmpty(section.Lead)
                    ? (draft?.HelpNotes != null && draft.HelpNotes.TryGetValue(section.Key, out var personal)
                        ? personal
                        : "*Раздел пуст.*")
                    : section.Lead);

            string? note = null;
            if (draft?.HelpNotes != null)
                draft.HelpNotes.TryGetValue(section.Key, out note);
            bool hasPersonal = !string.IsNullOrEmpty(note);

            if (hasPersonal)
            {
                // Режим «свои значения»: только персональная подборка + короткая
                // подсказка, где взять полный список. Полный каталог Items
                // не дублируем — он доступен через /vampire_help.
                eb.AddField("Твои значения", VampireEmbeds.TruncateField(note), inline: false);
                if (section.Items != null && section.Items.Count > 0)
                {
                    eb.AddField("📚 Полный список",
                        $"В разделе **{section.Items.Count}** параметров. Откройте `/vampire_help {section.Key}`.",
                        inline: false);
                }
            }
            else if (section.Items != null && section.Items.Count > 0)
            {
                // Краткий режим (без draft или без личных данных):
                // показываем весь каталог чанками по 7.
                int perField = 7;
                int shown = 0;
                var itemsList = section.Items.ToList();
                while (shown < itemsList.Count)
                {
                    int take = System.Math.Min(perField, itemsList.Count - shown);
                    var chunk = itemsList.GetRange(shown, take);
                    var sb = new System.Text.StringBuilder();
                    foreach (var item in chunk)
                    {
                        sb.Append("• **").Append(item.Name).Append("**");
                        if (!string.IsNullOrEmpty(item.Description))
                        {
                            if (item.Description.Length > 200)
                                sb.Append(" — ").Append(TruncateAtWord(item.Description, 199)).Append("…");
                            else
                                sb.Append(" — ").Append(item.Description);
                        }
                        sb.AppendLine();
                    }
                    eb.AddField(shown == 0 ? "Список" : "…продолжение", sb.ToString(), inline: false);
                    shown += take;
                }
            }

            return eb.Build();
        }

        /// <summary>
        /// Обрезать строку по последнему пробелу, чтобы не рубить слово посередине.
        /// Если пробела в пределах max нет — рубим ровно по max (фолбэк).
        /// </summary>
        private static string TruncateAtWord(string s, int max)
        {
            if (s.Length <= max) return s;
            int cut = s.LastIndexOfAny(new[] { ' ', '\t', '\n', '\r' }, max - 1);
            if (cut <= 0) return s.Substring(0, max);
            return s.Substring(0, cut);
        }
    }
}
