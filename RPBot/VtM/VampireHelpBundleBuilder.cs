using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RPBot.VtM;

/// <summary>
/// Строит <c>HelpNotes</c> для <see cref="VampireCharacter"/>:
/// словарь { sectionKey: текстПодсказки } по реальным значениям персонажа.
/// </summary>
/// <remarks>
/// <para>Алгоритм:</para>
/// <list type="number">
/// <item>Для каждой секции каталога собираем только «интересные» пункты —
/// те, что совпадают с выбранным значением (>= 1 для атрибутов/дисциплин/фонов).</item>
/// <item>Пустые секции в bundle не попадают.</item>
/// <item>Итоговый текст под ключом секции сохраняется в
/// <see cref="VampireCharacter.HelpNotes"/> и рендерится через
/// кнопку "ℹ️ Справка" под финальным листом.</item>
/// </list>
/// </remarks>
public static class VampireHelpBundleBuilder
{
    /// <summary>Жёсткий лимит длины Discord-поля embed'а.</summary>
    public const int MaxDiscordFieldLength = 1024;

    /// <summary>
    /// Собрать bundle по персонажу. Возвращает новый словарь
    /// <c>{ sectionKey: text }</c>; пустой, если персонаж null.
    /// </summary>
    public static Dictionary<string, string> Build(VampireCharacter? c)
    {
        var result = new Dictionary<string, string>();
        if (c == null) return result;

        // 1. Архетип / Натура / Маска.
                var archetype = !string.IsNullOrWhiteSpace(c.Archetype)
                    ? VampireHelpArchetypeCatalog.FormatForArchetype(c.Archetype)
                    : "";
                if (!string.IsNullOrEmpty(archetype)
                    || !string.IsNullOrWhiteSpace(c.Nature)
                    || !string.IsNullOrWhiteSpace(c.Demeanor))
                {
                    var sb = new StringBuilder();
                    if (!string.IsNullOrEmpty(archetype))
                    {
                        sb.AppendLine($"• Архетип: **{c.Archetype}**");
                        var entry = VampireHelpArchetypeCatalog.FindByName(c.Archetype);
                        if (entry != null && !string.IsNullOrEmpty(entry.Restore))
                            sb.AppendLine($"    Персонаж восстанавливает пункт Воли {entry.Restore}.");
                    }
                    if (!string.IsNullOrWhiteSpace(c.Nature))
                        sb.AppendLine($"• Натура: **{c.Nature}** — как ведёт себя персонаж.");
                    if (!string.IsNullOrWhiteSpace(c.Demeanor))
                        sb.AppendLine($"• Маска: **{c.Demeanor}** — как выглядит со стороны.");
                    result["archetype"] = Trim(sb);
                }

                var attrLines = BuildAttributeLines(c);
                if (attrLines.Count > 0)
                    result["attributes"] = TrimString("Атрибуты персонажа:\n" + string.Join("\n", attrLines));

                var abilityLines = BuildAbilityLines(c);
                if (abilityLines.Count > 0)
                    result["abilities"] = TrimString("Способности персонажа:\n" + string.Join("\n", abilityLines));

        var disciplineLines = BuildDisciplineLines(c);
        if (disciplineLines.Count > 0)
            result["disciplines"] = TrimString("Дисциплины персонажа:\n" + string.Join("\n", disciplineLines));

        var virtueLines = BuildVirtueLines(c);
        if (virtueLines.Count > 0)
            result["virtues"] = TrimString("Добродетели:\n" + string.Join("\n", virtueLines));

        var bgLines = BuildBackgroundLines(c);
        if (bgLines.Count > 0)
            result["backgrounds"] = TrimString("Фоны / факты:\n" + string.Join("\n", bgLines));

        var mfLines = BuildMeritsFlawsLines(c);
        if (mfLines.Count > 0)
            result["merits_flaws"] = TrimString("Достоинства и недостатки:\n" + string.Join("\n", mfLines));

        if (!string.IsNullOrWhiteSpace(c.Clan))
        {
            var clanItems = VampireHelpClansCatalog.BuildSection().Items;
            // Ключ c.Clan — «Вентру», имя каталога — «Вентру (Ventrue)»:
            // сравниваем часть до скобок, иначе матч не найдётся.
            var hint = clanItems.FirstOrDefault(i =>
                string.Equals(NameBeforeParens(i.Name), NameBeforeParens(c.Clan), System.StringComparison.OrdinalIgnoreCase));
            var desc = hint?.Description ?? "Клановые особенности — см. книгу V20.";
            result["clans"] = $"Клан **{c.Clan}** — {desc}";
        }

        var wlLines = new List<string>();
        // Потолок воли берём из VampireFinishingResolver.ComputeWillpower (V20 стр. 86:
        // Воля = Смелость + бонус freebie, кэп 1..10). Поле c.Willpower помечено
        // [Obsolete] — после Шага 6 оно больше не источник истины.
        var wpMax = VampireFinishingResolver.ComputeWillpower(c);
        if (wpMax > 0)
        {
#pragma warning disable CS0618 // WillpowerPoints — runtime-значение, для листа помечено obsolete.
            wlLines.Add($"• Воля: {wpMax} (текущая: {c.WillpowerPoints})");
#pragma warning restore CS0618
        }
        // Человечность: тоже вычисляем (c.Humanity помечено obsolete, источник истины — ComputeHumanity).
        var hum = VampireFinishingResolver.ComputeHumanity(c);
        if (hum > 0)
            wlLines.Add($"• Человечность: {hum}/10");
        if (wlLines.Count > 0)
            result["willpower_health"] = "Состояние:\n" + string.Join("\n", wlLines);

        // Кровь и ярость (V5): общесистемная механика — испытание Крови есть у
        // любого вампира, а Голод и флаг ярости — персональный статус.
        var hungerClamped = c.Hunger < 0 ? 0 : (c.Hunger > 5 ? 5 : c.Hunger);
        var bloodLines = new List<string> { $"• Голод: {hungerClamped}/5" };
        if (c.InFrenzy)
            bloodLines.Add("• 🔥 Персонаж в голодной ярости — уйдёт при Голоде ≤ 1.");
        bloodLines.Add("• Сдерживание ярости: проверка воли, сложность 4, пул — текущие пункты Воли.");
        result[VampireHelpBloodFrenzyCatalog.SectionKey] =
            "Кровь и ярость:\n" + string.Join("\n", bloodLines);

        return result;
    }

