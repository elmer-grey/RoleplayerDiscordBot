using System.Collections.Generic;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM
{
    /// <summary>
    /// Обрабатывает нажатия кнопок/SelectMenu справки (customId
    /// <c>vtm_help:*</c> — общий <c>/v_help</c>; <c>vtm_chelp:*</c> —
    /// боевая <c>/v_combat_help</c>).
    /// </summary>
    public static class VampireHelpButtonHandler
    {
        public static async Task HandleAsync(
            SocketMessageComponent component,
            VampireStorage storage)
        {
            if (component == null) return;

            var customId = component.Data?.CustomId ?? "";
            if (!VampireHelpComponents.TryParsePrefix(
                    customId, out var prefix, out var action, out var sectionKey))
            {
                await component.RespondAsync("⚠️ Неизвестное действие.", ephemeral: true);
                return;
            }

            // Боевой префикс (vtm_chelp) перебирает каталог /v_combat_help,
            // общий (vtm_help) — каталог /v_help. Персональные значения
            // («Твои значения») у боевой справки не бывает.
            bool isCombat = prefix == VampireHelpComponents.CombatPrefix;
            var sections = isCombat
                ? VampireHelpCombatCatalog.AllSections()
                : VampireHelpCatalog.AllSections();

            // Поднимаем 3-сек окно до 15 минут: иначе тяжёлый Build (читает JSON,
            // реестр, draft) + UpdateAsync не укладываются в срок — Discord показывает
            // «Приложение не отвечает», хотя handler штатно отрабатывает.
            bool deferred = false;
            try
            {
                await component.DeferAsync(ephemeral: true);
                deferred = true;
            }
            catch
            {
                // Уже ответили/обработали — продолжаем без deferral.
            }

            try
            {
                switch (action)
                {
                    case "select":
                    {
                        var v = component.Data?.Values;
                        if (v != null)
                        {
                            foreach (var chosenRaw in v)
                            {
                            if (!string.IsNullOrEmpty(chosenRaw)
                                && chosenRaw.StartsWith(prefix + ":"))
                            {
                                sectionKey = chosenRaw.Substring((prefix + ":").Length);
                                break;
                            }
                            }
                        }
                        await RenderAsync(component, sectionKey, storage, deferred, 0, sections, isCombat);
                        return;
                    }
                    case "nav":
                        await RenderAsync(component, sectionKey, storage, deferred, 0, sections, isCombat);
                        return;
                    case "page":
                    {
                        // customId: <prefix>:page:<key>/<pageIndex>
                        if (!VampireHelpComponents.TryParsePage(sectionKey, out var pageSection, out var pageIndex))
                        {
                            await RespondOrFollowupAsync(component, "⚠️ Не удалось определить страницу справки.", deferred);
                            return;
                        }
                        await RenderAsync(component, pageSection, storage, deferred, pageIndex, sections, isCombat);
                        return;
                    }
                    case "close":
                        if (component.Message != null)
                        {
                            try { await component.Message.DeleteAsync(); }
                            catch { /* Удалено / нет прав — игнор. */ }
                        }
                        else
                        {
                            // Ephemeral-окно (например, /v_help): component.Message == null,
                            // Discord не даёт REST-удаление ephemeral — кнопкой окно не убрать.
                            // Отвечаем, чтобы не появлялось «Приложение не отвечает»
                            // (замечание владельца 2026-11-13).
                            try { await component.RespondAsync(
                                "ℹ️ Это окно закрыть кнопкой нельзя (эфемерное сообщение) — " +
                                "просто сверни его сам.", ephemeral: true); }
                            catch { /* уже ответили — игнор. */ }
                        }
                        return;
                    default:
                        await RespondOrFollowupAsync(component, $"⚠️ Неизвестное действие: {action}", deferred);
                        return;
                }
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Discord,
                    $"vtm_help handler failed: action={action} section={sectionKey} ex={ex.GetType().Name}: {ex.Message}");
                if (!deferred)
                {
                    try { await component.RespondAsync("⚠️ Не удалось обработать кнопку.", ephemeral: true); }
                    catch (Exception rex)
                    {
                        try { BotLogger.Warn(LogCategory.Discord, $"[vtm-help] best-effort RespondAsync failed: action={action} section={sectionKey} user={component.User.Id} {rex}"); } catch { }
                    }
                }
                else
                {
                    await RespondOrFollowupAsync(component, "⚠️ Не удалось обработать кнопку.", deferred: true);
                }
            }
        }

        /// <summary>
        /// Ephemeral-ответ, безопасный после DeferAsync: RespondAsync после deferral
        /// бросает InvalidOperationException («already responded») — нужен
        /// FollowupEphemeralAsync. До deferral обычный RespondAsync.
        /// </summary>
        private static async Task RespondOrFollowupAsync(
            SocketMessageComponent component, string text, bool deferred)
        {
            try
            {
                if (deferred)
                    await component.FollowupAsync(text, ephemeral: true);
                else
                    await component.RespondAsync(text, ephemeral: true);
            }
            catch
            {
                // Token expired / unknown interaction — молча.
            }
        }

        private static async Task RenderAsync(
                        SocketMessageComponent component,
                        string sectionKey,
                        VampireStorage storage,
                        bool deferred,
                        int pageIndex,
                        IReadOnlyList<VampireHelpSection> sections,
                        bool isCombat)
        {
            // П.8 (раздельные хелпы): на сервере — общая информация по секции;
            // персональные значения («Твои значения») подмешиваем только в DM.
            // У боевой справки персональных значений нет — draft всегда null.
            var isDm = !component.GuildId.HasValue;
            var character = !isCombat && isDm ? TryFindCharacter(component, storage) : null;

            // Clamp pageIndex за границами (кнопки от другой секции/устаревший пост).
            int pageCount = VampireHelpEmbed.CalcPageCount(sectionKey);
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex >= pageCount) pageIndex = pageCount - 1;

            var prefix = isCombat ? VampireHelpComponents.CombatPrefix : VampireHelpComponents.Prefix;
            var embed = VampireHelpEmbed.Build(sectionKey, character, pageIndex);
            // Персональный режим пагинации не имеет — pageCount = 1.
            var cb = character != null
                ? VampireHelpComponents.BuildFullOverlay(sectionKey, 0, 1)
                : VampireHelpComponents.BuildFullOverlay(sectionKey, pageIndex, pageCount, sections, prefix);

            // Не создаём новое сообщение при каждом нажатии: правим
            // то же сообщение, к которому привязаны кнопки.
            //   • Если мы НЕ делали DeferAsync (deferred=false) — это первичный
            //     ответ, и нам доступен UpdateAsync (он же edit исходного).
            //   • Если уже сделали DeferAsync — UpdateAsync бросает
            //     'Cannot update twice' (лог 2026-09-28 15:07:
            //     vtm_help handler failed action=nav section=virtues). В этом
            //     случае правим через ModifyOriginalResponseAsync (follow-up
            //     edit — допустим после defer).
            // Раньше код всегда звал UpdateAsync, что и приводило к падению
            // при deferred=true.
            try
            {
                if (deferred)
                {
                    await component.ModifyOriginalResponseAsync(m =>
                    {
                        m.Embed = embed;
                        m.Components = cb;
                    });
                }
                else
                {
                    await component.UpdateAsync(m =>
                    {
                        m.Embed = embed;
                        m.Components = cb;
                    });
                }
            }
            catch (Exception ex)
            {
                // Фолбэк: исходное сообщение недоступно (например, удалено).
                try { await component.FollowupAsync(embed: embed, components: cb, ephemeral: true); }
                catch (Exception fex)
                {
                    try { BotLogger.Warn(LogCategory.Discord, $"[vtm-help-nav] ModifyOriginalResponseAsync failed → FollowupAsync also failed: section={sectionKey} page={pageIndex} user={component.User.Id} {fex}"); } catch { }
                }
            }
        }

        private static VampireCharacter? TryFindCharacter(SocketMessageComponent c, VampireStorage storage)
        {
            try
            {
                var author = c.User as SocketUser;
                if (author == null || storage == null) return null;
                return storage.GetByPlayerId(author.Id);
            }
            catch
            {
                return null;
            }
        }
    }
}
