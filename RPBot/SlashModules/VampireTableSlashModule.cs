using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Стол партии (блок J ST-инструментария): <c>/vampire_table</c> публикует
/// в канале компактную панель состояния всех привязанных персонажей —
/// Воля, Голод, здоровье (трек V20 + статусы), Опыт.
/// <para>Без систем прав (решение владельца, Пункт 11). Обновление — кнопкой
/// 🔄 на самой панели (edit-in-place).</para>
/// </summary>
public sealed class VampireTableSlashModule : ISlashCommandModule
{
    public string Name => "vampire_table";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "vampire_table",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
        => new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("vampire_table")
                .WithDescription(
                    "Стол партии: воля, голод, здоровье и опыт всех привязанных персонажей."),
        };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "vampire_table" => await HandleTableAsync(command),
                _ => await UnknownAsync(command),
            };
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == HttpStatusCode.NotFound
                  || dex.HttpCode == HttpStatusCode.BadRequest)
        {
            // Токен/форма уже истёк — Discord не примет ответ. Не роняем цепочку.
            return true;
        }
    }

    private async Task<bool> HandleTableAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync(
                "Команда работает только на сервере.", ephemeral: true);
            return true;
        }

        var bound = await LoadBoundAsync(guildId);

        BotLogger.Info(LogCategory.System,
            $"[vampire_table][INPUT] user={command.User.Id} guild={guildId} " +
            $"персонажей={bound.Count}");

        var embed = VampireTableEmbed.Build(bound);
        await command.RespondAsync(
            embed: embed,
            components: VampireTableComponents.Refresh(guildId));

        BotLogger.Info(LogCategory.System,
            $"[vampire_table][SENT] user={command.User.Id} guild={guildId} " +
            $"персонажей={bound.Count}");
        return true;
    }

    /// <summary>
    /// Привязанные персонажи гильдии (PlayerId != 0), отсортированные по имени.
    /// Используется и slash-командой, и кнопкой «🔄 Обновить» в Program.cs.
    /// </summary>
    internal static async Task<List<VampireCharacter>> LoadBoundAsync(ulong guildId)
    {
        var storage = await VampireStorageCache.GetAsync(guildId);
        return VampireTableEmbed.FilterBound(storage?.ListAll());
    }

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        await command.RespondAsync("Неизвестная команда.", ephemeral: true);
        return true;
    }
}