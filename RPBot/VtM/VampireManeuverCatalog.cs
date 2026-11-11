using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Справочник манёвров, оружия и брони по правилам VtM V20.
/// <para>Источник: <c>v20_p285-320.txt</c>, печатные стр. 293–300.</para>
/// </summary>
/// <remarks>
/// <para>Все типы представлены в виде статических полей и коллекций, чтобы
/// облегчить встраивание в slash-команды (<c>/v_damage</c>, <c>/v_soak</c>),
/// секции боевой справки (<see cref="VampireHelpCombatCatalog"/>) и
/// автоматизированные тесты.</para>
/// <para>При обновлении правил — поднять <see cref="SchemaVersion"/> и
/// продублировать правки в <c>vtm-dice-rules.md</c>.</para>
/// </remarks>
public static class VampireManeuverCatalog
{
    /// <summary>Версия схемы справочника. Поднимается при изменении структуры.</summary>
    public const int SchemaVersion = 2;

    /// <summary>Список всех манёвров ближнего боя (V20, стр. 295–297).</summary>
    public static readonly IReadOnlyList<Maneuver> Melee = new Maneuver[]
    {
        new("удар_рукой",        "Удар рукой",     MeleeKind.Attack,    "Ловкость + Драка",        0, "Сила",           DamageType.Bashing),
        new("удар_ногой",        "Удар ногой",     MeleeKind.Attack,    "Ловкость + Драка",        1, "Сила + 1",       DamageType.Bashing),
        new("удар_когтями",      "Удар когтями",   MeleeKind.Attack,    "Ловкость + Драка",        0, "Сила + 1",       DamageType.Aggravated),
        new("укус",              "Укус",           MeleeKind.Attack,    "Ловкость + Драка",        1, "Сила + 1",       DamageType.Aggravated,
            "Требует предшествующего клинча/захвата/броска. Можно заменить на Поцелуй (без урона)."),
        new("поцелуй",           "Поцелуй",        MeleeKind.Attack,    "Ловкость + Драка",        1, "—",              DamageType.None,
            "Замена Укуса без нанесения повреждений. Используется для кормления."),
        new("клинч",             "Клинч",          MeleeKind.Attack,    "Сила + Драка",            0, "Сила",           DamageType.Bashing,
            "Можно поддерживать несколько ходов."),
        new("бросок",            "Бросок",         MeleeKind.Attack,    "Сила + Драка",            1, "Сила + 1",       DamageType.Bashing,
            "При неудаче жертвы (Лов + Атлетика 7) — сбивание; при успехе защиты — +1 к сл. на след. ход."),
        new("подсечка",          "Подсечка",       MeleeKind.Attack,    "Ловкость + (Драка или Фехтование)", 1, "Сила", DamageType.Bashing,
            "Защита Лов + Атлетика 8. При успехе — сбивание."),
        new("разоружение",       "Разоружение",    MeleeKind.Attack,    "Ловкость + Фехтование",   1, "Особый",         DamageType.None,
            "Успех = количество успехов превышает Силу противника."),
        new("удар_оружием",      "Удар оружием",   MeleeKind.Attack,    "Ловкость + Фехтование",   0, "Оружие",         DamageType.Bashing,
            "База и тип повреждения — из таблицы оружия."),
        new("блок",              "Блок",           MeleeKind.Defense,   "Ловкость + Драка",        0, "—",              DamageType.None,
            "Защита от лёгких повреждений. Уменьшает успехи атаки противника."),
        new("парирование",       "Парирование",    MeleeKind.Defense,   "Ловкость + Фехтование",   0, "—",              DamageType.None,
            "Защита от любой атаки. Контратака: урон оружия +1d10 за каждый доп. успех сверх первого."),
        new("уклонение",         "Уклонение",      MeleeKind.Defense,   "Ловкость + Атлетика",     0, "—",              DamageType.None,
            "Защита от любой атаки. Уменьшает успехи атаки противника."),
        new("захват",            "Захват",         MeleeKind.Attack,    "Сила + Драка",            0, "—",              DamageType.None,
            "Можно поддерживать несколько ходов. Позволяет провести Укус."),
    };

