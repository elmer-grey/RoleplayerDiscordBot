using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Каталог секций «боевой справки» (<c>/v_combat_help</c>). Собран по образцу
/// <see cref="VampireHelpCatalog"/>: те же <see cref="VampireHelpSection"/>,
/// но отдельный список секций и отдельный контекст кнопок (customId
/// <c>vtm_chelp:*</c>).
/// </summary>
/// <remarks>
/// <para>Секции:</para>
/// <list type="bullet">
/// <item><c>basics</c> — Фазы боя и формула урона (параметры /v_damage).</item>
/// <item><c>maneuvers</c> — Манёвры ближнего/дистанционного боя и общие
/// модификаторы (генерируются из <see cref="VampireManeuverCatalog"/>).</item>
/// <item><c>damage_types</c> — Типы повреждений: лёгкое/тяжёлое/губительное,
/// проверка на прочность, лечение.</item>
/// <item><c>armor</c> — Броня (классы из каталога + правило защиты бота).</item>
/// <item><c>weapons</c> — Холодное и огнестрельное оружие.</item>
/// <item><c>diablerie</c> — Диаблери (перенесено из общего /v_help).</item>
/// </list>
/// </remarks>
public static class VampireHelpCombatCatalog
{
    /// <summary>Все боевые секции в фиксированном порядке (для пагинации).</summary>
    public static IReadOnlyList<VampireHelpSection> AllSections() => new VampireHelpSection[]
    {
        BuildBasicsSection(),
        BuildManeuversSection(),
        BuildDamageTypesSection(),
        BuildArmorSection(),
        BuildWeaponsSection(),
        VampireHelpDiablerieCatalog.BuildSection(),
    };

