using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// <c>/v_diablerie</c> (V20 стр. 310–311) — мастер-инструмент, применяющий
/// итоги <b>успешного</b> диаблери к листам автоматически:
/// <list type="bullet">
/// <item>атакующему — понижение поколения (по разнице поколений) и −1
/// Человечности (через HumanityBonus, нижняя граница Чел. = 1);</item>
/// <item>жертве — полный губительный трек → Окончательная смерть (IsDead).</item>
/// </list>
/// Поколение и Человечность берутся из листов, вручную ничего вводить не надо;
/// опция «успех» не спрашивается: при провале мастер команду просто не вызывает.
/// После применения листы синхронизируются как в /v_stedit
/// (<see cref="VampireSyncHelper.RequestImmediateSyncAsync"/>).
/// Проверки эйфории/совести — по решению мастера (раздел справки «Диаблери»).
/// Доступ команды ограничивается на уровне Discord (решение владельца
/// 2026-11-11), бот роли не проверяет.
/// </summary>
internal sealed class VampireDiablerieCommands
{
    public async Task HandleDiablerieAsync(SocketSlashCommand command)
    {
        if (command.GuildId is not ulong guildId)
        {
            await command.RespondAsync(
                "Команда работает только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        VampireStorage? storage;
        try
        {
            storage = await VampireStorageCache.GetAsync(guildId);
        }
        catch
        {
            // fallthrough — ниже ответ «хранилище недоступно».
            storage = null;
        }
        if (storage == null)
        {
            await command.RespondAsync(
                "❌ Хранилище персонажей недоступно.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var attackerName = VampireCommandHelpers.GetString(command, "атакующий")?.Trim();
        var victimName = VampireCommandHelpers.GetString(command, "жертва")?.Trim();
        if (string.IsNullOrWhiteSpace(attackerName) || string.IsNullOrWhiteSpace(victimName))
        {
            await command.RespondAsync(
                "Нужны оба имени персонажей: `атакующий` и `жертва`. " +
                "Подсказки — в автокомплите (только вампиры: персонажи и NPC).",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        var (attacker, attackerErr) = ResolveCharacter(storage, attackerName!);
        if (attacker == null)
        {
            await command.RespondAsync(attackerErr, ephemeral: !command.IsDmInteraction());
            return;
        }
        var (victim, victimErr) = ResolveCharacter(storage, victimName!);
        if (victim == null)
        {
            await command.RespondAsync(victimErr, ephemeral: !command.IsDmInteraction());
            return;
        }

        if (attacker.CharacterId == victim.CharacterId)
        {
            await command.RespondAsync(
                "Атакующий и жертва — один и тот же персонаж.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (attacker.IsHuman)
        {
            await command.RespondAsync(
                $"«{attacker.CharacterName}» — смертный человек: у него нет Витэ и Зверя, " +
                "диаблери невозможно.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (victim.IsHuman)
        {
            await command.RespondAsync(
                $"«{victim.CharacterName}» — смертный человек: у смертных можно лишь выпить кровь " +
                "(кормление), диаблери применим только к вампирам.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (victim.Health?.IsDead == true)
        {
            await command.RespondAsync(
                $"«{victim.CharacterName}» уже мёртв окончательно.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        if (attacker.Health?.IsDead == true)
        {
            await command.RespondAsync(
                $"«{attacker.CharacterName}» уже мёртв окончательно.",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        var result = VampireDiablerieResolver.Resolve(
            attacker.Generation,
            victim.Generation,
            VampireFinishingResolver.ComputeHumanity(attacker),
            success: true);

        var attackerLines = VampireDiablerieResolver.ApplySuccessToAttacker(attacker, result);
        VampireDiablerieResolver.ApplyVictimDeath(victim);

        // ── Автопроверки после акта (решение владельца 2026-11-12) ─────
        // Эйфория (V20 стр. 310–311): Самоконтроль/Инстинкты против
        // 10 − Человечность (мин. 2); пул уже с голод-урезкой. Совесть
        // (V20 стр. 333): пул Человечности/Пути против 8; потери применяет
        // VampireMoralityResolver.ApplyConscience (включая расстройство).
        var rng = new SystemRandomAdapter();

        var euphoriaPoolInfo = VampireDiablerieResolver.EuphoriaPool(attacker);
        int euphoriaSuccesses = 0;
        IReadOnlyList<int> euphoriaDice = Array.Empty<int>();
        if (euphoriaPoolInfo.Pool > 0)
        {
            var euphoriaRoll = VampireDicePool.RollV20(euphoriaPoolInfo.Pool, rng);
            euphoriaDice = euphoriaRoll.Dice;
            euphoriaSuccesses = euphoriaDice.Count(d => d >= result.EuphoriaDifficulty);
        }

        var humanityNow = VampireFinishingResolver.ComputeHumanity(attacker);
        var consciencePool = VampireConscienceResolver.ConscienceDicePool(attacker, humanityNow);
        VampireConscienceResolver.ConscienceRollOutcome? conscienceOutcome = null;
        int conscienceSuccesses = 0;
        int? conscienceDifficulty = null;
        IReadOnlyList<int> conscienceDice = Array.Empty<int>();
        VampireMoralityResolver.MoralityApplyOutcome? conscienceApplied = null;
        VampireDerangementMechanics.HysteriaCheckOutcome? hysteriaCheck = null;
        if (consciencePool > 0)
        {
            var conscienceRoll = VampireDicePool.RollV20(consciencePool, rng);
            conscienceDice = conscienceRoll.Dice;
            var conscienceResult = VampireConscienceResolver.Roll(conscienceRoll.Dice);
            conscienceOutcome = conscienceResult.Outcome;
            conscienceSuccesses = conscienceResult.Successes;
            conscienceDifficulty = conscienceResult.Difficulty;
            conscienceApplied = VampireMoralityResolver.ApplyConscience(
                attacker, VampireConscienceResolver.Apply(conscienceResult.Outcome));
            // Истерия: при фактической деградации Человечности — авто-проверка
            // Воли (V20), провал = немедленный приступ ярости (флаг InFrenzy
            // сохраняется нижним UpsertAsync).
            hysteriaCheck = conscienceApplied.AppliedHumanityLoss > 0
                ? VampireDerangementMechanics.RollHysteriaCheck(attacker, rng)
                : null;
            if (hysteriaCheck is { Triggered: true }) attacker.InFrenzy = true;
        }

        try
        {
            await storage.UpsertAsync(attacker);
            await storage.UpsertAsync(victim);
        }
        catch (Exception ex)
        {
            await command.RespondAsync(
                $"❌ Не удалось сохранить листы: {ex.Message}",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        // Та же синхронизация, что у /v_stedit: обновить лист и DM-блоки
        // обоих участников (для NPC просто ничего не найдётся).
        _ = VampireSyncHelper.RequestImmediateSyncAsync(
            guildId, attacker.CharacterId, command.User.Id);
        _ = VampireSyncHelper.RequestImmediateSyncAsync(
            guildId, victim.CharacterId, command.User.Id);

        var newHumanity = VampireFinishingResolver.ComputeHumanity(attacker);
        BotLogger.Info(LogCategory.System,
            $"[v_diablerie][APPLIED] master={command.User.Id} guild={guildId} " +
            $"атак={attacker.CharacterId} «{attacker.CharacterName}» " +
            $"gen={result.AttackerGenerationBefore}→{attacker.Generation} " +
            $"чел→{newHumanity} " +
            $"эйфория={euphoriaPoolInfo.Pool}куб({euphoriaPoolInfo.VirtueName})/сложн{result.EuphoriaDifficulty}=успехов{euphoriaSuccesses} " +
            $"совесть={consciencePool}куб={conscienceOutcome?.ToString() ?? "нет_пула"} " +
            $"жертва={victim.CharacterId} «{victim.CharacterName}» isDead={victim.Health?.IsDead}");

        var eb = new EmbedBuilder
        {
            Title = "🩸 Диаблери завершено",
            Color = new Color(0x8B0000),
            Description = "Листы изменены и синхронизированы. " +
                "Механика — /v_combat_help, раздел «Диаблери».",
        };
        eb.AddField("Атакующий", string.Join("\n",
            new[] { DescribeParticipant(attacker, command) }.Concat(attackerLines)), inline: false);
        eb.AddField(
            "Жертва",
            $"{DescribeParticipant(victim, command)}\n☠ Окончательная смерть — выпита досуха.",
            inline: false);
        var checksField = BuildEuphoriaLine(euphoriaPoolInfo, result.EuphoriaDifficulty, euphoriaSuccesses) +
            "\n" + BuildConscienceLine(consciencePool, conscienceOutcome, conscienceSuccesses,
                conscienceDifficulty, conscienceApplied);
        if (hysteriaCheck != null)
            checksField += "\n" + BuildHysteriaLine(hysteriaCheck);
        // Картинка кубов обеих проверок — как в /v_roll (attachment + embed
        // ImageUrl; запрос владельца 2026-11-13 «Проверки после акта»).
        var diceRows = new List<(IReadOnlyList<int> Regular, IReadOnlyList<int> Hunger)>(3);
        if (euphoriaDice.Count > 0) diceRows.Add((euphoriaDice, Array.Empty<int>()));
        if (conscienceDice.Count > 0) diceRows.Add((conscienceDice, Array.Empty<int>()));
        var hysteriaDice = hysteriaCheck?.Dice;
        var hysteriaRowVisible = hysteriaDice is { Length: > 0 };
        if (hysteriaRowVisible) diceRows.Add((hysteriaDice!, Array.Empty<int>()));
        var diceStrip = VampireDiceImageProvider.BuildStripRows(diceRows);
        if (diceStrip is { } stripImg)
        {
            checksField += diceRows.Count == 3
                ? "\n(на картинке сверху вниз: эйфория, совесть, проверка Истерии)"
                : hysteriaRowVisible
                    ? "\n(на картинке — кубы проверки Истерии)"
                    : diceRows.Count == 2
                        ? "\n(на картинке: верхняя строка — эйфория, нижняя — совесть)"
                        : "\n(на картинке — кубы проверки выше)";
            eb.AddField("Проверки после акта", checksField, inline: false);
            eb.WithImageUrl("attachment://" + stripImg.FileName);
        }
        else
        {
            eb.AddField("Проверки после акта", checksField, inline: false);
        }
        if (result.GenerationDrop > 0)
        {
            eb.AddField("Справочно (автоматом не применяется)",
                $"Чёрные полосы в ауре: ≈{result.AuraStainsYears} г. (Чтение ауры). " +
                "Витэ жертвы усиливает Дисциплины диаблериста до конца сцены.",
                inline: false);
        }
        eb.Footer = new EmbedFooterBuilder
        {
            Text = "V20, стр. 310–311 · Поколение и Человечность взяты из листов; " +
                   "жертва выпита досуха.",
        };

        // Публичный ответ, компактный формат (решение владельца 2026-11-12):
        // итог акта виден столу; детали и справка — на месте, но без «до → после».
        if (diceStrip is FileAttachment stripFile)
            await command.RespondWithFileAsync(stripFile, embed: eb.Build(), ephemeral: false);
        else
            await command.RespondAsync(embed: eb.Build(), ephemeral: false);
    }

    /// <summary>Строка Истерии для поля «Проверки после акта»: авто-проверка
    /// Воли при деградации Человечности, провал = приступ ярости.</summary>
    private static string BuildHysteriaLine(VampireDerangementMechanics.HysteriaCheckOutcome hyst)
    {
        var prefix = $"Истерия (Воля {hyst.Pool.AdjustedPool}d10, сложность {hyst.Difficulty}): ";
        if (!string.IsNullOrEmpty(hyst.Note))
            return prefix + hyst.Note;
        return prefix + (hyst.Triggered
            ? $"❌ провал ({hyst.Successes} успехов) — немедленный **приступ ярости**"
            : $"✅ сдержался ({hyst.Successes} успехов)");
    }

    /// <summary>Строка эйфории для поля «Проверки после акта». Показывает,
    /// из чего сложился пул: добродетель минус голод-урезка (замечание
    /// владельца 2026-11-13: «съеден голодом» было непонятно).</summary>
    private static string BuildEuphoriaLine(
        VampireDiablerieResolver.EuphoriaPoolInfo poolInfo, int difficulty, int successes)
    {
        var craving = "❌ навязчивое желание повторить (по желанию мастера — последствия в сцене)";
        var hungerCut = Math.Max(0, poolInfo.Hunger - 1);
        if (poolInfo.Pool <= 0)
        {
            return "Эйфория: пул 0 — бросок невозможен (Голод " + poolInfo.Hunger +
                   " урезал «" + poolInfo.VirtueName + "» " + poolInfo.VirtueValue + ": " +
                   poolInfo.VirtueValue + " − " + hungerCut + " = 0) → " + craving + ".";
        }
        var pool = $"Эйфория: «{poolInfo.VirtueName}» пул {poolInfo.Pool}";
        if (hungerCut > 0)
            pool += $" (добродетель {poolInfo.VirtueValue} − голод-урезка {hungerCut})";
        return $"{pool}, сложность {difficulty}, успехов {successes} → " +
              (successes > 0 ? "✅ сдержался." : $"{craving}.");
    }

    /// <summary>Строка проверки совести для поля «Проверки после акта».</summary>
    private static string BuildConscienceLine(
        int pool,
        VampireConscienceResolver.ConscienceRollOutcome? outcome,
        int successes,
        int? difficulty,
        VampireMoralityResolver.MoralityApplyOutcome? applied)
    {
        if (outcome is not { } res)
            return "Совесть: пул 0 (Человечность/Путь не заданы) — бросок невозможен.";
        var after = applied is { } a
            ? $" (Чел. {a.OldHumanity} → {a.NewHumanity})"
            : "";
        return res switch
        {
            VampireConscienceResolver.ConscienceRollOutcome.Success =>
                $"Совесть: {pool} кубов, сложность {difficulty}, успехов {successes} → ✅ Человечность не тронута.",
            VampireConscienceResolver.ConscienceRollOutcome.Failure =>
                $"Совесть: {pool} кубов, сложность {difficulty}, успехов {successes} → ❌ −1 Человечность{after}.",
            _ =>
                $"Совесть: {pool} кубов, сложность {difficulty}, успехов {successes} → ❌ провал: " +
                $"−1 Человечность, −1 Совесть{after}" +
                (applied is VampireMoralityResolver.MoralityApplyOutcome b && !string.IsNullOrWhiteSpace(b.AddedDerangement)
                    ? $", расстройство «{b.AddedDerangement}»" : "") + ".",
        };
    }

    /// <summary>Имя листа + принадлежность (игрок / NPC / человек). Имя игрока
    /// берём как оно отображается на сервере (ник/глоб. имя), а не username из
    /// листа; fallback — username (замечание владельца 2026-11-13 про
    /// «(игрок domen_)»).</summary>
    private static string DescribeParticipant(VampireCharacter c, SocketSlashCommand command)
    {
        if (c.IsHuman)
            return $"«{c.CharacterName}» — 🚶 человек";
        var kind = c.IsNpc ? "🧛 NPC" : "🧛 персонаж";
        if (c.IsNpc || string.IsNullOrWhiteSpace(c.PlayerName))
            return $"«{c.CharacterName}» — {kind}";
        var guild = command.Channel as SocketGuildChannel;
        var display = guild?.GetUser(c.PlayerId)?.DisplayName;
        var owner = string.IsNullOrWhiteSpace(display) ? c.PlayerName : display;
        return $"«{c.CharacterName}» — {kind} (игрок {owner})";
    }

    /// <summary>
    /// Резолв имени: точное совпадение, затем substring; неоднозначность
    /// через <see cref="InvalidOperationException"/> со списком кандидатов.
    /// </summary>
    private static (VampireCharacter? Character, string Error) ResolveCharacter(
        VampireStorage storage, string needle)
    {
        try
        {
            var c = storage.FindByCharacterNameSubstring(needle);
            if (c == null)
            {
                return (null,
                    $"Не нашёл персонажа по имени «{needle}». " +
                    "Имя должно совпадать с листом — подсказки в автокомплите.");
            }
            return (c, "");
        }
        catch (InvalidOperationException ex)
        {
            return (null, ex.Message);
        }
    }
}