using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// ST-редактор листа (блок D ST-инструментария): точечные правки листа
/// персонажа от лица рассказчика — воля, голод, здоровье, человечность,
/// добродетели, атрибуты, навыки, дисциплины, достоинства/изъяны, опыт.
/// <para>Без систем прав (решение владельца, Пункт 11). Каждая заявка
/// показывает ephemeral-превью и требует подтверждения кнопкой; кнопки
/// гаснут после одного нажатия, а результат правки переписывает превью
/// на месте («Применяется…» → «✅ …»), новых сообщений не создаёт. План
/// строится заново на актуальном состоянии листа в момент подтверждения (см.
/// <see cref="VampireStEditService"/>).</para>
/// </summary>
public sealed class VampireStEditSlashModule : ISlashCommandModule
{
    public string Name => "v_stedit";

    public IReadOnlyCollection<string> CommandNames { get; } = new[]
    {
        "v_stedit",
    };

    public IReadOnlyList<SlashCommandBuilder> Register()
    {
        var field = new SlashCommandOptionBuilder()
            .WithName("поле")
            .WithDescription("Что именно правим в листе.")
            .WithType(ApplicationCommandOptionType.String)
            .WithRequired(true);
        foreach (var (name, desc) in FieldChoices)
            field.AddChoice(name, name);

        var action = new SlashCommandOptionBuilder()
            .WithName("действие")
            .WithDescription("Что сделать с полем.")
            .WithType(ApplicationCommandOptionType.String)
            .WithRequired(true);
        foreach (var (name, desc) in ActionChoices)
            action.AddChoice(name, name);

        var damage = new SlashCommandOptionBuilder()
            .WithName("тип")
            .WithDescription("Тип урона/лечения (для поля «здоровье»).")
            .WithType(ApplicationCommandOptionType.String)
            .WithRequired(false);
        foreach (var (name, _) in DamageChoices)
            damage.AddChoice(name, name);

        return new List<SlashCommandBuilder>
        {
            new SlashCommandBuilder()
                .WithName("v_stedit")
                .WithDescription(
                    "Правка листа персонажа рассказчиком: превью + подтверждение кнопкой.")
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("персонаж")
                    .WithDescription("Имя персонажа (можно часть имени).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(true)
                    .WithAutocomplete(true))
                .AddOption(field)
                .AddOption(action)
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("значение")
                    .WithDescription(
                        "Сколько ставим/прибавляем/вычитаем; для здоровья — ячеек.")
                    .WithType(ApplicationCommandOptionType.Integer)
                    .WithRequired(false))
                .AddOption(damage)
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("имя")
                    .WithDescription(
                        "Название (характеристика, навык, дисциплина, достоинство, изъян).")
                    .WithType(ApplicationCommandOptionType.String)
                    .WithRequired(false)
                    .WithAutocomplete(true))
        };
    }

    /// <summary>Опции «поле» → токены <see cref="VampireStEditService.TryKind"/>.</summary>
    private static readonly (string Name, string Desc)[] FieldChoices =
    {
        ("воля", "Постоянная Воля (Смелость + бонус)"),
        ("точки воли", "Текущий запас пунктов воли"),
        ("голод", "Текущий Голод (0..5; 0 = без голода)"),
        ("здоровье", "Шкала здоровья: урон/лечение/сброс"),
        ("человечность", "Человечность (Совесть + Самоконтроль + бонус)"),
        ("совесть", "Добродетель Совесть"),
        ("самоконтроль", "Добродетель Самоконтроль"),
        ("смелость", "Добродетель Смелость"),
        ("опыт", "Опыт: текущий запас и суммарный"),
        ("атрибут", "Характеристика по имени («имя»)"),
        ("навык", "Навык по имени («имя»)"),
        ("дисциплина", "Дисциплина по имени («имя»)"),
        ("достоинство", "Достоинство по имени («имя»)"),
        ("изъян", "Изъян по имени («имя»)"),
    };

    /// <summary>Опции «действие» → токены <see cref="VampireStEditService.TryParseAction"/>.</summary>
    private static readonly (string Name, string Desc)[] ActionChoices =
    {
        ("установить", "Задать точное значение"),
        ("прибавить", "Прибавить к текущему"),
        ("вычесть", "Вычесть из текущего"),
        ("залечить", "Залечить ячейки (здоровье)"),
        ("сбросить", "Сбросить (здоровье — очистить шкалу)"),
    };

    private static readonly (string Name, string Desc)[] DamageChoices =
    {
        ("лёгкий", "Лёгкий урон («/»)"),
        ("тяжёлый", "Тяжёлый урон («✕»)"),
        ("губительный", "Губительный урон («■»)"),
    };

    public async Task<bool> DispatchAsync(SocketSlashCommand command)
    {
        try
        {
            return command.Data.Name switch
            {
                "v_stedit" => await HandleStEditAsync(command),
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

    private async Task<bool> HandleStEditAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync(
                "Команда работает только на сервере.", ephemeral: true);
            return true;
        }

        var who = TryGetString(command, "персонаж")?.Trim() ?? "";
        var fieldToken = TryGetString(command, "поле")?.Trim() ?? "";
        var actionToken = TryGetString(command, "действие")?.Trim() ?? "";
        var amountGiven = TryGetInt(command, "значение", out var amount);
        var damageToken = TryGetString(command, "тип")?.Trim();
        var targetName = TryGetString(command, "имя")?.Trim();

        // ── Резолв персонажа: точное имя → часть имени (как /v_show).
        var storage = await VampireStorageCache.GetAsync(guildId);
        VampireCharacter? character;
        try
        {
            character = storage?.FindByCharacterNameSubstring(who);
        }
        catch (InvalidOperationException ex)
        {
            await command.RespondAsync(ex.Message, ephemeral: true);
            return true;
        }
        if (storage == null || character == null)
        {
            await command.RespondAsync(
                $"Персонаж «{who}» не найден.", ephemeral: true);
            return true;
        }

        BotLogger.Info(LogCategory.System,
            $"[v_stedit][INPUT] user={command.User.Id} guild={guildId} " +
            $"char={character.CharacterId} «{character.CharacterName}» " +
            $"поле='{fieldToken}' действие='{actionToken}' " +
            $"значение={(amountGiven ? amount.ToString() : "-")} " +
            $"тип='{damageToken ?? "-"}' имя='{targetName ?? "-"}'");

        // ── Сборка заявки и план правки (без изменения персонажа).
        var error = VampireStEditService.TryBuildRequest(
            guildId, character.CharacterId, character.CharacterName ?? "",
            fieldToken, actionToken, targetName,
            amountGiven ? amount : null, damageToken, out var request);
        if (error != null || request == null)
        {
            await command.RespondAsync(error ?? "Не удалось собрать заявку.",
                ephemeral: true);
            return true;
        }

        error = VampireStEditService.Plan(request, character, out var plan);
        if (error != null || plan == null)
        {
            await command.RespondAsync(error ?? "Не удалось построить план правки.",
                ephemeral: true);
            return true;
        }

        // ── Превью + кнопки подтверждения; заявка до подтверждения.
        VampireStEditPendingStore.Put(command.User.Id, request);

        var isOtherPlayer = character.PlayerId != 0
            && character.PlayerId != command.User.Id;
        var description = string.Join("\n", plan.Lines);
        if (isOtherPlayer)
            description += "\n\n⚠️ Это лист другого игрока — правка станет видна ему.";

        var embed = new EmbedBuilder()
            .WithTitle($"Правка листа: «{character.CharacterName}»")
            .WithDescription(description)
            .WithColor(isOtherPlayer ? Color.Orange : Color.Gold)
            .WithFooter("ST-инструмент · подтвердите кнопкой")
            .Build();

        await command.RespondAsync(
            embed: embed,
            components: VampireStEditComponents.ConfirmButtons(
                command.User.Id, character.CharacterId),
            ephemeral: true);
        return true;
    }

    private static async Task<bool> UnknownAsync(SocketSlashCommand command)
    {
        await command.RespondAsync("Неизвестная команда.", ephemeral: true);
        return true;
    }

    /// <summary>Целочисленная опция + признак «была указана».</summary>
    internal static bool TryGetInt(SocketSlashCommand command, string name, out int value)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == name);
        if (opt?.Value is long l) { value = (int)l; return true; }
        if (opt?.Value is int i) { value = i; return true; }
        value = 0;
        return false;
    }

    /// <summary>Значение указанной опции (или null, если не дана).</summary>
    internal static string? TryGetString(SocketSlashCommand command, string name)
    {
        var opt = command.Data.Options.FirstOrDefault(o => o.Name == name);
        return opt?.Value as string;
    }
}