    /// <summary>Список манёвров дистанционного боя (V20, стр. 297–299).</summary>
    public static readonly IReadOnlyList<Maneuver> Ranged = new Maneuver[]
    {
        new("беглый_огонь",      "Беглый огонь",   RangedKind.Attack,   "Ловкость + Стрельба",     0, "Оружие",         DamageType.Lethal,
            "Пул делится на количество выстрелов, до предела скорострельности."),
        new("короткая_очередь",  "Короткая очередь", RangedKind.Attack, "Ловкость + Стрельба",     0, "Оружие",         DamageType.Lethal,
                    "+2d10 к пулу, +1 к сложности, расход 3 патронов.", DamagePoolBonus: 2),
        new("длинная_очередь",   "Длинная очередь",  RangedKind.Attack, "Ловкость + Стрельба",     0, "Оружие",        DamageType.Lethal,
                    "+10d10 к пулу, +2 к сложности, расход ≥50% магазина.", DamagePoolBonus: 10),
        new("обстрел",           "Обстрел",        RangedKind.Attack,   "Ловкость + Стрельба",     0, "Особый",         DamageType.Lethal,
            "+10d10 к пулу, +2 к сложности. Пул делится между целями, минимум 1d10 каждой."),
        new("наведение",         "Наведение",      RangedKind.Support,  "Ловкость + Стрельба",     0, "—",              DamageType.None,
            "Целый ход. +1d10 на следующий выстрел (макс Восприятие); с оптикой — первый выстрел +3d10."),
        new("перезарядка",       "Перезарядка",    RangedKind.Support,  "—",                       0, "—",              DamageType.None,
            "Действие на целый ход."),
        new("стрельба_по_македонски", "Стрельба по-македонски", RangedKind.Attack, "Ловкость + Стрельба", 0, "Оружие", DamageType.Lethal,
            "+1 к сложности для неосновной руки."),
    };

    /// <summary>Общие боевые модификаторы (V20, печатные стр. 293–294).</summary>
    public static readonly IReadOnlyList<GeneralModifier> General = new GeneralModifier[]
    {
        new("атака_с_фланга",    "Атака с фланга",    "+1d10 к пулу атаки."),
        new("атака_с_тыла",      "Атака с тыла",      "+2d10 к пулу атаки."),
        new("засада",            "Засада",            "Встречная Лов + Скрытность vs Восприятие + Бдительность → свободная атака +1d10 за каждый успех."),
        new("численное_превосходство", "Численное превосходство",
            "+1 к пулу атаки за каждого противника после первого (макс +4)."),
        new("отмена_действия",   "Отмена действия",   "Проверка воли (сл. 6) или трата пункта воли."),
        new("прицеливание",      "Прицеливание",      "+1 к сл. для средней цели, +2 для маленькой, +3 для крошечной."),
        new("обездвижен_противник", "Обездвиженный противник",
            "+2d10 к пулу атаки. Полностью обездвиженный — атака автоматически успешна."),
        new("ослепленный_противник", "Ослеплённый противник",
            "+2d10 к пулу атаки. Сам ослеплён — +2 к сл. всех своих проверок."),
    };

    /// <summary>Таблица брони (V20, стр. 300).</summary>
    public static readonly IReadOnlyList<ArmorClass> Armor = new ArmorClass[]
    {
        new("класс_1", "Класс I — защитная одежда",     1,  0),
        new("класс_2", "Класс II — бронированная одежда", 2, -1),
        new("класс_3", "Класс III — лёгкий бронежилет",  3, -1),
        new("класс_4", "Класс IV — армейский бронежилет", 4, -2),
        new("класс_5", "Класс V — тяжёлая полицейская броня", 5, -3),
    };

    /// <summary>Таблица холодного оружия (V20, стр. 300).</summary>
    public static readonly IReadOnlyList<Weapon> MeleeWeapons = new Weapon[]
    {
        Weapon.CreateMelee("дубинка",  "Дубинка",   "Сила + 1", WeaponDamageKind.StrengthPlus, 1, DamageType.Bashing, "ВК",
            "Дробящее. Наносит лёгкие повреждения, если удар не направлен в голову."),
        Weapon.CreateMelee("бита",     "Бита",      "Сила + 2", WeaponDamageKind.StrengthPlus, 2, DamageType.Bashing, "ПП",
            "Дробящее. Наносит лёгкие повреждения, если удар не направлен в голову."),
        Weapon.CreateMelee("нож",      "Нож",       "Сила + 1", WeaponDamageKind.StrengthPlus, 1, DamageType.Lethal, "ПК"),
        Weapon.CreateMelee("меч",      "Меч",       "Сила + 2", WeaponDamageKind.StrengthPlus, 2, DamageType.Lethal, "ПП"),
        Weapon.CreateMelee("топор",    "Топор",     "Сила + 3", WeaponDamageKind.StrengthPlus, 3, DamageType.Lethal, "Н"),
        Weapon.CreateMelee("кол",      "Кол",       "Сила + 1", WeaponDamageKind.StrengthPlus, 1, DamageType.Lethal, "ПП",
            "Если вонзить в сердце, может парализовать вампира. Сл. 9, нужно нанести 3 повреждения."),
    };

