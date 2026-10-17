using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RPBot.VtM;

namespace RPBot.VtM;

/// <summary>
/// Проверка на прочность (Поглощение) по V20 — files/v20-damage-soak-rules-v1.md.
/// Чистая логика, без Discord — тестируемая.
/// </summary>
/// <remarks>
/// <para><b>Книжная модель (V20 печатные стр. 292–293, броня — 293):</b></para>
/// <list type="bullet">
///   <item>Сложность поглощения всегда 6 (не сложность атаки); Поглощение — рефлекс,
///   не действие; провал невозможен (только неудача).</item>
///   <item>Пул: лёгкие/тяжёлые = Выносливость + Стойкость;
///   губительные = ТОЛЬКО Стойкость.</item>
///   <item>Каждый успех нейтрализует один уровень урона; излишек сгорает.</item>
///   <item>Башинг: остаток лёгких уровней после поглощения делится пополам (вниз).</item>
///   <item>Броня: +Protection кубов к пулу (по решению владельца передаётся
///   опционально; износ игрок отслеживает сам).</item>
/// </list>
/// <para><b>Гибрид:</b> бросок идёт через <see cref="VampireDicePool.RollV5"/>
/// (regular/hunger разбиение, голодных кубов = min(Голод, пул)) и
/// <see cref="VampireDicePool.EvaluateHybrid"/> без специализации:
/// Total = нейтрализованные уровни, Кровавый триумф → все сырые успехи,
/// Кровавый провал → 0.</para>
/// <para>Смертных NPC в боёвке нет — резолвер всегда считает персонажа вампиром
/// (книжное отличие смертных помечено в эталоне).</para>
/// </remarks>
public static class VampireSoakResolver
{
    /// <summary>Сложность проверки на прочность (V20 стр. 292).</summary>
    public const int SoakDifficulty = 6;

    /// <summary>Имя характеристики Выносливость (пул поглощения).</summary>
    private const string StaminaName = "Выносливость";
    /// <summary>Имя Дисциплины Стойкость (пул поглощения).</summary>
    private const string FortitudeName = "Стойкость";

    /// <summary>Итог поглощения.</summary>
    /// <param name="Soakable">true — для этого типа урона поглощение возможно.</param>
    /// <param name="NotSoakableReason">Причина отсутствия поглощения (губительные без Стойкости; pool при нулевом пуле — нет броска).</param>
    /// <param name="DamageType">Тип входящего урона.</param>
    /// <param name="RawDamage">Входящие уровни урона.</param>
    /// <param name="Stamina">Выносливость жертвы.</param>
    /// <param name="Fortitude">Стойкость жертвы.</param>
    /// <param name="ArmorProtection">Кубов за класс брони (0 = без брони).</param>
    /// <param name="PoolSize">Итоговый пул поглощения.</param>
    /// <param name="HungerCubes">Сколько из пула — голодные кубы.</param>
    /// <param name="Difficulty">Сложность (всегда 6).</param>
    /// <param name="Roll">Кубы броска (V5-разбиение, null — броска не было).</param>
    /// <param name="Evaluation">Гибридная оценка кубов (null — броска не было).</param>
    /// <param name="Neutralized">Нейтрализованные уровни.</param>
    /// <param name="Remaining">Остаток урона после поглощения и башинг-халвинга.</param>
    /// <param name="Halved">true — применён башинг-халвинг.</param>
    /// <param name="Note">Примечание (источник, пометка).</param>
    public sealed record SoakResult(
        bool Soakable,
        string? NotSoakableReason,
        DamageType DamageType,
        int RawDamage,
        int Stamina,
        int Fortitude,
        int ArmorProtection,
        int PoolSize,
        int HungerCubes,
        int Difficulty,
        // V5RollResult / HybridRollResult объявлены в namespace RPBot.VtM
        // (не вложены в класс VampireDicePool) — ссылаемся по короткому имени.
        V5RollResult? Roll,
        HybridRollResult? Evaluation,
        int Neutralized,
        int Remaining,
        bool Halved,
        string? Note)
    {
        /// <summary>Строка кубов для пост-сообщения: обычные и голодные.</summary>
        public string DiceText
        {
            get
            {
                if (Roll == null) return "—";
                var reg = string.Join(" ", RollRegular().Select(d => (d >= SoakDifficulty) ? $"**{d}**" : d.ToString()));
                var hun = string.Join(" ", RollHunger().Select(d => (d >= SoakDifficulty) ? $"**{d}**" : d.ToString()));
                var parts = new StringBuilder();
                if (reg.Length > 0) parts.Append("Обычные: [").Append(reg).Append(']');
                if (hun.Length > 0)
                {
                    if (parts.Length > 0) parts.Append(" · ");
                    parts.Append("Голодные: [").Append(hun).Append(']');
                }
                return parts.Length > 0 ? parts.ToString() : "—";
            }
        }

        public IReadOnlyList<int> RollRegular() => Roll?.RegularDice ?? Array.Empty<int>();
        public IReadOnlyList<int> RollHunger() => Roll?.HungerDice ?? Array.Empty<int>();
    }

