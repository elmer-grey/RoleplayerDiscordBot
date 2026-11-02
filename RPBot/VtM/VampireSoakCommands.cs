using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Кнопка «Поглощение 🛡» на панели здоровья и модалка поглощения VtM
/// (V20 стр. 292–293; files/v20-damage-soak-rules-v1.md).
/// </summary>
/// <remarks>
/// <para>Поглощение НЕ применяет урон к треку здоровья — результат (остаток уровней)
/// игрок сам заносит кнопками «Нелетальный/Летальный/Агравированный урон».
/// Ошибку броска не моделируем: гибридная модель не выдаёт Botch в Total
/// (Кровавый провал = 0 нейтрализованных уровней).</para>
/// </remarks>
internal sealed class VampireSoakCommands
{
    /// <summary>
    /// Кнопка «Поглощение 🛡» открывает модалку поглощения.
    /// Деферить нельзя — модалка сама подтверждает interaction
    /// (та же ловушка, что была с кнопкой «Опыт»).
    /// </summary>
    public async Task HandleSoakButtonAsync(SocketMessageComponent component)
    {
        if (!VampireHealthComponents.TryParse(component.Data.CustomId, out var action, out var charId)
            || action != HealthAction.SoakOpen)
        {
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку поглощения.", ephemeral: !component.IsDmInteraction());
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync(
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /v_send.",
                ephemeral: !component.IsDmInteraction());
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
            await component.RespondAsync(
                "⚠️ Только владелец чарника может проходить поглощение.", ephemeral: !component.IsDmInteraction());
            return;
        }

        await component.RespondWithModalAsync(VampireSoakModal.Build(charId));
    }

    /// <summary>Обработка модалки поглощения.</summary>
    public async Task HandleSoakModalAsync(SocketModal modal)
    {
        if (!VampireSoakModal.TryParse(modal.Data.CustomId, out var charId))
        {
            await modal.RespondAsync("⚠️ Не удалось разобрать модалку поглощения.", ephemeral: !modal.IsDmInteraction());
            return;
        }

        string damageRaw = "", typeRaw = "", armorRaw = "", note = "";
        foreach (var comp in modal.Data.Components)
        {
            var id = comp.CustomId;
            var val = (comp.Value ?? string.Empty).Trim();
            if (string.Equals(id, VampireSoakModal.DamageFieldId, StringComparison.OrdinalIgnoreCase))
                damageRaw = val;
            else if (string.Equals(id, VampireSoakModal.TypeFieldId, StringComparison.OrdinalIgnoreCase))
                typeRaw = val;
            else if (string.Equals(id, VampireSoakModal.ArmorFieldId, StringComparison.OrdinalIgnoreCase))
                armorRaw = val;
            else if (string.Equals(id, VampireSoakModal.NoteFieldId, StringComparison.OrdinalIgnoreCase))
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
                await modal.RespondAsync("⚠️ Не удалось определить сервер листа.", ephemeral: !modal.IsDmInteraction());
                return;
            }
        }
        var storage = await VampireStorageCache.GetAsync(guildId);
        var character = storage.GetByCharacterId(charId);
        if (character == null)
        {
            await modal.RespondAsync("❌ Чарник не найден.", ephemeral: !modal.IsDmInteraction());
            return;
        }
        if (character.PlayerId != modal.User.Id)
        {
            await modal.RespondAsync("⚠️ Только владелец чарника может проходить поглощение.", ephemeral: !modal.IsDmInteraction());
            return;
        }

        if (!VampireSoakModal.TryParseDamage(damageRaw, out var rawDamage))
        {
            await modal.RespondAsync(
                "⚠️ Уровни урона — целое число 0..30.", ephemeral: !modal.IsDmInteraction());
            return;
        }
        if (!VampireSoakModal.TryParseDamageType(typeRaw, out var damageType))
        {
            await modal.RespondAsync(
                "⚠️ Тип урона не распознан. Используй: лёгкие / тяжёлые / губительные.",
                ephemeral: !modal.IsDmInteraction());
            return;
        }
        ArmorClass? armor;
        try
        {
            armor = VampireSoakModal.ResolveArmor(armorRaw);
        }
        catch (ArgumentException ex)
        {
            await modal.RespondAsync($"⚠️ {ex.Message}", ephemeral: !modal.IsDmInteraction());
            return;
        }

