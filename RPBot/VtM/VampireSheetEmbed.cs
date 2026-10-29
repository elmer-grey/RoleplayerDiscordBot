using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Discord;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Чистый конструктор embed'а листа персонажа по VtM V20 Anniversary, стр. 82.
/// </summary>
/// <remarks>
/// <para>Структура листа (как на официальной странице персонажа V20):</para>
/// <list type="bullet">
/// <item>Заголовок: имя персонажа + аватар thumbnail; в footer — V20 стр. 82.</item>
/// <item>Description: краткое Bio.</item>
/// <item>Шапка V20: Хроника / Натура / Маска / Амплуа / Клан / Поколение / Сир.</item>
/// <item>Характеристики (9 шт) — один центрированный блок, три колонки inline
/// (Физические / Социальные / Ментальные).</item>
/// <item>Способности (30 шт) — один центрированный блок, три колонки inline
/// (Таланты / Навыки / Знания). При value ≥ 4 показывается специализация в скобках.</item>
/// <item>Преимущества — один центрированный блок, три колонки inline
/// (Дисциплины / Факты биографии / Добродетели с 5 ячейками).</item>
/// <item>Нижний ряд, 3 колонки inline:
/// <list type="number">
/// <item>Достоинства и Недостатки (Merits + Flaws с ценами).</item>
/// <item>Человечность / Воля / Голод (+ Кровь).</item>
/// <item>Здоровье (V20 стр. 82, штраф по таблице) / Изъян / Опыт.</item>
/// </list>
/// </item>
/// </list>
/// <para>Источник истины для имён параметров — <see cref="VampireParameterCatalog"/>.</para>
/// </remarks>
public static class VampireSheetEmbed
{
    private const string DotFilled = "●";
    private const string DotEmpty = "○";

    /// <summary>Имя поля «Здоровье» в embed'е (используется в тестах и UI-коде).</summary>
    public const string HealthFieldName = "**Здоровье**";

    /// <summary>Имя поля «Опыт» в embed'е (используется в тестах и UI-коде).</summary>
    public const string ExperienceFieldName = "**Опыт**";

    /// <summary>Цвет рамки embed'а по умолчанию (тёмно-красный, в тон VtM).</summary>
    public static readonly Color DefaultColor = new Color(0x8B0000);

