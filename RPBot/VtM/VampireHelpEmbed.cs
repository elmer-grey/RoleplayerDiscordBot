using System;
using System.Collections.Generic;
using System.Linq;
using Discord;

namespace RPBot.VtM
{
    /// <summary>
    /// Строит embed-карточку справки для одной <see cref="VampireHelpSection"/>.
    /// При наличии персонажа подмешивает <c>HelpNotes</c> в первый абзац.
    /// </summary>
    /// <remarks>
    /// <para>Каталожные секции (у <see cref="VampireHelpSection.Items"/> десятки позиций)
    /// не влезают в один embed: Discord ограничивает 25 полей и 6000 символов на
    /// embed, поле — 1024 (баг 2026-10-14: merits_flaws «Field value length ≤ 1024»,
    /// затем «Field count ≤ 25»). Поэтому <see cref="BuildPages"/> жадно раскладывает
    /// пункты по страницам; каждый пункт — отдельное поле (имя = name,
    /// значение = description), так что вспомогательные поля «Список»/«…продолжение»
    /// больше не нужны. Навигация по страницам — кнопками в
    /// <see cref="VampireHelpButtonHandler"/>.</para>
    /// </remarks>
    public static class VampireHelpEmbed
    {
        /// <summary>Бюджет символов полей на страницу (reserve под title/lead/footer).</summary>
        private const int PageBudget = 4800;
        /// <summary>Максимум пунктов на страницу (Discord: ≤ 25 полей, reserve под title).</summary>
        private const int MaxFieldsPerPage = 24;
        /// <summary>Лимит длины значения поля.</summary>
        private const int MaxFieldValueChars = 1020;
        /// <summary>Лимит длины имени поля.</summary>
        private const int MaxFieldNameChars = 250;

        /// <summary>Embed одной секции (с личной подсветкой, если draft != null).</summary>
        /// <param name="pageIndex">Страница каталога 0..CalcPageCount-1; вне диапазона — clamp.</param>
        public static Embed Build(string sectionKey, VampireCharacter? draft = null, int pageIndex = 0)
        {
            var section = ResolveSection(sectionKey);

            string? note = null;
            if (draft?.HelpNotes != null)
            {
                draft.HelpNotes.TryGetValue(section.Key, out note);
            }
            bool hasPersonal = !string.IsNullOrEmpty(note);

            List<List<VampireHelpItem>>? pages = hasPersonal ? null : BuildPages(section);
            int pageCount = pages?.Count ?? 1;
            if (pages != null)
            {
                if (pageIndex < 0) pageIndex = 0;
                if (pageIndex >= pageCount) pageIndex = pageCount - 1;
            }

            var title = pageCount > 1
                ? $"📖 {section.Title} · стр. {pageIndex + 1}/{pageCount}"
                : $"📖 {section.Title}";

            var eb = new EmbedBuilder()
                .WithTitle(title)
                .WithColor(Discord.Color.Purple)
                .WithDescription(string.IsNullOrEmpty(section.Lead)
                    ? (hasPersonal ? note! : "*Раздел пуст.*")
                    : section.Lead);

            if (hasPersonal)
            {
                // Режим «свои значения»: только персональная подборка + короткая
                // подсказка, где взять полный каталог. Пункты каталога не дублируем.
                eb.AddField("Твои значения", VampireEmbeds.TruncateField(note), inline: false);
                if (section.Items != null && section.Items.Count > 0)
                {
                    eb.AddField("📚 Полный список",
                        $"В разделе **{section.Items.Count}** параметров. Откройте `/v_help {section.Key}`.",
                        inline: false);
                }
            }
            else
            {
                // Каталог: каждый пункт — отдельное поле (имя + описание),
                // разбитые по страницам в Discord-лимиты.
                foreach (var item in pages![pageIndex])
                {
                    var name = Truncate(item.Name ?? "", MaxFieldNameChars);
                    var value = string.IsNullOrEmpty(item.Description)
                        ? "—"
                        : TruncateAtWord(item.Description, MaxFieldValueChars - 1);
                    eb.AddField(name, value, inline: false);
                }
            }

            return eb.Build();
        }

        /// <summary>Число страниц каталога для секции (минимум 1, для пустой секции — 1).</summary>
        public static int CalcPageCount(string sectionKey)
        {
            var section = ResolveSection(sectionKey);
            return BuildPages(section).Count;
        }

        /// <summary>
        /// Резолв секции по ключу: сначала общий каталог /v_help, затем боевой
        /// /v_combat_help, затем fallback к первому разделу общего списка.
        /// </summary>
        private static VampireHelpSection ResolveSection(string sectionKey)
            => VampireHelpCatalog.FindSection(sectionKey)
                ?? VampireHelpCombatCatalog.FindSection(sectionKey)
                ?? VampireHelpCatalog.AllSections()[0];

        /// <summary>
        /// Жадно раскладывает пункты секции по страницам так, чтобы каждая
        /// укладывалась в Discord-лимиты: ≤ <see cref="MaxFieldsPerPage"/> полей,
        /// сумма символов имён/значений + длина lead ≤ 6000. Пункт с очень длинным
        /// описанием может занять страницу целиком — это допустимо и безопасно.
        /// </summary>
        internal static List<List<VampireHelpItem>> BuildPages(VampireHelpSection section)
        {
            var items = section.Items?.ToList() ?? new List<VampireHelpItem>();
            var pages = new List<List<VampireHelpItem>>();
            var leadCost = (section.Lead ?? string.Empty).Length;

            var current = new List<VampireHelpItem>();
            int currentCost = 0;
            // Бюджет страницы сжимается, если lead большой.
            int budget = PageBudget - Math.Clamp(leadCost - 1000, 0, PageBudget - 800);

            foreach (var item in items)
            {
                int cost = ItemCost(item);
                if (current.Count >= MaxFieldsPerPage || (current.Count > 0 && currentCost + cost > budget))
                {
                    pages.Add(current);
                    current = new List<VampireHelpItem>();
                    currentCost = 0;
                }
                current.Add(item);
                currentCost += cost;
            }
            if (current.Count > 0 || pages.Count == 0)
            {
                pages.Add(current);
            }
            return pages;
        }

        private static int ItemCost(VampireHelpItem item)
        {
            var name = item.Name ?? string.Empty;
            var value = item.Description ?? string.Empty;
            return name.Length + Math.Min(value.Length, MaxFieldValueChars) + 30;
        }

        /// <summary>Обрезка по слову с «…» на конце.</summary>
        private static string TruncateAtWord(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
                return text;
            var slice = text.Substring(0, maxLength);
            var lastSpace = slice.LastIndexOf(' ');
            if (lastSpace > maxLength * 0.6)
            {
                slice = slice.Substring(0, lastSpace);
            }
            var suffix = slice.EndsWith(".")
                ? ".."
                : "…";
            return slice.TrimEnd() + suffix;
        }

        private static string Truncate(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
                return text;
            return text.Substring(0, maxLength - 1) + "…";
        }
    }
}