using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM
{
    /// <summary>
    /// Обрабатывает нажатия кнопок/SelectMenu справки (customId <c>vtm_help:*</c>).
    /// </summary>
    public static class VampireHelpButtonHandler
    {
        public static async Task HandleAsync(
            SocketMessageComponent component,
            VampireStorage storage)
        {
            if (component == null) return;

            var customId = component.Data?.CustomId ?? "";
            if (!VampireHelpComponents.TryParse(customId, out var action, out var sectionKey))
            {
                await component.RespondAsync("⚠️ Неизвестное действие.", ephemeral: true);
                return;
            }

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
                                && chosenRaw.StartsWith(VampireHelpComponents.Prefix + ":"))
                            {
                                sectionKey = chosenRaw.Substring((VampireHelpComponents.Prefix + ":").Length);
                                break;
                            }
                            }
                        }
                        await RenderAsync(component, sectionKey, storage, deferred);
                        return;
                    }
                    case "nav":
                        await RenderAsync(component, sectionKey, storage, deferred);
                        return;
                    case "close":
                        try { await component.Message.DeleteAsync(); }
                        catch { /* Удалено / нет прав — игнор. */ }
                        return;
                    default:
                        await component.RespondAsync($"⚠️ Неизвестное действие: {action}", ephemeral: true);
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
                    catch { /* best-effort */ }
                }
            }
        }

        private static async Task RenderAsync(
                        SocketMessageComponent component,
                        string sectionKey,
                        VampireStorage storage,
                        bool deferred)
        {
                        var character = TryFindCharacter(component, storage);
                        var embed = VampireHelpEmbed.Build(sectionKey, character);
                        var prev = GetPrevKey(sectionKey);
                        var next = GetNextKey(sectionKey);
                        bool prevIsCurrent = string.Equals(prev, sectionKey, System.StringComparison.OrdinalIgnoreCase);
                        bool nextIsCurrent = string.Equals(next, sectionKey, System.StringComparison.OrdinalIgnoreCase);

                        var cb = new ComponentBuilder()
                            .WithSelectMenu(VampireHelpComponents.BuildMenuBuilder(sectionKey));
                        // Не добавляем prev/next если они совпадают с текущей секцией
                        // — это вызывает COMPONENT_CUSTOM_ID_DUPLICATED у Discord.
                        if (!prevIsCurrent)
                            cb.WithButton("◀ Назад",
                            VampireHelpComponents.BuildNavId(prev),
                            ButtonStyle.Secondary);
                        if (!nextIsCurrent)
                            cb.WithButton("Вперёд ▶",
                            VampireHelpComponents.BuildNavId(next),
                            ButtonStyle.Secondary);
                        cb.WithButton("Закрыть",
                            $"{VampireHelpComponents.Prefix}:{VampireHelpComponents.ActionClose}",
                            ButtonStyle.Danger);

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
                        m.Components = cb.Build();
                    });
                }
                else
                {
                    await component.UpdateAsync(m =>
                    {
                        m.Embed = embed;
                        m.Components = cb.Build();
                    });
                }
            }
            catch
            {
                // Фолбэк: исходное сообщение недоступно (например, удалено).
                try { await component.FollowupAsync(embed: embed, components: cb.Build(), ephemeral: true); }
                catch { /* token expired / unknown interaction */ }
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

        private static string GetPrevKey(string current)
        {
            var sections = VampireHelpCatalog.AllSections();
            int idx = -1;
            for (int i = 0; i < sections.Count; i++)
                if (string.Equals(sections[i].Key, current, System.StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            return idx > 0 ? sections[idx - 1].Key : sections[0].Key;
        }

        private static string GetNextKey(string current)
        {
            var sections = VampireHelpCatalog.AllSections();
            int idx = -1;
            for (int i = 0; i < sections.Count; i++)
                if (string.Equals(sections[i].Key, current, System.StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            if (idx < 0) return sections[0].Key;
            if (idx >= sections.Count - 1) return sections[^1].Key;
            return sections[idx + 1].Key;
        }
    }
}