    /// <summary>Найти боевую секцию по ключу. null если нет.</summary>
    public static VampireHelpSection? FindSection(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        foreach (var s in AllSections())
        {
            if (string.Equals(s.Key, key, System.StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    /// <summary>Секция «Фазы боя и формула урона» (контент старой стр. 1).</summary>
    private static VampireHelpSection BuildBasicsSection()
    {
        var items = new List<VampireHelpItem>
        {
            new("phases", "Фазы боя",
                "• *Инициатива* — Ловкость + Смекалка (или 6 + Лов + Смек).\n" +
                "• *Атака* — характеристика + навык. Сложность 6 (по умолчанию).\n" +
                "• *Результат* — пул урона и проверка на прочность."),
            new("damage_formula", "Формула урона (стр. 291)",
                "`pool = база_оружия + бонус_манёвра_к_пулу + max(0, успехи_атаки − 1)`\n" +
                "Первый успех не прибавляется, каждый последующий — +1d10. Пул не может " +
                "быть меньше базы + бонуса манёвра. Сложность проверки урона = 6, каждый " +
                "успех = 1 повреждение. Проверка урона — только неудача, не провал."),
            new("param_attack", "Параметр `attack` (/v_damage)",
                "Количество успехов проверки атаки (≥ 0) — не число кубиков.\n" +
                "Пример: 3 успеха → к базе прибавится max(0, 3−1) = +2d10 урона."),
            new("param_maneuver", "Параметр `манёвр`",
                "Название манёвра из каталога — бот сам подставит базу и тип урона. " +
                "У манёвра два разных поля:\n" +
                "• **«Точность» (Accuracy)** — модификатор к броскам **атаки** (кубикам), не к урону.\n" +
                "• **«Бонус к пулу» (DamagePoolBonus)** — фиксированная добавка к пулу урона " +
                "в d10 (напр. «Короткая очередь» = +2d10, «Длинная очередь» = +10d10).\n" +
                "Это РАЗНЫЕ числа, и они действуют на РАЗНЫЕ броски."),
            new("param_weapon", "Параметр `оружие`",
                "Ключ оружия из каталога (напр. «автомат», «автомат_7.62»). Бот проверит, " +
                "что манёвр требует оружия, и подставит базу/тип оружия."),
            new("param_manual", "`base` + `damage_type`, `label`",
                "Ручной ввод базы и типа урона — если манёвр не указан. Указывать и `манёвр`, " +
                "и `base`/`damage_type` одновременно нельзя. `label` — необязательная подпись " +
                "для истории."),
            new("health_modifiers", "Здоровье — модификаторы пула (стр. 302)",
                "`помят` +0 · `легко ранен` −1 · `ранен` −1 · `серьёзно ранен` −2 · " +
                "`тяжело ранен` −2 · `едва жив` −5 · `при смерти` — без сознания."),
        };
        return new VampireHelpSection(
            "basics",
            "🧭 Фазы боя и формула урона",
            "Как проходит бой: инициатива → атака → урон",
            "Бой в V20 проходит в три фазы; итогом атаки становится пул урона, " +
            "который жертва пробует пройти на прочность.",
            items);
    }

    /// <summary>
    /// Секция «Манёвры» — генерируется данными из
    /// <see cref="VampireManeuverCatalog"/> (Melee / Ranged / General).
    /// </summary>
    private static VampireHelpSection BuildManeuversSection()
    {
        var items = new List<VampireHelpItem>();
        foreach (var m in VampireManeuverCatalog.Melee)
        {
            items.Add(ManeuverItem($"melee_{m.Key}", m));
        }
        foreach (var m in VampireManeuverCatalog.Ranged)
        {
            items.Add(ManeuverItem($"ranged_{m.Key}", m));
        }
        foreach (var g in VampireManeuverCatalog.General)
        {
            items.Add(new VampireHelpItem(
                $"general_{g.Key}", g.Name, g.Effect));
        }
        return new VampireHelpSection(
            "maneuvers",
            "🤜 Манёвры",
            "Манёвры ближнего и дистанционного боя, общие модификаторы",
            "Манёвры задаются в `/v_damage` (параметр «манёвр»). «Точность» правит " +
            "кубиками атаки, «бонус к пуле» — добавка к броску урона. " +
            "Общие модификаторы применяются мастером к любой атаке.",
            items);
    }

    private static VampireHelpItem ManeuverItem(string key, Maneuver m)
    {
        var desc = $"`{m.Stat}` · точность `{m.Accuracy:+#;-#;0}` · урон `{m.DamageFormula}`";
        if (m.DamageKind != DamageType.None)
        {
            desc += $" ({DamageTag(m.DamageKind)})";
        }
        if (m.DamagePoolBonus != 0)
        {
            desc += $" · бонус к пулу `{m.DamagePoolBonus:+#;-#;0}`";
        }
        if (m.Notes != null)
        {
            desc += $". {m.Notes}";
        }
        return new VampireHelpItem(key, m.Name, desc);
    }

    /// <summary>Секция «Типы повреждений» (лёгкое/тяжёлое/губительное + прочность).</summary>
    private static VampireHelpSection BuildDamageTypesSection()
    {
        var items = new List<VampireHelpItem>
        {
            new("bashing", "Лёгкое ( / )",
                "Кулачный бой, падения и пр. Проверка на прочность: **Выносливость + Стойкость**. " +
                "Смертные проходят лёгкое наравне с вампирами."),
            new("lethal", "Тяжёлое ( Х )",
                "Оружие, серьёзные травмы. Проверка на прочность та же — " +
                "**Выносливость + Стойкость**; смертным не проходится."),
            new("aggravated", "Губительное ( Ж )",
                "Огонь, солнечный свет, клыки и когти. Прочность — только **Стойкость**; " +
                "смертным не проходится."),
            new("soak", "Проверка на прочность",
                "Пул прочности бросается против сложности 6; каждый успех гасит одну " +
                "отметку урона. Броня добавляет свой показатель кубов к пулу прочности " +
                "(см. секцию «Броня»); против огня и солнечного света она бесполезна."),
            new("healing", "Залечивание",
                "Кнопки блока «Здоровье» на листе персонажа: лёгкие, тяжёлые и губительные " +
                "отметки залечиваются по отдельности. Полный трек = «При смерти»; переполнение " +
                "лёгким/тяжёлым торпорит вампира, губительным — убивает окончательно."),
        };
        return new VampireHelpSection(
            "damage_types",
            "🩹 Типы повреждений",
            "Лёгкое, тяжёлое, губительное; проверка на прочность",
            "Тип урона определяет, какие характеристики идут в проверку на прочность " +
            "и как отметка рисуется на треке здоровья.",
            items);
    }

    /// <summary>
    /// Секция «Броня» — классы из <see cref="VampireManeuverCatalog.Armor"/> плюс
    /// правило бота (решение владельца): броня = +Protection кубов к пулу прочности.
    /// </summary>
    private static VampireHelpSection BuildArmorSection()
    {
        var items = new List<VampireHelpItem>();
        foreach (var a in VampireManeuverCatalog.Armor)
        {
            items.Add(new VampireHelpItem(
                $"armor_{a.Key}",
                a.Name,
                $"Показатель `{a.Protection:+#;-#;0}` · удобство `{a.ComfortModifier:+#;-#;0}`"));
        }
        items.Add(new VampireHelpItem(
            "protection_rule", "Как работает защита",
            "Броня добавляет свой показатель кубов к пулу прочности при проверке урона. " +
            "Удобство — штраф к действиям, пока броня надета. Износом игрок следит сам."));
        items.Add(new VampireHelpItem(
            "limits_rule", "Ограничения",
            "Против огня и солнечного света броня бесполезна. Губительное от когтей и " +
            "клыков броня поглотить может; губительное от огня и солнца — нет."));
        return new VampireHelpSection(
            "armor",
            "🛡 Броня",
            "Классы брони: защита, удобство, износ",
            "В боте защита брони — это добавка кубов к проверке на прочность " +
            "(упрощение книжной модели V20, стр. 300). Удобство: пока броня " +
            "надета, оно снижает пулы действий.",
            items);
    }

    /// <summary>
    /// Секция «Оружие» — холодное и огнестрельное из каталога, данными.
    /// </summary>
    private static VampireHelpSection BuildWeaponsSection()
    {
        var items = new List<VampireHelpItem>();
        foreach (var w in VampireManeuverCatalog.MeleeWeapons)
        {
            var desc = $"Урон `{w.DamageFormula}` ({DamageTag(w.DamageType)})";
            if (w.Notes != null)
            {
                desc += $". {w.Notes}";
            }
            items.Add(new VampireHelpItem($"weapon_{w.Key}", w.Name, desc));
        }
        foreach (var w in VampireManeuverCatalog.RangedWeapons)
        {
            var desc = $"База {w.DamageBase} ({DamageTag(w.DamageType)}) · " +
                       $"дист. {w.Range}/{w.MaxRange} м · скоростр. {w.RateOfFire} · " +
                       $"боезапас {w.Magazine}";
            if (!string.IsNullOrWhiteSpace(w.Concealment))
            {
                desc += $" · скрытность {w.Concealment}";
            }
            if (w.Notes != null)
            {
                desc += $". {w.Notes}";
            }
            items.Add(new VampireHelpItem($"weapon_{w.Key}", w.Name, desc));
        }
        return new VampireHelpSection(
            "weapons",
            "⚔ Оружие",
            "Холодное и огнестрельное оружие (V20, стр. 300–301)",
            "Ключ оружия указывается в параметре «оружие» команды `/v_damage`; " +
            "для холодного база часто = Сила + N.",
            items);
    }

    /// <summary>Читаемый тег типа повреждения для описаний.</summary>
    private static string DamageTag(DamageType kind) => kind switch
    {
        DamageType.Bashing => "лёгкие ( / )",
        DamageType.Lethal => "тяжёлые ( Х )",
        DamageType.Aggravated => "губительные ( Ж )",
        _ => "без урона",
    };
}
