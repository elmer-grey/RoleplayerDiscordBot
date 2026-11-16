using System;
using System.Collections.Generic;
using System.Linq;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Механика психических расстройств (V20 стр. 313–317).
/// </summary>
/// <remarks>
/// <para>Разделение по принципу «срабатывает само / решает мастер»
/// (решение владельца 2026-11-17):</para>
/// <list type="bullet">
/// <item><b>Автоматика</b> — расстройства, эффект которых полностью детерминирован:
/// <b>Паранойя</b> (+1 к сложности социальных проверок — авто-модификатор в
/// <see cref="VampireRollModifierResolver.ResolveAdvantages"/>), <b>Шизофрения</b>
/// (+3 к сложности проверки ярости — в <see cref="VampireFrenzyResolver"/>),
/// <b>Булимия</b> (проверка совести 7 при Поцелуе, при провале — допить до
/// полного запаса) и <b>Кровавый анимизм</b> (проверка Воли после пития:
/// сложность 6 — жертва жива, 9 — осушена) — оба хука в охотном флоу.</item>
/// <item><b>СТ-строки</b> — контекстные расстройства, триггер которых определяет
/// мастер: Биполярное, Диссоциативная фуга, ОКР, Расстройство
/// идентичности и «само превозношение» Мегаломании + проверка-по-подозрению
/// Паранойи. Выводятся строкой «Решение мастера» через
/// <see cref="StDescriptionLines"/>.</item>
/// </list>
/// <para>Броски по пулу Воли (решение владельца 2026-11-17, канон V20 — пул
/// равен ТЕКУЩИМ временным очкам): <see cref="WillpoolForAutoRoll"/> — единый
/// пул с модами Мегаломании (+1) и Шизофрении (−3); он используется в
/// Кровавом анимизме и в проверке Истерии
/// (<see cref="RollHysteriaCheck"/> — при деградации Человечности).</para>
/// <para>Имена — как в <c>derangements.v20.json</c> (NameRu), именно они
/// хранятся в <see cref="VampireCharacter.Derangements"/>.</para>
/// </remarks>
public static class VampireDerangementMechanics
{
    // ─── Имена (NameRu из каталога) ────────────────────────────────────────

    public const string Paranoia = "Паранойя";
    public const string Schizophrenia = "Шизофрения";
    public const string Megalomania = "Мегаломания";
    public const string Bulimia = "Булимия";
    public const string BloodAnimism = "Кровавый анимизм";
    public const string Bipolar = "Биполярное расстройство";
    public const string Hysteria = "Истерия";
    public const string DissociativeFugue = "Диссоциативная фуга";
    public const string Ocd = "Обсессивно-компульсивное расстройство";
    public const string MultipleIdentity = "Расстройство идентичности";

    // ─── Числа V20 ────────────────────────────────────────────────────────

    /// <summary>Булимия (V20 стр. ~314): проверка совести 7 при Поцелуе.</summary>
    public const int BulimiaConscienceDifficulty = 7;

    /// <summary>Кровавый анимизм: жертва выжила → проверка Воли 6.</summary>
    public const int AnimismDifficultyVictimAlive = 6;

    /// <summary>Кровавый анимизм: жертва осушена → проверка Воли 9.</summary>
    public const int AnimismDifficultyVictimDead = 9;

    /// <summary>Шизофрения: +3 к сложности проверки ярости.</summary>
    public const int SchizophreniaFrenzyPenalty = 3;

    /// <summary>Мегаломания: +1 d10 к пулу авто-проверок Воли (V20: «+1d10 к пулу проверок воли»).</summary>
    public const int MegalomaniaWillpoolBonus = 1;

    /// <summary>Шизофрения: −3 d10 от пула авто-проверок Воли (V20: «пул воли −3d10»).</summary>
    public const int SchizophreniaWillpoolPenalty = 3;

    /// <summary>Истерия: сложность проверки Воли при деградации Человечности
    /// (V20 даёт диапазон 6–8; согласовано с владельцем — 8).</summary>
    public const int HysteriaFrenzyDifficulty = 8;

    // ─── Проверки наличия ─────────────────────────────────────────────────

    public static bool Has(VampireCharacter? character, string nameRu)
        => character?.Derangements != null && character.Derangements.Contains(nameRu);

    public static bool HasParanoia(VampireCharacter? character) => Has(character, Paranoia);