    /// <summary>Таблица дистанционного оружия (V20, стр. 301).
    /// Значения <c>Range</c> — оптимальная дистанция (м), <c>MaxRange</c> —
        /// предельная (×2). До правки Bug #17 поля были перепутаны местами.
        /// Эталон — V20 Core, стр. 301 (таблица «Дистанционное оружие»).</summary>
        ///
        /// Шпаргалка по стр. 301:
        ///   Тип                Урон    Дист.    Скор.  Боезапас
        ///   Лёгкий револьвер    4      12 (×2=24)   3     6
        ///   Тяжёлый револьвер   6      35 (×2=70)   2     6
        ///   Лёгкий пист-сам.   4      20 (×2=40)   4    15+1
        ///   Тяжёлый пист-сам.  5      25 (×2=50)   3    13+1
        ///   Винтовка           8     200 (×2=400)  3    13+1
        ///   Лёгкий ПП          4      20 (×2=40)   3    17+1
        ///   Тяжёлый ПП         4      50 (×2=100)  3    30+1
        ///   Автомат            7     150 (×2=300)  5    30+1
        ///   Дробовик           8      20 (×2=40)   1     5+1
        ///   Самозар. дробовик  8      20 (×2=40)   3     6+1
        ///   Арбалет            5      20 (×2=40)   1     1
    public static readonly IReadOnlyList<Weapon> RangedWeapons = new Weapon[]
    {
        Weapon.CreateRanged("легкий_револьвер",        "Лёгкий револьвер (Смит-Вессон М36, .38)",          4, 12, 24, 3,  6,  "ВК", DamageType.Lethal,
            "Смертным — тяжёлые; вампирам — лёгкие, кроме выстрела в голову."),
        Weapon.CreateRanged("тяжелый_револьвер",       "Тяжёлый револьвер (Ругер Редхок, .44)",             6, 35, 70, 2,  6,  "ПК", DamageType.Lethal),
        Weapon.CreateRanged("легкий_саморез_пистолет", "Лёгкий самозарядный пистолет (HK USP, 9мм)",        4, 20, 40, 4,  15, "ВК", DamageType.Lethal),
        Weapon.CreateRanged("тяжелый_саморез_пистолет","Тяжёлый самозарядный пистолет (Springfield XD, .45)",5, 25, 50, 3,  13, "ПК", DamageType.Lethal),
        Weapon.CreateRanged("винтовка",                "Винтовка (Beretta Tikka T3, .30-06)",                8, 200, 400, 3, 13,  "Н", DamageType.Lethal),
        Weapon.CreateRanged("легкий_пп",               "Лёгкий пистолет-пулемёт (Glock 18, 9мм)",           4, 20, 40, 3,  17, "ПК", DamageType.Lethal,
            "Поддерживает очереди и обстрел."),
        Weapon.CreateRanged("тяжелый_пп",              "Тяжёлый пистолет-пулемёт (HK MP5, 9мм)",            4, 50, 100, 3, 30, "ПП", DamageType.Lethal,
            "Поддерживает очереди и обстрел."),
        Weapon.CreateRanged("автомат",                 "Автомат (FN SCAR, 5.56 НАТО)",                      7, 150, 300, 5, 30, "Н",  DamageType.Lethal,
            "Поддерживает очереди и обстрел."),
        Weapon.CreateRanged("дробовик",                "Дробовик (Remington 870, 12-й калибр)",             8, 20, 40, 1,  5,  "ПП", DamageType.Lethal),
        Weapon.CreateRanged("саморез_дробовик",        "Самозарядный дробовик (Benelli M4, 12-й калибр)",   8, 20, 40, 3,  6,  "ПП", DamageType.Lethal),
        Weapon.CreateRanged("арбалет",                 "Арбалет",                                            5, 20, 40, 1,  1,  "ПП", DamageType.Lethal,
            "Перезаряжается 5 ходов. Стрелой можно пронзить сердце вампира. В голову/сердце — лёгкие, иначе тоже лёгкие; смертным — всегда тяжёлые."),
    };

