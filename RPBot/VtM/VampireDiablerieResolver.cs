using System;
using System.Collections.Generic;

namespace RPBot.VtM;

/// <summary>
/// Чистая логика диаблери (Vampire: the Masquerade V20).
/// Не делает сетевых вызовов — только арифметика по правилам V20.
/// </summary>
/// <remarks>
/// <para>Источник правил: <c>v20_pages320-380.txt</c> стр. 310-311.</para>
/// <para>Ответ команды <c>/v_diablerie</c> — справочный текст с итогами,
/// без побочных эффектов на листы (понижение поколения и потеря Человечности
/// применяет рассказчик вручную).</para>
/// </remarks>
public static class VampireDiablerieResolver
{
    /// <summary>Минимальное понижение поколения за успешное диаблери
    /// (V20 стр. 311: «...может понизить поколение персонажа более чем на одну ступень»).</summary>
    public const int GenerationDropMin = 1;

    /// <summary>Понижение поколения, если разница поколений ≥ 5 (V20 стр. 311: «более чем
    /// на одну ступень» — минимум две). Бонус за возраст 2000+ лет (3-4 ступени)
    /// остаётся на усмотрение рассказчика.</summary>
    public const int GenerationDropLarge = 2;

    /// <summary>Разница поколений, при которой понижение увеличено с +1 до +2.</summary>
    public const int GenerationGapLargeThreshold = 5;

    /// <summary>Снижение Человечности за сам факт диаблери (минимум).</summary>
    public const int HumanityLossFlat = 1;

    /// <summary>Минимальная длительность «чёрных полос» в ауре (годы).</summary>
    public const int AuraStainsYearsMin = 1;

    /// <summary>
    /// Результат расчёта диаблери.
    /// </summary>
    /// <param name="Success">true, если атакующий выпил жертву (полный успех).</param>
    /// <param name="AttackerGenerationBefore">Поколение атакующего до диаблери.</param>
    /// <param name="AttackerGenerationAfter">Поколение атакующего после диаблери.</param>
    /// <param name="GenerationDrop">На сколько поколений понижен атакующий (0 — диаблери не состоялся).</param>
    /// <param name="HumanityLossFlat">Базовое снижение Человечности за сам акт (1 — минимум).</param>
    /// <param name="EuphoriaDifficulty">Сложность проверки самоконтроля/инстинктов после успеха (10 − Человечность).</param>
    /// <param name="AuraStainsYears">Срок, в течение которого в ауре диаблериста остаются чёрные полосы.</param>
    /// <param name="Notes">Текстовые замечания для вывода (например «уязвим к атакам, сложность 2»).</param>
    public sealed record Result(
        bool Success,
        int AttackerGenerationBefore,
        int AttackerGenerationAfter,
        int GenerationDrop,
        int HumanityLossFlat,
        int EuphoriaDifficulty,
        int AuraStainsYears,
        IReadOnlyList<string> Notes);