    public static bool HasSchizophrenia(VampireCharacter? character) => Has(character, Schizophrenia);

    public static bool HasBulimia(VampireCharacter? character) => Has(character, Bulimia);

    public static bool HasBloodAnimism(VampireCharacter? character) => Has(character, BloodAnimism);

    public static bool HasHysteria(VampireCharacter? character) => Has(character, Hysteria);

    public static bool HasMegalomania(VampireCharacter? character) => Has(character, Megalomania);

    // ─── Пул авто-проверок Воли ───────────────────────────────────────────

    /// <summary>
    /// Пул авто-проверки Воли: текущие временные очки (канон V20 — решение
    /// владельца 2026-11-17) с модами расстройств: <b>Мегаломания</b> +1 куб,
    /// <b>Шизофрения</b> −3 куба. Итог клампится в 0..<see cref="VampireDicePool.MaxTotalDice"/>.
    /// </summary>
    public sealed record WillpoolInfo(int BasePool, int AdjustedPool, IReadOnlyList<string> Adjustments);

    public static WillpoolInfo WillpoolForAutoRoll(VampireCharacter? character)
    {
#pragma warning disable CS0618 // WillpowerPoints устарели для листа, но хранят фактический запас.
        var basePool = Math.Clamp(character?.WillpowerPoints ?? 0, 0, VampireDicePool.MaxTotalDice);
#pragma warning restore CS0618

        var delta = 0;
        var adjustments = new List<string>();
        if (HasMegalomania(character))
        {
            delta += MegalomaniaWillpoolBonus;
            adjustments.Add($"Мегаломания: +{MegalomaniaWillpoolBonus} куб");
        }
        if (HasSchizophrenia(character))
        {
            delta -= SchizophreniaWillpoolPenalty;
            adjustments.Add($"Шизофрения: −{SchizophreniaWillpoolPenalty} куба");
        }

        var adjusted = Math.Clamp(basePool + delta, 0, VampireDicePool.MaxTotalDice);
        return new WillpoolInfo(basePool, adjusted, adjustments);
    }


    // ─── СТ-строки ────────────────────────────────────────────────────────

    private static readonly (string Name, string Line)[] StRules =
    {
        (Paranoia, "малейшее подозрение может вызвать проверку сопротивления ярости — решает мастер"),
        (Schizophrenia, "+3 к сложности проверок ярости и −3 куба от пула Воли — применено автоматически; " +
            "галлюцинации и уход от реальности — решает мастер"),
        (Megalomania, "+1 куб к пулу авто-проверок Воли — применён автоматически; " +
            "само превозношение и его последствия — решает мастер"),
        (Bipolar, "смена фаз (депрессия/мания, d10 сцен) и сложность сопротивления — решает мастер"),
        (Hysteria, "при деградации Человечности проверка Воли 8 бросается автоматически: " +
            "провал = немедленный приступ ярости; прочие поводы — решает мастер"),
        (DissociativeFugue, "при провале проверки Воли 8 — провал памяти, персонажем управляет мастер (d10 сцен)"),
        (Ocd, "нарушение ритуала: сдержаться — 1 пункт Воли до конца сцены — решает мастер"),
        (MultipleIdentity, "переключение личностей по эмоциональному стимулу — решает мастер"),
    };

    /// <summary>
    /// Итог проверки Воли Истерии: при провале у персонажа немедленный
    /// приступ ярости (флаг <see cref="VampireCharacter.InFrenzy"/> — ставит
    /// вызывающий код). <see cref="Triggered"/>=true — флаг ставить.
    /// </summary>
    public sealed record HysteriaCheckOutcome(
        WillpoolInfo Pool, int Difficulty, int[] Dice, int Successes, bool Triggered, string? Note);

    /// <summary>
    /// Проверка Воли Истерии при деградации Человечности (V20 стр. 313–317:
    /// «любой провал = немедленный приступ ярости»; сложность 8 — согласовано
    /// с владельцем из диапазона 6–8). Возвращает null, если Истерии нет.
    /// </summary>
    public static HysteriaCheckOutcome? RollHysteriaCheck(VampireCharacter? character, IRandom rng)
    {
        if (!HasHysteria(character) || rng == null) return null;

        var pool = WillpoolForAutoRoll(character);
        if (pool.AdjustedPool < 1)
            return new HysteriaCheckOutcome(pool, HysteriaFrenzyDifficulty, Array.Empty<int>(), 0,
                Triggered: true,
                Note: "Воли не осталось (0 пунктов) — сдержать истерику нечем.");

        var roll = VampireDicePool.RollV20(pool.AdjustedPool, rng);
        var successes = roll.Dice.Count(d => d >= HysteriaFrenzyDifficulty);
        return new HysteriaCheckOutcome(pool, HysteriaFrenzyDifficulty, roll.Dice, successes,
            Triggered: successes < 1, Note: null);
    }

