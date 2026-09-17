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

            if (draft?.HelpNotes != null
                && draft.HelpNotes.TryGetValue(section.Key, out var note)
                && !string.IsNullOrEmpty(note))
            {
                eb.AddField("Твои значения", note, inline: false);
            }

            if (section.Items != null && section.Items.Count > 0)
            {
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
                                            sb.Append(" — ").Append(item.Description.Substring(0, 199)).Append("…");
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
    }
}
