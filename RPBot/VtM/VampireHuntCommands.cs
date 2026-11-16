using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Редизайн охоты (решение владельца 2026-11-17, V20 стр. 278–279):
/// <list type="number">
/// <item>Кнопка «🩸 Охота» → SelectMenu районов (сложности 4–8).</item>
/// <item>Выбор района → SelectMenu способов (пул = характеристика + способность)
/// или «Другое» → подсказка ручного /v_roll.</item>
/// <item>Выбор способа → авто-бросок (обычные кубы + голодные, успех = Total ≥
/// сложности района). Успех → сцена питья с кнопками «Продолжить кормиться» /
/// «Оставить в покое»; неудача → час впустую; провал → строка-осложнение для СТ.</item>
/// <item>«Продолжить кормиться» → бросок сопротивления Зверю: пул = Самоконтроль,
/// успех при хотя бы одном кубике ≥ 4 + Голод. Успех → Голод −1 (не ниже 1),
/// кнопки остаются; провал → жертва погибает, осушение (Голод 0) и авто-проверка
/// совести (грех 4 — осушение в аффекте ярости).</item>
/// <item>«Оставить в покое» → сцена закрывается, Голод −1 (не ниже 1).</item>
/// </list>
/// Броски публикуются в канал бросков (постоянно, со стрипом кубов), в ЛС —
/// эфемерные транзитные дубликаты (решение владельца: «всё, что в ДМ, — эфемерное,
/// постоянное — только в канале»).
/// </summary>
internal sealed class VampireHuntCommands
{
    /// <summary>Грех «аффект» по V20-иерархии (стр. 334): осушение в приступе ярости — грех 4.</summary>
    private const int SlaughterSinLevel = 4;

    /// <summary>Без осушения Голод не снимается ниже 1 (V5 печатная 205–206, решение владельца).</summary>
    private const int MinHungerWithoutKilling = 1;

