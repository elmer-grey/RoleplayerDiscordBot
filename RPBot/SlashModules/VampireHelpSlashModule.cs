using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// <c>/vampire_help</c> — отдельная команда справки по VtM, не привязанная
/// к листу конкретного персонажа. Выводит краткое описание всех элементов
/// выбранного раздела (архетипы, дисциплины, фоны и т.п.).
/// </summary>
/// <remarks>
/// <para>Отличие от «Помощи» под листом персонажа:
/// <see cref="VampireHelpEmbed.Build"/> вызывается с <c>draft=null</c>,
/// поэтому личная подсветка («Твои значения») не показывается —
/// только каталожный список.</para>
/// <para>Аргумент <c>section</c> — обязательный SelectMenu с 9 разделами
/// каталога (см. <see cref="VampireHelpCatalog.AllSections"/>).
/// Пагинация между разделами — кнопками ◀ Назад / Вперёд ▶.</para>
/// </remarks>
public sealed class VampireHelpSlashModule : ISlashCommandModule
{
    public string Name => "vampire-help";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "vampire_help",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
    {
        var sections = VampireHelpCatalog.AllSections();

        var sectionOption = new SlashCommandOptionBuilder()
            .WithName("section")
            .WithDescription("Раздел справки.")
            .WithType(ApplicationCommandOptionType.String)
            .WithRequired(true);
        foreach (var s in sections)
            sectionOption.AddChoice(s.Title, s.Key);

        return new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("vampire_help")
                .WithDescription("Краткая справка по разделу VtM (без листа персонажа).")
                .AddOption(sectionOption),
        };
    }

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        if (command.CommandName != "vampire_help")
            return false;

        var sectionKey = command.Data.Options
            .FirstOrDefault(o => o.Name == "section")?.Value as string;
        if (string.IsNullOrEmpty(sectionKey))
        {
            await command.RespondAsync("⚠️ Не указан раздел справки.", ephemeral: true);
            return true;
        }

        var section = VampireHelpCatalog.FindSection(sectionKey);
        if (section == null)
        {
            await command.RespondAsync(
                $"⚠️ Раздел «{sectionKey}» не найден в каталоге.", ephemeral: true);
            return true;
        }

        // Краткий режим: draft=null → нет поля «Твои значения», только Items.
        var embed = VampireHelpEmbed.Build(section.Key, draft: null);

        // Кнопки: SelectMenu + ◀/▶ секции + страничная навигация (если раздел
        // разбит на страницы, например «Достоинства и недостатки»).
        var components = VampireHelpComponents.BuildFullOverlay(
            section.Key, 0, VampireHelpEmbed.CalcPageCount(section.Key));

        // Эфемерный ответ: справку и её кнопки видит/нажимает только вызвавший
        // (не-эфемерная версия позволяла любому сервер-мейту кнопки нажимать).
        // Побочка ephemeral — исчезает вместе со всплывающим окном; владелец
        // выбрал этот вариант осознанно (19.10.2026). Ошибки ниже — ephemeral.
        await command.RespondAsync(embed: embed, components: components, ephemeral: true);
        return true;
    }
}
