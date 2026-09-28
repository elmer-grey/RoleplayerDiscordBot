using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработка кнопки «Опыт» и модалки опыта в листе персонажа VtM V20.
/// Поддерживает начисление (Grant) и полноценную трату (Spend) по таблице
/// V20 стр. 141 — см. <see cref="VampireExperienceSpendResolver"/>.
/// </summary>
internal sealed class VampireExperienceCommands
{
    /// <summary>
    /// Кнопка «Опыт» открывает модалку Grant или Spend.
    /// </summary>
    public async Task HandleExperienceButtonAsync(SocketMessageComponent component)
    {
        bool deferred = false;
        try
        {
            await component.DeferAsync(ephemeral: true);
            deferred = true;
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.VtM,
                $"[Experience] DeferAsync провалился: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        if (!VampireExperienceComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось разобрать кнопку опыта.");
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await SafeFollowupAsync(component, deferred,
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /vampire_send.");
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
                "⚠️ Только владелец чарника может изменять опыт.");
            return;
        }

        if (deferred)
        {
            // Modal.ShowAsync нельзя делать после DeferAsync — UI должен сам
            // открывать модалку. Здесь только информируем, что открытие
            // модалки требует нового клика (на практике defer в этой ветке
            // случается, только если модалка не отработала).
            await SafeFollowupAsync(component, deferred,
                "⚠️ Сейчас открыть модалку опыта нельзя — нажми ещё раз.");
            return;
        }

