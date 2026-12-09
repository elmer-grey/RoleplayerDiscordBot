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
/// <item><b>Изменить</b> — текстовый ввод Bio в DM (не модалка).</item>
/// <item><b>Изменить инвентарь</b> / <b>Изменить факты</b> — текстовый ввод
/// приватных блоков «Инвентарь» / «Известные факты» в DM (блок H). Эти блоки
/// видны только в DM-«Описание», на сервере не публикуются.</item>
/// <item>Также есть ветка смены аватарки отдельным сообщением.</item>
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
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку описания.", ephemeral: !component.IsDmInteraction());
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync("⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.", ephemeral: !component.IsDmInteraction());
            return;
        }
        var storage = await VampireStorageCache.GetAsync(resolvedGuildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await component.RespondAsync("❌ Чарник не найден.", ephemeral: !component.IsDmInteraction());
            return;
        }
        if (character.PlayerId != component.User.Id)
        {
            await component.RespondAsync("⚠️ Только владелец чарника может изменять описание.", ephemeral: !component.IsDmInteraction());
            return;
        }

        switch (action)
        {
            case VampireDescriptionComponents.DescriptionAction.Edit:
                await BeginFieldEditAsync(
                    component, character, BioEditTarget.Bio);
                return;

            case VampireDescriptionComponents.DescriptionAction.EditInventory:
                await BeginFieldEditAsync(
                    component, character, BioEditTarget.Inventory);
                return;

            case VampireDescriptionComponents.DescriptionAction.EditFacts:
                await BeginFieldEditAsync(
                    component, character, BioEditTarget.KnownFacts);
                return;

            case VampireDescriptionComponents.DescriptionAction.ChangeAvatar:
                await BeginAvatarChangeAsync(component, character);
                return;

            default:
                await component.RespondAsync("❓ Неизвестное действие.", ephemeral: !component.IsDmInteraction());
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
        // ЛС-нажатие: GuildId может быть пуст — резолвим по владельцу/чарнику,
        // как в BeginFieldEditAsync (иначе NRE «Nullable object must have a value»).
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(
            component, character.CharacterId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync(
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.",
                ephemeral: !component.IsDmInteraction());
            return;
        }
        var guildId = resolvedGuildId;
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
                ephemeral: !component.IsDmInteraction());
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
                ephemeral: !component.IsDmInteraction());
            return;
        }

        await component.RespondAsync(
            "📨 Открыл ЛС. Пришлите туда новую аватарку или «нет» для очистки.",
            ephemeral: !component.IsDmInteraction());
    }

    /// <summary>
    /// Начать процесс редактирования текстового поля (описание / инвентарь /
    /// известные факты) в DM: прислать подсказку с текущим значением,
    /// зарегистрировать ожидание.
    /// </summary>
    private static async Task BeginFieldEditAsync(
        SocketMessageComponent component, VampireCharacter character, BioEditTarget target)
    {
        // Кнопку могут нажать прямо в ЛС (расчёт владельца: редактирование
        // приватных блоков — вообще только в ЛС). GuildId при этом пустой —
        // берём из резолвера (реестр/перебор хранилищ); раньше это был NRE
        // «Nullable object must have a value» (замечание 2025-12-10, п.11.1).
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(
            component, character.CharacterId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync(
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.",
                ephemeral: !component.IsDmInteraction());
            return;
        }
        var guildId = resolvedGuildId;
        var userId = component.User.Id;
        var user = component.User;

        var current = target switch
        {
            BioEditTarget.Inventory => character.Inventory ?? "",
            BioEditTarget.KnownFacts => character.KnownFacts ?? "",
            _ => character.Bio ?? "",
        };
        var (fieldTitle, fieldName, limit) = FieldInfo(target);

        // Зарегистрировать ожидание ДО отправки подсказки, чтобы игрок не
        // успел отправить текст раньше, чем мы зашли в TryHandleBioEditMessageAsync.
        VampireBioEditRegistry.Instance.Begin(userId, guildId, character.CharacterId, current, target);

        IDMChannel? dm = null;
        try { dm = await user.CreateDMChannelAsync(); }
        catch (Exception ex)
        {
            VampireBioEditRegistry.Instance.Cancel(userId);
            try { BotLogger.Warn(LogCategory.Discord, $"[BioEdit] DM open failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
            await component.RespondAsync(
                "❌ Не удалось открыть ЛС. Проверьте, что ЛС у бота разрешены.",
                ephemeral: !component.IsDmInteraction());
            return;
        }

        var preview = current.Trim();
        var previewBlock = string.IsNullOrEmpty(preview)
            ? "_(сейчас поле пустое)_"
            : (preview.Length <= 1800
                ? preview
                : preview.Substring(0, 1799) + "…");
        var prompt =
            $"✏️ **{fieldTitle}**\n\n" +
            $"Отправьте в это ЛС новый текст для {fieldName} (до {limit} символов).\n" +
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
                ephemeral: !component.IsDmInteraction());
            return;
        }

        await component.RespondAsync(
            "📨 Открыл ЛС. Пришлите туда новый текст.",
            ephemeral: !component.IsDmInteraction());
    }

    /// <summary>
    /// Человекочитаемые названия и лимит длины текстового поля:
    /// Bio — 4000, инвентарь/факты — 1000 (лимит поля embed 1024).
    /// </summary>
    internal static (string Title, string Name, int Limit) FieldInfo(BioEditTarget target) => target switch
    {
        BioEditTarget.Inventory => ("Изменение инвентаря", "поля «Инвентарь»", VampireDescriptionEmbed.MaxInventoryLength),
        BioEditTarget.KnownFacts => ("Изменение известных фактов", "блока «Известные факты»", VampireDescriptionEmbed.MaxKnownFactsLength),
        _ => ("Изменение описания", "поля «Описание»", VampireDescriptionEmbed.MaxBioLength),
    };
}