    /// <summary>
    /// Рассчитать итог диаблери.
    /// </summary>
    /// <param name="attackerGeneration">Поколение атакующего (3..15).</param>
    /// <param name="victimGeneration">Поколение жертвы (3..15).</param>
    /// <param name="attackerHumanity">Человечность (или PathRating) атакующего (1..10).</param>
    /// <param name="success">true, если атакующий выпил жертву и не был прерван.</param>
    public static Result Resolve(
        int attackerGeneration,
        int victimGeneration,
        int attackerHumanity,
        bool success)
    {
        ValidateGeneration(attackerGeneration, nameof(attackerGeneration));
        ValidateGeneration(victimGeneration, nameof(victimGeneration));
        ValidateHumanity(attackerHumanity, nameof(attackerHumanity));

        var notes = new List<string>();

        if (!success)
        {
            notes.Add("Диаблери не состоялось — атакующий не довёл процесс до конца.");
            // При провале диаблери эйфории и чёрных полос нет.
            // Снижение Человечности — только если жертва уже частично выпита
            // (вызывающий код не передаёт частичный успех — намеренно упрощено).
            return new Result(
                Success: false,
                AttackerGenerationBefore: attackerGeneration,
                AttackerGenerationAfter: attackerGeneration,
                GenerationDrop: 0,
                HumanityLossFlat: 0,
                EuphoriaDifficulty: 0,
                AuraStainsYears: 0,
                Notes: notes);
        }

        var gap = attackerGeneration - victimGeneration;
        var drop = gap <= 0 ? 0 : gap >= GenerationGapLargeThreshold ? GenerationDropLarge : GenerationDropMin;
        var newGen = Math.Max(3, attackerGeneration - drop);

        var euphoriaDiff = Math.Max(2, 10 - attackerHumanity);
        // Чёрные полосы (V20 печ. 311): «из показателя поколения диаблериста
        // НА МОМЕНТ совершения диаблери вычесть поколение жертвы» (пример
        // книги: 12-е диаблеризует 9-е, став 11-м — полосы 3 года), минимум 1.
        var auraYears = Math.Max(AuraStainsYearsMin, attackerGeneration - victimGeneration);

        notes.Add(
            "Пока шёл акт диаблери, сложность любых атак против атакующего = 2.");
        notes.Add(
            $"Понижение поколения: {attackerGeneration} → {newGen} (−{drop}).");
        notes.Add(
            $"Чёрные полосы в ауре видны через «Чтение ауры», срок ≈ {auraYears} г.");
        notes.Add(
            $"Эйфория → проверка самоконтроля/инстинктов, сложность {euphoriaDiff}.");
        notes.Add(
            "Сам акт снижает Человечность на 1; при отягчающих обстоятельствах — проверка совести (сложность 8).");
        if (newGen - victimGeneration >= 3)
        {
            notes.Add("Часть Витэ жертвы может временно усилить Дисциплины атакующего до конца сцены.");
        }

        return new Result(
            Success: true,
            AttackerGenerationBefore: attackerGeneration,
            AttackerGenerationAfter: newGen,
            GenerationDrop: drop,
            HumanityLossFlat: HumanityLossFlat,
            EuphoriaDifficulty: euphoriaDiff,
            AuraStainsYears: auraYears,
            Notes: notes);
    }

