using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Воля и Здоровье.
/// </summary>
public static class VampireHelpWillpowerHealthCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "willpower_health",
        title: "Воля и Здоровье",
        topic: "Willpower / Health / Humanity",
        lead:
            "**Воля (Willpower)** — ресурс для преодоления внутренних и внешних препятствий. " +
            "Восстановление: 1 кубик за сцену по правилам, либо за «Consonance» (соответствие поступков Натуре) — " +
            "см. секцию «Архетип / Натура».\n\n" +
            "**Здоровье (Health)** — шкала повреждений (дисциплина «Стойкость» добавляет кубики сверху).\n\n" +
            "**Человечность (Humanity)** отражает меру сохранения человеческой личности. Шаг 5 это явный параметр, " +
            "попадает в лист.",
        items: new[]
        {
            new VampireHelpItem("willpower", "Willpower (Воля)",
                "Восстановление за сцену и за действие в духе Натуры.",
                levels: new Dictionary<int, string>
                {
                    [1] = "1 кубик/сцена.",
                    [3] = "3 кубика/сцена.",
                    [5] = "5 кубиков/сцена.",
                }),
            new VampireHelpItem("health", "Health (Здоровье)",
                "Damage track: Bruised, Hurt, Injured, Mauled, Crippled, Incapacitated.",
                levels: new Dictionary<int, string>
                {
                    [7] = "Вампир стартует с 7 хитами (×11 для Фераль).",
                    [5] = "5 хитов — лёгкий стартовый пакет.",
                    [3] = "3 хита — полусмертный старт.",
                }),
            new VampireHelpItem("humanity", "Humanity (Человечность)",
                "От 1 до 10. Каждый шаг ниже 10 — один Слабость / Недостаток."),
            new VampireHelpItem("consonance", "Consonance (Резонанс)",
                "Поступки в духе Натуры дают шанс восстановления Воли — правила в секции Архетип / Натура."),
        });
}
