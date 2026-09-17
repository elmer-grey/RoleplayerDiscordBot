using System.Collections.Generic;
using System.Linq;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Кнопки и SelectMenu под сообщением-справкой VtM (пагинация разделов).
    /// </summary>
    /// <remarks>
    /// <para>CustomId формат:</para>
    /// <list type="bullet">
    /// <item><c>vtm_help:&lt;key&gt;</c> для SelectMenu
    /// (выбор конкретной секции).</item>
    /// <item><c>vtm_help:close</c> — кнопка «Закрыть».</item>
    /// </list>
    /// <para>Это независимые от VampireSheetComponents id, поэтому
    /// handler регистрируется отдельно в Program.cs.</para>
    /// </remarks>
    public static class VampireHelpComponents
    {
        public const string Prefix = "vtm_help";
        public const string ActionClose = "close";

        /// <summary>Собрать ActionRow, в котором SelectMenu со списком разделов справки.</summary>
                public static ActionRowComponent BuildSectionMenuRow(string currentKey)
        {
                    return new ActionRowBuilder().WithSelectMenu(BuildMenuBuilder(currentKey)).Build();
                }

                /// <summary>Собрать SelectMenuBuilder с разделами справки.</summary>
                public static SelectMenuBuilder BuildMenuBuilder(string currentKey)
                {
                    var builder = new SelectMenuBuilder()
                        .WithPlaceholder("Раздел справки")
                        .WithCustomId($"{Prefix}:select");

                    foreach (var section in VampireHelpCatalog.AllSections())
                    {
                        var description = string.IsNullOrEmpty(section.Topic)
                            ? section.Title
                            : section.Topic;
                        builder.AddOption(
                            label: Truncate(section.Title, 100),
                            description: Truncate(description, 100),
                            value: $"{Prefix}:{section.Key}",
                            isDefault: string.Equals(section.Key, currentKey, System.StringComparison.OrdinalIgnoreCase));
                    }
                    return builder;
                }

        /// <summary>Кнопки под справкой: ◀ / ▶ (если есть соседние секции) + «Закрыть».</summary>
        public static MessageComponent BuildNavigationRow(string currentKey)
        {
            var sections = VampireHelpCatalog.AllSections();
            int idx = IndexOf(sections, currentKey);
            bool hasPrev = idx > 0;
            bool hasNext = idx >= 0 && idx < sections.Count - 1;

            var cb = new ComponentBuilder();
            if (hasPrev)
                cb.WithButton("◀ Назад",
                    BuildNavId(sections[idx - 1].Key),
                    ButtonStyle.Secondary, disabled: false);
            else
                cb.WithButton("◀ Назад",
                    BuildNavId(sections[0].Key),
                    ButtonStyle.Secondary, disabled: true);

            if (hasNext)
                cb.WithButton("Вперёд ▶",
                    BuildNavId(sections[idx + 1].Key),
                    ButtonStyle.Secondary, disabled: false);
            else
                cb.WithButton("Вперёд ▶",
                    BuildNavId(sections[idx].Key),
                    ButtonStyle.Secondary, disabled: true);

            cb.WithButton("Закрыть",
                $"{Prefix}:{ActionClose}",
                ButtonStyle.Danger);

            return cb.Build();
        }

        /// <summary>CustomId кнопки навигации: <c>vtm_help:nav:&lt;key&gt;</c>.</summary>
        public static string BuildNavId(string sectionKey)
            => $"{Prefix}:nav:{sectionKey}";

        /// <summary>Попробовать распарсить customId кнопки/меню справки.</summary>
        public static bool TryParse(string customId, out string action, out string sectionKey)
        {
            action = "";
            sectionKey = "";
            if (string.IsNullOrEmpty(customId) || !customId.StartsWith(Prefix + ":"))
                return false;
            var rest = customId.Substring((Prefix + ":").Length);
            var parts = rest.Split(new[] { ':' }, 2);
            action = parts[0];
            if (parts.Length > 1) sectionKey = parts[1];
            return true;
        }

        /// <summary>Это customId нашего хелпа?</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(Prefix + ":");

        private static int IndexOf(IReadOnlyList<VampireHelpSection> sections, string key)
        {
            for (int i = 0; i < sections.Count; i++)
                if (string.Equals(sections[i].Key, key, System.StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}
