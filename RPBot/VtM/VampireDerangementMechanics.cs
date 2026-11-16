using System;
using System.Collections.Generic;
using System.Linq;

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
/// мастер: Биполярное, Истерия, Диссоциативная фуга, ОКР, Расстройство
/// идентичности + вольевая часть Шизофрении и проверка-по-подозрению Паранойи
/// (и Мегаломания — в системе нет бросков по пулу Воли). Выводятся строкой
/// «Решение мастера» через <see cref="StDescriptionLines"/>.</item>
/// </list>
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

    // ─── Проверки наличия ─────────────────────────────────────────────────

    public static bool Has(VampireCharacter? character, string nameRu)
        => character?.Derangements != null && character.Derangements.Contains(nameRu);

    public static bool HasParanoia(VampireCharacter? character) => Has(character, Paranoia);

    public static bool HasSchizophrenia(VampireCharacter? character) => Has(character, Schizophrenia);

    public static bool HasBulimia(VampireCharacter? character) => Has(character, Bulimia);

    public static bool HasBloodAnimism(VampireCharacter? character) => Has(character, BloodAnimism);

    // ─── СТ-строки ────────────────────────────────────────────────────────

    private static readonly (string Name, string Line)[] StRules =
    {
        (Paranoia, "малейшее подозрение может вызвать проверку сопротивления ярости — решает мастер"),
        (Schizophrenia, "+3 к сложности проверок Воли, пул Воли может снижаться — решает мастер " +
            "(+3 к проверкам ярости применено автоматически)"),
        (Megalomania, "+1 d10 к пулу проверок Воли (в системе нет бросков по пулу Воли) — решает мастер"),
        (Bipolar, "смена фаз (депрессия/мания, d10 сцен) и сложность сопротивления — решает мастер"),
        (Hysteria, "каждый эмоциональный стресс — проверка сопротивления ярости 6–8; " +
            "провал = немедленный приступ — решает мастер"),
        (DissociativeFugue, "при провале проверки Воли 8 — провал памяти, персонажем управляет мастер (d10 сцен)"),
        (Ocd, "нарушение ритуала: сдержаться — 1 пункт Воли до конца сцены — решает мастер"),
        (MultipleIdentity, "переключение личностей по эмоциональному стимулу — решает мастер"),
    };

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