    /// <summary>
    /// Выполнить Поглощение: рассчитать пул по типу урона, бросить гибридно и вернуть
    /// нейтрализованные уровни. Не применяет урон к HealthState — только расчёт.
    /// </summary>
    /// <param name="character">Активный персонаж (жертва).</param>
    /// <param name="rawDamage">Входящие уровни урона (≥0).</param>
    /// <param name="damageType">Тип входящего урона.</param>
    /// <param name="armor">Класс брони или null (опция броска, решение владельца).</param>
    /// <param name="rng">Источник случайности.</param>
    public static SoakResult Resolve(
        VampireCharacter character,
        int rawDamage,
        DamageType damageType,
        ArmorClass? armor,
        IRandom rng)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));
        if (rng == null) throw new ArgumentNullException(nameof(rng));
        if (rawDamage < 0) rawDamage = 0;

        var stamina = Math.Max(0, character.GetAttributeValue(StaminaName));
        var fortitude = Math.Max(0, VampireAdvantagesResolver.GetDisciplineValue(character, FortitudeName));
        var armorRating = Math.Max(0, armor?.Protection ?? 0);

        // Пул по книжной матрице (305): губительные — только Стойкость (+ броня).
        // Броня защищает от лёгких/тяжёлых и от губительных когтей/клыков
        // (огонь/солнце не отслеживаем — пометка в эталоне).
        int pool;
        string? note = null;
        switch (damageType)
        {
            case DamageType.Bashing:
            case DamageType.Lethal:
                pool = stamina + fortitude + armorRating;
                break;
            case DamageType.Aggravated:
                pool = fortitude + armorRating;
                note = armor != null
                    ? "Броня защищает от губительных повреждений когтей/клыков; против огня и солнца бесполезна."
                    : "Броня защищает от губительных повреждений когтей/клыков; против огня и солнца бесполезна.";
                break;
            default:
                return new SoakResult(false, "Тип урона не задан.", damageType, rawDamage,
                    stamina, fortitude, armorRating, 0, 0, SoakDifficulty, null, null, 0, rawDamage, false, note);
        }

        if (pool <= 0)
        {
            var reason = damageType == DamageType.Aggravated
                ? "Пул поглощения пуст: Стойкость не развита, а Выносливость против губительных не применяется."
                : "Пул поглощения пуст: Выносливость и Стойкость нулевые.";
            return new SoakResult(false, reason, damageType, rawDamage,
                stamina, fortitude, armorRating, 0, 0, SoakDifficulty, null, null, 0, rawDamage, false, note);
        }

        var hunger = Math.Clamp(character.Hunger, 0, VampireDicePool.MaxHunger);
        var hungerCubes = Math.Min(hunger, pool);

        // Гибрид: разбиение regular/hunger + EvaluateHybrid без специализации.
        // Total = нейтрализованные уровни; Кровавый триумф → все сырые, Кровавый провал → 0.
        var v5 = VampireDicePool.RollV5(pool, hungerCubes, rng);
        var hybrid = VampireDicePool.EvaluateHybrid(v5.RegularDice, v5.HungerDice, null);
        var neutralized = Math.Max(0, hybrid.Total);

        // Башинг-халвинг: остаток лёгких уровней после поглощения делится пополам (вниз).
        var afterSoak = Math.Max(0, rawDamage - neutralized);
        var halved = damageType == DamageType.Bashing && afterSoak > 0;
        var remaining = halved ? afterSoak / 2 : afterSoak;

        // Излишек успехов сгорает (стр. 292) — Total показываем как есть.
        return new SoakResult(true, null, damageType, rawDamage,
            stamina, fortitude, armorRating, pool, hungerCubes, SoakDifficulty,
            v5, hybrid, Math.Min(neutralized, rawDamage), remaining, halved, note);
    }

    /// <summary>
    /// Пул поглощения без броска — для предпросмотра/подсказок.
    /// </summary>
    public static int ComputePoolSize(
        VampireCharacter character, DamageType damageType, ArmorClass? armor)
    {
        if (character == null) return 0;
        var stamina = Math.Max(0, character.GetAttributeValue(StaminaName));
        var fortitude = Math.Max(0, VampireAdvantagesResolver.GetDisciplineValue(character, FortitudeName));
        var armorRating = Math.Max(0, armor?.Protection ?? 0);
        return damageType switch
        {
            DamageType.Bashing => stamina + fortitude + armorRating,
            DamageType.Lethal => stamina + fortitude + armorRating,
            DamageType.Aggravated => fortitude + armorRating,
            _ => 0,
        };
    }
}