    private static List<string> BuildAttributeLines(VampireCharacter c)
    {
        var lines = new List<string>();
        if (c.AttributesStruct == null) return lines;

        // Группируем по категориям (Физические, Социальные, Ментальные),
        // чтобы подсказки шли под своим параметром, а не сортировались
        // вперемешку (баг 38 — рандомный порядок после рендера).
        var sections = new (string Header, (string Key, string Ru, Func<VampireAttributes, int> Get)[] Specs)[]
        {
            ("**Физические:**",      new (string, string, Func<VampireAttributes, int>)[]
            {
                ("strength",     "Сила",         a => a.Strength),
                ("dexterity",    "Ловкость",     a => a.Dexterity),
                ("stamina",      "Выносливость", a => a.Stamina),
            }),
            ("**Социальные:**",      new (string, string, Func<VampireAttributes, int>)[]
            {
                ("charisma",     "Обаяние",          a => a.Charisma),
                ("manipulation", "Манипуляция",      a => a.Manipulation),
                ("appearance",   "Привлекательность", a => a.Appearance),
            }),
            ("**Ментальные:**",      new (string, string, Func<VampireAttributes, int>)[]
            {
                ("perception",   "Восприятие",   a => a.Perception),
                ("intelligence", "Интеллект",    a => a.Intelligence),
                ("wits",         "Смекалка",     a => a.Wits),
            }),
        };

        foreach (var (header, specs) in sections)
        {
            bool headerAdded = false;
            // Внутри категории сортируем по убыванию значения, чтобы самый
            // прокачанный параметр шёл первым.
            var ordered = specs
                .Select(s => (s, Value: s.Get(c.AttributesStruct)))
                .Where(t => t.Value > 0)
                .OrderByDescending(t => t.Value)
                .ThenBy(t => t.s.Ru);
            foreach (var (spec, value) in ordered)
            {
                if (!headerAdded)
                {
                    lines.Add(header);
                    headerAdded = true;
                }
                lines.Add($"• **{spec.Ru}** — {value}");
                var entry = VampireHelpAttributesCatalog.BuildSection().Items
                    .FirstOrDefault(i => string.Equals(i.Key, spec.Key, System.StringComparison.OrdinalIgnoreCase));
                if (entry?.Levels != null
                    && entry.Levels.TryGetValue(value, out var desc)
                    && !string.IsNullOrEmpty(desc))
                {
                    lines.Add($"    └ {desc}");
                }
            }
            if (headerAdded) lines.Add("");
        }

        return lines;
    }

