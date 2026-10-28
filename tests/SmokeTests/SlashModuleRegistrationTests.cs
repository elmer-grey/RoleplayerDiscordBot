using System;
using System.Linq;
using Discord;
using Xunit;
using RPBot;
using RPBot.SlashModules;
using RPBot.VtM;

namespace SmokeTests;

/// <summary>
/// Предохранитель от краха регистрации slash-команд: Discord валидирует
/// имена/описания на клиенте (AtMost 100 для описаний, 32 для имён,
/// 25 для Choice), и нарушение валит весь запуск бота (см. лог
/// 20261028_163306: /vampire_stroll «пресет» = 112 символов).
/// Тест повторяет модульную часть CommandHandler.GetAllCommands и
/// прогоняет SlashCommandBuilder.Build() — те же проверки, что и Discord.
/// </summary>
public sealed class SlashModuleRegistrationTests
{
    private static ISlashCommandModule[] CreateModules() => new ISlashCommandModule[]
    {
        new VampireTopLevelSlashModule(new VampireCommands()),
        new VampireCombatSlashModule(),
        new VampireRollSlashModule(),
        new VampireStEditSlashModule(),
        new VampireTableSlashModule(),
        new VampireNpcWizardSlashModule(),
        new VampireStartSlashModule(),
        new VampireHelpSlashModule(),
    };

    private static void AssertValid(SlashCommandBuilder builder, string owner)
    {
        Assert.True(builder.Build() is not null);
        Assert.True(builder.Name.Length <= 32, $"{owner}: имя команды >32 символов.");
        if (!string.IsNullOrEmpty(builder.Description))
        {
            Assert.True(builder.Description.Length <= 100,
                $"{owner}: описание команды >100 символов.");
        }

        foreach (var option in builder.Options ?? new List<SlashCommandOptionBuilder>())
        {
            var tag = $"{owner}: опция «{option.Name}»";
            Assert.True(option.Name.Length <= 32, $"{tag}: имя >32 символов.");
            Assert.True((option.Description ?? "").Length <= 100, $"{tag}: описание >100 символов.");
            Assert.True((option.Choices?.Count ?? 0) <= 25, $"{tag}: Choice >25.");
        }
    }

    [Fact]
    public void AllSlashModules_RegisterValidCommands()
    {
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var module in CreateModules())
        {
            var builders = module.Register();
            Assert.NotEmpty(builders);

            foreach (var builder in builders)
            {
                Assert.True(seen.Add(builder.Name),
                    $"Дубликат имени команды: {builder.Name}");
                AssertValid(builder, module.GetType().Name);
            }
        }

        Assert.True(seen.Count >= 20,
            "Модульный реестр должен содержать все VtM-команды.");
    }

    [Fact]
    public void VampireRollModule_StrollOptionDescriptions_FitDiscordLimits()
    {
        var module = new VampireRollSlashModule();
        var stroll = module.Register().Single(b => b.Name == "vampire_stroll");

        var preset = stroll.Options.Single(o => o.Name == "пресет");
        Assert.True(preset.Description.Length <= 100,
            $"Описание опции «пресет» = {preset.Description.Length} симв. >100.");
        Assert.Contains("/vampire_stpreset", preset.Description);
    }
}