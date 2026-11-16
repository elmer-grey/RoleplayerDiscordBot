using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// <c>/v_derangements</c> — СТ-инструмент расстройств (решение владельца
/// 2026-11-17): игроки больше не выбирают расстройства сами (кнопки блока
/// «Мораль» убраны). Мастер получает таблицу всех чарников гильдии
/// (с расстройствами и без), выбирает персонажа и начисляет/удаляет
/// расстройство через каскад SelectMenu — как в шаге 5.2 визарда.
/// <para>Ответ всегда эфемерный: расстройства — сценарная информация.</para>
/// </summary>
public sealed class VampireDerangementsSlashModule : ISlashCommandModule
{
    public string Name => "v_derangements";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_derangements",
    };

    /// <summary>Лимит строк таблицы в embed.</summary>
    private const int TableLimit = 20;

    /// <summary>Лимит опций SelectMenu (Discord).</summary>
    private const int MenuLimit = 25;

    public IReadOnlyList<SlashCommandBuilder> Register()
        => new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_derangements")
                .WithDescription(
                    "Расстройства гильдии (только для мастера): таблица + начислить/удалить.")
        };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_derangements" => await HandleAsync(command),
                _ => false,
            };
        }
        catch (Discord.Net.HttpException dex)
            when (dex.HttpCode == System.Net.HttpStatusCode.NotFound
                  || dex.HttpCode == System.Net.HttpStatusCode.BadRequest)
        {
            // Токен/форма уже истёк — Discord не примет ответ. Не роняем цепочку.
            return true;
        }
    }

    private async Task<bool> HandleAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync("Команда работает только на сервере.", ephemeral: true);
            return true;
        }

        // Доступ: администратор или мастер-роль из ServerConfig (как /v_stlist).
        var user = command.User as SocketGuildUser
            ?? (command.Channel as SocketGuildChannel)?.Guild.GetUser(command.User.Id);
        var config = Program.ServerConfigResolver?.Invoke(guildId);
        var isMaster = user is not null
            && (user.GuildPermissions.Administrator
                || (config?.MasterRoleId.HasValue == true
                    && user.Roles.Any(r => r.Id == config.MasterRoleId.Value)));
        if (!isMaster)
        {
            await command.RespondAsync(
                "🛇 Доступен только мастеру (роль мастера или администратор).",
                ephemeral: true);
            return true;
        }

        var storage = await VampireStorageCache.GetAsync(guildId);
        if (storage == null)
        {
            await command.RespondAsync("❌ Хранилище персонажей недоступно.", ephemeral: true);
            return true;
        }

        var all = storage.ListAll()
            .OrderBy(c => c.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (all.Count == 0)
        {
            await command.RespondAsync("На этом сервере пока нет чарников.", ephemeral: true);
            return true;
        }

        await command.RespondAsync(embed: BuildTableEmbed(all),
            components: BuildPickMenu(all), ephemeral: true);
        return true;
    }

    /// <summary>Таблица чарников: «имя — расстройства / нет расстройств».</summary>
    internal static Embed BuildTableEmbed(IReadOnlyList<VampireCharacter> characters)
    {
        var lines = new List<string>(characters.Count);
        var withDerangement = 0;
        foreach (var c in characters)
        {
            var derangements = c.Derangements ?? new List<string>();
            var value = derangements.Count == 0
                ? "нет расстройств"
                : string.Join(", ", derangements) + $" ({derangements.Count})";
            if (derangements.Count > 0) withDerangement++;
            var suffix = c.IsNpc ? " (NPC)" : "";
            lines.Add($"**{c.CharacterName}**{suffix} — {value}");
        }
        var body = string.Join("\n", lines.Take(TableLimit));
        if (lines.Count > TableLimit)
            body += $"\n_Показаны первые {TableLimit} из {lines.Count} — выбери персонажа в меню ниже._";

        return new EmbedBuilder
        {
            Title = $"🎭 Расстройства гильдии ({withDerangement}/{characters.Count})",
            Color = Color.Purple,
            Description = body,
        }
        .WithFooter("Выбери персонажа в меню — начислить или удалить расстройство")
        .Build();
    }

    /// <summary>SelectMenu персонажей (id персонажа в value).</summary>
    internal static MessageComponent BuildPickMenu(IReadOnlyList<VampireCharacter> characters)
    {
        var candidates = characters
            .Take(VampireDerangementStComponentsOptions.CandidateLimit)
            .Select(c =>
            {
                var derangements = c.Derangements ?? new List<string>();
                var hint = derangements.Count == 0
                    ? "нет расстройств"
                    : string.Join(", ", derangements) + $" ({derangements.Count})";
                return (c.CharacterId, c.CharacterName ?? "Без имени", hint);
            })
            .ToList();
        return VampireDerangementStComponents.BuildPickMenu(candidates);
    }

    private static class VampireDerangementStComponentsOptions
    {
        public const int CandidateLimit = 25;
    }

    /// <summary>Общая точка входа для меню расстройств (Program: vtm_drmg:*).</summary>
    public static async Task HandleComponentsAsync(SocketMessageComponent component)
    {
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            deferred = true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[DrmgSt] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        if (!VampireDerangementStComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await FollowupAsync(component, deferred, "⚠️ Не удалось разобрать меню расстройств.");
            return;
        }
        if (component.GuildId is not ulong guildId)
        {
            await FollowupAsync(component, deferred,
                "⚠️ Доступен только на сервере — вызови /v_derangements в канале гильдии.");
            return;
        }

        // Повторная ST-проверка на каждый шаг меню (как /v_stlist).
        var user = component.User as SocketGuildUser
            ?? (component.Channel as SocketGuildChannel)?.Guild.GetUser(component.User.Id);
        var config = Program.ServerConfigResolver?.Invoke(guildId);
        var isMaster = user is not null
            && (user.GuildPermissions.Administrator
                || (config?.MasterRoleId.HasValue == true
                    && user.Roles.Any(r => r.Id == config.MasterRoleId.Value)));
        if (!isMaster)
        {
            await FollowupAsync(component, deferred,
                "🛇 Только мастер может изменять расстройства.");
            return;
        }

        var storage = await VampireStorageCache.GetAsync(guildId);
        if (storage == null)
        {
            await FollowupAsync(component, deferred, "❌ Хранилище персонажей недоступно.");
            return;
        }

        switch (action)
        {
            case DerangementStAction.Pick:
            {
                var values = component.Data.Values;
                if (values == null || values.Count == 0
                    || !Guid.TryParseExact(values.First(), "N", out var pickedId))
                {
                    await FollowupAsync(component, deferred, "ℹ️ Персонаж не выбран.");
                    return;
                }
                var picked = storage.GetByCharacterId(pickedId);
                if (picked == null)
                {
                    await FollowupAsync(component, deferred, "❌ Чарник не найден.");
                    return;
                }
                await ShowCardAsync(component, picked, "Персонаж выбран.");
                return;
            }
            case DerangementStAction.Add:
            {
                var character = storage.GetByCharacterId(charId);
                if (character == null)
                {
                    await FollowupAsync(component, deferred, "❌ Чарник не найден.");
                    return;
                }
                var values = component.Data.Values;
                if (values == null || values.Count == 0)
                {
                    await FollowupAsync(component, deferred, "ℹ️ Расстройство не выбрано.");
                    return;
                }
                var name = values.First();
                character.Derangements ??= new List<string>();
                if (character.Derangements.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    await FollowupAsync(component, deferred,
                        $"ℹ️ У «{character.CharacterName}» уже есть «{name}».");
                    return;
                }
                character.Derangements.Add(name);
                await storage.UpsertAsync(character);
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    guildId, charId, component.User.Id);
                await ShowCardAsync(component, character,
                    $"✅ Начислено расстройство «{name}»" +
                    (VampireDerangementCatalog.Describe(name) is { } desc && desc.Length > 0
                        ? $": {desc}"
                        : "."));
                return;
            }
            case DerangementStAction.Remove:
            {
                var character = storage.GetByCharacterId(charId);
                if (character == null)
                {
                    await FollowupAsync(component, deferred, "❌ Чарник не найден.");
                    return;
                }
                var values = component.Data.Values;
                if (values == null || values.Count == 0)
                {
                    await FollowupAsync(component, deferred, "ℹ️ Расстройство не выбрано.");
                    return;
                }
                var name = values.First();
                if ((character.Derangements?.RemoveAll(d =>
                        string.Equals(d, name, StringComparison.OrdinalIgnoreCase)) ?? 0) <= 0)
                {
                    await FollowupAsync(component, deferred,
                        $"ℹ️ У «{character.CharacterName}» нет расстройства «{name}».");
                    return;
                }
                await storage.UpsertAsync(character);
                await VampireSyncHelper.RequestImmediateSyncAsync(
                    guildId, charId, component.User.Id);
                await ShowCardAsync(component, character, $"✅ Удалено расстройство «{name}».");
                return;
            }
        }
    }

    /// <summary>Карточка персонажа в исходном сообщении (edit) или followup.</summary>
    private static async Task ShowCardAsync(
        SocketMessageComponent component, VampireCharacter character, string note)
    {
        var derangements = character.Derangements ?? new List<string>();
        var lines = derangements.Count == 0
            ? "нет расстройств"
            : string.Join("\n", derangements.Select(d =>
                $"• **{d}**" + (VampireDerangementCatalog.IsKnown(d) ? "" : " (заметка мастера)")));

        var eb = new EmbedBuilder
        {
            Title = $"🎭 Расстройства: {character.CharacterName}{(character.IsNpc ? " (NPC)" : "")}",
            Color = Color.Purple,
            Description = $"{note}\n\n{lines}",
        };
        if (derangements.Count > 0
            && VampireDerangementCatalog.Describe(derangements[0]) is { } hint && hint.Length > 0)
        {
            eb.WithFooter("Эффект первого по списку: " + hint);
        }
        else
        {
            eb.WithFooter("Расстройства лечатся ролево: время, терапия, сюжет (V20 стр. 313–317)");
        }
        var embed = eb.Build();

        var message = component.Message;
        if (message != null)
        {
            try
            {
                await message.ModifyAsync(props =>
                {
                    props.Content = null;
                    props.Embed = embed;
                    props.Components = VampireDerangementStComponents
                        .BuildCardMenus(character.CharacterId, derangements);
                });
                return;
            }
            catch (Exception ex)
            {
                try { BotLogger.Warn(LogCategory.VtM,
                    $"[DrmgSt] ModifyAsync не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
            }
        }
        await FollowupComponentsAsync(component, embed,
            VampireDerangementStComponents.BuildCardMenus(character.CharacterId, derangements));
    }

    private static async Task FollowupAsync(
        SocketMessageComponent component, bool deferred, string text)
    {
        if (!deferred)
        {
            try { await component.RespondAsync(text, ephemeral: !component.IsDmInteraction()); }
            catch (Exception ex) { WarnFollowup(component, "RespondAsync", ex); }
            return;
        }
        try { await component.FollowupAsync(text, ephemeral: !component.IsDmInteraction()); }
        catch (Exception ex) { WarnFollowup(component, "FollowupAsync", ex); }
    }

    private static async Task FollowupComponentsAsync(
        SocketMessageComponent component, Embed embed, MessageComponent components)
    {
        try
        {
            await component.FollowupAsync(embed: embed, components: components,
                ephemeral: !component.IsDmInteraction());
        }
        catch (Exception ex) { WarnFollowup(component, "FollowupAsync(card)", ex); }
    }

    private static void WarnFollowup(SocketMessageComponent component, string op, Exception ex)
    {
        try
        {
            BotLogger.Warn(LogCategory.VtM,
                $"[DrmgSt/{op}] user={component.User.Id} {ex.GetType().Name}: {ex.Message}");
        }
        catch { }
    }
}
