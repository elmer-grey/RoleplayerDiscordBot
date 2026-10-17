using System;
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
            await component.RespondAsync("⚠️ Не удалось разобрать кнопку поглощения.", ephemeral: true);
            return;
        }
        var resolvedGuildId = await VampireCommandHelpers.ResolveGuildForCharacterAsync(component, charId);
        if (resolvedGuildId == 0)
        {
            await component.RespondAsync(
                "⚠️ Не удалось определить сервер листа. Перешлите лист через /vampire_send.",
                ephemeral: true);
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
            await component.RespondAsync(
                "⚠️ Только владелец чарника может проходить поглощение.", ephemeral: true);
            return;
        }

        await component.RespondWithModalAsync(VampireSoakModal.Build(charId));
    }

    /// <summary>Обработка модалки поглощения.</summary>
    public async Task HandleSoakModalAsync(SocketModal modal)
    {
        if (!VampireSoakModal.TryParse(modal.Data.CustomId, out var charId))
        {
            await modal.RespondAsync("⚠️ Не удалось разобрать модалку поглощения.", ephemeral: true);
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
            await modal.RespondAsync("⚠️ Только владелец чарника может проходить поглощение.", ephemeral: true);
            return;
        }

        if (!VampireSoakModal.TryParseDamage(damageRaw, out var rawDamage))
        {
            await modal.RespondAsync(
                "⚠️ Уровни урона — целое число 0..30.", ephemeral: true);
            return;
        }
        if (!VampireSoakModal.TryParseDamageType(typeRaw, out var damageType))
        {
            await modal.RespondAsync(
                "⚠️ Тип урона не распознан. Используй: лёгкие / тяжёлые / губительные.",
                ephemeral: true);
            return;
        }
        ArmorClass? armor;
        try
        {
            armor = VampireSoakModal.ResolveArmor(armorRaw);
        }
        catch (ArgumentException ex)
        {
            await modal.RespondAsync($"⚠️ {ex.Message}", ephemeral: true);
            return;
        }

        var result = VampireSoakResolver.Resolve(character, rawDamage, damageType, armor, new SystemRandomAdapter());

        BotLogger.Info(LogCategory.VtM,
            $"[Soak][RESULT] char={charId} user={modal.User.Id} type={damageType} raw={rawDamage} " +
            $"pool={result.PoolSize} (Вын={result.Stamina} Стойк={result.Fortitude} броня={result.ArmorProtection}) " +
            $"hungerCubes={result.HungerCubes} neutralized={result.Neutralized} remaining={result.Remaining} " +
            $"outcome={result.Evaluation?.Outcome.ToString() ?? "none"}");

        // Поглощение не мутирует лист: занесение остатка — вручную кнопками здоровья.
        await modal.RespondAsync(BuildResultText(character, result, note), embed: BuildResultEmbed(result), ephemeral: true);
    }

    /// <summary>Текстовый итог поглощения для ephemeral-ответа.</summary>
    private static string BuildResultText(VampireCharacter character, VampireSoakResolver.SoakResult r, string note)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("🛡 **Поглощение ").Append(r.RawDamage).Append(" урон")
          .Append(DamageTypeWord(r.DamageType)).Append("**: пул ")
          .Append(r.Soakable ? r.PoolSize.ToString() : "0")
          .Append(" (Выносливость ").Append(r.Stamina)
          .Append(" + Стойкость ").Append(r.Fortitude);
        if (r.ArmorProtection > 0)
            sb.Append(" + броня ").Append(r.ArmorProtection);
        sb.Append("), сложность ").Append(VampireSoakResolver.SoakDifficulty).Append('.');

        if (!r.Soakable)
        {
            sb.Append("\n").Append(r.NotSoakableReason);
        }
        else if (r.Roll == null || r.Evaluation == null)
        {
            // Уже исключено в Resolve (Soakable ⇒ Roll != null), но держим безопасно.
            sb.Append("\nПоглощение не выполнено.");
        }
        else
        {
            sb.Append("\nНейтрализовано: **").Append(r.Neutralized).Append("** из **").Append(r.RawDamage).Append("**.");
            if (r.Roll.TotalSuccesses != r.Evaluation.Total)
                sb.Append(" (гибрид: ").Append(r.Evaluation.Total).Append(')');
            if (r.Evaluation.Outcome == HybridOutcome.MessyTriumph)
                sb.Append("\n🩸 **Кровавый триумф** — нейтрализованы все сырые успехи.");
            else if (r.Evaluation.Outcome == HybridOutcome.MessyFailure)
                sb.Append("\n🩸 **Кровавый провал** — поглощение не нейтрализовало ни одного уровня.");
            if (r.Halved)
                sb.Append("\n⤷ Башинг: остаток делится пополам (вниз) → **").Append(r.Remaining).Append("**.");
            else
                sb.Append("\n⤷ Осталось занести: **").Append(r.Remaining).Append("**.");
            if (r.Note != null)
                sb.Append("\n").Append(r.Note);
        }

        var noteLine = string.IsNullOrEmpty(note) ? "" : $" — _{note}_";
        sb.Append(noteLine);
        return sb.ToString();
    }

    /// <summary>Служебный embed с разбором броска.</summary>
    private static Embed BuildResultEmbed(VampireSoakResolver.SoakResult r)
    {
        var eb = new EmbedBuilder()
            .WithTitle("Проверка на прочность — бросок")
            .WithColor(r.Evaluation != null && r.Neutralized > 0 ? Color.Green : Color.Red);
        if (r.Roll == null)
        {
            eb.WithDescription("Броска не было (пул пуст или тип несовместим).");
            return eb.Build();
        }
        var lines = new System.Text.StringBuilder()
            .AppendLine($"Кубы: {r.DiceText}")
            .AppendLine($"Пул: {r.PoolSize} → обычных {r.RollRegular().Count}, голодных {r.HungerCubes}")
            .AppendLine($"Сложность: {r.Difficulty}");
        if (r.Evaluation != null)
        {
            lines.AppendLine($"Кровавая проверка: {(r.Evaluation.HasHungerPool ? r.Evaluation.Outcome.ToString() : "нет голодного пула")}");
            lines.AppendLine($"Итог (нейтрализовано): {r.Evaluation.Total}");
        }
        eb.WithDescription(lines.ToString());
        return eb.Build();
    }

    private static string DamageTypeWord(DamageType t) => t switch
    {
        DamageType.Bashing => " лёгких",
        DamageType.Lethal => " тяжёлых",
        DamageType.Aggravated => " губительных",
        _ => "",
    };
}