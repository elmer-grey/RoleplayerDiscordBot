using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Обработка кнопок блока «Описание» в листе персонажа VtM V20.
/// CustomId: <c>vtm_desc:&lt;action&gt;:&lt;characterId&gt;</c>.
/// </summary>
/// <remarks>
/// <item><b>Изменить</b> — текстовый ввод Bio в DM (не модалка).
/// Сейчас также есть ветка для смены аватарки отдельным сообщением —
/// план Батча Б, шаг 2.</item>
/// </remarks>
public sealed class VampireDescriptionCommands
{
    /// <summary>
    /// Обработать нажатие кнопки «Изменить» под блоком «Описание».
    /// </summary>
    public async Task HandleDescriptionButtonAsync(SocketMessageComponent component)
    {
        if (!VampireDescriptionComponents.TryParse(component.Data.CustomId,
                out var action, out var charId))
        {
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку описания.", ephemeral: true);
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync("⚠️ Не удалось определить сервер листа. Перешлите лист через /vampire_send.", ephemeral: true);
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await component.RespondAsync("❌ Чарник не найден.", ephemeral: true);
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await component.RespondAsync("⚠️ Только владелец чарника может изменять описание.", ephemeral: true);
            return;
        }

        switch (action)
        {
            case VampireDescriptionComponents.DescriptionAction.Edit:
                await BeginBioEditAsync(component, character);
                return;

            case VampireDescriptionComponents.DescriptionAction.ChangeAvatar:
                await BeginAvatarChangeAsync(component, character);
                return;

            default:
                await component.RespondAsync("❓ Неизвестное действие.", ephemeral: true);
                return;
        }
    }

    /// <summary>
    /// Начать процесс смены аватарки в DM: ждём вложение-картинку или
    /// «нет» для очистки. Аналогично визарду — через
    /// <see cref="VampireBioEditRegistry"/> + <see cref="VampireAvatarValidator"/>.
    /// </summary>
    private static async Task BeginAvatarChangeAsync(
        SocketMessageComponent component, VampireCharacter character)
    {
        var guildId = component.GuildId!.Value;
        var userId = component.User.Id;
        var user = component.User;

        // Используем тот же реестр: переводим в режим ожидания аватарки,
        // Bio-текст не трогаем (равен текущему).
        VampireBioEditRegistry.Instance.Begin(userId, guildId, character.CharacterId, character.Bio ?? "");
        VampireBioEditRegistry.Instance.MoveToAvatar(userId);

        IDMChannel? dm = null;
        try { dm = await user.CreateDMChannelAsync(); }
        catch (Exception ex)
        {
            VampireBioEditRegistry.Instance.Cancel(userId);
            try { BotLogger.Warn(LogCategory.Discord, $"[AvatarChange] DM open failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await component.RespondAsync(
                "❌ Не удалось открыть ЛС. Проверьте, что ЛС у бота разрешены.",
                ephemeral: true);
            return;
        }

        var prompt =
            "🖼 **Смена аватарки**\n\n" +
            "Пришлите в это ЛС изображение-вложение (jpg/png/webp, до 8 МБ) " +
            "или ссылку на картинку.\n" +
            "Чтобы убрать аватарку — пришлите `нет`.\n" +
            "_(Таймаут 5 минут; для отмены пришлите `отмена`.)_";
        try
        {
            await dm.SendMessageAsync(prompt);
        }
        catch (Exception ex)
        {
            VampireBioEditRegistry.Instance.Cancel(userId);
            try { BotLogger.Warn(LogCategory.Discord, $"[AvatarChange] SendMessage failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await component.RespondAsync(
                "❌ Не удалось отправить подсказку в ЛС.",
                ephemeral: true);
            return;
        }

        await component.RespondAsync(
            "📨 Открыл ЛС. Пришлите туда новую аватарку или «нет» для очистки.",
            ephemeral: true);
    }

    /// <summary>
    /// Начать процесс редактирования Bio (и опционально — аватарки) в DM:
    /// прислать подсказку с текущим значением, зарегистрировать ожидание.
    /// </summary>
    private static async Task BeginBioEditAsync(
        SocketMessageComponent component, VampireCharacter character)
    {
        var guildId = component.GuildId!.Value;
        var userId = component.User.Id;
        var user = component.User;

        // Зарегистрировать ожидание ДО отправки подсказки, чтобы игрок не
        // успел отправить текст раньше, чем мы зашли в TryHandleBioEditMessageAsync.
        VampireBioEditRegistry.Instance.Begin(userId, guildId, character.CharacterId, character.Bio ?? "");

        IDMChannel? dm = null;
        try { dm = await user.CreateDMChannelAsync(); }
        catch (Exception ex)
        {
            VampireBioEditRegistry.Instance.Cancel(userId);
            try { BotLogger.Warn(LogCategory.Discord, $"[BioEdit] DM open failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await component.RespondAsync(
                "❌ Не удалось открыть ЛС. Проверьте, что ЛС у бота разрешены.",
                ephemeral: true);
            return;
        }

        var preview = (character.Bio ?? "").Trim();
        var previewBlock = string.IsNullOrEmpty(preview)
            ? "_(сейчас описание пустое)_"
            : (preview.Length <= 1800
                ? preview
                : preview.Substring(0, 1799) + "…");
        var prompt =
            "✏️ **Изменение описания**\n\n" +
            "Отправьте в это ЛС новый текст для поля «Описание» (до 4000 символов).\n" +
            "Текущее значение:\n" +
            "```\n" + previewBlock + "\n```\n" +
            "_(Если хотите отменить — пришлите `отмена` или подождите 5 минут.)_";
        try
        {
            await dm.SendMessageAsync(prompt);
        }
        catch (Exception ex)
        {
            VampireBioEditRegistry.Instance.Cancel(userId);
            try { BotLogger.Warn(LogCategory.Discord, $"[BioEdit] SendMessage failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await component.RespondAsync(
                "❌ Не удалось отправить подсказку в ЛС.",
                ephemeral: true);
            return;
        }

        await component.RespondAsync(
            "📨 Открыл ЛС. Пришлите туда новый текст для описания.",
            ephemeral: true);
    }
}