            private static readonly (string Key, string Ru, Func<VampireAbilities, int> Get, string Category)[] _abilitySpec =
        {
                ("alertness",         "Бдительность",          a => a.Бдительность,           "Таланты"),
                ("athletics",         "Атлетика",              a => a.Атлетика,               "Таланты"),
                ("brawl",             "Драка",                 a => a.Драка,                  "Таланты"),
                ("empathy",           "Эмпатия",               a => a.Эмпатия,                "Таланты"),
                ("expression",        "Красноречие",           a => a.Красноречие,            "Таланты"),
                ("intimidation",      "Запугивание",           a => a.Запугивание,            "Таланты"),
                ("leadership",        "Лидерство",             a => a.Лидерство,              "Таланты"),
                ("streetwise",        "УличноеЧутьё",          a => a.УличноеЧутьё,           "Таланты"),
                ("awareness",         "ШестоеЧувство",         a => a.ШестоеЧувство,          "Таланты"),

                ("animalken",         "ОбращениеСЖивотными",   a => a.ОбращениеСЖивотными,    "Навыки"),
                ("crafts",            "Ремесло",               a => a.Ремесло,                "Навыки"),
                ("drive",             "Вождение",              a => a.Вождение,               "Навыки"),
                ("etiquette",         "Этикет",                a => a.Этикет,                 "Навыки"),
                ("firearms",          "Стрельба",              a => a.Стрельба,               "Навыки"),
                ("larceny",           "Воровство",             a => a.Воровство,              "Навыки"),
                ("martial_arts",      "РукопашныйБой",         _ => 0,                        "Навыки"),
                ("meditation",        "Исполнение",            a => a.Исполнение,             "Навыки"),
                ("melee",             "Фехтование",            a => a.Фехтование,             "Навыки"),
                ("stealth",           "Скрытность",            a => a.Скрытность,             "Навыки"),
                ("survival",          "Выживание",             a => a.Выживание,              "Навыки"),

                ("academics",         "ГуманитарныеНауки",     a => a.ГуманитарныеНауки,      "Знания"),
                ("computer",          "Информатика",           a => a.Информатика,            "Знания"),
                ("finance",           "Финансы",               a => a.Финансы,                "Знания"),
                ("investigation",     "Расследование",         a => a.Расследование,          "Знания"),
                ("law",               "Юриспруденция",         a => a.Юриспруденция,          "Знания"),
                ("medicine",          "Медицина",              a => a.Медицина,               "Знания"),
                ("occult",            "Оккультизм",            a => a.Оккультизм,             "Знания"),
                ("politics",          "Политика",              a => a.Политика,               "Знания"),
                ("science",           "ЕстественныеНауки",     a => a.ЕстественныеНауки,      "Знания"),
                ("technology",        "Электроника",           a => a.Электроника,            "Знания"),
            };