    public async Task HandleAsync(SocketMessageComponent component)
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
                $"[HuntBtn] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        if (!VampireHuntComponents.TryParse(component.Data.CustomId,
                out var action, out var districtIndex, out var charId))
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Не удалось разобрать кнопку охоты.");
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
                "⚠️ Только владелец чарника может управлять охотой.");
            return;
        }

        switch (action)
        {
            case HuntAction.SelectDistrict:
                await HandleDistrictSelectedAsync(component, character, charId, deferred);
                return;
            case HuntAction.SelectMethod:
                await HandleMethodSelectedAsync(component, storage, character, charId,
                    resolvedGuildId, districtIndex, deferred);
                return;
            case HuntAction.Feed:
                await HandleFeedAsync(component, storage, character, charId, resolvedGuildId, deferred);
                return;
            case HuntAction.Stop:
                await HandleStopAsync(component, storage, character, charId, resolvedGuildId, deferred);
                return;
        }
    }

    private static Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text,
        MessageComponent? components = null)
        => VampireDmReply.FollowupAsync(component, deferred, text, components);

    // ─── Шаг 1: район выбран → показать способы ───────────────────────────

    private static async Task HandleDistrictSelectedAsync(
        SocketMessageComponent component, VampireCharacter character, Guid charId, bool deferred)
    {
        var values = component.Data.Values;
        if (values == null || values.Count == 0 || !int.TryParse(values.First(), out var districtIndex))
        {
            await SafeFollowupAsync(component, deferred, "ℹ️ Район не выбран.");
            return;
        }
        var district = VampireHuntCatalog.GetDistrict(districtIndex);
        if (district == null)
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Неизвестный район охоты.");
            return;
        }

        var menu = VampireHuntComponents.BuildMethodMenu(districtIndex, charId);
        var title = $"📍 **{character.CharacterName}** — охота: район «{district.Name}» (сложность {district.Difficulty}).\nВыбери способ охоты:";
        if (await TryEditOriginAsync(component, title, menu))
            return;
        await SafeFollowupAsync(component, deferred, title, components: menu);
    }

    // ─── Шаг 2: способ выбран → бросок охоты ─────────────────────────────

    private static async Task HandleMethodSelectedAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        int districtIndex,
        bool deferred)
    {
        var values = component.Data.Values;
        if (values == null || values.Count == 0)
        {
            await SafeFollowupAsync(component, deferred, "ℹ️ Способ не выбран.");
            return;
        }
        var picked = values.First();

        // «Другое» — подсказка ручного броска (решение владельца 2026-11-17).
        if (picked == "other")
        {
            var editedHint = await TryEditOriginAsync(component,
                "🎯 Кидай бросок вручную:\n" + VampireHuntCatalog.OtherMethodHint, null);
            if (!editedHint)
                await SafeFollowupAsync(component, deferred, VampireHuntCatalog.OtherMethodHint);
            return;
        }
        if (!int.TryParse(picked, out var methodIndex))
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Не удалось разобрать способ охоты.");
            return;
        }
        var district = VampireHuntCatalog.GetDistrict(districtIndex);
        var method = VampireHuntCatalog.GetMethod(methodIndex);
        if (district == null || method == null)
        {
            await SafeFollowupAsync(component, deferred, "⚠️ Неизвестный способ охоты.");
            return;
        }

        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        if (hungerBefore <= 0)
        {
            await SafeFollowupAsync(component, deferred,
                "ℹ️ Голод уже 0 — персонаж сыт, охота не требуется.");
            return;
        }

        await TryEditOriginAsync(component,
            $"🎯 Выбор принят: район «{district.Name}», способ «{method.Name}».",
            null);

        await RollHuntAsync(component, storage, character, charId, resolvedGuildId,
            district, method, hungerBefore, deferred);
    }

    /// <summary>Бросок охоты: пул = характеристика + способность (+ Стадо), голодные кубы по Голод.</summary>
    private static async Task RollHuntAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        HuntDistrict district,
        HuntMethod method,
        int hungerBefore,
        bool deferred)
    {
        var difficulty = VampireHuntCatalog.ApplyHuntingBackgrounds(
            character, district, out var herdBonus, out var backgroundNote);
        var characteristicValue = Math.Max(0, character.GetAttributeValue(method.Characteristic));
        var abilityValue = Math.Max(0, character.GetAbilityValue(method.Ability));
        var poolSize = characteristicValue + abilityValue + herdBonus;

        if (poolSize < 1)
        {
            await SafeFollowupAsync(component, deferred,
                $"⚠️ Пул охоты равен 0: {method.Characteristic} = {characteristicValue}, " +
                $"{method.Ability} = {abilityValue}. Распредели очки или брось /v_roll вручную.");
            return;
        }

        string? specializationRaw = null;
        if (character.Specializations != null
            && character.Specializations.TryGetValue(method.Ability, out var specRaw))
        {
            specializationRaw = specRaw;
        }
        var specialization = string.IsNullOrWhiteSpace(specializationRaw) ? null : specializationRaw!.Trim();

        var hungerDiceCount = Math.Min(hungerBefore, poolSize);
        var rng = new SystemRandomAdapter();
        var roll = VampireDicePool.RollV5(poolSize, hungerDiceCount, rng);
        var hybrid = VampireDicePool.EvaluateHybrid(
            roll.RegularDice, roll.HungerDice, specialization);

        var isTriumph = hybrid.Outcome == HybridOutcome.MessyTriumph;
        var isSuccess = hybrid.Total >= difficulty && hybrid.Outcome != HybridOutcome.MessyFailure;
        var isSlaughter = hybrid.Outcome == HybridOutcome.Botch
            || hybrid.Outcome == HybridOutcome.MessyFailure;

        var strip = VampireDiceImageProvider.BuildStrip(roll.RegularDice, roll.HungerDice);
        var embed = BuildHuntRollEmbed(character, district, method, poolSize, hungerDiceCount,
            difficulty, hybrid, isSuccess, isSlaughter, backgroundNote, specialization,
            strip is FileAttachment sf ? sf.FileName : null);

        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, embed, null, strip is FileAttachment f ? new[] { f } : null);

        if (isSuccess)
        {
            var sceneEmbed = BuildSceneEmbed(character, hungerBefore, isTriumph);
            var scenePublished = published
                && await VampireRollChannelPublisher.PublishAsync(
                    component, sceneEmbed,
                    VampireHuntComponents.BuildSceneButtons(charId));
            if (!scenePublished)
            {
                // Канал не настроен (или не опубликован) — сцена с кнопками уходит в ЛС.
                await SafeFollowupAsync(component, deferred,
                    "⚠️ Канал не настроен — сцена питья только в ЛС.\nУстановите vtm_roll_channel " +
                    "(BotUI или /set_server_property key:vtm_roll_channel).",
                    components: VampireHuntComponents.BuildSceneButtons(charId));
            }
            else
            {
                await SafeFollowupAsync(component, deferred,
                    "🩸 Охота удалась — сцена питья открыта в канале бросков.");
            }
        }
        else
        {
            var outcomeText = isSlaughter
                ? "❌ **Провал** — осложнение описано в канале бросков (мастер решает последствия)."
                : "ℹ️ **Неудача** — час охоты впустую, Голод не изменился.";
            await SafeFollowupAsync(component, deferred, outcomeText);
            if (!published)
            {
                await SafeFollowupAsync(component, deferred,
                    "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                    "(BotUI или /set_server_property key:vtm_roll_channel).");
            }
        }

        // DM-дубликат броска — транзитный (итог остаётся в канале).
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, embed, strip is FileAttachment stripFile ? stripFile : null);
    }

    // ─── Кнопка «Продолжить кормиться»: сопротивление Зверю ───────────────

    private static async Task HandleFeedAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        bool deferred)
    {
        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        if (hungerBefore <= 0)
        {
            await CloseSceneAsync(component, deferred,
                "ℹ️ Персонаж сыт (Голод 0) — сцена питья закрыта.");
            return;
        }

        var resistanceDifficulty = 4 + Math.Clamp(hungerBefore, 1, VampireDicePool.MaxHunger);
        var selfControl = Math.Max(0,
            VampireAdvantagesResolver.GetVirtueValue(character, VampireParameterCatalog.VirtueSelfControl));

        var rng = new SystemRandomAdapter();
        var dice = selfControl > 0 ? VampireDicePool.RollV20(selfControl, rng).Dice : Array.Empty<int>();
        var resisted = selfControl > 0 && dice.Any(d => d >= resistanceDifficulty);
        // Сопротивление — обычная (не гибридная) проверка: единицы лишь не дают успеха.

        var strip = VampireDiceImageProvider.BuildStrip(dice, Array.Empty<int>());
        var resistEmbed = BuildResistanceEmbed(character, selfControl, resistanceDifficulty,
            dice, resisted, strip is FileAttachment rf ? rf.FileName : null);

        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, resistEmbed, null, strip is FileAttachment f ? new[] { f } : null);
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, resistEmbed, strip is FileAttachment stripFile ? stripFile : null);
        if (!published)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                "(BotUI или /set_server_property key:vtm_roll_channel).");
        }

        if (resisted)
        {
            // Голод не опускается ниже 1 без осушения (V5 печатная 205–206).
            var hungerAfter = hungerBefore > MinHungerWithoutKilling
                ? hungerBefore - 1
                : hungerBefore;
            character.Hunger = hungerAfter;
            await storage.UpsertAsync(character);
            await VampireSyncHelper.RequestImmediateSyncAsync(resolvedGuildId, charId, component.User.Id);

            // Авто-механика расстройств после Поцелуя: Булимия (проверка совести 7,
            // провал → допить до полного запаса — жертва погибает) и Кровавый анимизм
            // (проверка Воли: 6 — жертва жива). Осушение завершает поток внутри.
            var drained = await ApplyKissDerangementsAsync(
                component, storage, character, charId, resolvedGuildId, deferred, hungerAfter);
            if (drained)
                return;

            if (hungerAfter <= MinHungerWithoutKilling)
            {
                await CloseSceneAsync(component, deferred,
                    $"🩸 **{character.CharacterName}** насытился — Голод: {hungerBefore} → **{hungerAfter}** (без осушения меньше не влезет).");
                return;
            }
            var stillHunting = BuildSceneEmbed(character, hungerAfter, false);
            await TryEditSceneAsync(component, stillHunting,
                VampireHuntComponents.BuildSceneButtons(charId));
            await SafeFollowupAsync(component, deferred,
                $"🩸 Вовремя остановился. Голод: {hungerBefore} → **{hungerAfter}**. Кнопки остаются — можешь продолжить ещё раз.");
            return;
        }

        // Провал сопротивления: Зверь вырвался, жертва погибает — осушение.
        await DrainVictimAsync(component, storage, character, charId, resolvedGuildId, deferred);
    }

    // ─── Кнопка «Оставить в покое»: закрыть сцену ─────────────────────────

    private static async Task HandleStopAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        bool deferred)
    {
        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        var hungerAfter = hungerBefore > MinHungerWithoutKilling ? hungerBefore - 1 : hungerBefore;
        character.Hunger = hungerAfter;
        await storage.UpsertAsync(character);
        await VampireSyncHelper.RequestImmediateSyncAsync(resolvedGuildId, charId, component.User.Id);

        var hungerLine = hungerBefore == hungerAfter
            ? $"Голод остался **{hungerAfter}** (меньше без осушения не влезет)."
            : $"Голод: {hungerBefore} → **{hungerAfter}**.";
        var closed = await CloseSceneAsync(component, deferred,
            $"🛑 Ты оставил жертву. {hungerLine}");
    }

    /// <summary>Осушение жертвы: Голод 0, сцена обновлена, авто-совесть (грех 4).</summary>
    private static async Task DrainVictimAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        bool deferred)
    {
        var hungerBefore = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        character.Hunger = 0;
        VampireHungerFrenzy.SweepFrenzyState(character);
        await storage.UpsertAsync(character);
        await VampireSyncHelper.RequestImmediateSyncAsync(resolvedGuildId, charId, component.User.Id);

        await TryEditSceneAsync(component,
            BuildSlaughterSceneEmbed(character, hungerBefore), null);
        await SafeFollowupAsync(component, deferred,
            $"❌ Зверь вырвался — человек умер. Голод: {hungerBefore} → **0** (полное осушение).");

        // Авто-проверка совести: грех 4 «осушение в аффекте ярости» (V20 стр. 334).
        // Бросается только если Человечность/Путь не ниже уровня греха.
        var currentHumanity = VampireFinishingResolver.ComputeHumanity(character);
        var sinThreshold = string.IsNullOrEmpty(character.Path) || character.PathRating <= 0
            ? currentHumanity
            : character.PathRating;
        if (sinThreshold < SlaughterSinLevel)
        {
            await SafeFollowupAsync(component, deferred,
                $"ℹ️ Грех уровня {SlaughterSinLevel} ниже текущей Человечности/Пути ({sinThreshold}) — проверка деградации не требуется.");
            return;
        }
        var poolSize = VampireConscienceResolver.ConscienceDicePool(character, currentHumanity);
        if (poolSize < 1)
        {
            await SafeFollowupAsync(component, deferred,
                "ℹ️ Пул проверки совести равен 0 (Человечность не задана). Бросок не требуется.");
            return;
        }

        var rng = new SystemRandomAdapter();
        var roll = VampireDicePool.RollV20(poolSize, rng);
        var conscienceResult = VampireConscienceResolver.Roll(roll.Dice);
        var apply = VampireConscienceResolver.Apply(conscienceResult.Outcome);
        var applied = VampireMoralityResolver.ApplyConscience(character, apply);
        // Истерия: при фактической деградации Человечности — авто-проверка
        // Воли (V20), провал = немедленный приступ ярости (флаг InFrenzy).
        var hysteria = applied.AppliedHumanityLoss > 0
            ? VampireDerangementMechanics.RollHysteriaCheck(character, rng)
            : null;
        if (hysteria is { Triggered: true }) character.InFrenzy = true;
        await storage.UpsertAsync(character);
        await VampireSyncHelper.RequestImmediateSyncAsync(resolvedGuildId, charId, component.User.Id);

        var conscienceStrip = VampireDiceImageProvider.BuildStrip(roll.Dice, Array.Empty<int>());
        var conscienceEmbed = VampireEmbeds.BuildConscienceCheckEmbed(
            character, poolSize, roll, conscienceResult, apply, applied,
            conscienceStrip is FileAttachment csF ? csF : null);
        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var consciencePublished = await VampireRollChannelPublisher.PublishAsync(
            component, conscienceEmbed, null,
            conscienceStrip is FileAttachment cs ? new[] { cs } : null);
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, conscienceEmbed,
            conscienceStrip is FileAttachment cs2 ? cs2 : null);
        if (!consciencePublished)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                "(BotUI или /set_server_property key:vtm_roll_channel).");
        }

        // Истерия: исход проверки Воли — после embed'а совести, до анимизма.
        if (hysteria != null)
            await VampireDerangementMechanics.PublishHysteriaResultAsync(
                component, deferred, resolvedGuildId, character, hysteria);

        // Кровавый анимизм: жертва осушена → проверка Воли сложность 9.
        await ApplyAnimismAsync(component, character, resolvedGuildId, deferred,
            victimDrained: true);
    }

    // ─── Авто-механика расстройств при Поцелуе (Булимия, Кровавый анимизм) ──

    /// <summary>
    /// Автоматическая механика расстройств после пития (решение владельца
    /// 2026-11-17): <b>Булимия</b> — проверка совести 7 при Поцелуе (V20),
    /// при провале персонаж допивает жертву до полного запаса — осушение,
    /// жертва погибает; затем <b>Кровавый анимизм</b> — проверка Воли
    /// (сложность 6 — жертва жива, 9 — осушена), при провале — голоса и
    /// воспоминания жертвы на часы (RP-последствие).
    /// </summary>
    /// <param name="hungerAfter">Голод после сдержанного пития (для embed сцены).</param>
    /// <returns>true — Булимия допила жертву досуха (лист обновлён внутри).</returns>
    private static async Task<bool> ApplyKissDerangementsAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId,
        ulong resolvedGuildId,
        bool deferred,
        int hungerAfter)
    {
        var drained = false;

        // ── Булимия: проверка совести 7 при Поцелуе (V20 стр. ~314). ──
        if (VampireDerangementMechanics.HasBulimia(character))
        {
            var humanity = VampireFinishingResolver.ComputeHumanity(character);
            var pool = VampireConscienceResolver.ConscienceDicePool(character, humanity);
            if (pool < 1)
            {
                await SafeFollowupAsync(component, deferred,
                    "ℹ️ Булимия: пул проверки совести 0 — последствия Поцелуя решает мастер.");
            }
            else
            {
                var rng = new SystemRandomAdapter();
                var roll = VampireDicePool.RollV20(pool, rng);
                var result = VampireConscienceResolver.Roll(
                    roll.Dice, VampireDerangementMechanics.BulimiaConscienceDifficulty);

                if (result.Outcome == VampireConscienceResolver.ConscienceRollOutcome.Success)
                {
                    await SafeFollowupAsync(component, deferred,
                        "🩸 Булимия: проверка совести при Поцелуе пройдена — питьё под контролем.");
                }
                else
                {
                    // Провал: −1 Человечности (ботч: ещё −1 Совесть + новое расстройство)
                    // и персонаж допивает жертву до полного запаса — осушение.
                    var apply = VampireConscienceResolver.Apply(result.Outcome);
                    var applied = VampireMoralityResolver.ApplyConscience(character, apply);
                    // Истерия: при фактической деградации Человечности —
                    // авто-проверка Воли (V20). Флаг ярости ставится ПОСЛЕ
                    // Sweep: осушение даёт Голод 0, а Sweep снимает
                    // InFrenzy при Голоде ≤ 1.
                    var hysteria = applied.AppliedHumanityLoss > 0
                        ? VampireDerangementMechanics.RollHysteriaCheck(character, rng)
                        : null;
                    character.Hunger = 0;
                    VampireHungerFrenzy.SweepFrenzyState(character);
                    if (hysteria is { Triggered: true }) character.InFrenzy = true;
                    await storage.UpsertAsync(character);
                    await VampireSyncHelper.RequestImmediateSyncAsync(resolvedGuildId, charId, component.User.Id);
                    drained = true;

                    await TryEditSceneAsync(component,
                        BuildBulimiaSceneEmbed(character, hungerAfter), null);

                    var strip = VampireDiceImageProvider.BuildStrip(roll.Dice, Array.Empty<int>());
                    var eb = new EmbedBuilder
                    {
                        Title = "🩸 Булимия: Поцелуй",
                        Color = Color.DarkRed,
                        Description = $"**{character.CharacterName}** не смог остановиться: проверка совести " +
                            "при Поцелуе провалена — жертва допита до полного запаса (осушение). " +
                            "Мастера стоит уведомить: следы, свидетели, Человечность…",
                    };
                    eb.AddField("Пул", $"{pool} d10", inline: true);
                    eb.AddField("Сложность",
                        VampireDerangementMechanics.BulimiaConscienceDifficulty.ToString(), inline: true);
                    eb.AddField("Успехов", $"{result.Successes} / {result.Difficulty}", inline: true);
                    eb.AddField("Исход", VampireConscienceResolver.Describe(result.Outcome), inline: false);
                    if (strip is FileAttachment ba) eb.WithImageUrl("attachment://" + ba.FileName);
                    var bulimiaEmbed = eb.Build();
                    VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
                    var published = await VampireRollChannelPublisher.PublishAsync(
                        component, bulimiaEmbed, null,
                        strip is FileAttachment bf ? new[] { bf } : null);
                    await VampireDmReply.FollowupWithFileAsync(
                        component, deferred, bulimiaEmbed, strip is FileAttachment bd ? bd : null);
                    if (!published)
                    {
                        await SafeFollowupAsync(component, deferred,
                            "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                            "(BotUI или /set_server_property key:vtm_roll_channel).");
                    }

                    // Истерия: исход проверки Воли — после embed'а осушения.
                    if (hysteria != null)
                        await VampireDerangementMechanics.PublishHysteriaResultAsync(
                            component, deferred, resolvedGuildId, character, hysteria);
                }
            }
        }

        // ── Кровавый анимизм: проверка Воли после пития. ──
        await ApplyAnimismAsync(component, character, resolvedGuildId, deferred, drained);
        return drained;
    }

    /// <summary>
    /// Кровавый анимизм: проверка Воли после пития (V20). Жертва жива — сложность 6,
    /// осушена — 9. При провале — RP-последствие «голоса и воспоминания жертвы на
    /// часы»: механику бот не применяет, решение за мастером.
    /// </summary>
    private static async Task ApplyAnimismAsync(
        SocketMessageComponent component,
        VampireCharacter character,
        ulong resolvedGuildId,
        bool deferred,
        bool victimDrained)
    {
        if (!VampireDerangementMechanics.HasBloodAnimism(character)) return;

        var difficulty = victimDrained
            ? VampireDerangementMechanics.AnimismDifficultyVictimDead
            : VampireDerangementMechanics.AnimismDifficultyVictimAlive;
        // Канон V20: пул Воли = ТЕКУЩИЕ временные очки (решение владельца
        // 2026-11-17), с модами Мегаломании (+1) и Шизофрении (−3).
        var poolInfo = VampireDerangementMechanics.WillpoolForAutoRoll(character);
        var pool = poolInfo.AdjustedPool;
        if (pool < 1)
        {
            await SafeFollowupAsync(component, deferred,
                "ℹ️ Кровавый анимизм: пул Воли 0 — проверка невозможна, решает мастер.");
            return;
        }

        var rng = new SystemRandomAdapter();
        var roll = VampireDicePool.RollV20(pool, rng);
        var successes = roll.Dice.Count(d => d >= difficulty);
        var isSuccess = successes >= 1;

        var strip = VampireDiceImageProvider.BuildStrip(roll.Dice, Array.Empty<int>());
        var eb = new EmbedBuilder
        {
            Title = "👻 Кровавый анимизм",
            Color = isSuccess ? Color.DarkGreen : Color.DarkRed,
            Description = $"**{character.CharacterName}** верит, что вместе с кровью поглощает душу жертвы: " +
                (victimDrained
                    ? "жертва осушена — голоса мёртвого наполняют сознание (сложность 9)."
                    : "жертва жива — нужно удержать рассудок (сложность 6)."),
        };
        eb.AddField("Пул Воли", $"{pool} d10", inline: true);
        if (poolInfo.BasePool != pool)
            eb.AddField("Базовый пул", $"{poolInfo.BasePool}", inline: true);
        if (poolInfo.Adjustments.Count > 0)
            eb.AddField("Моды пула", string.Join("\n", poolInfo.Adjustments), inline: true);
        eb.AddField("Сложность", difficulty.ToString(), inline: true);
        eb.AddField("Успехов", successes.ToString(), inline: true);
        eb.AddField("Исход", isSuccess
            ? "✅ Успех — персонаж собран: мимолётный шёпот прошёл по краю сознания."
            : "❌ Провал — голоса и обрывки воспоминаний жертвы на часы; RP-последствие решает мастер.", inline: false);
        if (strip is FileAttachment aa) eb.WithImageUrl("attachment://" + aa.FileName);
        eb.WithFooter("V20 стр. 313–317 · расстройства");
        var embed = eb.Build();

        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, embed, null, strip is FileAttachment af ? new[] { af } : null);
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, embed, strip is FileAttachment ad ? ad : null);
        if (!published)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                "(BotUI или /set_server_property key:vtm_roll_channel).");
        }
    }

    // ─── Embed-билдеры ────────────────────────────────────────────────────

    private static Embed BuildHuntRollEmbed(
        VampireCharacter character,
        HuntDistrict district,
        HuntMethod method,
        int poolSize,
        int hungerDiceCount,
        int difficulty,
        HybridRollResult hybrid,
        bool isSuccess,
        bool isSlaughter,
        string backgroundNote,
        string? specialization,
        string? stripFileName)
    {
        var eb = new EmbedBuilder
        {
            Title = isSlaughter ? "🩸 Охота: провал" : isSuccess ? "🩸 Охота: успех" : "🩸 Охота: неудача",
            Color = isSlaughter ? Color.DarkRed : isSuccess ? Color.DarkGreen : Color.DarkOrange,
            Description = $"**{character.CharacterName}** охотится в «{district.Name}».",
        };
        eb.AddField("Способ", $"{method.Name}: {method.Characteristic} + {method.Ability}", inline: true);
        eb.AddField("Сложность района", difficulty.ToString(), inline: true);
        var poolText = $"{poolSize} d10";
        if (hungerDiceCount > 0) poolText += $" (из них голодных {hungerDiceCount})";
        if (hybrid.SpecBonus > 0) poolText += $", специализация (+{hybrid.SpecBonus})";
        eb.AddField("Пул", poolText, inline: true);
        eb.AddField("Успехов", $"{hybrid.Total} / {difficulty}", inline: true);
        var outcomeText = isSuccess
            ? (hybrid.Outcome == HybridOutcome.MessyTriumph
                ? "✅ Успех (Кровавый триумф — Зверь был слишком жёстким)."
                : "✅ Успех — жертва найдена, персонаж начал пить кровь…")
            : isSlaughter
                ? "❌ Провал — осложнение: мастер решает последствия (погоня, свидетель, лишний труп…)."
                : "ℹ️ Неудача — час охоты впустую, Голод не изменился.";
        eb.AddField("Исход", outcomeText, inline: false);
        if (!string.IsNullOrEmpty(backgroundNote))
            eb.AddField("Фоны", backgroundNote, inline: false);
        if (!string.IsNullOrEmpty(stripFileName))
            eb.WithImageUrl("attachment://" + stripFileName);
        eb.WithFooter("V20 стр. 278–279 · охота");
        return eb.Build();
    }

    private static Embed BuildSceneEmbed(VampireCharacter character, int hunger, bool messyNote)
    {
        var eb = new EmbedBuilder
        {
            Title = "🩸 Сцена питья",
            Color = Color.DarkRed,
            Description = $"**{character.CharacterName}** начал пить кровь у человека…" +
                "\nКровь тёплая, живая. Зверь рвётся вперёд — нужно вовремя остановиться." +
                (messyNote ? "\n⚠️ Кровавый триумф: Зверь проснулся — остановиться будет труднее." : ""),
        };
        eb.AddField("Голод", hunger.ToString(), inline: true);
        eb.AddField("Что дальше",
            "«Продолжить кормиться» — проверка сопротивления Зверю (Самоконтроль, " +
            "кубик ≥ 4 + Голод): успех → Голод −1, провал → жертва погибает.\n" +
            "«Оставить в покое» — отпустить жертву, Голод −1.", inline: false);
        AppendStLines(eb, character);
        eb.WithFooter("Без осушения Голод не снимается ниже 1");
        return eb.Build();
    }

    private static Embed BuildSlaughterSceneEmbed(VampireCharacter character, int hungerBefore)
    {
        var eb = new EmbedBuilder
        {
            Title = "💀 Зверь вырвался",
            Color = Color.DarkRed,
            Description = $"**{character.CharacterName}** не остановился вовремя. Человек умер в его руках — " +
                "тело осушено до капли. Мастера стоит уведомить: следы, свидетели, Человечность…",
        };
        eb.AddField("Голод", $"{hungerBefore} → **0** (полное осушение)", inline: true);
        AppendStLines(eb, character);
        return eb.Build();
    }

    private static Embed BuildBulimiaSceneEmbed(VampireCharacter character, int hungerBefore)
    {
        var eb = new EmbedBuilder
        {
            Title = "💀 Булимия: жажда победила",
            Color = Color.DarkRed,
            Description = $"**{character.CharacterName}** не смог остановиться — расстройство взяло своё: " +
                "жертва допита до полного запаса крови. Человек умер, тело осушено досуха. " +
                "Мастера стоит уведомить: следы, свидетели, Человечность…",
        };
        eb.AddField("Голод", $"{hungerBefore} → **0** (полное осушение)", inline: true);
        AppendStLines(eb, character);
        return eb.Build();
    }

    private static Embed BuildResistanceEmbed(
        VampireCharacter character,
        int poolSize,
        int difficulty,
        int[] dice,
        bool resisted,
        string? stripFileName)
    {
        var eb = new EmbedBuilder
        {
            Title = resisted ? "🩸 Зверь сдержан" : "💀 Зверь вырвался",
            Color = resisted ? Color.DarkGreen : Color.DarkRed,
            Description = "Проверка сопротивления Зверю (сцена питья): пул = Самоконтроль, " +
                $"успех при хотя бы одном кубике ≥ {difficulty} (4 + Голод).",
        };
        eb.AddField("Пул", $"{poolSize} d10", inline: true);
        eb.AddField("Успех", resisted ? "✅ да" : "❌ нет", inline: true);
        eb.AddField("Персонаж", character.CharacterName, inline: true);
        if (!string.IsNullOrEmpty(stripFileName))
            eb.WithImageUrl("attachment://" + stripFileName);
        AppendStLines(eb, character);
        eb.WithFooter(resisted
            ? "Голод −1 — лист обновлён."
            : "Осушение: Голод 0, жертва погибла — следует проверка совести.");
        return eb.Build();
    }

    /// <summary>Строки «Решение мастера» по контекстным расстройствам на листе.</summary>
    private static void AppendStLines(EmbedBuilder eb, VampireCharacter character)
    {
        var stLines = VampireDerangementMechanics.StDescriptionLines(character);
        if (stLines.Count > 0)
            eb.AddField("Решение мастера", string.Join("\n", stLines), inline: false);
    }

    // ─── Вспомогательные операции с сообщениями сцены ─────────────────────

    /// <summary>Редактировать исходное сообщение с меню (если Discord дал Message).</summary>
    private static async Task<bool> TryEditOriginAsync(
        SocketMessageComponent component, string text, MessageComponent? components)
    {
        var message = component.Message;
        if (message == null) return false;
        try
        {
            await message.ModifyAsync(props =>
            {
                props.Content = text;
                props.Embed = null;
                props.Components = components;
            });
            return true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[Hunt] ModifyAsync не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
            return false;
        }
    }

    /// <summary>Редактировать сообщение сцены (embed + кнопки; null components = убрать).</summary>
    private static async Task<bool> TryEditSceneAsync(
        SocketMessageComponent component, Embed embed, MessageComponent? components)
    {
        var message = component.Message;
        if (message == null) return false;
        try
        {
            await message.ModifyAsync(props =>
            {
                props.Content = null;
                props.Embed = embed;
                props.Components = components ?? new ComponentBuilder().Build();
            });
            return true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[HuntScene] ModifyAsync не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
            return false;
        }
    }

    /// <summary>Удалить сообщение сцены (кнопка «Оставить в покое» — решение владельца).</summary>
    private static async Task<bool> CloseSceneAsync(
        SocketMessageComponent component, bool deferred, string note)
    {
        var message = component.Message;
        try
        {
            if (message != null)
            {
                await message.DeleteAsync();
                return true;
            }
            await SafeFollowupAsync(component, deferred, note);
            return false;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[HuntClose] DeleteAsync не удался: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await SafeFollowupAsync(component, deferred, note);
            return false;
        }
    }
}
