using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Достоинства и Недостатки (Merits/Flaws).
/// </summary>
public static class VampireHelpMeritsFlawsCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "merits_flaws",
        title: "Достоинства и Недостатки",
        topic: "Merits / Flaws — общий список",
        lead:
            "**Достоинства** — дают +1..+7 дополнительных очков опыта за игру (чем мощнее достоинство, тем дороже).\n\n" +
            "**Недостатки** — обратное: дают бонусные свободные пункты при создании персонажа (Шаг 5), которыми можно сразу поднять Дисциплины, Добродетели или Факты.\n\n" +
            "Стоимость конкретного достоинства или недостатка определяется его описанием в V20 стр. 110–115.",
        items: new[]
        {
            new VampireHelpItem("acute_sense", "Acute Sense (Острое чувство) [1 M]",
                "+1 на конкретное восприятие. Стоимость 1."),
            new VampireHelpItem("ambidextrous", "Ambidextrous (Двурукий) [1 M]",
                "+1 на любые ловкость-зависимые при использовании слабой руки."),
            new VampireHelpItem("blissful_touch", "Blissful Touch [2 M]",
                "Питание не ранит жертву (полное восстановление)."),
            new VampireHelpItem("beauty", "Beauty (Красота) [2 M]",
                "+1 Обаяние/Внешность в конкретном контексте."),
            new VampireHelpItem("catlike_balance", "Catlike Balance [1 M]",
                "Ловкость-ролл на сохранение равновесия без штрафов."),
            new VampireHelpItem("clairvoyance", "Clairvoyance [5 M]",
                "Предвидение дальних событий."),
            new VampireHelpItem("enemy", "Enemy (Враг) [1-5 F]",
                "Есть назойливый враг. Чем выше значение, тем мощнее враг. Бонус: +1..+5 очков."),
            new VampireHelpItem("gullible", "Gullible (Доверчивый) [2 F]",
                "Сложнее заметить обман. Бонус: +2 очков."),
            new VampireHelpItem("red_eyed", "Red-Eyed (Красные глаза) [1 F]",
                "Глаза наливаются красным при голоде."),
            new VampireHelpItem("shunned", "Shunned (Изгой) [1-4 F]",
                "Кэмеровский статус -1 или ещё хуже."),
            new VampireHelpItem("spectral", "Spectral Corruption [2 F]",
                "Отпечаток на крови — духи по-разному реагируют."),
        });
}
