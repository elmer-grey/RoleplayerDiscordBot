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
                                    await RenderAsync(component, sectionKey, storage);
                                    return;
                                }
                case "nav":
                    await RenderAsync(component, sectionKey, storage);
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

        private static async Task RenderAsync(
                        SocketMessageComponent component,
                        string sectionKey,
                        VampireStorage storage)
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

            try
            {
                await component.UpdateAsync(m =>
                {
                    m.Embed = embed;
                    m.Components = cb.Build();
                });
            }
            catch
            {
                await component.RespondAsync(embed: embed, components: cb.Build(), ephemeral: true);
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
