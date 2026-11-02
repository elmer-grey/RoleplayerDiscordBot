using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// NPC-визард (блок G ST-инструментария): <c>/v_stnpc</c> открывает в
/// ЛС упрощённый визард создания NPC — без капов и минимальных порогов,
/// все шаги разблокированы сразу (решение владельца).
/// <para>Без систем прав (решение владельца, Пункт 11).</para>
/// </summary>
public sealed class VampireNpcWizardSlashModule : ISlashCommandModule
{
    public string Name => "v_stnpc";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_stnpc",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
        => new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_stnpc")
                .WithDescription(
                    "Создание NPC пошагово, без ограничений. Откроется в личных сообщениях."),
        };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_stnpc" => await HandleStartAsync(command),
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

    private async Task<bool> HandleStartAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync(
                "Команда работает только на сервере.", ephemeral: !command.IsDmInteraction());
            return true;
        }

        BotLogger.Info(LogCategory.System,
            $"[v_npc][INPUT] user={command.User.Id} guild={guildId}");

        // Рендер визарда может занять время — отвечаем followup'ом после.
        bool deferSucceeded;
        try
        {
            await command.DeferAsync(ephemeral: !command.IsDmInteraction());
            deferSucceeded = true;
        }
        catch (Exception deferEx)
        {
            BotLogger.Warn(LogCategory.Cmd,
                $"[v_npc] DeferAsync failed: {deferEx.Message}");
            deferSucceeded = false;
        }

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        var user = guild?.GetUser(command.User.Id) ?? command.User as SocketUser;
        if (user == null)
        {
            await RespondOrFollowupAsync(command, deferSucceeded,
                "Не удалось определить пользователя на сервере.", ephemeral: !command.IsDmInteraction());
            return true;
        }

        var session = VampireNpcWizardRegistry.Instance.Get(guildId, command.User.Id);
        if (session == null)
        {
            session = new VampireNpcWizardSession
            {
                GuildId = guildId,
                UserId = command.User.Id,
                User = user,
            };
            VampireNpcWizardRegistry.Instance.Set(guildId, command.User.Id, session);
        }
        else
        {
            // Повторный вызов: пользователь сохранил свой прежний черновик.
            session.User = user;
        }

        IDMChannel dm;
        try
        {
            dm = await user.CreateDMChannelAsync();
            if (dm == null)
            {
                await RespondOrFollowupAsync(command, deferSucceeded,
                    "Не удалось открыть личные сообщения: Discord вернул пустой канал. " +
                    "Разблокируйте ЛС в настройках Discord и повторите.",
                    ephemeral: !command.IsDmInteraction());
                return true;
            }
        }
        catch (Exception ex)
        {
            await RespondOrFollowupAsync(command, deferSucceeded,
                $"Не удалось открыть личные сообщения: {ex.Message}. " +
                "Разблокируйте ЛС в настройках Discord и повторите.",
                ephemeral: !command.IsDmInteraction());
            return true;
        }

        // Повторный вызов поверх старого меню: удаляем прежнее, чтобы в ЛС
        // не пухли старые экраны (как CleanupOrphanedWizardScreensAsync).
        if (session.MenuMessageId != 0)
        {
            try
            {
                var oldMenu = await dm.GetMessageAsync(session.MenuMessageId) as IUserMessage;
                if (oldMenu != null) await oldMenu.DeleteAsync();
            }
            catch { }
            session.MenuMessageId = 0;
        }

        try
        {
            await VampireNpcWizardDmHandler.SendMenuAsync(dm, session);
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.System,
                $"[v_npc] Меню не отправлено: {ex.GetType().Name}: {ex.Message}");
            await RespondOrFollowupAsync(command, deferSucceeded,
                "Не удалось отправить меню визарда в ЛС. Проверь, что бот может вам писать.",
                ephemeral: !command.IsDmInteraction());
            return true;
        }

        session.DmChannel = dm;
        await RespondOrFollowupAsync(command, deferSucceeded,
            "📨 Открыл ЛС — визард NPC там. Выбирай шаг кнопкой и жди подсказку.",
            ephemeral: !command.IsDmInteraction());

        BotLogger.Info(LogCategory.System,
            $"[v_npc][SENT] start user={command.User.Id} guild={guildId}");
        return true;
    }

    private static async Task RespondOrFollowupAsync(
        SocketSlashCommand command, bool deferSucceeded, string message, bool ephemeral)
    {
        try
        {
            if (deferSucceeded)
                await command.FollowupAsync(message, ephemeral: ephemeral);
            else
                await command.RespondAsync(message, ephemeral: ephemeral);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Cmd, $"[v_npc] Ответ не отправлен: {ex.Message}");
        }
    }

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        await command.RespondAsync("Неизвестная команда.", ephemeral: !command.IsDmInteraction());
        return true;
    }
}