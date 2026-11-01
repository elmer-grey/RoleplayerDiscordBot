using Discord;

namespace RPBot.VtM;

/// <summary>
/// Испытание Крови (Rouse Check, V5): активация дисциплины требует пробуждения крови.
/// Один кубик d10; <c>6+</c> — кровь пробуждена (Голод не растёт), <c>1–5</c> — провал,
/// +1 Голод (кламп по максимуму 5). Голод — часть гибридного броска (кубы Голо́да,
/// files/hybrid-roll-v20v5-v2.md), поэтому выросший Голод увеличивает число голодных
/// кубов в броске /v_roll, следующем за испытанием.
/// </summary>
public static class VampireRouseCheck
{
    /// <summary>Порог успеха: кубик d10 ≥ 6 (V5).</summary>
    public const int SuccessThreshold = 6;

    /// <summary>Проверить брошенный кубик и посчитать новый Голод. Чистая функция.</summary>
    public static RouseOutcome Resolve(int die, int hungerBefore)
    {
        if (die < 1 || die > 10)
            throw new ArgumentOutOfRangeException(nameof(die), $"Кубик должен быть 1..10, получено {die}.");
        var before = Math.Clamp(hungerBefore, 0, VampireDicePool.MaxHunger);
        var success = die >= SuccessThreshold;
        var after = success ? before : Math.Min(VampireDicePool.MaxHunger, before + 1);
        return new RouseOutcome(die, success, before, after);
    }

    /// <summary>Бросить испытание: d10 + <see cref="Resolve"/>.</summary>
    public static RouseOutcome Roll(int hungerBefore, IRandom rng) =>
        Resolve(rng.Next(1, 11), hungerBefore);

    public sealed record RouseOutcome(int Die, bool Success, int HungerBefore, int HungerAfter)
    {
        /// <summary>True, если провал поднял Голод (+1). При Голоде 5 рост невозможен.</summary>
        public bool HungerChanged => HungerAfter != HungerBefore;
    }

    /// <summary>
    /// Embed испытания — первое сообщение ответа команды /v_roll;
    /// основным постом броска идёт следующим сообщением (решение владельца 2026-11-02).
    /// </summary>
    public static Embed BuildEmbed(string disciplineName, RouseOutcome outcome)
    {
        var eb = new EmbedBuilder
        {
            Title = "🩸 Испытание Крови",
            Color = outcome.Success ? Color.DarkGreen : Color.DarkRed,
            Description = $"Активация дисциплины «{disciplineName}» требует пробуждения крови: кубик d10 ≥ {SuccessThreshold}.",
        };
        eb.AddField("Кубик", $"🎲 {outcome.Die} — {(outcome.Success ? "успех" : "провал")}", inline: true);
        var hungerText = outcome.HungerChanged
            ? $"{outcome.HungerBefore} → **{outcome.HungerAfter}** (+1)"
            : outcome.Success
                ? $"Остаётся {outcome.HungerBefore}"
                : $"Остаётся {outcome.HungerAfter} (максимум)";
        eb.AddField("Голод", hungerText, inline: true);
        eb.WithFooter(outcome.HungerChanged
            ? "Голод вырос — лист обновлён."
            : "Голод не растёт.");
        return eb.Build();
    }
}