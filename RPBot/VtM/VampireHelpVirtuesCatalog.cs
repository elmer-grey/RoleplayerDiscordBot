using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Раздел справки VtM: Добродетели (Conscience / Self-Control / Courage).
/// </summary>
/// <remarks>
/// <para>Жёстко зашит в код — содержимое стабильное и версионируется вместе с ботом.
/// Если потребуется редактировать без перекомпиляции — перевести на JSON по образцу
/// <see cref="VampireHelpArchetypeCatalog"/>.</para>
/// </remarks>
public static class VampireHelpVirtuesCatalog
{
    public static VampireHelpSection BuildSection() => new VampireHelpSection(
        key: "virtues",
        title: "Добродетели",
        topic: "Conscience / Self-Control / Courage (шпаргалка)",
        lead:
            "**Conscience** — добродетель Совести. Определяет, насколько персонаж придерживается моральных ограничений своей Натуры.\n" +
            "**Self-Control** — добродетель Самообладания. Определяет, насколько персонаж управляет своими импульсами и волей.\n" +
            "**Courage** — добродетель Храбрости. Определяет, насколько персонаж противостоит страху и искушениям.\n\n" +
            "Каждая добродетель измеряется от 1 до 5 и влияет на максимальный уровень Воли и общий «порог» сопротивления.",
        items: new[]
        {
            new VampireHelpItem("conscience", "Conscience (Совесть)",
                "Мера моральных ограничений персонажа. Используется для роллов «устоять перед искушением» в духе Натуры."),
            new VampireHelpItem("self_control", "Self-Control (Самообладание)",
                "Мера контроля импульсов (гнев, голод, желания). Используется для роллов «устоять перед зовом зверя»."),
            new VampireHelpItem("courage", "Courage (Храбрость)",
                "Мера готовности встретиться со страхом, болью и опасностью. Используется для роллов против ужаса."),
        });

    /// <summary>
    /// Описание конкретной добродетели для bundle (по level 1..5).
    /// </summary>
    public static string Format(int dots, string kind)
    {
        var tier = dots switch
        {
            >= 5 => "высочайший",
            4 => "превосходный",
            3 => "выраженный",
            2 => "прочный",
            _ => "базовый"
        };
        return $"{KindRu(kind)} — {dots} ({tier})";
    }

    private static string KindRu(string kind) => kind?.ToLowerInvariant() switch
    {
        "conscience" => "Совесть",
        "self_control" or "selfcontrol" => "Самообладание",
        "courage" => "Храбрость",
        _ => kind
    };
}
