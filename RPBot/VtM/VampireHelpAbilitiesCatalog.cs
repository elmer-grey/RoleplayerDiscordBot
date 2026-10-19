using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Способности (Talents / Skills / Knowledges).
/// </summary>
/// <remarks>
/// <para>Канонический список V20 стр. 84 (10 талантов, 10 навыков, 10 знаний — итого 30).
/// Имена совпадают с <see cref="VampireAbilitiesCatalog"/>.</para>
/// </remarks>
public static class VampireHelpAbilitiesCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "abilities",
        title: "Способности",
        topic: "Таланты / Навыки / Знания (шпаргалка)",
        lead:
            "**Таланты** — интуитивные способности, опираются на Восприятие/Ловкость/Обаяние/Силу/Интеллект.\n" +
            "**Навыки** — приобретённые тренировкой, опираются на Ловкость/Восприятие/Смекалку.\n" +
            "**Знания** — теоретические, академические, опираются на Интеллект.\n\n" +
            "Распределение на Шаге 3: 13/9/5 пунктов между категориями.",
        items: BuildItems());

    private static IReadOnlyList<VampireHelpItem> BuildItems()
    {
        var list = new List<VampireHelpItem>();

        // ── Таланты (10) ─────────────────────────────────────────
        list.Add(new VampireHelpItem("alertness", "Бдительность [Талант]",
            "Замечать скрытое и неожиданное."));
        list.Add(new VampireHelpItem("athletics", "Атлетика [Талант]",
            "Бег, лазание, прыжки, плавание."));
        list.Add(new VampireHelpItem("brawl", "Драка [Талант]",
            "Кулачный и ближний бой."));
        list.Add(new VampireHelpItem("intimidation", "Запугивание [Талант]",
            "Грубая сила убеждения, давление."));
        list.Add(new VampireHelpItem("expression", "Красноречие [Талант]",
            "Ясно и точно выражать свои мысли: беседа, литература, выступления."));
        list.Add(new VampireHelpItem("leadership", "Лидерство [Талант]",
            "Вдохновлять и вести за собой."));
        list.Add(new VampireHelpItem("streetwise", "Уличное чутьё [Талант]",
            "Ориентирование в субкультуре улиц и криминальном мире."));
        list.Add(new VampireHelpItem("subterfuge", "Хитрость [Талант]",
            "К цели идти, не раскрывая истинных мотивов: интриги, ложь, игра на два фронта."));
        list.Add(new VampireHelpItem("awareness", "Шестое чувство [Талант]",
            "Ощущать присутствие сверхъестественных существ, предметов и явлений."));
        list.Add(new VampireHelpItem("empathy", "Эмпатия [Талант]",
            "Чувствовать эмоции и намерения окружающих."));

        // ── Навыки (10) ──────────────────────────────────────────
        list.Add(new VampireHelpItem("animalken", "Обращение с животными [Навык]",
            "Управление и понимание животных."));
        list.Add(new VampireHelpItem("crafts", "Ремесло [Навык]",
            "Создание и починка вещей (столярное, кузнечное и т.п.)."));
        list.Add(new VampireHelpItem("drive", "Вождение [Навык]",
            "Управление транспортом."));
        list.Add(new VampireHelpItem("etiquette", "Этикет [Навык]",
            "Знание правил хорошего тона, манеры."));
        list.Add(new VampireHelpItem("firearms", "Стрельба [Навык]",
            "Огнестрельное оружие."));
        list.Add(new VampireHelpItem("larceny", "Воровство [Навык]",
            "Карманная кража, взлом замков, проникновение."));
        list.Add(new VampireHelpItem("performance", "Исполнение [Навык]",
            "Актёрская игра, музыка, танец."));
        list.Add(new VampireHelpItem("melee", "Фехтование [Навык]",
            "Клинки, древковое оружие."));
        list.Add(new VampireHelpItem("stealth", "Скрытность [Навык]",
            "Тихо передвигаться, маскировка, уход от слежки."));
        list.Add(new VampireHelpItem("survival", "Выживание [Навык]",
            "Ориентирование в дикой природе, добыча пищи/укрытия."));

        // ── Знания (10) ──────────────────────────────────────────
        list.Add(new VampireHelpItem("academics", "Гуманитарные науки [Знание]",
            "История, философия, лингвистика."));
        list.Add(new VampireHelpItem("computer", "Информатика [Знание]",
            "Программирование, сети, базы данных."));
        list.Add(new VampireHelpItem("finance", "Финансы [Знание]",
            "Бухгалтерия, торговля, оценка стоимости."));
        list.Add(new VampireHelpItem("investigation", "Расследование [Знание]",
            "Улики, зацепки, архивы, подшивки, поиск информации."));
        list.Add(new VampireHelpItem("law", "Юриспруденция [Знание]",
            "Знание юридических норм и лазеек."));
        list.Add(new VampireHelpItem("medicine", "Медицина [Знание]",
            "Диагностика, лечение, спасение жизни."));
        list.Add(new VampireHelpItem("occult", "Оккультизм [Знание]",
            "Тайные знания, сверхъестественные традиции."));
        list.Add(new VampireHelpItem("politics", "Политика [Знание]",
            "Структуры власти, интриги."));
        list.Add(new VampireHelpItem("science", "Естественные науки [Знание]",
            "Точные и естественные науки."));
        list.Add(new VampireHelpItem("technology", "Электроника [Знание]",
            "Бытовая техника, системы связи, электронные замки."));

        return list;
    }

    /// <summary>Короткая подсказка уровня для bundle: «Бдительность 3 (хорошо)».</summary>
    public static string Format(string abilityName, int dots)
    {
        var tier = dots switch { >= 5 => "идеально", 4 => "отлично", 3 => "хорошо", 2 => "заметно", 1 => "слабо", _ => "—" };
        return $"{abilityName} {dots} ({tier})";
    }
}