    private static void ValidateGeneration(int value, string paramName)
    {
        if (value < 3 || value > 15)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                value,
                "Поколение должно быть в диапазоне 3..15.");
        }
    }

    /// <summary>
    /// Применить итог успешного диаблери к листу атакующего (мутирует):
    /// понижение поколения и −1 Человечности через <c>HumanityBonus</c>
    /// (согласовано с <see cref="VampireMoralityResolver"/>: нижняя граница —
    /// итоговая Чел. = 1; ниже — только решением мастера через /v_stedit).
    /// Возвращает строки изменений для embed.
    /// </summary>
    public static IReadOnlyList<string> ApplySuccessToAttacker(
        VampireCharacter attacker, Result result)
    {
        var lines = new List<string>();
        if (attacker == null) throw new ArgumentNullException(nameof(attacker));
        if (result == null) throw new ArgumentNullException(nameof(result));
        if (!result.Success) return lines;

        // ── 1. Понижение поколения ────────────────────────────────────
        var oldGen = attacker.Generation;
        if (result.GenerationDrop > 0 && result.AttackerGenerationAfter != oldGen)
        {
            attacker.Generation = result.AttackerGenerationAfter;
            lines.Add($"Поколение: {oldGen} → {attacker.Generation} (−{result.GenerationDrop})");
        }
        else
        {
            lines.Add("Поколение не изменилось (жертва не старше атакующего).");
        }

        // ── 2. −1 Человечность (минимум) через HumanityBonus ──────────
        var oldHumanity = VampireFinishingResolver.ComputeHumanity(attacker);
        var con = VampireAdvantagesResolver.GetVirtueValue(
            attacker, VampireParameterCatalog.VirtueConscience);
        var scl = VampireAdvantagesResolver.GetVirtueValue(
            attacker, VampireParameterCatalog.VirtueSelfControl);
        // Нижняя граница HumanityBonus: итоговая Чел. = MinHumanity (1).
        int minBonus = -(con + scl) + 1;
        int allowed = attacker.HumanityBonus - minBonus;
        int actual = Math.Min(1, Math.Max(0, allowed));
        if (actual > 0)
            attacker.HumanityBonus -= actual;
        var newHumanity = VampireFinishingResolver.ComputeHumanity(attacker);
        lines.Add(actual > 0
            ? $"Человечность: {oldHumanity} → {newHumanity}"
            : $"Человечность осталась {oldHumanity} (уже на минимуме; дальше — только решением мастера).");

        return lines;
    }

    /// <summary>
    /// Пометить жертву диаблери мёртвой (мутирует): трек переполняется
    /// губительными отметками — по механике <see cref="HealthState"/>
    /// «полный занятый трек + губительное» даёт Окончательную смерть
    /// (<c>IsDead=true</c>); чистый трек принимает ровно <c>Size</c> отметок
    /// как «При смерти», поэтому шаг сверх размера гарантирует IsDead.
    /// Возвращает строку изменений для embed.
    /// </summary>
    public static string ApplyVictimDeath(VampireCharacter victim)
    {
        if (victim == null) throw new ArgumentNullException(nameof(victim));
        victim.Health ??= new HealthState(7);
        var size = victim.Health.Size;
        // Переполняем трек губительными отметками: чистая шкала станет
        // полностью губительной, занятая — выстелется сдвигом; шаг сверх
        // размера ставит флаг IsDead.
        victim.Health.ApplyAggravated(size + 1);
        return $"Жертва «{victim.CharacterName}» — ☠ Окончательная смерть (выпита досуха).";
    }

    /// <summary>
    /// Пул автоматической проверки эйфории (V20 стр. 310–311): добродетель
    /// «Инстинкты» (если задана вместо «Самоконтроль») либо «Самоконтроль»,
    /// с адаптацией владельца 17.10.2026 для проверок самоконтроля/инстинктов:
    /// пул = Добродетель − (Голод − 1), не ниже 0 (вместо книжного лимита
    /// «не больше запаса пунктов крови»). Сложность берётся из
    /// <see cref="Result.EuphoriaDifficulty"/> (10 − Человечность, минимум 2).
    /// </summary>
    public static EuphoriaPoolInfo EuphoriaPool(VampireCharacter attacker)
    {
        if (attacker == null) throw new ArgumentNullException(nameof(attacker));
        var instinctDriven = VampireFrenzyResolver.IsInstinctDriven(attacker);
        var virtueName = instinctDriven
            ? "Инстинкты"
            : VampireParameterCatalog.VirtueSelfControl;
        int value = 0;
        if (attacker.Virtues != null && attacker.Virtues.TryGetValue(virtueName, out var v))
            value = v;
        value = Math.Clamp(value, 0, VampireDicePool.MaxSingleAttribute);
        var virtueRawValue = value;
        var hunger = Math.Clamp(attacker.Hunger, 0, VampireDicePool.MaxHunger);
        value = Math.Max(0, Math.Min(value, value - Math.Max(0, hunger - 1)));
        return new EuphoriaPoolInfo(value, virtueName, virtueRawValue, hunger, instinctDriven);
    }

    private static void ValidateHumanity(int value, string paramName)
    {
        if (value < 1 || value > 10)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                value,
                "Человечность должна быть в диапазоне 1..10.");
        }
    }

    /// <summary>Пул авто-проверки эйфории: значение добродетели (после
    /// голод-урезки), имя и «сырое» значение добродетели (до урезки), текущий
    /// Голод и признак «Инстинкты». Сырые числа нужны, чтобы в ответе
    /// /v_diablerie показывать, из чего сложился пул (замечание владельца
    /// 2026-11-13: сообщение «съеден голодом» непонятно).</summary>
    public sealed record EuphoriaPoolInfo(
        int Pool,
        string VirtueName,
        int VirtueValue,
        int Hunger,
        bool InstinctDriven);
}