            private static List<string> BuildAbilityLines(VampireCharacter c)
            {
                var lines = new List<string>();
                if (c.AbilitiesStruct == null) return lines;

                // Группируем по категориям (Таланты, Навыки, Знания) — подсказки
                // идут под своим параметром, а не сортируются вперемешку (баг 38).
                string[] categories = { "Таланты", "Навыки", "Знания" };
                foreach (var cat in categories)
                {
                    bool headerAdded = false;
                    var ordered = _abilitySpec
                        .Where(s => s.Category == cat)
                        .Select(s => (s, Value: s.Get(c.AbilitiesStruct)))
                        .Where(t => t.Value > 0)
                        .OrderByDescending(t => t.Value)
                        .ThenBy(t => t.s.Ru);
                    foreach (var (spec, value) in ordered)
                    {
                        if (!headerAdded)
                        {
                            lines.Add($"**{cat}:**");
                            headerAdded = true;
                        }
                        lines.Add($"• **{spec.Ru}** — {value}");
                        var tier = value switch
                        {
                            5 => "Мастер: редкий профессионал.",
                            4 => "Эксперт: признанный специалист.",
                            3 => "Умелец: опытный практик.",
                            2 => "Любитель: базовые навыки.",
                            _ => "Новичок: минимальные навыки.",
                        };
                        lines.Add($"    └ {tier}");
                    }
                    if (headerAdded) lines.Add("");
                }
                return lines;
            }

    private static List<string> BuildDisciplineLines(VampireCharacter c)
    {
        var lines = new List<string>();
        var sources = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
        if (c.Disciplines != null)
            foreach (var kv in c.Disciplines) sources[kv.Key] = kv.Value;
        if (c.FreebieDisciplines != null)
            foreach (var kv in c.FreebieDisciplines)
            {
                sources.TryGetValue(kv.Key, out var cur);
                sources[kv.Key] = cur + kv.Value;
            }

        // Клановые дисциплины (по русскому имени) — для пометки незадействованных.
        var clanDisciplines = VampireParameterCatalog.GetClanDisciplines(c.Clan ?? "");

        foreach (var kv in sources
                                  .Where(x => x.Value > 0)
                                  .OrderByDescending(x => x.Value)
                                  .ThenBy(x => x.Key))
        {
            lines.Add($"• **{kv.Key}** — {kv.Value}");
            // Все закрашенные уровни — разные способности у каждого. Краткое
            // описание каждого, чтобы было видно, что доступно.
            var entry = VampireHelpDisciplinesCatalog.FindByName(kv.Key);
            if (entry?.Levels != null)
            {
                for (int lvl = 1; lvl <= Math.Min(kv.Value, entry.Levels.Count); lvl++)
                {
                    if (entry.Levels.TryGetValue(lvl, out var desc) && !string.IsNullOrEmpty(desc))
                    {
                        // Сокращаем до ~120 символов на строку, чтобы bundle не раздувался.
                        var shortDesc = desc.Length > 140
                            ? desc.Substring(0, 139) + "…"
                            : desc;
                        lines.Add($"    • {shortDesc}");
                    }
                }
            }
        }

        // Незадействованные клановые — краткая пометка (одной строкой на каждую).
        foreach (var clanDisc in clanDisciplines)
        {
            if (sources.TryGetValue(clanDisc, out var v) && v > 0) continue;
            lines.Add($"• **{clanDisc}** — клановое, не взято");
        }
        return lines;
    }

    private static List<string> BuildVirtueLines(VampireCharacter c)
    {
        var lines = new List<string>();
        if (c.Virtues != null)
        {
                var keys = new[] {
                    VampireParameterCatalog.VirtueConscience,
                    VampireParameterCatalog.VirtueSelfControl,
                    VampireParameterCatalog.VirtueCourage,
                };
                foreach (var key in keys)
                {
                    if (c.Virtues.TryGetValue(key, out var v) && v > 0)
                        lines.Add($"• {VirtueRu(key)} — {v}");
                }
            }
            return lines;
        }

