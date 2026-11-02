using System;
using Discord;

namespace RPBot.VtM;

/// <summary>Действия кнопок меню NPC-визарда (блок G ST-инструментария).</summary>
public enum VampireNpcWizardAction
{
    /// <summary>Шаг 1: имя и клан (остальное — био).</summary>
    Concept,
    /// <summary>Шаг 2: характеристики.</summary>
    Attributes,
    /// <summary>Шаг 3: способности.</summary>
    Abilities,
    /// <summary>Шаг 4: дисциплины.</summary>
    Disciplines,
    /// <summary>Шаг 5: достоинства.</summary>
    Merits,
    /// <summary>Шаг 6: изъяны.</summary>
    Flaws,
    /// <summary>Шаг 7: состояние (Воля/Голод/Человечность/Опыт/Здоровье).</summary>
    State,
    /// <summary>Переключить создаваемое существо: вампир ↔ человек.</summary>
    Kind,
    /// <summary>Сохранить NPC в хранилище (PlayerId = 0).</summary>
    Save,
    /// <summary>Отменить и выбросить черновик.</summary>
    Cancel,
}

/// <summary>
/// Кнопки меню NPC-визарда. Все шаги доступны сразу — упрощённый визард
/// без капов и порогов (решение владельца, блок G ST-инструментария).
/// </summary>
public static class VampireNpcWizardComponents
{
    /// <summary>Префикс customId всех кнопок визарда.</summary>
    public const string Prefix = "vtm_npc";

    /// <summary>Собрать customId кнопки (2 части — действия, состояние в реестре).</summary>
    public static string BuildId(VampireNpcWizardAction action)
        => Prefix + ":" + ActionToString(action);

    /// <summary>Разобрать customId. True только у наших кнопок.</summary>
    public static bool TryParse(string customId, out VampireNpcWizardAction action)
    {
        action = VampireNpcWizardAction.Concept;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(Prefix + ":", StringComparison.Ordinal)) return false;
        var token = customId.Substring(Prefix.Length + 1);
        if (TryTokenToAction(token, out var parsed))
        {
            action = parsed;
            return true;
        }
        return false;
    }

    /// <summary>Быстрая проверка префикса для маршрутизации кнопок.</summary>
    public static bool IsOurButton(string customId)
        => !string.IsNullOrEmpty(customId)
           && customId.StartsWith(Prefix + ":", StringComparison.Ordinal);

    /// <summary>
    /// Меню визарда — все шаги разблокированы сразу. В режиме «человек»
    /// шаг «Дисциплины» скрыт (у смертного их нет), а кнопка переключения
    /// показывает противоположный режим.
    /// </summary>
    public static MessageComponent Menu(bool isHuman = false)
    {
        var builder = new ComponentBuilder()
            .WithButton(new ButtonBuilder()
                .WithLabel(isHuman ? "🚶 Человек" : "🧛 Вампир")
                .WithStyle(ButtonStyle.Success)
                .WithCustomId(BuildId(VampireNpcWizardAction.Kind)))
            .WithButton(new ButtonBuilder()
                .WithLabel("1️⃣ Имя и клан")
                .WithStyle(ButtonStyle.Primary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Concept)))
            .WithButton(new ButtonBuilder()
                .WithLabel("2️⃣ Характеристики")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Attributes)))
            .WithButton(new ButtonBuilder()
                .WithLabel("3️⃣ Способности")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Abilities)));
        if (!isHuman)
        {
            builder.WithButton(new ButtonBuilder()
                .WithLabel("4️⃣ Дисциплины")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Disciplines)));
        }
        builder
            .WithButton(new ButtonBuilder()
                .WithLabel("5️⃣ Достоинства")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Merits)))
            .WithButton(new ButtonBuilder()
                .WithLabel("6️⃣ Изъяны")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.Flaws)))
            .WithButton(new ButtonBuilder()
                .WithLabel("7️⃣ Состояние")
                .WithStyle(ButtonStyle.Secondary)
                .WithCustomId(BuildId(VampireNpcWizardAction.State)))
            .WithButton(new ButtonBuilder()
                .WithLabel("💾 Сохранить NPC")
                .WithStyle(ButtonStyle.Success)
                .WithCustomId(BuildId(VampireNpcWizardAction.Save)))
            .WithButton(new ButtonBuilder()
                .WithLabel("❌ Отменить")
                .WithStyle(ButtonStyle.Danger)
                .WithCustomId(BuildId(VampireNpcWizardAction.Cancel)));
        return builder.Build();
    }

    private static string ActionToString(VampireNpcWizardAction action) => action switch
    {
        VampireNpcWizardAction.Concept => "concept",
        VampireNpcWizardAction.Attributes => "attributes",
        VampireNpcWizardAction.Abilities => "abilities",
        VampireNpcWizardAction.Disciplines => "disciplines",
        VampireNpcWizardAction.Merits => "merits",
        VampireNpcWizardAction.Flaws => "flaws",
        VampireNpcWizardAction.State => "state",
        VampireNpcWizardAction.Kind => "kind",
        VampireNpcWizardAction.Save => "save",
        VampireNpcWizardAction.Cancel => "cancel",
        _ => "unknown",
    };

    private static bool TryTokenToAction(string token, out VampireNpcWizardAction action)
    {
        switch (token)
        {
            case "concept": action = VampireNpcWizardAction.Concept; return true;
            case "attributes": action = VampireNpcWizardAction.Attributes; return true;
            case "abilities": action = VampireNpcWizardAction.Abilities; return true;
            case "disciplines": action = VampireNpcWizardAction.Disciplines; return true;
            case "merits": action = VampireNpcWizardAction.Merits; return true;
            case "flaws": action = VampireNpcWizardAction.Flaws; return true;
            case "state": action = VampireNpcWizardAction.State; return true;
            case "kind": action = VampireNpcWizardAction.Kind; return true;
            case "save": action = VampireNpcWizardAction.Save; return true;
            case "cancel": action = VampireNpcWizardAction.Cancel; return true;
            default: action = VampireNpcWizardAction.Concept; return false;
        }
    }
}