        var result = VampireSoakResolver.Resolve(character, rawDamage, damageType, armor, new SystemRandomAdapter());

        BotLogger.Info(LogCategory.VtM,
            $"[Soak][RESULT] char={charId} user={modal.User.Id} type={damageType} raw={rawDamage} " +
            $"pool={result.PoolSize} (Вын={result.Stamina} Стойк={result.Fortitude} броня={result.ArmorProtection}) " +
            $"hungerCubes={result.HungerCubes} neutralized={result.Neutralized} remaining={result.Remaining} " +
            $"outcome={result.Evaluation?.Outcome.ToString() ?? "none"}");

        // Политика вызова с листа: статический эмбед публикуется в канал
        // бросков того сервера, где хранится лист; игроку в личку идёт
        // ephemeral-дубликат того же эмбеда.
        // Поглощение не мутирует лист: занесение остатка — вручную кнопками здоровья.
        var embed = BuildResultEmbed(result, note);
        IReadOnlyList<FileAttachment>? soakAttachments = null;
        var soakStrip = VampireDiceImageProvider.BuildStrip(
            result.RollRegular(), result.RollHunger());
        if (soakStrip is FileAttachment soakStripFile)
        {
            soakAttachments = new FileAttachment[] { soakStripFile };
        }
        var published = await VampireRollChannelPublisher.PublishForGuildAsync(
            guildId, embed, null, soakAttachments);
        if (published)
        {
            if (soakStrip is FileAttachment stripFile)
                await modal.RespondWithFileAsync(stripFile, embed: embed, ephemeral: !modal.IsDmInteraction());
            else
                await modal.RespondAsync(embed: embed, ephemeral: !modal.IsDmInteraction());
            return;
        }

        await modal.RespondTransientAsync(
            "⚠️ Канал не настроен. Установите vtm_roll_channel " +
            "(BotUI или /set_server_property key:vtm_roll_channel).",
            delaySeconds: 5);
    }

    /// <summary>
    /// Статический embed броска поглощения: публикуется в канал бросков и
    /// дублируется в личку игроку (ephemeral).
    /// </summary>
    private static Embed BuildResultEmbed(VampireSoakResolver.SoakResult r, string note)
    {
        var eb = new EmbedBuilder()
            .WithTitle("Проверка на прочность — бросок")
            .WithColor(r.Evaluation != null && r.Neutralized > 0 ? Color.Green : Color.Red);
        if (r.Roll == null)
        {
            eb.WithDescription(r.NotSoakableReason ?? "Броска не было (пул пуст или тип несовместим).");
            return eb.Build();
        }
        var soakStrip = VampireDiceImageProvider.BuildStrip(r.RollRegular(), r.RollHunger());
        if (soakStrip is FileAttachment stripFile)
            eb.WithImageUrl("attachment://" + stripFile.FileName);
        var lines = new System.Text.StringBuilder()
            .AppendLine($"Пул: {r.PoolSize} → обычных {r.RollRegular().Count}, голодных {r.HungerCubes}")
            .AppendLine($"Сложность: {r.Difficulty}")
            .AppendLine($"Нейтрализовано: **{r.Neutralized}** из **{r.RawDamage}**");
        if (r.Evaluation != null)
        {
            lines.AppendLine($"Кровавая проверка: {(r.Evaluation.HasHungerPool ? r.Evaluation.Outcome.ToString() : "нет голодного пула")}");
        }
        if (r.Halved)
            lines.AppendLine($"⤷ Башинг: остаток делится пополам (вниз) → **{r.Remaining}**.");
        else
            lines.AppendLine($"⤷ Осталось занести: **{r.Remaining}**.");
        if (!string.IsNullOrEmpty(note))
            lines.AppendLine($"— _{note}_");
        eb.WithDescription(lines.ToString());
        return eb.Build();
    }
}