    // ─── Поисковые хелперы ─────────────────────────────────────────

    public static Maneuver? FindMelee(string key) =>
        Maneuver.Find(Melee, key) ?? Maneuver.FindByName(Melee, key);

    public static Maneuver? FindRanged(string key) =>
        Maneuver.Find(Ranged, key) ?? Maneuver.FindByName(Ranged, key);

    public static Weapon? FindWeapon(string key)
    {
        foreach (var w in MeleeWeapons)
        {
            if (w.Key == key) return w;
        }
        foreach (var w in RangedWeapons)
        {
            if (w.Key == key) return w;
        }
        // Фоллбэк: пользователь мог ввести русское название из автокомплита.
        foreach (var w in MeleeWeapons)
        {
            if (string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase)) return w;
        }
        foreach (var w in RangedWeapons)
        {
            if (string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase)) return w;
        }
        return null;
    }

    public static ArmorClass? FindArmor(string key)
    {
        var normalized = NormalizeArmorKey(key);
        return ArmorClass.Find(Armor, normalized) ?? ArmorClass.FindByName(Armor, normalized);
    }

    /// <summary>
    /// Короткие алиасы брони: цифры «1»..«5» и римские «I»..«V» разворачиваются в ключ «класс_N».
    /// Остальное возвращается без изменений (поиск по ключу/названию идёт дальше).
    /// </summary>
    private static string NormalizeArmorKey(string key)
    {
        var t = key?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t)) return key ?? "";
        var n = t switch
        {
            "1" or "i" => 1,
            "2" or "ii" => 2,
            "3" or "iii" => 3,
            "4" or "iv" => 4,
            "5" or "v" => 5,
            _ => 0,
        };
        return n > 0 ? $"класс_{n}" : key;
    }

    /// <summary>Все ключи манёвров и оружия для выпадающих списков slash-команд.</summary>
    public static IEnumerable<string> AllKeys()
    {
        foreach (var m in Melee) yield return m.Key;
        foreach (var m in Ranged) yield return m.Key;
        foreach (var w in MeleeWeapons) yield return w.Key;
        foreach (var w in RangedWeapons) yield return w.Key;
        foreach (var a in Armor) yield return a.Key;
    }
}

/// <summary>Тип манёвра ближнего боя.</summary>
public enum MeleeKind { Attack, Defense }

/// <summary>Тип манёвра дистанционного боя.</summary>
public enum RangedKind { Attack, Defense, Support }

/// <summary>Тип повреждения по V20.</summary>
public enum DamageType
{
    /// <summary>Без повреждения (защитный манёвр, поцелуй, разоружение).</summary>
    None,
    /// <summary>Лёгкие повреждения (/).</summary>
    Bashing,
    /// <summary>Тяжёлые повреждения (Х).</summary>
    Lethal,
    /// <summary>Губительные повреждения (Ж).</summary>
    Aggravated,
}

/// <summary>Как оружие задаёт базу урона.</summary>
public enum WeaponDamageKind
{
    /// <summary>Фиксированная база (например, револьвер — 4).</summary>
    Fixed,
    /// <summary>База = Сила + N (например, меч — Сила + 2).</summary>
    StrengthPlus,
}

/// <summary>Описание манёвра (ближний или дистанционный).</summary>
public sealed record Maneuver(
    string Key,
    string Name,
    /// <summary>Общий тип манёвра — атака/защита/поддержка.</summary>
    object Kind,
    string Stat,
    int Accuracy,
    string DamageFormula,
    DamageType DamageKind,
    string? Notes = null,
    /// <summary>
    /// Фиксированная добавка к пулу урона в d10 (V20 стр. 291 + 299).
    /// Например, «Короткая очередь» = +2d10, «Длинная очередь» = +10d10.
    /// По умолчанию 0 — обычные манёвры без бонуса к пулу.
    /// </summary>
    int DamagePoolBonus = 0)
{
    /// <summary>Ищет манёвр по ключу в коллекции.</summary>
    public static Maneuver? Find(IReadOnlyList<Maneuver> list, string key)
    {
        foreach (var m in list)
        {
            if (m.Key == key) return m;
        }
        return null;
    }

    /// <summary>
    /// Ищет манёвр по русскому имени (без учёта регистра).
    /// Используется как фоллбэк, когда пользователь ввёл название из
    /// автокомплита, а не slug.
    /// </summary>
    public static Maneuver? FindByName(IReadOnlyList<Maneuver> list, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var m in list)
        {
            if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return m;
        }
        return null;
    }
}

