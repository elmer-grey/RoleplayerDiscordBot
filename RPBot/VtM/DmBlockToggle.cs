using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Хелпер для тоггла видимых блоков под листом персонажа в DM:
/// первый клик — открывает новое сообщение в DM и регистрирует его
/// в <see cref="VampireDmBlockIndex"/>;
/// повторный клик — удаляет сообщение и снимает регистрацию.
/// </summary>
internal static class DmBlockToggle
{
    /// <summary>
    /// Тоггл блока. Если блок уже открыт — закрывает, иначе открывает.
    /// Возвращает user-facing текст для ephemeral-ответа.
    /// </summary>
    public static async Task<string> TryToggleAsync(
        SocketMessageComponent component,
        Guid characterId,
        DmBlockKind kind,
        Func<SocketUser, Task<(Embed? embed, MessageComponent? components)>> buildPayload)
    {
        if (!component.GuildId.HasValue)
            return "Кнопки листа работают только на сервере.";

        var storage = await VampireStorageCache.GetAsync(component.GuildId.Value);
        var character = storage.GetByCharacterId(characterId);
        if (character == null)
            return "❌ Чарник не найден в хранилище.";

        // Безопасность: кнопки листа видит любой, но реагировать должен
        // только владелец персонажа.
        if (character.PlayerId != component.User.Id)
            return "⛔ Это не твой персонаж.";

        var index = new VampireDmBlockIndex(component.User.Id);
        await index.LoadAsync();

        var existing = index.Get(characterId.ToString("N"), kind);
        if (existing != null)
        {
            // Блок уже открыт — закрываем.
            try
            {
                var ch = await component.User.CreateDMChannelAsync();
                var msg = await ch.GetMessageAsync(existing.MessageId);
                if (msg is IUserMessage um)
                    await um.DeleteAsync();
            }
            catch
            {
                // Сообщение уже удалено / нет прав — не критично.
            }
            await index.ClearAsync(characterId.ToString("N"), kind);
            await component.RespondAsync("Скрыл блок.", ephemeral: true);
            return "closed";
        }

        var (embed, components) = await buildPayload(component.User);
        if (embed == null)
        {
            await component.RespondAsync(
                "ℹ️ Нечего показывать — у персонажа не заполнены данные для этого блока.",
                ephemeral: true);
            return "empty";
        }

        // Открываем DM-канал и шлём новое сообщение.
        var dm = await component.User.CreateDMChannelAsync();
        var msg2 = await dm.SendMessageAsync(embed: embed, components: components);
        await index.SetAsync(characterId.ToString("N"), kind, dm.Id, msg2.Id);

        await component.RespondAsync("Открыл блок в личке.", ephemeral: true);
        return "opened";
    }
}

