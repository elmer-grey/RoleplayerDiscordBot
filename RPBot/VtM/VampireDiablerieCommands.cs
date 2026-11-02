using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// <c>/v_diablerie</c> (V20 стр. 310-311) — справочный расчёт итогов
/// диаблери. Ничего не меняет в листах — это решение рассказчика,
/// который применяет результат вручную.
/// </summary>
internal sealed class VampireDiablerieCommands
{
    public async Task HandleDiablerieAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var attackerOpt = VampireCommandHelpers.GetUser(command, "attacker");
        var victimOpt = VampireCommandHelpers.GetUser(command, "victim");
        if (!attackerOpt.HasValue || !victimOpt.HasValue)
        {
            await command.RespondAsync(
                "Нужны оба участника: `@attacker` и `@victim`.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (attackerOpt.Value.id == victimOpt.Value.id)
        {
            await command.RespondAsync(
                "Атакующий и жертва — один и тот же пользователь.",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        // gen/hum — Integer-опции, поэтому GetString() вернёт null
        // (раньше команда ругалась «gen должен быть целым числом 3..15»
        // даже при корректном вводе). Используем TryGetInt.
        if (!VampireCommandHelpers.TryGetInt(command, "gen", out var attackerGen))
        {
            await command.RespondAsync(
                "`gen` должен быть целым числом 3..15 (поколение атакующего).",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (attackerGen < 3 || attackerGen > 15)
        {
            await command.RespondAsync(
                "`gen` должен быть в диапазоне 3..15 (поколение атакующего). " +
                $"Получено: {attackerGen}.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (!VampireCommandHelpers.TryGetInt(command, "hum", out var attackerHum))
        {
            await command.RespondAsync(
                "`hum` должен быть целым числом 1..10 (Человечность или Path атакующего).",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (attackerHum < 1 || attackerHum > 10)
        {
            await command.RespondAsync(
                "`hum` должен быть в диапазоне 1..10 (Человечность или Path атакующего). " +
                $"Получено: {attackerHum}.",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        var successRaw = VampireCommandHelpers.GetString(command, "success");
        var success = successRaw is null
            ? true
            : string.Equals(successRaw, "true", StringComparison.OrdinalIgnoreCase)
              || successRaw == "1"
              || string.Equals(successRaw, "yes", StringComparison.OrdinalIgnoreCase);

        var victimGenStored = await VampireCommandHelpers.TryReadVictimGenerationAsync(guildId.Value, victimOpt.Value.id);
        int victimGen;
        if (victimGenStored is { } stored)
        {
            victimGen = stored;
        }
        else
        {
            // Жертва без листа персонажа (например, бот, NPC, мастер).
            // По V20 стр. 311 диаблери выгодно, когда жертва старше
            // (меньшее поколение). Принимаем минимально допустимое
            // расхождение: поколение жертвы = поколение атакующего − 1,
            // но не ниже 3 (третье поколение — старейшины).
            victimGen = Math.Max(3, attackerGen - 1);
        }

        VampireDiablerieResolver.Result result;
        try
        {
            result = VampireDiablerieResolver.Resolve(
                attackerGen,
                victimGen,
                attackerHum,
                success);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            await command.RespondAsync($"Параметр вне диапазона: {ex.Message}", ephemeral: !command.IsDmInteraction());
            return;
        }

        var eb = new EmbedBuilder
        {
            Title = success ? "🩸 Диаблери: итоги" : "🩸 Диаблери: провал",
            Color = success ? new Color(0x8B0000) : new Color(0x555555),
        };
        eb.AddField("Атакующий", $"<@{attackerOpt.Value.id}>", inline: true);
        eb.AddField("Жертва", $"<@{victimOpt.Value.id}>", inline: true);
        eb.AddField("Поколение жертвы", $"{victimGen}-е", inline: true);

        if (victimGenStored is null)
        {
            eb.AddField(
                "ℹ️ Замечание",
                "У жертвы нет листа персонажа — поколение взято по " +
                "умолчанию (на 1 меньше поколения атакующего, мин. 3-е). " +
                "Если в реальности жертва старше/младше — рассказчик применит " +
                "итог вручную.",
                inline: false);
        }

        if (success)
        {
            eb.AddField(
                "Поколение атакующего",
                $"{result.AttackerGenerationBefore} → **{result.AttackerGenerationAfter}** (−{result.GenerationDrop})",
                inline: false);
            eb.AddField(
                "Чёрные полосы в ауре",
                $"{result.AuraStainsYears} г.",
                inline: true);
            eb.AddField(
                "Проверка эйфории",
                $"сложность **{result.EuphoriaDifficulty}**",
                inline: true);
            eb.AddField(
                "Снижение Человечности",
                $"минимум −{result.HumanityLossFlat} (плюс проверка совести по решению ST).",
                inline: false);
        }
        else
        {
            eb.AddField(
                "Поколение атакующего",
                $"{result.AttackerGenerationBefore} (без изменений).",
                inline: false);
        }

        var noteText = string.Join("\n• ", new[] { string.Empty }.Concat(result.Notes));
        eb.AddField("Заметки", VampireEmbeds.TruncateField(noteText), inline: false);
        eb.AddField(
            "Как это работает (V20 стр. 310–311)",
            "• **Поколение атакующего падает**, если жертва старше (меньшее число). " +
            "Чем больше разница, тем сильнее падение.\n" +
            "• **Чёрные полосы в ауре** появляются у диаблериста на N лет = числу «съеденных» поколений. " +
            "Читается Ясновидением.\n" +
            "• **Проверка эйфории** — бросок Воли против сложности, чтобы не «подсесть» на чужую кровь. " +
            "При провале — навязчивое желание повторить.\n" +
            "• **Человечность** падает минимум на 1, плюс по решению ST — проверка совести за сам акт.\n" +
            "• Эта команда **не меняет листы** — это справочный расчёт. Рассказчик применяет итог вручную.",
            inline: false);
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "Vampire: the Masquerade V20, стр. 310-311. Применить изменения — в листах вручную.",
        };

        await command.RespondAsync(embed: eb.Build(), ephemeral: command.IsDmInteraction());
    }
}