/// <summary>Общий боевой модификатор (V20, печатные стр. 293–294).</summary>
public sealed record GeneralModifier(string Key, string Name, string Effect);

/// <summary>Класс брони (V20, стр. 300).</summary>
public sealed record ArmorClass(string Key, string Name, int Protection, int ComfortModifier)
{
    /// <summary>Ищет класс брони по ключу.</summary>
    public static ArmorClass? Find(IReadOnlyList<ArmorClass> list, string key)
    {
        foreach (var a in list)
        {
            if (a.Key == key) return a;
        }
        return null;
    }

    /// <summary>
    /// Ищет класс брони по русскому имени (без учёта регистра).
    /// Фоллбэк для автокомплита: пользователь мог выбрать из подсказки
    /// русское название, а не slug.
    /// </summary>
    public static ArmorClass? FindByName(IReadOnlyList<ArmorClass> list, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var a in list)
        {
            if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) return a;
        }
        return null;
    }
}

/// <summary>
/// Оружие (холодное или дистанционное).
/// <para>Использовать <see cref="CreateMelee"/> и <see cref="CreateRanged"/> для создания записей.</para>
/// </summary>
public sealed record Weapon
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string DamageFormula { get; init; } = "";
    public WeaponDamageKind DamageFormulaKind { get; init; } = WeaponDamageKind.Fixed;
    public int DamageBase { get; init; }
    public DamageType DamageType { get; init; } = DamageType.Bashing;
    public string Concealment { get; init; } = "";
    public string? Notes { get; init; }
    public int Range { get; init; }
    public int MaxRange { get; init; }
    public int RateOfFire { get; init; }
    public int Magazine { get; init; }

    /// <summary>Создать запись холодного оружия.</summary>
    public static Weapon CreateMelee(
        string key, string name, string damageFormula, WeaponDamageKind kind,
        int damageBase, DamageType damageType, string concealment, string? notes = null)
        => new()
        {
            Key = key,
            Name = name,
            DamageFormula = damageFormula,
            DamageFormulaKind = kind,
            DamageBase = damageBase,
            DamageType = damageType,
            Concealment = concealment,
            Notes = notes,
        };

    /// <summary>Создать запись дистанционного оружия.</summary>
    /// <remarks>
    /// Bug #17: <c>maxRange</c> должен быть ≥ <c>range</c> — оптимальная
    /// дистанция не может быть больше предельной. Раньше поля в каталоге
    /// были перепутаны (напр. винтовка .30-06 — 200/40), и игрок видел
    /// абсурдное «Дистанция 200 м (макс 40)». Если параметры пришли
    /// в обратном порядке, метод логирует предупреждение и автоматически
    /// их меняет, чтобы старые тестовые данные не падали.
    /// </remarks>
    public static Weapon CreateRanged(
        string key, string name, int damageBase, int range, int maxRange,
        int rateOfFire, int magazine, string concealment, DamageType damageType, string? notes = null)
    {
        if (maxRange < range)
        {
            BotLogger.Warn(LogCategory.System,
                $"[VampireManeuverCatalog] Weapon '{name}' (key='{key}'): " +
                $"maxRange={maxRange} < range={range}. Меняю местами (V20 стр. 301).");
            (range, maxRange) = (maxRange, range);
        }
        return new()
        {
            Key = key,
            Name = name,
            DamageFormula = damageBase.ToString(),
            DamageFormulaKind = WeaponDamageKind.Fixed,
            DamageBase = damageBase,
            DamageType = damageType,
            Concealment = concealment,
            Range = range,
            MaxRange = maxRange,
            RateOfFire = rateOfFire,
            Magazine = magazine,
            Notes = notes,
        };
    }
}
