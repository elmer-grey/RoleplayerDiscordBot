using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Кланы (V20).
/// </summary>
public static class VampireHelpClansCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "clans",
        title: "Кланы",
        topic: "13 основных кланов V20",
        lead:
            "Клан определяет три клановые дисциплины, печать клана и слабость.\n" +
            "Клановые дисциплины покупаются на старте по 3 точки (шаг 4.1), " +
            "если персонаж не «Каитиф» и не заменил пустую клановую на свободную.",
        items: new[]
        {
            new VampireHelpItem("assamite", "Ассамиты (Assamite)",
                "Клановые: Стремительность, Сокрытие, Упокоение. Слабость: привязка к диаблери.",
                extra: "Стремительность / Сокрытие / Упокоение (Celerity / Obfuscate / Quietus)"),
            new VampireHelpItem("brujah", "Бруха (Brujah)",
                "Клановые: Стремительность, Мощь, Величие. Слабость: вспышки ярости.",
                extra: "Стремительность / Мощь / Величие (Celerity / Potence / Presence)"),
            new VampireHelpItem("followers_of_set", "Последователи Сета (Followers of Set)",
                "Клановые: Сокрытие, Величие, Серпентис. Слабость: солнце и дневной свет.",
                extra: "Сокрытие / Величие / Серпентис (Obfuscate / Presence / Serpentis)"),
            new VampireHelpItem("gangrel", "Гангрел (Gangrel)",
                "Клановые: Анимализм, Стойкость, Метаморфозы. Слабость: привязка к звериной форме.",
                extra: "Анимализм / Стойкость / Метаморфозы (Animalism / Fortitude / Protean)"),
            new VampireHelpItem("giovanni", "Джованни (Giovanni)",
                "Клановые: Доминирование, Некромантия, Мощь. Слабость: привязка к семейным связям.",
                extra: "Доминирование / Некромантия / Мощь (Dominate / Necromancy / Potence)"),
            new VampireHelpItem("lasombra", "Ласомбра (Lasombra)",
                "Клановые: Доминирование, Затмение, Мощь. Слабость: отражение в зеркалах.",
                extra: "Доминирование / Затмение / Мощь (Dominate / Obtenebration / Potence)"),
            new VampireHelpItem("malkavian", "Малкавиане (Malkavian)",
                "Клановые: Ясновидение, Помешательство, Сокрытие. Слабость: проклятие безумия.",
                extra: "Ясновидение / Помешательство / Сокрытие (Auspex / Dementation / Obfuscate)"),
            new VampireHelpItem("nosferatu", "Носферату (Nosferatu)",
                "Клановые: Анимализм, Сокрытие, Мощь. Слабость: уродство.",
                extra: "Анимализм / Сокрытие / Мощь (Animalism / Obfuscate / Potence)"),
            new VampireHelpItem("ravnos", "Равнос (Ravnos)",
                "Клановые: Анимализм, Фантасмагория, Стойкость. Слабость: привязка к Гадству.",
                extra: "Анимализм / Фантасмагория / Стойкость (Animalism / Chimerstry / Fortitude)"),
            new VampireHelpItem("tzimisce", "Цимисхи (Tzimisce)",
                "Клановые: Анимализм, Ясновидение, Преображение. Слабость: привязка к родовой земле.",
                extra: "Анимализм / Ясновидение / Преображение (Animalism / Auspex / Vicissitude)"),
            new VampireHelpItem("ventrue", "Вентру (Ventrue)",
                "Клановые: Доминирование, Стойкость, Величие. Слабость: привязка к изощрённому вкусу.",
                extra: "Доминирование / Стойкость / Величие (Dominate / Fortitude / Presence)"),
            new VampireHelpItem("toreador", "Тореадор (Toreador)",
                "Клановые: Ясновидение, Стремительность, Величие. Слабость: одержимость красотой.",
                extra: "Ясновидение / Стремительность / Величие (Auspex / Celerity / Presence)"),
            new VampireHelpItem("tremere", "Тремер (Tremere)",
                "Клановые: Ясновидение, Доминирование, Тауматургия. Слабость: привязка к сиру по крови.",
                extra: "Ясновидение / Доминирование / Тауматургия (Auspex / Dominate / Thaumaturgy)"),
            new VampireHelpItem("caitiff", "Каитиф (Caitiff)",
                "Без клановых дисциплин и без печати. Может выбрать любую дисциплину как первую.",
                extra: "Любые"),
            new VampireHelpItem("thin-blood", "Слабокровные (Thin-Blood)",
                "Поколение 13–15. Ограниченная дисциплина, ослабленные эффекты, доступ к Дисциплинам Тор'джир.",
                extra: "Варианты Слабокровных (Thin-Blood)"),
        });
}
