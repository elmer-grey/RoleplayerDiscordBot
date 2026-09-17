using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Фоны (Backgrounds).
/// </summary>
public static class VampireHelpBackgroundsCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "backgrounds",
        title: "Фоны",
        topic: "Шпаргалка по фонам V20",
        lead:
            "Фоны отражают ресурсы, связи и привилегии персонажа. Уровень 1..5.\n" +
            "Шаг 4.2 в визарде работает с **фактами** — конкретными экземплярами, например " +
            "«Убежище», «Слуги», «Влияние».",
        items: new[]
        {
            new VampireHelpItem("allies", "Allies (Союзники)",
                "Люди, готовые помочь без явных причин."),
            new VampireHelpItem("ancestors", "Ancestors (Предки)",
                "Духи предков-помощников (Миньон / Тзин / Р'бей)."),
            new VampireHelpItem("arcane", "Arcane (Скрытые тайны)",
                "Аксессуары, лей-линии и арканы."),
            new VampireHelpItem("artifact", "Artifact (Артефакты)",
                "Сверхъестественные предметы."),
            new VampireHelpItem("contacts", "Contacts (Контакты)",
                "Информаторы по интересам."),
            new VampireHelpItem("domain", "Domain (Владения)",
                "Контроль над территорией."),
            new VampireHelpItem("elder_fellowship", "Elder Fellowship (Старейшина)",
                "Покровительство старейшины."),
            new VampireHelpItem("fame", "Fame (Известность)",
                "Публичная известность. Внимание — и проблемы."),
            new VampireHelpItem("generation", "Generation (Поколение)",
                "При рождении — определяет стартовую силу крови."),
            new VampireHelpItem("herd", "Herd (Стадо)",
                "Безопасные источники крови."),
            new VampireHelpItem("influence", "Influence (Влияние)",
                "Связи в политических и бизнес-кругах."),
            new VampireHelpItem("mentor", "Mentor (Наставник)",
                "Наставник, помогающий советом и связями."),
            new VampireHelpItem("mythic_background", "Mythic Bg. (Мифический фон)",
                "Связи в сверхъестественном мире (Цена указана в описании)."),
            new VampireHelpItem("resources", "Resources (Ресурсы)",
                "Деньги, недвижимость и доступ к ним."),
            new VampireHelpItem("retainers", "Retainers (Слуги)",
                "Смертные/некоторые сверхъестественные слуги."),
            new VampireHelpItem("status", "Status (Статус)",
                "Репутация в Камарилье или ином секторе."),
            new VampireHelpItem("haven", "Haven (Убежище)",
                "Безопасность места сна и дневного укрытия."),
        });
}