    /// <summary>
    /// Собрать embed листа персонажа.
    /// </summary>
    /// <param name="character">Персонаж. Не должен быть <c>null</c>.</param>
    /// <returns>Готовый Discord <see cref="Embed"/>.</returns>
    public static Embed Build(VampireCharacter character)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));

        var eb = new EmbedBuilder
        {
            Title = string.IsNullOrWhiteSpace(character.CharacterName)
                ? "Безымянный вампир"
                : character.CharacterName,
            Color = DefaultColor,
        };

        // Bio НЕ выводится в основном листе — место нужно под важные данные.
        // Полное описание с фото показывается отдельным embed'ом по кнопке «Описание»:
        // см. <see cref="VampireDescriptionEmbed"/>.

        // В основном листе аватар НЕ показываем — он «съедает» ширину embed
                // (Discord сжимает текстовые блоки до узкой колонки справа от картинки).
                // Полное описание с фото показывается отдельным embed'ом по кнопке
                // «Описание» (см. <see cref="VampireDescriptionEmbed"/>).

        eb.Author = new EmbedAuthorBuilder
        {
            Name = string.IsNullOrEmpty(character.PlayerName)
                ? "Игрок не указан"
                : character.PlayerName
        };

        // Шапка листа — три inline-колонки (V20 стр. 82, блок «Идентификация»).
                // Колонка 1: имя персонажа + игрок + хроника.
                // Колонка 2: натура, маска, амплуа.
                // Колонка 3: клан, поколение, сир.
                // Если все поля в колонке пустые — колонку не добавляем, чтобы не
                // оставлять пустые inline-блоки. Но Discord требует минимум 1 символ
                // в Value, поэтому добавляем ZWSP при необходимости.
                var col1 = BuildHeaderColumn1(character);
                var col2 = BuildHeaderColumn2(character);
                var col3 = BuildHeaderColumn3(character);
                if (col1 != null)
                    eb.AddField(col1);
                if (col2 != null)
                    eb.AddField(col2);
                if (col3 != null)
                    eb.AddField(col3);

        // Характеристики — full-width заголовок секции, затем три inline-колонки
        // (Физ / Соц / Мент). Заголовки групп живут внутри Name колонок
        // («**Физические:**»), а тела — в Value.
        // Value — ZWSP (zero-width space), чтобы пройти валидацию
        // Discord (минимум 1 не-whitespace символ). \u200B не whitespace,
        // не пустой, не null. Визуально не виден, не даёт лишней
        // строки внутри блока (в отличие от «\n» или « »).
        // Перед каждой full-width секцией (кроме «Идентификация»)
        // ставится AddSectionBreak — full-width поле Name=ZWSP, Value=ZWSP,
        // которое даёт 1 видимую пустую строку между блоками. Без него
        // заголовок «прилипает» к последнему значению предыдущего блока.
        AddSectionBreak(eb);
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Характеристики**",
            Value = "\u200B",
            IsInline = false,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Физические:**",
            Value = BuildCharacteristicColumnBody(character, VampireParameterCatalog.Physical),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Социальные:**",
            Value = BuildCharacteristicColumnBody(character, VampireParameterCatalog.Social),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Ментальные:**",
            Value = BuildCharacteristicColumnBody(character, VampireParameterCatalog.Mental),
            IsInline = true,
        });

        // Способности — full-width заголовок, затем три inline-колонки
        // (Таланты / Навыки / Знания) со специализациями при value ≥ 4.
        // Заголовки групп выводятся внутри Name колонок («**Таланты:**»).
        AddSectionBreak(eb);
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Способности**",
            Value = "\u200B",
            IsInline = false,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = $"**{GroupNameForAbilities(VampireParameterCatalog.Talents)}:**",
            Value = VampireEmbeds.TruncateField(BuildAbilityColumnBody(character, VampireParameterCatalog.Talents)),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = $"**{GroupNameForAbilities(VampireParameterCatalog.Skills)}:**",
            Value = VampireEmbeds.TruncateField(BuildAbilityColumnBody(character, VampireParameterCatalog.Skills)),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = $"**{GroupNameForAbilities(VampireParameterCatalog.Knowledges)}:**",
            Value = VampireEmbeds.TruncateField(BuildAbilityColumnBody(character, VampireParameterCatalog.Knowledges)),
            IsInline = true,
        });

        // Преимущества — full-width заголовок, затем три inline-колонки
        // (Дисциплины / Факты биографии / Добродетели). Заголовки групп — в Name.
        AddSectionBreak(eb);
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Преимущества**",
            Value = "\u200B",
            IsInline = false,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Дисциплины:**",
            Value = VampireEmbeds.TruncateField(BuildAdvantagesColumnBody(character)),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Факты биографии:**",
            Value = VampireEmbeds.TruncateField(BuildBackgroundsColumnBody(character)),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Добродетели:**",
            Value = VampireEmbeds.TruncateField(BuildVirtuesColumnBody(character)),
            IsInline = true,
        });

        // Нижний ряд: четыре inline-колонки. Объединяем их общим full-width
        // заголовком «Дополнительно», чтобы шапки колонок не «слипались»
        // с шапками секции «Преимущества» выше.
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Дополнительно**",
            Value = "\u200B",
            IsInline = false,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Достоинства и недостатки**",
            Value = VampireEmbeds.TruncateField(BuildMeritsFlawsBlock(character)),
            IsInline = true,
        });
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "**Суть**",
            Value = BuildEssenceBlock(character),
            IsInline = true,
        });
        // Блок «Мораль» из основного embed листа убран — пользователь ожидает
        // видеть его отдельным DM-блоком (как Воля/Здоровье), а не столбцом.
        // Кнопка «Мораль» в листе тогглит отдельный блок под листом.
                eb.AddField(new EmbedFieldBuilder
                {
                    Name = HealthFieldName,
                    Value = (character.Health != null
                        ? BuildHealthTableV20(character.Health)
                        : BuildHealthTableV20(new HealthState(VampireFinishingResolver.HealthTrackSize)))
                        + (string.IsNullOrWhiteSpace(character.Weakness)
                            ? ""
                            : "\n\n**Изъян:** " + character.Weakness),
                    IsInline = true,
                });

        // Опыт — отдельный full-width блок под здоровьем.
        eb.AddField(new EmbedFieldBuilder
        {
            Name = ExperienceFieldName,
            Value = $"{character.ExperienceCurrent} / {character.ExperienceTotal}",
            IsInline = false,
        });

        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Лист персонажа по VtM V20 Anniversary, стр. 82 · /v_show",
        };

        return eb.Build();
    }

    // ─── Блоки ────────────────────────────────────────────────────────────

    /// <summary>
    /// Добавить между секциями листа «разделитель» — ZWSP в Name и Value.
    /// Discord рендерит это как одну пустую строку (визуальный enter
    /// между блоками). Value не должен быть полностью пустым/whitespace —
    /// иначе Discord.Net бросает ArgumentException. Один ZWSP — минимум,
    /// который проходит валидацию и при этом невидим в Discord.
    /// </summary>
    private static void AddSectionBreak(EmbedBuilder eb)
    {
        eb.AddField(new EmbedFieldBuilder
        {
            Name = "\u200B",
            Value = "\u200B",
            IsInline = false,
        });
    }

    // ─── Шапка листа: три inline-колонки (V20 стр. 82, «Идентификация») ──
        //
        // Колонка 1: имя + игрок + хроника
        // Колонка 2: натура + маска + амплуа
        // Колонка 3: клан + поколение + сир
        //
        // Возвращаем null, если в колонке нет ни одного непустого значения — Discord
        // сам разнесёт оставшиеся колонки, без пустых inline-блоков.

        private static EmbedFieldBuilder? BuildHeaderColumn1(VampireCharacter c)
        {
            var lines = new List<string>();
            // Имя персонажа как заголовок (жирный), чтобы сразу видно.
            var name = string.IsNullOrWhiteSpace(c.CharacterName) ? "Безымянный вампир" : c.CharacterName;
            lines.Add($"**Имя:** {name}");
            // Игрок: всегда показываем, даже если PlayerName пустой —
            // тогда будет «(не указан)», потому что имя игрока критично для листа.
            lines.Add(string.IsNullOrWhiteSpace(c.PlayerName)
                ? "**Игрок:** _(не указан)_"
                : $"**Игрок:** {DiscordMarkdown.EscapeText(c.PlayerName)}");
            if (!string.IsNullOrWhiteSpace(c.Chronicle))
                lines.Add($"**Хроника:** {c.Chronicle}");
            return MakeInlineField(string.IsNullOrWhiteSpace(c.CharacterName) ? "\u200B" : null, lines);
        }

        private static EmbedFieldBuilder? BuildHeaderColumn2(VampireCharacter c)
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(c.Nature))
                lines.Add($"**Натура:** {c.Nature}");
            if (!string.IsNullOrWhiteSpace(c.Demeanor))
                lines.Add($"**Маска:** {c.Demeanor}");
            if (!string.IsNullOrWhiteSpace(c.Concept))
                lines.Add($"**Амплуа:** {c.Concept}");
            if (lines.Count == 0) return null;
            return MakeInlineField(null, lines);
        }

        private static EmbedFieldBuilder? BuildHeaderColumn3(VampireCharacter c)
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(c.Clan))
            {
                var clanLine = new StringBuilder("**Клан:** ").Append(c.Clan);
                if (c.Generation > 0 && c.Generation != 13) // 13 = default новообращённого, не показываем без клана
                    clanLine.Append($" ({c.Generation}-е поколение)");
                lines.Add(clanLine.ToString());
            }
            else if (c.Generation > 0 && c.Generation != 13)
            {
                // Клан не задан, но поколение задано — показываем только поколение.
                lines.Add($"**Поколение:** {c.Generation}-е");
            }
            if (!string.IsNullOrWhiteSpace(c.Sire))
                lines.Add($"**Сир:** {c.Sire}");
            if (lines.Count == 0) return null;
            return MakeInlineField(null, lines);
        }

        private static EmbedFieldBuilder MakeInlineField(string? name, List<string> bodyLines)
        {
            var field = new EmbedFieldBuilder
            {
                Value = string.Join("\n", bodyLines),
                IsInline = true,
            };
            // Если name не задан — ставим ZWSP (U+200B), потому что
            // Discord.NET кидает NullReferenceException в EmbedBuilder.Length,
            // когда хотя бы у одного поля Name == null. ZWSP визуально
            // невидим, но Name.Length > 0, и валидация Discord проходит.
            field.Name = name ?? "\u200B";
            return field;
        }

    /// <summary>Тело колонки «Характеристики» для одной группы (Физ / Соц / Мент) — без заголовка группы. Используется в листе тремя inline-колонками; заголовок группы вынесен в Name поля.</summary>
    public static string BuildCharacteristicColumnBody(VampireCharacter c, IReadOnlyList<string> names)
    {
        var sb = new StringBuilder();
        foreach (var name in names)
        {
            int value = c.GetAttributeValue(name);
            sb.Append("`").Append(PadRight(name, 13)).Append("` ");
            // Привлекательность у Носферату/Самеди зачёркнута изъяном клана (всегда 0).
            if (name == "Привлекательность"
                && VampireParameterCatalog.NormalizeClan(c.Clan) is "Носферату" or "Последователи Сета")
            {
                sb.Append("̶○̶○̶○̶○̶○̶ (зачёркнуто изъяном)");
            }
            else
            {
                int dots = Math.Min(value, 5);
                string dotsStr = DotsString(dots, 5);
                if (dots >= 4
                    && c.Specializations != null
                    && c.Specializations.TryGetValue(name, out var spec)
                    && !string.IsNullOrWhiteSpace(spec))
                {
                    sb.Append(dotsStr).Append(" (").Append(spec).Append(')');
                }
                else
                {
                    sb.Append(dotsStr);
                }
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>Полная колонка «Характеристики» (с заголовком). Сохранено для обратной совместимости и тестов.</summary>
    public static string BuildCharacteristicColumn(VampireCharacter c, IReadOnlyList<string> names, string title)
    {
        var sb = new StringBuilder();
        sb.Append("**").Append(title).AppendLine(":**");
        sb.Append(BuildCharacteristicColumnBody(c, names));
        return sb.ToString();
    }

    /// <summary>Тело столбца способностей (Таланты / Навыки / Знания) со специализациями при value ≥ 4. Без заголовка группы.</summary>
    public static string BuildAbilityColumnBody(VampireCharacter c, IReadOnlyList<string> names)
    {
        var sb = new StringBuilder();
        foreach (var name in names)
        {
            int value = c.GetAbilityValue(name);
            sb.Append("`").Append(PadRight(name, 13)).Append("` ");
            int dots = Math.Min(value, 5);
            string dotsStr = DotsString(dots, 5);
            if (dots >= 4
                && c.Specializations != null
                && c.Specializations.TryGetValue(name, out var spec)
                && !string.IsNullOrWhiteSpace(spec))
            {
                sb.Append(dotsStr).Append(" (").Append(spec).Append(')');
            }
            else
            {
                sb.Append(dotsStr);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>Полный столбец способностей (с заголовком). Сохранено для обратной совместимости и тестов.</summary>
    public static string BuildAbilityColumn(VampireCharacter c, IReadOnlyList<string> names)
    {
        var sb = new StringBuilder();
        string groupName = GroupNameForAbilities(names);
        if (!string.IsNullOrEmpty(groupName))
            sb.Append("**").Append(groupName).AppendLine(":**");
        sb.Append(BuildAbilityColumnBody(c, names));
        return sb.ToString();
    }

    /// <summary>Тело колонки «Дисциплины» (до 6 строк). Без заголовка группы.</summary>
    public static string BuildAdvantagesColumnBody(VampireCharacter c)
    {
        var sb = new StringBuilder();
        // Собираем объединённое множество имён: Шаг 4.1 + freebie.
        var names = new SortedSet<string>(StringComparer.Ordinal);
        if (c.Disciplines != null) foreach (var k in c.Disciplines.Keys) names.Add(k);
        if (c.FreebieDisciplines != null) foreach (var k in c.FreebieDisciplines.Keys) names.Add(k);
        if (names.Count > 0)
        {
            int shown = 0;
            foreach (var name in names)
            {
                if (shown >= 6) break;
                int value = VampireAdvantagesResolver.GetDisciplineValue(c, name);
                sb.Append("`").Append(PadRight(name, 13)).Append("` ");
                sb.AppendLine(DotsString(Math.Clamp(value, 0, 5), 5));
                shown++;
            }
        }
        else
        {
            sb.AppendLine("`—`");
        }
        return sb.ToString();
    }

    /// <summary>Полная колонка «Дисциплины» (с заголовком). Сохранено для обратной совместимости и тестов.</summary>
    public static string BuildAdvantagesColumn(VampireCharacter c)
    {
        var sb = new StringBuilder();
        sb.AppendLine("**Дисциплины:**");
        sb.Append(BuildAdvantagesColumnBody(c));
        return sb.ToString();
    }

    /// <summary>Тело колонки «Факты биографии» (Backgrounds) — до 6 строк. Без заголовка группы.</summary>
    public static string BuildBackgroundsColumnBody(VampireCharacter c)
    {
        var sb = new StringBuilder();
        // Собираем объединённое множество имён: Шаг 4.2 + freebie.
        var names = new SortedSet<string>(StringComparer.Ordinal);
        if (c.Backgrounds != null) foreach (var k in c.Backgrounds.Keys) names.Add(k);
        if (c.FreebieBackgrounds != null) foreach (var k in c.FreebieBackgrounds.Keys) names.Add(k);
        if (names.Count > 0)
        {
            int shown = 0;
            foreach (var name in names)
            {
                if (shown >= 6) break;
                int rank = Math.Clamp(VampireAdvantagesResolver.GetBackgroundRank(c, name), 1, 5);
                sb.Append("• `").Append(name).Append("` ").Append(DotsString(rank, 5)).AppendLine();
                shown++;
            }
        }
        else
        {
            sb.AppendLine("`—`");
        }
        return sb.ToString();
    }

    /// <summary>Полная колонка «Факты биографии» (с заголовком). Сохранено для обратной совместимости и тестов.</summary>
    public static string BuildBackgroundsColumn(VampireCharacter c)
    {
        var sb = new StringBuilder();
        sb.AppendLine("**Факты биографии:**");
        sb.Append(BuildBackgroundsColumnBody(c));
        return sb.ToString();
    }

    /// <summary>Тело колонки «Добродетели»: Совесть, Самоконтроль, Смелость — по 5 ячеек. Без заголовка.</summary>
    /// <remarks>Альтернативы Путей (Решимость/Инстинкты) в отображении убраны;
    /// значение по-прежнему берётся как max(Primary, Alt).</remarks>
    public static string BuildVirtuesColumnBody(VampireCharacter c)
    {
        var sb = new StringBuilder();
        foreach (var slot in VirtueSlots)
        {
            int value = 0;
            if (c.Virtues != null)
            {
                if (c.Virtues.TryGetValue(slot.Primary, out var p)) value = Math.Max(value, p);
                if (!string.IsNullOrEmpty(slot.Alt) && c.Virtues.TryGetValue(slot.Alt, out var a)) value = Math.Max(value, a);
            }
            // Имя без альтернативы («Совесть/Решимость» — имена для вставших
            // на Путь, Пути в модуле нет). Паддинг 18 → 12: длинная метка
            // заставляла точки уезжать на следующую строку узкой inline-колонки.
            sb.Append("`").Append(PadRight(slot.Primary, 12)).Append("` ");
            // M8: для неинициализированных добродетелей (value=0) показываем
            // «—» вместо «○○○○○». Пустые точки визуально читаются как
            // «персонаж имеет 0/5», хотя по факту поле ещё не заполнено
            // визардом. Это вводило игроков в заблуждение.
            string valueStr = value <= 0 ? "—" : DotsString(Math.Clamp(value, 0, 5), 5);
            sb.AppendLine(valueStr);
        }
        return sb.ToString();
    }

    /// <summary>Полная колонка «Добродетели» (с заголовком). Сохранено для обратной совместимости и тестов.</summary>
    public static string BuildVirtuesColumn(VampireCharacter c)
    {
        var sb = new StringBuilder();
        sb.AppendLine("**Добродетели:**");
        sb.Append(BuildVirtuesColumnBody(c));
        return sb.ToString();
    }

    private static readonly IReadOnlyList<(string Primary, string Alt)> VirtueSlots = new[]
    {
        ("Совесть", "Решимость"),
        ("Самоконтроль", "Инстинкты"),
        ("Смелость", ""),
    };

    /// <summary>Колонка «Достоинства и недостатки» — Merits + Flaws с ценами.</summary>
    public static string BuildMeritsFlawsBlock(VampireCharacter c)
    {
        var sb = new StringBuilder();
        bool hasMerits = c.Merits != null && c.Merits.Count > 0;
        bool hasFlaws = c.Flaws != null && c.Flaws.Count > 0;
        if (!hasMerits && !hasFlaws)
        {
            sb.AppendLine("`—`");
            return sb.ToString();
        }
        if (hasMerits)
        {
            sb.AppendLine("`Достоинства`");
            foreach (var kv in c.Merits!)
                sb.Append("• `").Append(kv.Key).Append("` — ").Append(kv.Value).AppendLine();
        }
        if (hasFlaws)
        {
            sb.AppendLine("`Недостатки`");
            foreach (var kv in c.Flaws!)
            {
                var isAutoWeakBlood = kv.Key == VampireMeritsFlawsResolver.WeakBloodFlawName
                    && VampireMeritsFlawsResolver.AutoWeakBloodActive(c);
                sb.Append("• `").Append(kv.Key).Append("` — ").Append(kv.Value);
                if (isAutoWeakBlood) sb.Append(" — авто (Шаг 1)");
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    /// <summary>Колонка «Суть»: Человечность / Воля / Голод. Кровь не показывается — в V20 её роль играет Голод.</summary>
    /// <remarks>
    /// При Голод = 5 персонаж находится «в ярости» (V20 стр. 268+) — добавляем строку-предупреждение.
    /// Если у Гангрела есть активные атавизмы (<see cref="VampireFrenzyResolver"/>), выводим их
    /// отдельной строкой — рассказчик и игрок должны видеть, что Зверь уже далёк от человеческого облика.
    /// </remarks>
    public static string BuildEssenceBlock(VampireCharacter c)
    {
        var sb = new StringBuilder();
        sb.Append("`").Append(PadRight("Человечность", 13)).Append("` ");
            var humanity = VampireFinishingResolver.ComputeHumanity(c);
            var rawHumanity = VampireFinishingResolver.ComputeRawHumanity(c);
            sb.AppendLine(rawHumanity < humanity
                ? $"{humanity} (сырое: {rawHumanity})"
                : DotsString(humanity, 10));
            sb.Append("`").Append(PadRight("Воля", 13)).Append("` ");
            var will = VampireFinishingResolver.ComputeWillpower(c);
            var rawWill = VampireFinishingResolver.ComputeRawWillpower(c);
            sb.AppendLine(rawWill < will
                ? $"{will} (сырое: {rawWill})"
                : DotsString(will, 10));
            // Вторая строка — трек потраченной воли: 10 квадратов, крестик
            // заполняется слева направо при трате. Порядок следует из арифметики:
            // spent = потолок − остаток, поэтому при пополнении крестик снимается
            // с правого края автоматически. Легаси-чарники (points ещё не
            // приводились к потолку) показываются пустым треком без крестиков.
            var willSpent = 0;
            if (c.WillpowerPointsInitialized)
            {
                var pts = Math.Clamp(c.WillpowerPoints, 0, will);
                willSpent = will - pts;
            }
            // Трек без код-выделения: репорт 2026-10-29 — инлайн-код вокруг
            // квадратов воспринимается как лишняя подсветка. Глифы ✕/□ Discord
            // рисует одинаковой ширины и без моноширинности, так что бэктики
            // не нужны.
            sb.Append(new string('✕', willSpent));
            sb.Append(new string('□', 10 - willSpent));
            sb.AppendLine();
            // Статус персонажа: показываем только если отличается от нормального.
            var status = VampireFinishingResolver.ComputeStatus(c);
            if (status != VampireFinishingResolver.CharacterStatus.Normal)
            {
                sb.Append("`").Append(PadRight("Статус", 13)).Append("` ");
                sb.AppendLine(VampireFinishingResolver.DescribeStatus(status));
            }
            sb.Append("`").Append(PadRight("Голод", 13)).AppendLine("`");
            // Точки Голод — отдельной строкой под ярлыком (репорт 2026-10-29):
            // по аналогии с треком Воли.
            sb.AppendLine(DotsString(Math.Clamp(c.Hunger, 0, 5), 5));
        if (c.Hunger >= 5)
        {
            sb.AppendLine("**⚠ Зверь в ярости**");
        }
        if (HasAtavisms(c))
        {
            sb.AppendLine();
            sb.AppendLine("**🐾 Атавизмы:**");
            var entries = c.ActiveAtavismEntries;
            if (entries != null && entries.Count > 0)
            {
                for (var i = 0; i < entries.Count; i++)
                {
                    sb.Append("• ").Append(entries[i].Describe());
                    if (i < entries.Count - 1) sb.AppendLine();
                }
            }
            else
            {
                for (var i = 0; i < c.ActiveAtavisms.Count; i++)
                {
                    sb.Append("• ❔ ").Append(c.ActiveAtavisms[i]);
                    if (i < c.ActiveAtavisms.Count - 1) sb.AppendLine();
                }
            }
        }
        return sb.ToString();
    }

    private static bool HasAtavisms(VampireCharacter c) =>
        (c.ActiveAtavismEntries != null && c.ActiveAtavismEntries.Count > 0)
        || (c.ActiveAtavisms != null && c.ActiveAtavisms.Count > 0);

    /// <summary>Колонка «Здоровье»: V20 стр. 82 в виде таблицы 3×7 (статус, штраф, ячейка). Изъян и Опыт вынесены в отдельные блоки ниже.</summary>
    public static string BuildHealthTableV20(HealthState h)
    {
        return VampireHealthEmbed.BuildHealthTableRows(h);
    }
    // ─── Утилиты ──────────────────────────────────────────────────────────

    private static string GroupNameForAbilities(IReadOnlyList<string> names)
    {
        if (ReferenceEquals(names, VampireParameterCatalog.Talents)) return "Таланты";
        if (ReferenceEquals(names, VampireParameterCatalog.Skills)) return "Навыки";
        if (ReferenceEquals(names, VampireParameterCatalog.Knowledges)) return "Знания";
        return "";
    }

    /// <summary>Строка из <paramref name="filled"/> закрашенных и пустых точек суммарной длины <paramref name="total"/>.</summary>
    public static string DotsString(int filled, int total)
    {
        if (total < 0) total = 0;
        if (filled < 0) filled = 0;
        if (filled > total) filled = total;
        return string.Concat(Enumerable.Repeat(DotFilled, filled)) +
               string.Concat(Enumerable.Repeat(DotEmpty, total - filled));
    }

    private static string PadRight(string s, int width)
    {
        if (s == null) s = "";
        return s.Length >= width ? s : s + new string(' ', width - s.Length);
    }

    private static string Truncate(string s, int max)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= max) return s;
        return s.Substring(0, Math.Max(0, max - 1)) + "…";
    }
}
