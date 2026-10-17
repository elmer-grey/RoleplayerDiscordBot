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
                // Краткий режим (без draft или без личных данных): показываем
                // каталог чанками, ограниченными и составом, и длиной поля —
                // Discord допускает максимум 1024 символа на поле; 7 записей
                // по ~200 символов легко перерастали лимит (лог 2026-10-14
                // 20:59:12 «Field value length must be less than or equal to 1024»).
                const int MaxFieldValueChars = 1000;
                var itemsList = section.Items.ToList();
                bool firstField = true;
                var sb = new System.Text.StringBuilder();
                void FlushField()
                {
                    if (sb.Length == 0) return;
                    eb.AddField(firstField ? "Список" : "…продолжение", sb.ToString(), inline: false);
                    firstField = false;
                    sb.Clear();
                }
                foreach (var item in itemsList)
                {
                    var line = "• **" + item.Name + "**";
                    if (!string.IsNullOrEmpty(item.Description))
                    {
                        line += " — " + (item.Description.Length > 200
                            ? TruncateAtWord(item.Description, 199) + "…"
                            : item.Description);
                    }
                    // Робастность: одна запись длиннее лимита — жёсткая обрезка.
                    if (line.Length > MaxFieldValueChars)
                        line = line.Substring(0, MaxFieldValueChars - 1) + "…";
                    // Если строка целиком не влезает в текущее поле — закрываем
                    // его и открываем «…продолжение».
                    if (sb.Length > 0 && sb.Length + line.Length + 2 > MaxFieldValueChars)
                        FlushField();
                    sb.AppendLine(line);
                }
                FlushField();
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
