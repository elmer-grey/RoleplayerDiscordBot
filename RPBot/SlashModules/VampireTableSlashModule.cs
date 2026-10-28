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
/// Стол партии (блок J ST-инструментария): <c>/v_table</c> публикует
/// в канале компактную панель состояния всех привязанных персонажей —
/// Воля, Голод, здоровье (трек V20 + статусы), Опыт.
/// <para>Без систем прав (решение владельца, Пункт 11). Обновление — кнопкой
/// 🔄 на самой панели (edit-in-place).</para>
/// </summary>
public sealed class VampireTableSlashModule : ISlashCommandModule
{
    public string Name => "v_table";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_table",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
        => new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_table")
                .WithDescription(
                    "Стол партии: воля, голод, здоровье и опыт всех привязанных персонажей."),
        };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_table" => await HandleTableAsync(command),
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
            $"[v_table][INPUT] user={command.User.Id} guild={guildId} " +
            $"персонажей={bound.Count}");

        var embed = VampireTableEmbed.Build(bound);
        await command.RespondAsync(
            embed: embed,
            components: VampireTableComponents.Refresh(guildId));

        // Регистрируем сообщение для автосинхронизации: изменения любого
        // персонажа гильдии (debounce) будут перерендеривать и таблицу.
        try
        {
            var original = await command.GetOriginalResponseAsync();
            if (original != null)
            {
                var tableIndex = new VampireTableIndex(guildId);
                await tableIndex.LoadAsync();
                await tableIndex.RegisterAsync(command.Channel.Id, original.Id);
            }
        }
        catch (Exception ex)
        {
            // Регистрация не должна ронять публикацию: таблица просто
            // останется без автосинхронизации до следующего /v_table.
            BotLogger.Warn(LogCategory.System,
                $"[v_table] не смог зарегистрировать таблицу для синка: {ex.GetType().Name}: {ex.Message}");
        }

        BotLogger.Info(LogCategory.System,
            $"[v_table][SENT] user={command.User.Id} guild={guildId} " +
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