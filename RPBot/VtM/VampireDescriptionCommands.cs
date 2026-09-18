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
/// <list type="bullet">
///   <item><b>Изменить</b> — открывает модалку для редактирования поля
///   <see cref="VampireCharacter.Bio"/>. Текст модалки сохраняется в персонажа.</item>
///   <item><b>Скрыть</b> — удаляет кнопки под текущим блоком (сообщение остаётся,
///   но уже без интерактива).</item>
/// </list>
/// </remarks>
public sealed class VampireDescriptionCommands
{
    /// <summary>Префикс модалки Bio.</summary>
    public const string BioModalPrefix = "vtm_desc_bio";

    /// <summary>CustomId модалки редактирования Bio.</summary>
    public static string BuildBioModalId(Guid characterId)
        => $"{BioModalPrefix}:{characterId:N}";

    /// <summary>Распарсить customId модалки Bio.</summary>
    public static bool TryParseBioModal(string customId, out Guid characterId)
    {
        characterId = Guid.Empty;
        if (string.IsNullOrEmpty(customId)) return false;
        if (!customId.StartsWith(BioModalPrefix + ":")) return false;
        var parts = customId.Split(':');
        if (parts.Length != 2) return false;
        if (!Guid.TryParseExact(parts[1], "N", out characterId)) return false;
        return characterId != Guid.Empty;
    }

    /// <summary>Построить модалку редактирования Bio.</summary>
    public static Modal BuildBioModal(Guid characterId, string currentBio)
    {
        var maxLen = Math.Min(currentBio?.Length ?? 0, 1900);
        var placeholder = currentBio?.Length > 0 ? currentBio : "Свободный текст: предыстория, черты характера, важные события.";
        return new ModalBuilder()
            .WithTitle("Описание персонажа")
            .WithCustomId(BuildBioModalId(characterId))
            .AddTextInput(
                label: "Биография",
                customId: "bio",
                style: TextInputStyle.Paragraph,
                value: maxLen > 0 ? currentBio!.Substring(0, maxLen) : null,
                placeholder: placeholder,
                minLength: 0,
                maxLength: 1900,
                required: false)
            .Build();
    }

    /// <summary>
    /// Обработать нажатие кнопки «Изменить» / «Скрыть» под блоком «Описание».
    /// </summary>
    public async Task HandleDescriptionButtonAsync(SocketMessageComponent component)
    {
        if (!VampireDescriptionComponents.TryParse(component.Data.CustomId,
                out var action, out var charId))
        {
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку описания.", ephemeral: true);
            return;
        }
        if (!component.GuildId.HasValue)
        {
            await component.RespondAsync("Кнопки работают только на сервере.", ephemeral: true);
            return;
        }
        var storage = await VampireStorageCache.GetAsync(component.GuildId.Value);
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
                await component.RespondWithModalAsync(BuildBioModal(charId, character.Bio ?? ""));
                return;

            case VampireDescriptionComponents.DescriptionAction.Close:
                // Скрываем интерактив: убираем кнопки, оставляя embed.
                try
                {
                    await component.UpdateAsync(m =>
                    {
                        m.Components = new ComponentBuilder().Build();
                    });
                }
                catch
                {
                    // Если нельзя отредактировать — фолбэк эфемерным сообщением.
                    await component.RespondAsync("Скрыто.", ephemeral: true);
                }
                return;

            default:
                await component.RespondAsync("❓ Неизвестное действие.", ephemeral: true);
                return;
        }
    }

    /// <summary>
    /// Обработать сабмит модалки Bio.
    /// </summary>
    public async Task HandleBioModalAsync(SocketModal modal)
    {
        if (!TryParseBioModal(modal.Data.CustomId, out var charId))
        {
            await modal.RespondAsync("⚠️ Не удалось разобрать модалку Bio.", ephemeral: true);
            return;
        }

        string raw = string.Empty;
        foreach (var comp in modal.Data.Components)
        {
            if (string.Equals(comp.CustomId, "bio", StringComparison.OrdinalIgnoreCase))
                raw = comp.Value ?? string.Empty;
        }

        var guildId = modal.GuildId ?? (modal.User as SocketGuildUser)?.Guild.Id;
        if (!guildId.HasValue)
        {
            await modal.RespondAsync("Модалка доступна только на сервере.", ephemeral: true);
            return;
        }
        var storage = await VampireStorageCache.GetAsync(guildId.Value);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await modal.RespondAsync("❌ Чарник не найден.", ephemeral: true);
            return;
        }
        if (character.PlayerId != modal.User.Id)
        {
            await modal.RespondAsync("⚠️ Только владелец чарника может менять описание.", ephemeral: true);
            return;
        }

        character.Bio = raw.Trim();
        await storage.UpsertAsync(character);
        await modal.RespondAsync("✅ Описание сохранено.", ephemeral: true);
    }
}
