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
            "Клан определяет три каузальные дисциплины, печать клана и слабость.\n" +
            "Каузальные дисциплины покупаются на старте по 3 точки (шаг 4.1), " +
            "если персонаж не Caitiff и не заменил пустую каузальную на свободную.",
        items: new[]
        {
            new VampireHelpItem("assamite", "Assamite (Ассамиты)",
                "Каузальные: Quietus, Celerity, Obfuscate. Слабость: привязка к диаблери.",
                extra: "Quietus / Celerity / Obfuscate"),
            new VampireHelpItem("brujah", "Brujah (Бруха)",
                "Каузальные: Celerity, Potence, Presence. Слабость: вспышки ярости.",
                extra: "Celerity / Potence / Presence"),
            new VampireHelpItem("followers_of_set", "Followers of Set (Последователи Сета)",
                "Каузальные: Obfuscate, Presence, Serpentis. Слабость: солнце и дневной свет.",
                extra: "Obfuscate / Presence / Serpentis"),
            new VampireHelpItem("gangrel", "Gangrel (Гангрел)",
                "Каузальные: Animalism, Fortitude, Protean. Слабость: привязка к звериной форме.",
                extra: "Animalism / Fortitude / Protean"),
            new VampireHelpItem("giovanni", "Giovanni (Джованни)",
                "Каузальные: Dominate, Necromancy, Potence. Слабость: привязка к семейным связям.",
                extra: "Dominate / Necromancy / Potence"),
            new VampireHelpItem("lasombra", "Lasombra (Ласомбра)",
                "Каузальные: Dominate, Obtenebration, Potence. Слабость: отражение в зеркалах.",
                extra: "Dominate / Obtenebration / Potence"),
            new VampireHelpItem("malkavian", "Malkavian (Малкавиане)",
                "Каузальные: Auspex, Dementation, Obfuscate. Слабость: проклятие безумия.",
                extra: "Auspex / Dementation / Obfuscate"),
            new VampireHelpItem("nosferatu", "Nosferatu (Носферату)",
                "Каузальные: Animalism, Obfuscate, Potence. Слабость: уродство.",
                extra: "Animalism / Obfuscate / Potence"),
            new VampireHelpItem("ravnos", "Ravnos (Равнос)",
                "Каузальные: Animalism, Chimerstry, Fortitude. Слабость: привязка к Гадству.",
                extra: "Animalism / Chimerstry / Fortitude"),
            new VampireHelpItem("tzimisce", "Tzimisce (Цимисхи)",
                "Каузальные: Animalism, Auspex, Vicissitude. Слабость: привязка к родовой земле.",
                extra: "Animalism / Auspex / Vicissitude"),
            new VampireHelpItem("ventrue", "Ventrue (Вентру)",
                "Каузальные: Dominate, Fortitude, Presence. Слабость: привязка к изощрённому вкусу.",
                extra: "Dominate / Fortitude / Presence"),
            new VampireHelpItem("toreador", "Toreador (Тореадор)",
                "Каузальные: Auspex, Celerity, Presence. Слабость: одержимость красотой.",
                extra: "Auspex / Celerity / Presence"),
            new VampireHelpItem("tremere", "Tremere (Тремер)",
                "Каузальные: Auspex, Dominate, Thaumaturgy. Слабость: привязка к сиру по крови.",
                extra: "Auspex / Dominate / Thaumaturgy"),
            new VampireHelpItem("caitiff", "Caitiff (Кайтифф)",
                "Без каузальных и без печати. Может выбрать любую дисциплину как первую.",
                extra: "Любые"),
            new VampireHelpItem("thin-blood", "Thin-Blood (Слабокровные)",
                "Поколение 13–15. Ограниченная дисциплина, ослабленные эффекты, доступ к Дисциплинам Тор'джир.",
                extra: "Thin-Blood варианты"),
        });
}