        await component.RespondWithModalAsync(VampireExperienceModal.Build(action, charId));
    }

    /// <summary>
    /// Обработка модалки: начисление (Grant) или трата по таблице V20 стр. 141 (Spend).
    /// </summary>
    public async Task HandleExperienceModalAsync(SocketModal modal)
    {
        if (!VampireExperienceModal.TryParse(modal.Data.CustomId, out var action, out var charId))
        {
            await modal.RespondAsync("⚠️ Не удалось разобрать модалку опыта.", ephemeral: true);
            return;
        }

        // Считываем все 5 (Spend) или 1 (Grant) поле модалки.
        string kindRaw = "";
        string originRaw = "";
        string target = "";
        string currentRaw = "";
        string note = "";
        string amountRaw = "";
        foreach (var comp in modal.Data.Components)
        {
            var id = comp.CustomId;
            var val = (comp.Value ?? string.Empty).Trim();
            if (string.Equals(id, VampireExperienceModal.KindFieldId, StringComparison.OrdinalIgnoreCase))
                kindRaw = val;
            else if (string.Equals(id, VampireExperienceModal.DisciplineOriginFieldId, StringComparison.OrdinalIgnoreCase))
                originRaw = val;
            else if (string.Equals(id, VampireExperienceModal.TargetFieldId, StringComparison.OrdinalIgnoreCase))
                target = val;
            else if (string.Equals(id, VampireExperienceModal.CurrentValueFieldId, StringComparison.OrdinalIgnoreCase))
                currentRaw = val;
            else if (string.Equals(id, VampireExperienceModal.AmountFieldId, StringComparison.OrdinalIgnoreCase))
                amountRaw = val;
            // Свободное «note» поле — захватываем по id строкой.
            else if (string.Equals(id, "note", StringComparison.OrdinalIgnoreCase))
                note = val;
        }

        ulong guildId;
        if (modal.GuildId.HasValue)
        {
            guildId = modal.GuildId.Value;
        }
        else
        {
            guildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(modal.User.Id, charId);
            if (guildId == 0)
            {
                await modal.RespondAsync("⚠️ Не удалось определить сервер листа.", ephemeral: true);
                return;
            }
        }
        var storage = await VampireStorageCache.GetAsync(guildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await modal.RespondAsync("❌ Чарник не найден.", ephemeral: true);
            return;
        }
        if (character.PlayerId != modal.User.Id)
        {
            await modal.RespondAsync("⚠️ Только владелец чарника может изменять опыт.", ephemeral: true);
            return;
        }

        string msg;
        if (action == ExperienceModalAction.Grant)
        {
            if (!VampireExperienceModal.TryParseAmount(amountRaw, out var amount))
            {
                await modal.RespondAsync(
                    "⚠️ Количество опыта должно быть положительным целым.",
                    ephemeral: true);
                return;
            }
            character.ExperienceCurrent += amount;
            character.ExperienceTotal   += amount;
            var noteLine = string.IsNullOrEmpty(note) ? "" : $" — _{note}_";
            msg = $"✅ Начислено **{amount}** опыта{noteLine}. " +
                  $"Текущий: **{character.ExperienceCurrent}**, всего: **{character.ExperienceTotal}**.";
        }
        else
        {
            // Spend: полноценная логика по таблице V20 стр. 141.
                        if (!VampireExperienceSpendResolver.TryParseKind(kindRaw, out var kind))
                        {
                            await modal.RespondAsync(
                                "⚠️ Категория покупки не распознана. Допустимые: " +
                                "new_ability, new_disc, new_thaum, attribute, ability, " +
                                "discipline, secondary_thaum, virt, hum/humanity/path, wp/willpower.",
                                ephemeral: true);
                            return;
                        }
                        if (!VampireExperienceSpendResolver.TryParseDisciplineOrigin(originRaw, out var origin))
                        {
                            await modal.RespondAsync(
                                "⚠️ Происхождение дисциплины не распознано. Используй clan/outsider/caitiff или оставь пустым.",
                                ephemeral: true);
                            return;
                        }
                        int currentForCost;
                        if (kind == ExperienceSpendKind.NewAbility ||
                            kind == ExperienceSpendKind.NewDiscipline ||
                            kind == ExperienceSpendKind.NewThaumaturgyPath ||
                            kind == ExperienceSpendKind.SecondaryThaumaturgyPath)
                        {
                            currentForCost = 0;
                        }
                        else
                        {
                            if (!int.TryParse(currentRaw, out currentForCost) || currentForCost < 0)
                            {
                                await modal.RespondAsync(
                                    "⚠️ Текущее значение должно быть неотрицательным целым (для новых покупок = 0).",
                                    ephemeral: true);
                                return;
                            }
                        }

                        var outcome = VampireExperienceSpendResolver.Apply(character, kind, target, origin);
            if (outcome.PreviousValue != currentForCost &&
                (kind == ExperienceSpendKind.DisciplineIncrease ||
                 kind == ExperienceSpendKind.AttributeIncrease ||
                 kind == ExperienceSpendKind.AbilityIncrease ||
                 kind == ExperienceSpendKind.VirtueIncrease ||
                 kind == ExperienceSpendKind.HumanityOrPath ||
                 kind == ExperienceSpendKind.WillpowerIncrease))
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[Experience] current mismatch (введено={currentForCost}, " +
                    $"у персонажа={outcome.PreviousValue}) — использовали реальное значение.");
            }

            if (!outcome.Ok)
            {
                // Отмена траты не потребовалась — резолвер сам не списывает,
                // если Apply не выполнился. Сообщаем причину.
                msg = FormatError(outcome);
            }
            else
            {
                var noteLine = string.IsNullOrEmpty(note) ? "" : $" — _{note}_";
                msg = $"✅ Потрачено **{outcome.Cost}** XP на «{outcome.TargetFieldName}»: " +
                      $"{outcome.PreviousValue} → {outcome.NewValue}{noteLine}. " +
                      $"Остаток: **{character.ExperienceCurrent}**.";
                BotLogger.Info(LogCategory.VtM,
                    $"[Experience] Spend OK kind={kind} target='{target}' " +
                    $"cost={outcome.Cost} {outcome.PreviousValue}->{outcome.NewValue} " +
                    $"by {modal.User.Id} char={charId}");
                                }
                            }

                            await storage.UpsertAsync(character);

                            // Немедленная синхронизация — embed блока «Опыт» и основной лист
                            // должны обновиться до ephemeral-ответа (баг 19).
                            await VampireSyncHelper.RequestImmediateSyncAsync(
                                guildId, charId, modal.User.Id);
                            await modal.RespondAsync(msg, ephemeral: true);
                        }

                        private static string FormatError(VampireExperienceSpendResolver.SpendOutcome o)
                        {
                            var field = o.TargetFieldName ?? "(цель не указана)";
                            var p = o.ErrorParams ?? Array.Empty<string>();
                            return o.ErrorKey switch
                            {
                                "target_required"      => "⚠️ Укажи имя цели (что улучшаем).",
                                "ability_unknown"      => $"⚠️ Способность «{field}» не найдена. Проверь список талантов/навыков/знаний V20 стр. 92-93.",
                                "attribute_unknown"    => $"⚠️ Характеристика «{field}» не найдена. Проверь список V20 стр. 91.",
                                "virtue_unknown"       => $"⚠️ Добродетель «{field}» не найдена. Используй Совесть/Самоконтроль/Смелость.",
                                "not_enough_xp"        => p.Count >= 2
                                    ? $"⚠️ Недостаточно опыта: нужно {p[0]}, доступно {p[1]}."
                                    : $"⚠️ Недостаточно опыта.",
                                "free_purchase"        => "⚠️ Эту покупку нельзя оплатить опытом (цена = 0).",
                                "needs_wizard_step"    => p.Count >= 1
                                    ? $"⚠️ Эту покупку нужно делать через визард: {p[0]} (там же +1 ограничение)."
                                    : "⚠️ Покупка через визард.",
                                "write_failed"         => $"⚠️ Не удалось применить: {p.FirstOrFallback()}.",
                                "unsupported_kind"     => "⚠️ Категория не поддерживается.",
                                _                      => "⚠️ Не удалось применить покупку.",
                            };
                        }

    private static async Task SafeFollowupAsync(
        SocketMessageComponent component, bool deferred, string text)
    {
        if (!deferred)
        {
            try { await component.RespondAsync(text, ephemeral: true); }
            catch { /* token expired / unknown interaction */ }
            return;
        }
        try { await component.FollowupAsync(text, ephemeral: true); }
        catch { /* token expired */ }
    }
}

internal static class ArrayStringExtensions
{
    public static string FirstOrFallback(this IReadOnlyList<string> arr, string fallback = "")
        => arr != null && arr.Count > 0 ? arr[0] : fallback;
}
