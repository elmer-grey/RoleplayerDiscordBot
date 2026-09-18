using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Обработка кнопок главной панели листа (Описание/Воля/Здоровье/Клан/Мораль/Опыт/Ярость/ToggleActive).
/// </summary>
internal sealed class VampireSheetButtonHandler
{
    public async Task HandleSheetButtonAsync(SocketMessageComponent component)
    {
        if (!VampireSheetComponents.TryParse(component.Data.CustomId, out var action, out var charId))
        {
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку.", ephemeral: true);
            return;
        }
        if (!component.GuildId.HasValue)
        {
            await component.RespondAsync("Кнопки листа работают только на сервере.", ephemeral: true);
            return;
        }
        var storage = await VampireStorageCache.GetAsync(component.GuildId.Value);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await component.RespondAsync("❌ Чарник не найден в хранилище.", ephemeral: true);
            return;
        }

        switch (action)
        {
            case VampireSheetAction.Description:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Description,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireDescriptionEmbed.Build(character), null)));
                return;
            }
            case VampireSheetAction.Willpower:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Willpower,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireWillpowerEmbed.Build(character),
                         VampireWillpowerComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Health:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Health,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireHealthEmbed.Build(character),
                         VampireHealthComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Clan:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Clan,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireClanEmbed.Build(character), null)));
                return;
            }
            case VampireSheetAction.Morality:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Morality,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireMoralityEmbed.BuildEmbed(character),
                         VampireMoralityComponents.Build(charId))));
                return;
            }
            case VampireSheetAction.Experience:
                // Опыт — не блок, а панель кнопок сразу под листом,
                // поэтому остаётся ephemeral.
                await component.RespondAsync(
                    "**Опыт** — выберите действие:",
                    components: VampireExperienceComponents.Build(charId),
                    ephemeral: true);
                return;
            case VampireSheetAction.Frenzy:
            {
                await DmBlockToggle.TryToggleAsync(
                    component, charId, DmBlockKind.Frenzy,
                    _ => Task.FromResult<(Embed?, MessageComponent?)>(
                        (VampireFrenzyEmbed.Build(character),
                         VampireFrenzyComponents.Build(character))));
                return;
            }
            case VampireSheetAction.ToggleActive:
                await ToggleActiveAsync(component, storage, character, charId);
                return;
            case VampireSheetAction.Help:
            {
                // Кнопка «ℹ️ Справка» — открывает HelpBundle (SelectMenu + первая секция)
                // в личке игрока. Тоггл: если сообщение уже есть — закрываем,
                // иначе публикуем.
                if (character.PlayerId != component.User.Id)
                {
                    await component.RespondAsync("⛔ Это не твой персонаж.", ephemeral: true);
                    return;
                }

                var index = new VampireDmBlockIndex(component.User.Id);
                await index.LoadAsync();
                var helpKey = $"help:{charId:N}";
                var existing = index.Get(helpKey, DmBlockKind.Help);
                if (existing != null)
                {
                    try
                    {
                        var ch = await component.User.CreateDMChannelAsync();
                        var msg = await ch.GetMessageAsync(existing.MessageId);
                        if (msg is IUserMessage um)
                            await um.DeleteAsync();
                    }
                    catch { /* игнор */ }
                    await index.ClearAsync(helpKey, DmBlockKind.Help);
                    await component.RespondAsync("Скрыл справку.", ephemeral: true);
                    return;
                }

                var firstSection = VampireHelpCatalog.AllSections()[0];
                var cb2 = new ComponentBuilder()
                    .WithSelectMenu(VampireHelpComponents.BuildMenuBuilder(firstSection.Key))
                    .WithButton("◀ Назад",
                        VampireHelpComponents.BuildNavId(firstSection.Key),
                        ButtonStyle.Secondary, disabled: true)
                    .WithButton("Вперёд ▶",
                        VampireHelpComponents.BuildNavId(firstSection.Key),
                        ButtonStyle.Secondary, disabled: false)
                    .WithButton("Закрыть",
                        $"{VampireHelpComponents.Prefix}:{VampireHelpComponents.ActionClose}",
                        ButtonStyle.Danger);
                var dm = await component.User.CreateDMChannelAsync();
                var helpMsg = await dm.SendMessageAsync(
                    embed: VampireHelpEmbed.Build(firstSection.Key, character),
                    components: cb2.Build());
                await index.SetAsync(helpKey, DmBlockKind.Help, dm.Id, helpMsg.Id);
                await component.RespondAsync("Открыл справку в личке.", ephemeral: true);
                return;
            }
            default:
                await component.RespondAsync("⚠️ Неизвестное действие кнопки.", ephemeral: true);
                return;
        }
    }

    private static async Task ToggleActiveAsync(
        SocketMessageComponent component,
        VampireStorage storage,
        VampireCharacter character,
        Guid charId)
    {
        var guildId = component.GuildId!.Value;
        var playerId = component.User.Id;
        var registry = VampireActiveRegistry.Instance;

        var ownedByPlayer = storage.ListAll()
            .Where(c => c.PlayerId == playerId)
            .ToList();

        if (ownedByPlayer.Count <= 1)
        {
            await component.RespondAsync(
                "ℹ️ У вас только один персонаж — кнопка активности не нужна.",
                ephemeral: true);
            return;
        }

        var current = registry.GetActiveCharacterId(guildId, playerId);
        if (current.HasValue && current.Value == charId)
        {
            await component.RespondAsync(
                $"✅ «{character.CharacterName}» уже активен — он и так будет использоваться для бросков.",
                ephemeral: true);
            return;
        }

        registry.SetActiveCharacterId(guildId, playerId, charId);
        await component.RespondAsync(
            $"✅ «{character.CharacterName}» теперь активный. " +
            "Дальнейшие броски пойдут по нему. Переключить обратно — кнопка в листе.",
            ephemeral: true);
    }
}
