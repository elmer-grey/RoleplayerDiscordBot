using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Фоны (Backgrounds).
/// </summary>
public static class VampireHelpBackgroundsCatalog
{
    /// <summary>
    /// Найти запись фона по русскому имени (например, «Союзники» в «Allies (Союзники)»).
    /// Регистронезависимо. null если не нашли.
    /// </summary>
    public static VampireHelpItem? FindByRussianName(string? russianName)
    {
        if (string.IsNullOrWhiteSpace(russianName)) return null;
        var needle = russianName.Trim();
        foreach (var item in BuildSection().Items)
        {
            var name = item.Name ?? "";
            // Извлекаем русскую часть из скобок. Если скобок нет — сравниваем по всему Name.
            var open = name.IndexOf('(');
            var close = name.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                var ru = name.Substring(open + 1, close - open - 1).Trim();
                if (string.Equals(ru, needle, System.StringComparison.OrdinalIgnoreCase))
                    return item;
            }
            else if (string.Equals(name, needle, System.StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }
        return null;
    }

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
