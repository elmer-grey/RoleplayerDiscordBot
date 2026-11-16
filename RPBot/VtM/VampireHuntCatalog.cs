using System;
using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>Район охоты (V20 стр. 279, таблица сложностей).</summary>
/// <param name="Name">Название района.</param>
/// <param name="Difficulty">Сложность проверки охоты (4–8).</param>
/// <param name="Description">Краткое описание (для SelectMenu, до 100 символов).</param>
public sealed record HuntDistrict(string Name, int Difficulty, string Description);

/// <summary>
/// Способ охоты (V20 стр. 278): каждая пара «характеристика + способность».
/// </summary>
/// <param name="Name">Название способа.</param>
/// <param name="Characteristic">Имя характеристики (VampireParameterCatalog).</param>
/// <param name="Ability">Имя способности (VampireParameterCatalog).</param>
/// <param name="Description">Краткое описание.</param>
public sealed record HuntMethod(string Name, string Characteristic, string Ability, string Description);

/// <summary>
/// Каталог охоты (V20 стр. 278–279): предзабитые районы города со сложностями
/// проверки по угодью и способы охоты (пул = характеристика + способность).
/// «Разные способы»: если ни один не подходит — пункт «Другое» ведёт к ручному
/// броску /v_roll (решение владельца 2026-11-17).
/// </summary>
public static class VampireHuntCatalog
{
    /// <summary>Районы охоты: трущобы 4, бедный/богемный 5, деловой/промышленный 6, пригород 7, охраняемый 8.</summary>
    public static readonly IReadOnlyList<HuntDistrict> Districts = new[]
    {
        new HuntDistrict("Трущобы, кормушка", 4, "Бродяги, дешёвые гостиницы, вечерние бары"),
        new HuntDistrict("Бедный район", 5, "Выпившие, заблудившиеся, уставшие прохожие"),
        new HuntDistrict("Богемный квартал", 5, "Студенты, художники, безалаберная золотая молодёжь"),
        new HuntDistrict("Деловой центр", 6, "Задержавшиеся на работе клерки, ночные смены"),
        new HuntDistrict("Промзона", 6, "Дальнобойщики, рабочие ночных смен"),
        new HuntDistrict("Пригород", 7, "Спальные кварталы: людей мало, все в домах"),
        new HuntDistrict("Охраняемый анклав", 8, "Камеры, консьержи, частная охрана"),
    };

    /// <summary>Способы охоты: пул = характеристика + способность (V20 стр. 278).</summary>
    public static readonly IReadOnlyList<HuntMethod> Methods = new[]
    {
        new HuntMethod("Клуб или бар", "Привлекательность", "Хитрость",
            "Затеряться в толпе и подсадить жертву на коктейль"),
        new HuntMethod("Погоня в парке", "Выносливость", "Атлетика",
            "Догнать одинокого бегуна или позднего прохожего"),
        new HuntMethod("Переулки", "Смекалка", "Уличное чутьё",
            "Выследить бездомного, который и так живёт на улице"),
        new HuntMethod("Элитный салон", "Привлекательность", "Этикет",
            "Вечера, приёмы и закрытые вечеринки"),
        new HuntMethod("Соблазнение в баре", "Обаяние", "Красноречие",
            "Убедить жертву уехать с тобой"),
        new HuntMethod("Проникновение в дом", "Ловкость", "Скрытность",
            "Тихий вход к спящему человеку"),
        new HuntMethod("Нападение на улице", "Сила", "Драка",
            "Грубая сила: перехватить и обездвижить"),
        new HuntMethod("Выследить пешехода", "Восприятие", "Бдительность",
            "Из тени наблюдать и выбрать последнюю жертву"),
        new HuntMethod("Кровавый банк", "Интеллект", "Медицина",
            "Донорские пакеты крови из клиники"),
        new HuntMethod("Ферма или трасса", "Смекалка", "Выживание",
            "Грузовики на ночёвке, фермы у шоссе"),
    };

    /// <summary>Подсказка для пункта «Другое (свой способ)» (решение владельца 2026-11-17).</summary>
    public const string OtherMethodHint =
        "Если ни один способ не подходит — брось вручную: `/v_roll`, выбрав интересующие " +
        "характеристику и способность, сложность — по сложности выбранного района.";

    /// <summary>Получить район по индексу (значение SelectMenu).</summary>
    public static HuntDistrict? GetDistrict(int index) =>
        index >= 0 && index < Districts.Count ? Districts[index] : null;

    /// <summary>Получить способ по индексу (значение SelectMenu).</summary>
    public static HuntMethod? GetMethod(int index) =>
        index >= 0 && index < Methods.Count ? Methods[index] : null;

    /// <summary>
    /// Модификатор сложности по фонам (V20 стр. 279): Слава + Домен снижают
    /// сложность (не ниже 3).
    /// </summary>
    public static int ApplyHuntingBackgrounds(
        VampireCharacter character, HuntDistrict district, out int herdBonus, out string backgroundNote)
    {
        herdBonus = 0;
        backgroundNote = "";
        if (character == null) return district.Difficulty;

        var fame = VampireAdvantagesResolver.GetBackgroundRank(character, "Слава");
        var domain = VampireAdvantagesResolver.GetBackgroundRank(character, "Домен");
        herdBonus = VampireAdvantagesResolver.GetBackgroundRank(character, "Стадо");
        if (herdBonus > 0) herdBonus = Math.Min(herdBonus, VampireDicePool.MaxTotalDice);

        var difficulty = Math.Max(3, district.Difficulty - (fame + domain));
        var parts = new List<string>();
        if (fame + domain > 0)
            parts.Add($"Слава {fame} + Домен {domain} → сложность {district.Difficulty} → **{difficulty}**");
        if (herdBonus > 0)
            parts.Add($"Стадо {herdBonus} → +{herdBonus} кубик(ов)");
        backgroundNote = string.Join("; ", parts);
        return difficulty;
    }
}