    /// <summary>Embed проверки Воли Истерии (кубик d10 ≥ сложности). Картинку добавляет публикатор.</summary>
    public static Embed BuildHysteriaEmbed(VampireCharacter character, HysteriaCheckOutcome outcome)
    {
        var eb = new EmbedBuilder
        {
            Title = outcome.Triggered ? "💥 Истерический приступ" : "💥 Истерия: сдержался",
            Color = outcome.Triggered ? Color.Red : Color.DarkGreen,
            Description = $"**{character.CharacterName}** теряет пункт Человечности — эмоции рвутся наружу: " +
                $"проверка Воли, сложность {outcome.Difficulty} (кубик d10 ≥ {outcome.Difficulty}).",
        };
        eb.AddField("Пул Воли", $"{outcome.Pool.AdjustedPool} d10", inline: true);
        if (outcome.Pool.BasePool != outcome.Pool.AdjustedPool)
            eb.AddField("Базовый пул", $"{outcome.Pool.BasePool}", inline: true);
        if (outcome.Pool.Adjustments.Count > 0)
            eb.AddField("Моды пула", string.Join("\n", outcome.Pool.Adjustments), inline: true);
        eb.AddField("Успехов", $"{outcome.Successes} / {outcome.Difficulty}", inline: true);
        eb.AddField("Исход", outcome.Triggered
            ? "❌ Провал — **немедленный приступ ярости**: персонаж в ярости (флаг в таблице листа)."
            : "✅ Успех — сдержался: приступ отложен, но эмоции на взводе.",
            inline: false);
        if (!string.IsNullOrEmpty(outcome.Note))
            eb.AddField("Примечание", outcome.Note, inline: false);
        eb.WithFooter("V20 стр. 313–317 · расстройства");
        return eb.Build();
    }

    /// <summary>
    /// Опубликовать результат проверки Воли Истерии: канал VtM-бросков
    /// (SetPendingGuildId → PublishAsync) + дубликат в ЛС. Вызывается после
    /// embed'а совести, до других расстройств-бросков (анимизма).
    /// </summary>
    public static async System.Threading.Tasks.Task PublishHysteriaResultAsync(
        SocketMessageComponent component, bool deferred, ulong resolvedGuildId,
        VampireCharacter character, HysteriaCheckOutcome outcome)
    {
        var strip = outcome.Dice is { Length: > 0 }
            ? VampireDiceImageProvider.BuildStrip(outcome.Dice, Array.Empty<int>())
            : null;
        var embed = BuildHysteriaEmbed(character, outcome);

        VampireRollChannelPublisher.SetPendingGuildId(resolvedGuildId);
        var published = await VampireRollChannelPublisher.PublishAsync(
            component, embed, null, strip is FileAttachment f ? new[] { f } : null);
        await VampireDmReply.FollowupWithFileAsync(
            component, deferred, embed, strip is FileAttachment sf ? sf : null);
        if (!published)
        {
            await VampireDmReply.FollowupAsync(component, deferred,
                "⚠️ Канал не настроен. Установите vtm_roll_channel " +
                "(BotUI или /set_server_property key:vtm_roll_channel).");
        }
    }


    /// <summary>
    /// Строки «Решение мастера» для контекстных расстройств на листе.
    /// Порядок — как в таблице <see cref="StRules"/>, только те, что есть у персонажа.
    /// </summary>
    public static IReadOnlyList<string> StDescriptionLines(VampireCharacter? character)
    {
        if (character?.Derangements == null || character.Derangements.Count == 0)
            return Array.Empty<string>();
        var lines = new List<string>();
        foreach (var (name, rule) in StRules)
        {
            if (!character.Derangements.Contains(name)) continue;
            lines.Add($"Расстройство «{name}»: {rule}.");
        }
        return lines;
    }
}
