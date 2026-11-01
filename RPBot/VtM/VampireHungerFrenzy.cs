using System;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Голодная ярость (V5, рус. изд. стр. 208, 220, 222).
/// <para>Триггер (стр. 220, дословно): провал испытания Крови при Голоде 5 →
/// «проверку сопротивления голодной ярости»; стр. 208: «немедленно пройти
/// проверку воли со сложностью 4, чтобы воспротивиться голодной ярости»;
/// таблица стимулов (стр. 222): «Провал испытания Крови, когда Голод равен 5»
/// — сложность 4.</para>
/// <para>Проверка воли в V5 бросается по ТЕКУЩИМ пунктам Воли (стр. 124,
/// пример Бавны: рейтинг 7, потратила 3 → пул 4d10), пул Голо́да не
/// используется (стр. 205). Трата пункта воли не требуется. Нужны
/// <see cref="SustainDifficulty"/> успехов (кубик d10 ≥ 6).</para>
/// <para>Провал проверки → персонаж «немедленно впадает в голодную ярость»:
/// стремится к ближайшему источнику крови; состояние уходит, когда Голод
/// опускается до 1 (насытился) или по решению рассказчика.</para>
/// <para>Важно (стр. 220): провал испытания Крови НЕ отменяет основной бросок
/// дисциплины — «поражение в испытании Крови не означает, что вампир не может
/// применить свою способность». Поэтому проверка сдерживания вставляется
/// отдельным постом между испытанием и броском.</para>
/// </summary>
public static class VampireHungerFrenzy
{
    /// <summary>Сложность проверки сдерживания: 4 успеха (стр. 208, 220, 222).</summary>
    public const int SustainDifficulty = 4;

    /// <summary>
    /// Триггер автоматической проверки: испытание Крови провалено, КОГДА Голод
    /// равен 5 («Провал испытания Крови, когда Голод равен 5», стр. 222) —
    /// то есть Голод ДО броска (HungerBefore). Провал, лишь подхвативший Голод
    /// с 4 до 5, не триггерит: само испытание прошло при Голоде 4.
    /// </summary>
    public static bool ShouldTriggerRage(VampireRouseCheck.RouseOutcome outcome) =>
        outcome != null
        && !outcome.Success
        && outcome.HungerBefore >= VampireDicePool.MaxHunger;

    /// <summary>
    /// Пул проверки сдерживания: текущие пункты Воли (V5 стр. 124).
    /// Поле <see cref="VampireCharacter.WillpowerPoints"/> устарело для листа,
    /// но живёт как фактический запас (нормализуется
    /// <see cref="VampireCharacter.EnsureWillpowerPointsValid"/>).
    /// </summary>
    public static int ResistancePoolSize(VampireCharacter character)
    {
#pragma warning disable CS0618 // WillpowerPoints устарели для листа, но хранят фактический запас.
        var pool = character?.WillpowerPoints ?? 0;
#pragma warning restore CS0618
        return Math.Clamp(pool, 0, VampireDicePool.MaxTotalDice);
    }

    /// <summary>Бросить проверку сдерживания: пул обычных d10 (без голодных).</summary>
    public static int[] RollResistance(int poolSize, IRandom rng)
    {
        var capped = Math.Clamp(poolSize, 0, VampireDicePool.MaxTotalDice);
        var dice = new int[capped];
        for (var i = 0; i < capped; i++) dice[i] = rng.Next(1, 10);
        return dice;
    }

    /// <summary>
    /// Итог проверки сдерживания: успехов ≥ <see cref="SustainDifficulty"/> —
    /// сдержался; иначе Зверь вырвался (впадает в голодную ярость).
    /// Голодные кости не участвуют (V5 стр. 205).
    /// </summary>
    public static FrenzyResistanceResult Resolve(int[] dice)
    {
        var count = dice?.Length ?? 0;
        if (count == 0)
            return new FrenzyResistanceResult(Array.Empty<int>(), 0, false, VolitionExhausted);
        var hybrid = VampireDicePool.EvaluateHybrid(dice, Array.Empty<int>(), null);
        return new FrenzyResistanceResult(
            dice, hybrid.Total, hybrid.Total >= SustainDifficulty, null);
    }

    /// <summary>Текст для случая, когда пунктов воли не осталось (пул 0).</summary>
    public const string VolitionExhausted = "Воли не осталось (0 пунктов) — сдержать Зверя нечем.";

    public sealed record FrenzyResistanceResult(int[] Dice, int Successes, bool Held, string? Note);

    /// <summary>Поставить/снять флаг ярости по канону: ярость уходит при Голоде ≤ 1.</summary>
    public static void SweepFrenzyState(VampireCharacter character)
    {
        if (character != null && character.InFrenzy && character.Hunger <= 1)
            character.InFrenzy = false;
    }

    /// <summary>
    /// Embed проверки сдерживания голодной ярости (пост между испытанием
    /// Крови и основным броском при /v_roll; отдельный пост при кнопке
    /// Искры жизни). Картинку кубов добавляет вызывающий код.
    /// </summary>
    public static Embed BuildEmbed(int poolSize, FrenzyResistanceResult result)
    {
        var eb = new EmbedBuilder
        {
            Title = result.Held ? "🔥 Зверь сдержан" : "🔥 Голодная ярость",
            Color = result.Held ? Color.DarkGreen : Color.Red,
            Description = "Испытание Крови провалено при Голоде 5 — проверка сопротивления " +
                $"голодной ярости: проверка воли, сложность {SustainDifficulty} " +
                "(кубик d10 ≥ 6, по текущим пунктам Воли).",
        };
        eb.AddField("Пул воли", $"{poolSize} d10", inline: true);
        eb.AddField("Успехи", $"{result.Successes} / {SustainDifficulty}", inline: true);
        eb.AddField("Итог",
            result.Held
                ? "✅ Сдержался — Зверь отступил, персонаж действует как обычно."
                : $"❌ Сдержаться не удалось — персонаж **в голодной ярости**: рвётся к ближайшему источнику крови." +
                  $"\nСостояние уйдёт, когда Голод опустится до 1 (насытился).",
            inline: false);
        if (!string.IsNullOrEmpty(result.Note))
            eb.AddField("Примечание", result.Note, inline: false);
        eb.WithFooter(result.Held
            ? "Лист обновлён."
            : "Лист обновлён — флаг ярости виден в таблице персонажа.");
        return eb.Build();
    }

    /// <summary>
    /// Embed испытания Крови для кнопки «Искра жизни» (формулировка про
    /// имитацию живого облика, а не про активацию дисциплины).
    /// </summary>
    public static Embed BuildBlushEmbed(VampireRouseCheck.RouseOutcome outcome)
    {
        var eb = new EmbedBuilder
        {
            Title = "🫀 Искра жизни",
            Color = outcome.Success ? Color.DarkGreen : Color.DarkRed,
            Description = "Имитация живого облика требует пробуждения крови: испытание Крови, " +
                $"кубик d10 ≥ {VampireRouseCheck.SuccessThreshold}. " +
                "При успехе эффект длится до рассвета (тёплая кожа, дыхание, сердцебиение).",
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
            : outcome.Success
                ? "Живой облик — до рассвета."
                : "Голод не растёт.");
        return eb.Build();
    }
}