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
    /// <item><c>vtm_help:nav:&lt;key&gt;</c> — переход к соседней секции.</item>
    /// <item><c>vtm_help:page:&lt;key&gt;/&lt;pageIndex&gt;</c> — страница каталога.</item>
    /// </list>
    /// <para>Это независимые от VampireSheetComponents id, поэтому
    /// handler регистрируется отдельно в Program.cs.</para>
    /// </remarks>
    public static class VampireHelpComponents
    {
        public const string Prefix = "vtm_help";
        /// <summary>Префикс кнопок/меню боевой справки (/<c>v_combat_help</c>).</summary>
        public const string CombatPrefix = "vtm_chelp";
        public const string ActionClose = "close";
        public const string ActionPage = "page";

        /// <summary>Собрать ActionRow, в котором SelectMenu со списком разделов справки.</summary>
        public static ActionRowComponent BuildSectionMenuRow(
            string currentKey,
            IReadOnlyList<VampireHelpSection>? sections = null,
            string? prefix = null)
        {
            return new ActionRowBuilder().WithSelectMenu(BuildMenuBuilder(currentKey, sections, prefix)).Build();
        }

        /// <summary>Собрать SelectMenuBuilder с разделами справки.</summary>
        public static SelectMenuBuilder BuildMenuBuilder(
            string currentKey,
            IReadOnlyList<VampireHelpSection>? sections = null,
            string? prefix = null)
        {
            var effectivePrefix = prefix ?? Prefix;
            var effectiveSections = sections ?? VampireHelpCatalog.AllSections();
            var builder = new SelectMenuBuilder()
                .WithPlaceholder("Раздел справки")
                .WithCustomId($"{effectivePrefix}:select");

            foreach (var section in effectiveSections)
            {
                var description = string.IsNullOrEmpty(section.Topic)
                    ? section.Title
                    : section.Topic;
                builder.AddOption(
                    label: Truncate(section.Title, 100),
                    description: Truncate(description, 100),
                    value: $"{effectivePrefix}:{section.Key}",
                    isDefault: string.Equals(section.Key, currentKey, System.StringComparison.OrdinalIgnoreCase));
            }
            return builder;
        }

        /// <summary>Кнопки под справкой: ◀ / ▶ (если есть соседние секции) + «Закрыть».</summary>
        public static MessageComponent BuildNavigationRow(
            string currentKey,
            IReadOnlyList<VampireHelpSection>? sections = null,
            string? prefix = null)
        {
            var effectiveSections = sections ?? VampireHelpCatalog.AllSections();
            var effectivePrefix = prefix ?? Prefix;
            int idx = IndexOf(effectiveSections, currentKey);
            bool hasPrev = idx > 0;
            bool hasNext = idx >= 0 && idx < effectiveSections.Count - 1;

            var cb = new ComponentBuilder();
            // Не добавляем prev/next если их нет — это вызывает
            // COMPONENT_CUSTOM_ID_DUPLICATED (две disabled-кнопки получили бы
            // одинаковый customId при sections.Count == 1).
            if (hasPrev)
                cb.WithButton("◀ Назад",
                    BuildNavId(effectivePrefix, effectiveSections[idx - 1].Key),
                    ButtonStyle.Secondary);
            if (hasNext)
                cb.WithButton("Вперёд ▶",
                    BuildNavId(effectivePrefix, effectiveSections[idx + 1].Key),
                    ButtonStyle.Secondary);

            cb.WithButton("Закрыть",
                $"{effectivePrefix}:{ActionClose}",
                ButtonStyle.Danger);

            return cb.Build();
        }

        /// <summary>
        /// Полный оверлей под справкой (страница 0 по умолчанию). Используется в местах,
        /// где справка публикуется отдельным сообщением в DM/канале.
        /// </summary>
        public static MessageComponent BuildHelpOverlay(
            string currentKey,
            IReadOnlyList<VampireHelpSection>? sections = null,
            string? prefix = null)
            => BuildFullOverlay(currentKey, 0, VampireHelpEmbed.CalcPageCount(currentKey), sections, prefix);

        /// <summary>CustomId кнопки навигации: <c>vtm_help:nav:&lt;key&gt;</c>.</summary>
        public static string BuildNavId(string sectionKey)
            => $"{Prefix}:nav:{sectionKey}";

        /// <summary>CustomId кнопки навигации с явным префиксом контекста.</summary>
        public static string BuildNavId(string prefix, string sectionKey)
            => $"{prefix}:nav:{sectionKey}";

        /// <summary>CustomId кнопки страницы: <c>vtm_help:page:&lt;key&gt;/&lt;pageIndex&gt;</c>.</summary>
        public static string BuildPageId(string sectionKey, int pageIndex)
            => $"{Prefix}:{ActionPage}:{sectionKey}/{pageIndex}";

        /// <summary>CustomId кнопки страницы с явным префиксом контекста.</summary>
        public static string BuildPageId(string prefix, string sectionKey, int pageIndex)
            => $"{prefix}:{ActionPage}:{sectionKey}/{pageIndex}";

        /// <summary>
        /// Полный набор рядов под справкой: SelectMenu разделов + ◀/▶ по секциям +
        /// (если pageCount &gt; 1) ряд страниц «◀ | n/m | ▶» + «Закрыть».
        /// Список секций и префикс customId параметризуются: общий /v_help
        /// (<see cref="Prefix"/>) и боевая /v_combat_help (<see cref="CombatPrefix"/>)
        /// перебирают свои каталоги.
        /// </summary>
        public static MessageComponent BuildFullOverlay(
            string currentKey,
            int pageIndex,
            int pageCount,
            IReadOnlyList<VampireHelpSection>? sections = null,
            string? prefix = null)
        {
            var effectiveSections = sections ?? VampireHelpCatalog.AllSections();
            var effectivePrefix = prefix ?? Prefix;
            var cb = new ComponentBuilder()
                .WithSelectMenu(BuildMenuBuilder(currentKey, effectiveSections, effectivePrefix));

            int idx = IndexOf(effectiveSections, currentKey);
            bool hasPrev = idx > 0;
            bool hasNext = idx >= 0 && idx < effectiveSections.Count - 1;

            // Не добавляем prev/next если их нет — фикс COMPONENT_CUSTOM_ID_DUPLICATED.
            if (hasPrev)
                cb.WithButton("◀ Назад",
                    BuildNavId(effectivePrefix, effectiveSections[idx - 1].Key),
                    ButtonStyle.Secondary);
            if (hasNext)
                cb.WithButton("Вперёд ▶",
                    BuildNavId(effectivePrefix, effectiveSections[idx + 1].Key),
                    ButtonStyle.Secondary);

            cb.WithButton("Закрыть",
                $"{effectivePrefix}:{ActionClose}",
                ButtonStyle.Danger);

            if (pageCount > 1)
            {
                var pageRow = new ActionRowBuilder();
                if (pageIndex > 0)
                    pageRow.WithButton("◀",
                        BuildPageId(effectivePrefix, currentKey, pageIndex - 1),
                        ButtonStyle.Secondary);
                pageRow.WithButton($"Стр. {pageIndex + 1} из {pageCount}",
                    BuildPageId(effectivePrefix, currentKey, pageIndex),
                    ButtonStyle.Secondary,
                    disabled: true);
                if (pageIndex < pageCount - 1)
                    pageRow.WithButton("▶",
                        BuildPageId(effectivePrefix, currentKey, pageIndex + 1),
                        ButtonStyle.Secondary);
                cb.AddRow(pageRow);
            }

            return cb.Build();
        }

        /// <summary>
        /// Распарсить customId страницы <c>vtm_help:page:&lt;key&gt;/&lt;pageIndex&gt;</c>.
        /// </summary>
        public static bool TryParsePage(string sectionArg, out string sectionKey, out int pageIndex)
        {
            sectionKey = sectionArg ?? "";
            pageIndex = 0;
            var slash = sectionKey.LastIndexOf('/');
            if (slash <= 0 || slash >= sectionKey.Length - 1)
                return false;
            if (!int.TryParse(sectionKey.Substring(slash + 1), out pageIndex))
                return false;
            sectionKey = sectionKey.Substring(0, slash);
            return pageIndex >= 0;
        }

        /// <summary>Попробовать распарсить customId кнопки/меню справки.</summary>
        public static bool TryParse(string customId, out string action, out string sectionKey)
            => TryParsePrefix(customId, out _, out action, out sectionKey);

        /// <summary>
        /// Распарсить customId с явным распознаванием префикса: общий
        /// <c>vtm_help:*</c> или боевой <c>vtm_chelp:*</c>.
        /// </summary>
        public static bool TryParsePrefix(
            string customId, out string prefix, out string action, out string sectionKey)
        {
            prefix = "";
            action = "";
            sectionKey = "";
            if (string.IsNullOrEmpty(customId))
                return false;
            if (customId.StartsWith(CombatPrefix + ":"))
            {
                prefix = CombatPrefix;
            }
            else if (!customId.StartsWith(Prefix + ":"))
            {
                return false;
            }
            else
            {
                prefix = Prefix;
            }
            var rest = customId.Substring((prefix + ":").Length);
            var parts = rest.Split(new[] { ':' }, 2);
            action = parts[0];
            if (parts.Length > 1) sectionKey = parts[1];
            return true;
        }

        /// <summary>Это customId нашего хелпа (общего или боевого)?</summary>
        public static bool IsOurButton(string customId)
            => !string.IsNullOrEmpty(customId)
                && (customId.StartsWith(Prefix + ":") || customId.StartsWith(CombatPrefix + ":"));

        /// <summary>Это customId кнопок/меню боевой справки?</summary>
        public static bool IsCombatButton(string customId)
            => !string.IsNullOrEmpty(customId) && customId.StartsWith(CombatPrefix + ":");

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
