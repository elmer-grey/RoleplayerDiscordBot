using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Пикер опыта (редизайн 2026-11-17): вместо модалок Grant/Spend — каскад
/// «категория → цель → подтверждение» с ценами V20 стр. 141, как в шаге 5.2
/// визарда. Блок «Опыт» (DM-блок листа) содержит SelectMenu категорий и
/// кнопку «+1 XP». Начисление опытных баллов мастером — через /v_stedit.
/// </summary>
internal sealed class VampireExperienceCommands
{
    public async Task HandleExperienceButtonAsync(SocketMessageComponent component)
    {
        // ── DeferAsync сразу, до любых IO (storage-кеш на холодном старте
        // уходит за 3 сек — «Приложение не отвечает»).
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: !component.IsDmInteraction());
            deferred = true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[Experience] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        if (!VampireExperienceComponents.TryParse(component.Data.CustomId,
                out var action, out var charId, out var categoryIndex, out var target))
        {
            // Старые live-сообщения с кнопками-модалками (grant/spend).
            if (VampireExperienceComponents.TryParseLegacy(component.Data.CustomId, out _))
            {
                await SafeFollowupAsync(component, deferred,
                    "ℹ️ Модалки «Начислить/Потратить» убраны. Открой блок «Опыт» заново " +
                    "через кнопку под листом (или /v_send).");
            }
            else
            {
                await SafeFollowupAsync(component, deferred, "⚠️ Не удалось разобрать кнопку опыта.");
            }
            return;
        }

        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.");
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await SafeFollowupAsync(component, deferred, "❌ Чарник не найден.");
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Только владелец чарника может распоряжаться опытом.");
            return;
        }

        try
        {
            switch (action)
            {
                case ExperienceAction.Menu:
                    await ShowMainMenuAsync(component, character);
                    return;

                case ExperienceAction.ShowCategory:
                {
                    var values = component.Data.Values;
                    if (categoryIndex < 0)
                    {
                        // SelectMenu категорий: индекс категории в values[0].
                        if (values == null || values.Count == 0
                            || !int.TryParse(values.First(), out categoryIndex)
                            || (uint)categoryIndex >= (uint)VampireExperienceComponents.Categories.Count)
                        {
                            await SafeFollowupAsync(component, deferred, "⚠️ Неизвестная категория.");
                            return;
                        }
                        await ShowTargetMenuAsync(component, character, categoryIndex);
                        return;
                    }
                    // SelectMenu целей (категория уже в customId): цель — values[0].
                    if (values == null || values.Count == 0 || !int.TryParse(values.First(), out var targetIdx)
                        || (uint)targetIdx >= (uint)BuildTargets(categoryIndex, character).Count)
                    {
                        await SafeFollowupAsync(component, deferred, "⚠️ Неизвестная цель.");
                        return;
                    }
                    await ShowConfirmAsync(component, character, categoryIndex, targetIdx);
                    return;
                }

                case ExperienceAction.Buy:
                    await HandleBuyAsync(component, deferred, resolvedGuildId, storage, character,
                        categoryIndex, target);
                    return;

                case ExperienceAction.GrantOne:
                    await HandleGrantOneAsync(component, deferred, resolvedGuildId, storage, character);
                    return;
            }
        }
        catch (Exception ex)
        {
            try { BotLogger.Error(LogCategory.VtM,
                $"[Experience] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); } catch { }
            await SafeFollowupAsync(component, deferred,
                "⚠️ Что-то пошло не так. Подробности в логах бота.");
        }
    }

    // ── Главные экраны ────────────────────────────────────────────────

    private static async Task ShowMainMenuAsync(SocketMessageComponent component, VampireCharacter character)
    {
        await TryEditBlockAsync(component, character,
            VampireExperienceComponents.BuildMainMenu(character.CharacterId));
    }

    private static async Task ShowTargetMenuAsync(
        SocketMessageComponent component, VampireCharacter character, int categoryIndex)
    {
        var targets = BuildTargets(categoryIndex, character);
        var (catName, _) = VampireExperienceComponents.Categories[categoryIndex];
        var tuples = targets.Select(t => (t.Target, t.Label, t.Description)).ToList();
        var components = tuples.Count == 0
            ? VampireExperienceComponents.BuildMainMenu(character.CharacterId)
            : VampireExperienceComponents.BuildTargetMenu(
                character.CharacterId, categoryIndex, catName, tuples);
        var text = tuples.Count == 0
            ? "Для этой категории у персонажа нет доступных целей."
            : null;
        await TryEditBlockAsync(component, character, components, text);
    }

    private static async Task ShowConfirmAsync(
        SocketMessageComponent component, VampireCharacter character, int categoryIndex, int targetIdx)
    {
        var targets = BuildTargets(categoryIndex, character);
        var chosen = targets[targetIdx];
        var cost = chosen.Cost;
        var affordable = character.ExperienceCurrent >= cost;
        var components = VampireExperienceComponents.BuildConfirmButtons(
            character.CharacterId, categoryIndex, chosen.Target, cost, affordable);

        var newValue = chosen.CurrentValue + 1;
        var line = $"**{chosen.Label}** ({chosen.CurrentValue} → {newValue})\nЦена: **{cost} XP**.";

        var eb = new EmbedBuilder
        {
            Title = "Покупка за опыт",
            Color = VampireSheetEmbed.DefaultColor,
            Description = "V20 стр. 141\n" + line,
        }
        .WithFooter($"Остаток после покупки: {Math.Max(0, character.ExperienceCurrent - cost)} XP")
        .Build();

        await TryEditBlockAsync(component, character, components, text: null, embedOverride: eb);
    }

    // ── Действия ──────────────────────────────────────────────────────

    private static async Task HandleBuyAsync(
        SocketMessageComponent component, bool deferred, ulong guildId, VampireStorage storage,
        VampireCharacter character, int categoryIndex, string targetName)
    {
        if (categoryIndex < 0 || categoryIndex >= VampireExperienceComponents.Categories.Count)
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Неизвестная категория.");
            return;
        }

        var (kind, origin) = ResolveKind(categoryIndex, character, targetName);
        if (kind == null)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось определить категорию покупки. Выбери цель заново.");
            return;
        }

        var outcome = VampireExperienceSpendResolver.Apply(character, kind.Value, targetName, origin);
        if (!outcome.Ok)
        {
            await SafeFollowupAsync(component, deferred, FormatError(outcome));
            // Обновить блок, чтобы кнопки не «висели» со старой ценой.
            await TryEditBlockAsync(component, character,
                VampireExperienceComponents.BuildMainMenu(character.CharacterId));
            return;
        }

        await storage.UpsertAsync(character);
        await VampireSyncHelper.RequestImmediateSyncAsync(
            guildId, character.CharacterId, component.User.Id);

        BotLogger.Info(LogCategory.VtM,
            $"[Experience] Spend OK kind={kind} target='{targetName}' cost={outcome.Cost} " +
            $"{outcome.PreviousValue}->{outcome.NewValue} by {component.User.Id} char={character.CharacterId}");

        var note = string.IsNullOrEmpty(outcome.NoteMessage) ? "" : $" {outcome.NoteMessage}";
        await SafeFollowupAsync(component, deferred,
            $"✅ Потрачено **{outcome.Cost}** XP: «{outcome.TargetFieldName}» " +
            $"{outcome.PreviousValue} → {outcome.NewValue}.{note}\nОстаток: **{character.ExperienceCurrent}**.");

        await TryEditBlockAsync(component,
            storage.GetByCharacterId(character.CharacterId) ?? character,
            VampireExperienceComponents.BuildMainMenu(character.CharacterId));
    }

    private static async Task HandleGrantOneAsync(
        SocketMessageComponent component, bool deferred, ulong guildId, VampireStorage storage,
        VampireCharacter character)
    {
        character.ExperienceCurrent += 1;
        character.ExperienceTotal += 1;
        await storage.UpsertAsync(character);
        await VampireSyncHelper.RequestImmediateSyncAsync(
            guildId, character.CharacterId, component.User.Id);

        await SafeFollowupAsync(component, deferred,
            $"✅ Начислен **1** XP. Текущий: **{character.ExperienceCurrent}**, всего: **{character.ExperienceTotal}**.");

        await TryEditBlockAsync(component,
            storage.GetByCharacterId(character.CharacterId) ?? character,
            VampireExperienceComponents.BuildMainMenu(character.CharacterId));
    }

    // ── Каталог целей категории ──────────────────────────────────────

    private sealed record TargetEntry(string Target, string Label, string Description, int CurrentValue, int Cost);

    /// <summary>Цены/цели категории для персонажа (V20 стр. 141).</summary>
    private static List<TargetEntry> BuildTargets(int categoryIndex, VampireCharacter c)
    {
        var list = new List<TargetEntry>();
        switch (categoryIndex)
        {
            case 0: // Характеристика — current ×4
                foreach (var name in VampireParameterCatalog.Characteristics)
                {
                    var cur = c.AttributesStruct != null
                        ? VampireAttributesResolver.GetAttributeValue(c.AttributesStruct, name)
                        : 0;
                    list.Add(new TargetEntry(name, name,
                        $"{cur} → {cur + 1} · {VampireExperienceSpendResolver.CalculateCost(ExperienceSpendKind.AttributeIncrease, cur)} XP",
                        cur, VampireExperienceSpendResolver.CalculateCost(ExperienceSpendKind.AttributeIncrease, cur)));
                }
                return list;

            case 1: // Способность — current ×2 (новая 3)
                foreach (var name in VampireParameterCatalog.Talents
                             .Concat(VampireParameterCatalog.Skills)
                             .Concat(VampireParameterCatalog.Knowledges))
                {
                    var cur = c.GetAbilityValue(name);
                    var kind = cur == 0 ? ExperienceSpendKind.NewAbility : ExperienceSpendKind.AbilityIncrease;
                    var cost = VampireExperienceSpendResolver.CalculateCost(kind, cur);
                    var tag = cur == 0 ? "новая" : $"{cur} → {cur + 1}";
                    list.Add(new TargetEntry(name, name, $"{tag} · {cost} XP", cur, cost));
                }
                return list;

            case 2: // Дисциплина — клан ×5 / чужая ×7 / каитиф ×6 (новая 10)
            {
                var clanList = VampireParameterCatalog.GetClanDisciplines(c.Clan ?? "");
                var isCaitiff = string.Equals(
                    (c.Clan ?? "").Trim(), "Каитифы", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(c.Clan);
                // Клановые дисциплины, которых ещё нет — первыми.
                foreach (var name in clanList)
                {
                    if (VampireAdvantagesResolver.GetDisciplineValue(c, name) > 0) continue;
                    list.Add(new TargetEntry(name, name,
                        $"новая · {VampireExperienceSpendResolver.NewDisciplineCost} XP",
                        0, VampireExperienceSpendResolver.NewDisciplineCost));
                }
                // Уже изученные.
                foreach (var kv in c.Disciplines)
                {
                    var origin = ResolveDisciplineOrigin(kv.Key, clanList, isCaitiff);
                    var cost = VampireExperienceSpendResolver.CalculateCost(
                        ExperienceSpendKind.DisciplineIncrease, kv.Value, origin);
                    list.Add(new TargetEntry(kv.Key, kv.Key,
                        $"{kv.Value} → {kv.Value + 1} ({OriginLabel(origin)}) · {cost} XP",
                        kv.Value, cost));
                }
                // Остальные из каталога V20 — сторонние.
                foreach (var name in VampireParameterCatalog.AllDisciplines)
                {
                    if (clanList.Contains(name)) continue;
                    if (VampireAdvantagesResolver.GetDisciplineValue(c, name) > 0) continue;
                    list.Add(new TargetEntry(name, name,
                        $"новая · {VampireExperienceSpendResolver.NewDisciplineCost} XP",
                        0, VampireExperienceSpendResolver.NewDisciplineCost));
                }
                return list;
            }

            case 3: // Добродетель — current ×2 (кэп 5)
                foreach (var name in VampireParameterCatalog.Virtues)
                {
                    var cur = VampireAdvantagesResolver.GetVirtueValue(c, name);
                    var cost = VampireExperienceSpendResolver.CalculateCost(ExperienceSpendKind.VirtueIncrease, cur);
                    list.Add(new TargetEntry(name, name, $"{cur} → {cur + 1} · {cost} XP", cur, cost));
                }
                return list;

            case 4: // Человечность / Путь — current ×2 (кэп 10)
            {
                var onPath = !string.IsNullOrWhiteSpace(c.Path);
                var name = onPath ? $"Путь: {c.Path!.Trim()}" : "Человечность";
                var cur = VampireFinishingResolver.ComputeHumanity(c);
                var cost = VampireExperienceSpendResolver.CalculateCost(ExperienceSpendKind.HumanityOrPath, cur);
                list.Add(new TargetEntry(onPath ? "Путь" : "Человечность", name,
                    $"{cur} → {cur + 1} · {cost} XP", cur, cost));
                return list;
            }

            case 5: // Воля — current ×1 (кэп 10)
            {
                var cur = VampireFinishingResolver.ComputeWillpower(c);
                var cost = VampireExperienceSpendResolver.CalculateCost(ExperienceSpendKind.WillpowerIncrease, cur);
                list.Add(new TargetEntry("Воля", "Воля", $"{cur} → {cur + 1} · {cost} XP", cur, cost));
                return list;
            }

            default:
                return list;
        }
    }

    private static DisciplineSpendOrigin ResolveDisciplineOrigin(
        string discipline, IReadOnlyList<string> clanList, bool isCaitiff)
        => clanList.Contains(discipline) ? DisciplineSpendOrigin.Clan
            : isCaitiff ? DisciplineSpendOrigin.Caitiff
            : DisciplineSpendOrigin.Outsider;

    private static string OriginLabel(DisciplineSpendOrigin origin) => origin switch
    {
        DisciplineSpendOrigin.Clan => "клановая",
        DisciplineSpendOrigin.Caitiff => "каитиф",
        _ => "чужая",
    };

    /// <summary>Категория покупки по индексу + цель/происхождение.</summary>
    private static (ExperienceSpendKind? Kind, DisciplineSpendOrigin Origin) ResolveKind(
        int categoryIndex, VampireCharacter c, string targetName) => categoryIndex switch
    {
        0 => (ExperienceSpendKind.AttributeIncrease, DisciplineSpendOrigin.Clan),
        1 => (c.GetAbilityValue(targetName) == 0
                ? ExperienceSpendKind.NewAbility
                : ExperienceSpendKind.AbilityIncrease, DisciplineSpendOrigin.Clan),
        2 => ResolveDisciplineKind(c, targetName),
        3 => (ExperienceSpendKind.VirtueIncrease, DisciplineSpendOrigin.Clan),
        4 => (ExperienceSpendKind.HumanityOrPath, DisciplineSpendOrigin.Clan),
        5 => (ExperienceSpendKind.WillpowerIncrease, DisciplineSpendOrigin.Clan),
        _ => (null, DisciplineSpendOrigin.Clan),
    };

    private static (ExperienceSpendKind? Kind, DisciplineSpendOrigin Origin) ResolveDisciplineKind(
        VampireCharacter c, string targetName)
    {
        if (VampireAdvantagesResolver.GetDisciplineValue(c, targetName) == 0
            && string.Equals(targetName, "Тауматургия", StringComparison.OrdinalIgnoreCase))
        {
            // Первый уровень Тауматургии = новый путь (fixed 7 XP).
            return (ExperienceSpendKind.NewThaumaturgyPath, DisciplineSpendOrigin.Clan);
        }
        var currentValue = VampireAdvantagesResolver.GetDisciplineValue(c, targetName);
        var clanList = VampireParameterCatalog.GetClanDisciplines(c.Clan ?? "");
        var isCaitiff = string.Equals(
            (c.Clan ?? "").Trim(), "Каитифы", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(c.Clan);
        var origin = ResolveDisciplineOrigin(targetName, clanList, isCaitiff);
        return (currentValue == 0 ? ExperienceSpendKind.NewDiscipline
                : ExperienceSpendKind.DisciplineIncrease, origin);
    }

    // ── Экран/ответы ─────────────────────────────────────────────────

    /// <summary>
    /// Перерисовать DM-блок «Опыт» (edit-in-place): embed со счётчиками +
    /// переданные компоненты. Если исходное сообщение недоступно (лист из
    /// другого сеанса) — транзитный followup.
    /// </summary>
    private static async Task TryEditBlockAsync(
        SocketMessageComponent component, VampireCharacter character,
        MessageComponent components, string? text = null, Embed? embedOverride = null)
    {
        var embed = embedOverride ?? VampireExperienceEmbed.Build(character);
        var message = component.Message;
        if (message != null)
        {
            try
            {
                await message.ModifyAsync(props =>
                {
                    props.Content = text;
                    props.Embed = embed;
                    props.Components = components;
                });
                return;
            }
            catch (Exception ex)
            {
                try { BotLogger.Warn(LogCategory.VtM,
                    $"[Experience] ModifyAsync не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
            }
        }
        // Fallback: транзитный followup с меню (компоненты не удаляются).
        try
        {
            await component.FollowupAsync(
                text ?? "Блок «Опыт» (исходное сообщение уже не доступно для правки):",
                embed: embed, components: components,
                ephemeral: !component.IsDmInteraction());
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[Experience] Followup бэкпада не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }
    }

    private static Task SafeFollowupAsync(SocketMessageComponent component, bool deferred, string text)
        => VampireDmReply.FollowupAsync(component, deferred, text);

    private static string FormatError(VampireExperienceSpendResolver.SpendOutcome o)
    {
        var field = o.TargetFieldName ?? "(цель не указана)";
        var p = o.ErrorParams ?? Array.Empty<string>();
        return o.ErrorKey switch
        {
            "target_required"   => "⚠️ Укажи имя цели (что улучшаем).",
            "ability_unknown"   => $"⚠️ Способность «{field}» не найдена. Проверь список талантов/навыков/знаний V20 стр. 82–83.",
            "attribute_unknown" => $"⚠️ Характеристика «{field}» не найдена. Проверь список V20 стр. 82.",
            "virtue_unknown"    => $"⚠️ Добродетель «{field}» не найдена. Используй Совесть/Самоконтроль/Смелость.",
            "not_enough_xp"     => p.Count >= 2
                ? $"⚠️ Недостаточно опыта: нужно {p[0]}, доступно {p[1]}."
                : "⚠️ Недостаточно опыта.",
            "free_purchase"     => "⚠️ Эту покупку нельзя оплатить опытом (цена = 0).",
            "needs_wizard_step" => p.Count >= 1
                ? $"⚠️ Эту покупку нужно делать через визард: {p[0]} (там же +1 ограничение)."
                : "Покупка через визард.",
            "write_failed"      => $"⚠️ Не удалось применить: {p.FirstOrDefault() ?? ""}.",
            "above_max"         => p.Count >= 1
                ? $"⚠️ Достигнут книжный предел {p[0]} для «{field}» — выше повышать нельзя."
                : $"⚠️ Достигнут книжный предел для «{field}» — выше повышать нельзя.",
            "unsupported_kind"  => "⚠️ Категория не поддерживается.",
            _                   => "⚠️ Не удалось применить покупку.",
        };
    }
}
