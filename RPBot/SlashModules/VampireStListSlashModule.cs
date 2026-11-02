using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// <c>/v_stlist</c> — список всех созданных NPC со статами, только для
/// мастера (решение владельца 2026-11-03). Без опции «персонаж» — краткий
/// список; с именем NPC — полный лист одного NPC (все статы).
/// <para>Ответ всегда эфемерный: список NPC — сценарная информация,
/// игрокам её видеть не нужно (NPC скрыты и из автодополнения).</para>
/// </summary>
public sealed class VampireStListSlashModule : ISlashCommandModule
{
    public string Name => "v_stlist";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_stlist",
    };

    /// <summary>Сколько NPC показывать в кратком списке (лимит строк embed).</summary>
    private const int SummaryLimit = 20;

    /// <summary>Сколько символов Био печатать в полном листе.</summary>
    private const int BioPreviewLength = 500;

    public IReadOnlyList<SlashCommandBuilder> Register()
        => new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_stlist")
                .WithDescription(
                    "Список всех NPC сервера (только для мастера). С именем — полный лист NPC.")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("персонаж")
                    .WithDescription("Имя NPC для полного листа (необязательно).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
        };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_stlist" => await HandleStListAsync(command),
                _ => await UnknownAsync(command),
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

    private async Task<bool> HandleStListAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync(
                "Команда работает только на сервере.", ephemeral: !command.IsDmInteraction());
            return true;
        }

        // Доступ: администратор или мастер-роль из ServerConfig
        // (как /queue-валидация; без заданной роли — только админы).
        var user = command.User as SocketGuildUser
            ?? (command.Channel as SocketGuildChannel)?.Guild
                .GetUser(command.User.Id);
        var config = Program.ServerConfigResolver?.Invoke(guildId);
        var isMaster = user is not null
            && (user.GuildPermissions.Administrator
                || (config?.MasterRoleId.HasValue == true
                    && user.Roles.Any(r => r.Id == config.MasterRoleId.Value)));
        if (!isMaster)
        {
            await command.RespondAsync(
                "🛇 Список NPC доступен только мастеру (роль мастера или администратор).",
                ephemeral: !command.IsDmInteraction());
            return true;
        }

        VampireStorage? storage = null;
        try
        {
            storage = await VampireStorageCache.GetAsync(guildId);
        }
        catch
        {
            // fallthrough — ниже ответ «хранилище недоступно».
        }
        if (storage == null)
        {
            await command.RespondAsync(
                "❌ Хранилище персонажей недоступно.", ephemeral: !command.IsDmInteraction());
            return true;
        }

        var npcFilterOption = (command.Data.Options ?? Array.Empty<SocketSlashCommandDataOption>())
            .FirstOrDefault(o => o.Name == "персонаж")?.Value?.ToString();
        var npcs = storage.ListAll()
            .Where(c => c.IsNpc)
            .OrderBy(c => c.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        BotLogger.Info(LogCategory.Cmd,
            $"[v_stlist] user={command.User.Id} guild={guildId} " +
            $"npc={npcs.Count} withName={!string.IsNullOrWhiteSpace(npcFilterOption)}");

        if (!string.IsNullOrWhiteSpace(npcFilterOption))
        {
            await RespondSingleAsync(command, storage, npcs, npcFilterOption!.Trim());
            return true;
        }

        await RespondSummaryAsync(command, npcs);
        return true;
    }

    /// <summary>Краткий список всех NPC: по строке на NPC.</summary>
    private static async Task RespondSummaryAsync(
        SocketSlashCommand command, IReadOnlyList<VampireCharacter> npcs)
    {
        if (npcs.Count == 0)
        {
            await command.RespondAsync(
                "На этом сервере ещё нет NPC. Создать — `/v_stnpc`.",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        var eb = new EmbedBuilder
        {
            Title = $"🕵️ NPC сервера ({npcs.Count})",
            Color = VampireSheetEmbed.DefaultColor,
            Description = "Подробный лист одного NPC — `/v_stlist персонаж:<имя>`.\n",
        };

        var lines = new List<string>(npcs.Count);
        foreach (var npc in npcs)
        {
            var kind = npc.IsHuman
                ? "🚶 человек"
                : $"🧛 {(string.IsNullOrWhiteSpace(npc.Clan) ? "без клана" : npc.Clan)} · п.{npc.Generation}";
            var wp = VampireFinishingResolver.ComputeWillpower(npc);
            var state = $"Воля {wp}/{System.Math.Min(npc.WillpowerPoints, wp)}";
            if (!npc.IsHuman) state += $", Голод {npc.Hunger}";
            state += $", Черн. {VampireFinishingResolver.ComputeHumanity(npc)}";
            lines.Add($"**{npc.CharacterName}** — {kind}; {state}; опыт {npc.ExperienceCurrent}");
        }

        var value = string.Join("\n", lines.Take(SummaryLimit));
        if (lines.Count > SummaryLimit)
        {
            value += $"\n_Показаны первые {SummaryLimit} из {lines.Count}; " +
                "остальных — `/v_stlist персонаж:<имя>`._";
        }
        eb.AddField("Кратко", value.Length > 1024 ? value.Substring(0, 1021) + "…" : value);

        await command.RespondAsync(embed: eb.Build(), ephemeral: !command.IsDmInteraction());
    }

    /// <summary>Полный лист одного NPC (по подстроке имени, только NPC).</summary>
    private static async Task RespondSingleAsync(
        SocketSlashCommand command, VampireStorage storage,
        IReadOnlyList<VampireCharacter> npcs, string needle)
    {
        var candidates = npcs
            .Where(c => (c.CharacterName ?? "")
                .Contains(needle, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
        {
            await command.RespondAsync(
                $"Не нашёл NPC с именем, похожим на «{needle}». Список — `/v_stlist`.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (candidates.Count > 1)
        {
            var names = string.Join(", ", candidates
                .Select(c => c.CharacterName).Take(10));
            await command.RespondAsync(
                $"Найдено несколько NPC с именем, похожим на «{needle}», уточни: {names}.",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        var npc = candidates[0];
        var eb = BuildFullEmbed(npc);

        await command.RespondAsync(embed: eb.Build(), ephemeral: !command.IsDmInteraction());
    }

    /// <summary>Полный embed со всеми статами NPC.</summary>
    private static EmbedBuilder BuildFullEmbed(VampireCharacter npc)
    {
        var eb = new EmbedBuilder
        {
            Title = $"🕵️ NPC: {npc.CharacterName}",
            Color = VampireSheetEmbed.DefaultColor,
        };

        var kind = npc.IsHuman
            ? "🚶 Смертный человек"
            : $"🧛 {(string.IsNullOrWhiteSpace(npc.Clan) ? "Без клана" : npc.Clan)}" +
              $"{(npc.Generation > 0 ? $" · поколение {npc.Generation}" : "")}";
        eb.AddField("Вид", kind, true);

        var attrs = VampireParameterCatalog.Physical
            .Concat(VampireParameterCatalog.Social)
            .Concat(VampireParameterCatalog.Mental)
            .Select(n => (n, npc.GetAttributeValue(n)))
            .Where(t => t.Item2 > 0)
            .ToList();
        if (attrs.Count > 0)
            eb.AddField("Характеристики",
                string.Join(", ", attrs.Select(t => $"{t.n} {t.Item2}")));

        var abilities = VampireParameterCatalog.Talents
            .Concat(VampireParameterCatalog.Skills)
            .Concat(VampireParameterCatalog.Knowledges)
            .Select(n => (n, npc.GetAttributeValue(n)))
            .Where(t => t.Item2 > 0)
            .ToList();
        if (abilities.Count > 0)
            eb.AddField("Способности",
                string.Join(", ", abilities.Select(t => $"{t.n} {t.Item2}")));

        if (!npc.IsHuman && npc.Disciplines.Count > 0)
            eb.AddField("Дисциплины",
                string.Join(", ", npc.Disciplines.Select(kv => $"{kv.Key} {kv.Value}")));

        if (npc.Merits.Count > 0)
            eb.AddField("Достоинства",
                string.Join(", ", npc.Merits.Select(kv => $"{kv.Key} {kv.Value}")));
        if (npc.Flaws.Count > 0)
            eb.AddField("Изъяны",
                string.Join(", ", npc.Flaws.Select(kv => $"{kv.Key} {kv.Value}")));

        var wp = VampireFinishingResolver.ComputeWillpower(npc);
        var state = $"Воля {wp}, пунктов {System.Math.Min(npc.WillpowerPoints, wp)}";
        if (!npc.IsHuman)
        {
            state += $", Голод {npc.Hunger}, Человечность " +
                $"{VampireFinishingResolver.ComputeHumanity(npc)}";
        }
        else
        {
            state += $", Человечность {VampireFinishingResolver.ComputeHumanity(npc)}";
        }
        state += $", Опыт {npc.ExperienceCurrent}/{npc.ExperienceTotal}";
        eb.AddField("Состояние", state);

        eb.AddField("Здоровье", VampireTableEmbed.BuildHealthLine(npc));

        if ((npc.Bio ?? "").Trim().Length > 0)
        {
            var bio = npc.Bio!.Trim();
            eb.AddField("Био", bio.Length > BioPreviewLength
                ? bio.Substring(0, BioPreviewLength) + "…" : bio);
        }

        if (npc.IsHuman)
            eb.WithFooter("Смертный: Голод неприменим, клана и дисциплин нет");
        return eb;
    }

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        await command.RespondAsync("Неизвестная команда.", ephemeral: !command.IsDmInteraction());
        return true;
    }
}