    private static List<string> BuildBackgroundLines(VampireCharacter c)
    {
        var lines = new List<string>();
        var sources = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
        if (c.Backgrounds != null)
            foreach (var kv in c.Backgrounds) sources[kv.Key] = kv.Value;
        if (c.FreebieBackgrounds != null)
            foreach (var kv in c.FreebieBackgrounds)
            {
                sources.TryGetValue(kv.Key, out var cur);
                sources[kv.Key] = cur + kv.Value;
            }
        foreach (var kv in sources.Where(x => x.Value > 0)
                                  .OrderByDescending(x => x.Value)
                                  .ThenBy(x => x.Key))
        {
            lines.Add($"• {kv.Key} — {kv.Value}");
            // Только высший заполненный уровень (для атрибутов/фактов/добродетелей).
            var entry = VampireHelpBackgroundsCatalog.FindByRussianName(kv.Key);
            if (entry?.Levels != null
                && entry.Levels.TryGetValue(Math.Min(kv.Value, 5), out var desc)
                && !string.IsNullOrEmpty(desc))
            {
                lines.Add($"    └ {desc}");
            }
            else if (entry != null && !string.IsNullOrEmpty(entry.Description))
            {
                lines.Add($"    └ {entry.Description}");
            }
        }
        return lines;
    }

    private static List<string> BuildMeritsFlawsLines(VampireCharacter c)
    {
        var lines = new List<string>();
        foreach (var kv in c.Merits ?? new Dictionary<string, int>())
            if (kv.Value > 0) lines.Add($"+ {kv.Key} ({kv.Value})");
        foreach (var kv in c.Flaws ?? new Dictionary<string, int>())
        {
            if (kv.Value <= 0) continue;
            var isAutoGenFlaw = VampireMeritsFlawsResolver.AutoWeakBloodFlawName(c) == kv.Key;
            lines.Add($"− {kv.Key} ({kv.Value})" + (isAutoGenFlaw ? " [авто]" : ""));
        }
        return lines;
    }

    private static int ExtractInt(string s)
    {
        var i = s.LastIndexOf("— ", System.StringComparison.Ordinal);
        return i >= 0 && int.TryParse(s.Substring(i + 2).Trim().Split(' ')[0], out var n) ? n : 0;
    }

    private static string VirtueRu(string key)
    {
            // В VampireCharacter.Virtues ключи — русские константы VampireParameterCatalog.
            return key switch
            {
                VampireParameterCatalog.VirtueConscience => "Совесть",
                VampireParameterCatalog.VirtueSelfControl => "Самоконтроль",
                VampireParameterCatalog.VirtueCourage => "Смелость",
                _ => key ?? "",
            };
        }

    private static string TrimString(string s)
    {
        if (s == null) return "";
        if (s.Length <= MaxDiscordFieldLength) return s;
        // Режем по последней границе абзаца (\n\n), чтобы не оставлять
        // «висячий» обрывок вроде "...и.\n\nВ…" — лучше пусть абзац
        // закончится целиком, чем останется начатое слово.
        var hardCut = MaxDiscordFieldLength - 1;
        var softCut = s.LastIndexOf("\n\n", hardCut);
        if (softCut > hardCut / 2) return s.Substring(0, softCut) + "…";
        var lineCut = s.LastIndexOf('\n', hardCut);
        if (lineCut > hardCut / 2) return s.Substring(0, lineCut) + "…";
        return s.Substring(0, hardCut) + "…";
    }

    private static string Trim(StringBuilder sb) => TrimString(sb.ToString());

    private static string NameBeforeParens(string name)
    {
        var idx = name.IndexOf('(');
        return idx >= 0 ? name[..idx].Trim() : name.Trim();
    }
}
