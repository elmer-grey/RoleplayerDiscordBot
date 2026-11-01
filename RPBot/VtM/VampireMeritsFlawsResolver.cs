using System;
using System.Linq;

namespace RPBot.VtM;

/// <summary>
/// Резолвер Достоинств/Недостатков: добавление, удаление, валидация.
/// </summary>
/// <remarks>
/// <para>Правила V20 стр. 91 (пул Шага 5.2) и Приложения (каталог, стр. 515–535):</para>
/// <list type="bullet">
///   <item>Merits (достоинства) — покупаются за freebie. Цена 1..7.</item>
///   <item>Flaws (недостатки) — дают бонусные freebie при создании. Цена 1..7.</item>
///   <item>На Шаге 5 — выбор из каталога (<see cref="VampireMeritsFlawsCatalog"/>)
///         или свободный ввод (цена выбирается рассказчиком).</item>
///   <item>Имена регистро-независимы, но в словаре хранятся в канонической форме.</item>
/// </list>
/// <para>UI и freebie-пул НЕ интегрированы здесь — это реестр и валидация.
/// Шаг 5 интегрирует их через <see cref="VampireFinishingResolver"/> отдельно.</para>
/// </remarks>
public static class VampireMeritsFlawsResolver
{
    public enum Failure
    {
        None,
        InvalidName,
        InvalidCost,
        DuplicateMerit,
        DuplicateFlaw,
        NotFound,
        /// <summary>Превышен лимит Flaw на Шаге 5 (V20 стр. 91: сумма цен недостатков ≤ 7).</summary>
        MaxFlawsReached,
        /// <summary>Не хватает свободных пунктов на покупку Merit (V20 стр. 91).</summary>
        InsufficientFreebies,
        /// <summary>Пункт управляется автоматически (поколенческий недостаток «Четырнадцатое/Пятнадцатое поколение» при ген 14–15).</summary>
        AutoManaged,
    }

    public readonly struct Decision
    {
        public bool IsSuccess { get; }
        public Failure Failure { get; }
        public string Message { get; }

        private Decision(bool ok, Failure f, string msg)
        {
            IsSuccess = ok; Failure = f; Message = msg;
        }

        public static Decision Ok(string msg = "OK") => new Decision(true, Failure.None, msg);
        public static Decision Fail(Failure f, string msg) => new Decision(false, f, msg);
    }

    // ─── Read helpers ───────────────────────────────────────────────

    /// <summary>Сумма цен всех Merits.</summary>
    public static int MeritsCost(VampireCharacter draft)
    {
        if (draft == null) return 0;
        return draft.Merits?.Values.Sum() ?? 0;
    }

    /// <summary>Сумма цен всех Flaws.</summary>
    public static int FlawsCost(VampireCharacter draft)
    {
        if (draft == null) return 0;
        return draft.Flaws?.Values.Sum() ?? 0;
    }

    /// <summary>Количество Merits у персонажа.</summary>
    public static int MeritsCount(VampireCharacter draft)
        => draft?.Merits?.Count ?? 0;

    /// <summary>Количество Flaws у персонажа.</summary>
    public static int FlawsCount(VampireCharacter draft)
        => draft?.Flaws?.Count ?? 0;

    /// <summary>
    /// Сумма цен Flaws без авто-недостатка по поколению: лимит 7 пт (V20 стр. 91)
    /// регламентирует добровольный выбор, а поколенческий недостаток определяется
    /// полем «Поколение» (Шаг 1).
    /// </summary>
    public static int FlawsCostWithoutAutoFlaw(VampireCharacter draft)
    {
        int cost = FlawsCost(draft);
        if (!AutoWeakBloodActive(draft)) return cost;
        var canonical = AutoWeakBloodFlawName(draft);
        if (canonical != null && draft.Flaws != null
            && draft.Flaws.TryGetValue(canonical, out var autoCost))
            cost -= autoCost;
        return cost;
    }

    /// <summary>Максимум freebie-пунктов, которые можно получить за Flaw (V20 стр. 91).</summary>
    /// <remarks>
    /// V20 (точная цитата): «количество недостатков ограничено семью свободными пунктами
    /// (что означает, что общий запас свободных пунктов персонажа при желании можно
    /// увеличить до 22)». То есть лимит на сумму цен Flaws, а не на их количество.
    /// </remarks>
    public const int MaxFlawsBonus = 7;

    // ─── Поколенческий авто-недостаток (Шаг 1) ──────────────────────

    /// <summary>
    /// Каноническое имя недостатка «Слабая кровь» (V20, Приложение: 4 пт Физ).
    /// С 2026-11-02 — добровольный недостаток для любых вампиров; авто-недостаток
    /// по поколению теперь свой: «Четырнадцатое поколение» / «Пятнадцатое поколение».
    /// </summary>
    public const string WeakBloodFlawName = "Слабая кровь";

    /// <summary>Каноническое имя авто-недостатка для 14-го поколения (V20: 2 пт).</summary>
    public const string FourteenthGenerationFlawName = "Четырнадцатое поколение";

    /// <summary>Каноническое имя авто-недостатка для 15-го поколения (V20: 4 пт).</summary>
    public const string FifteenthGenerationFlawName = "Пятнадцатое поколение";

    /// <summary>Цена «Четырнадцатого поколения» (fallback, если каталог недоступен).</summary>
    public const int FourteenthGenerationFlawCost = 2;

    /// <summary>Цена «Пятнадцатого поколения» (fallback, если каталог недоступен).</summary>
    public const int FifteenthGenerationFlawCost = 4;

    /// <summary>Минимальное поколение, при котором назначается авто-недостаток (V20 стр. 31).</summary>
    public const int AutoWeakBloodMinGeneration = 14;

    /// <summary>Активен ли авто-недостаток для черновика (поколение 14–15).</summary>
    public static bool AutoWeakBloodActive(VampireCharacter draft)
        => draft != null && draft.Generation >= AutoWeakBloodMinGeneration;

    /// <summary>
    /// Имя авто-недостатка по поколению: 14 → «Четырнадцатое поколение» (2 пт),
    /// 15 → «Пятнадцатое поколение» (4 пт); иначе null. «Слабая кровь» с
    /// 2026-11-02 добровольная и авто-недостатком не назначается.
    /// </summary>
    public static string? AutoWeakBloodFlawName(VampireCharacter draft)
    {
        if (draft == null || !AutoWeakBloodActive(draft)) return null;
        return draft.Generation == 14 ? FourteenthGenerationFlawName : FifteenthGenerationFlawName;
    }

    /// <summary>Fallback-цена авто-недостатка по его имени (2 пт / 4 пт).</summary>
    public static int AutoWeakBloodFlawCost(string name)
        => name == FourteenthGenerationFlawName ? FourteenthGenerationFlawCost : FifteenthGenerationFlawCost;

    /// <summary>
    /// Синхронизировать поколенческий авто-недостаток с полем «Поколение» (аналог
    /// <see cref="VampireAdvantagesResolver.SyncGenerationBackground"/>): при поколении 14
    /// ставится «Четырнадцатое поколение» (2 пт), при 15 — «Пятнадцатое поколение» (4 пт)
    /// (+цена к пулу Шага 5.2), при поколении ≤ 13 — снимается. «Слабая кровь» с
    /// 2026-11-02 добровольная и этим механизмом не управляется. Автопоставка обходит
    /// лимит 7 пт за недостатки (V20 стр. 91 регламентирует добровольный выбор).
    /// </summary>
    /// <remarks>
    /// Снятие/замена при смене поколения проверяет перерасход пула Шага 5.2 так же, как
    /// <see cref="RemoveFlaw"/>: если траты Шага 5.2 уже съели освобождаемые пункты,
    /// возвращается Fail — сначала верните траты.
    /// </remarks>
    public static Decision SyncAutoGenerationFlaw(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        var target = AutoWeakBloodFlawName(draft);
        var present = CollectManagedGenerationFlaws(draft, target);
        bool hasTarget = target != null && draft.Flaws != null && draft.Flaws.ContainsKey(target);
        if (present.Count == 0 && (target == null || hasTarget))
            return Decision.Ok();

        // Пул Шага 5.2 после замены — проверяем перерасход так же, как в RemoveFlaw.
        int postEffective = SimulatedPoolAfterAutoGenerationChange(draft, target);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        if (consumed > postEffective)
            return Decision.Fail(Failure.InsufficientFreebies,
                "Нельзя сменить поколение: поколенческий недостаток снимается/заменяется автоматически, " +
                $"пул Шага 5.2 станет {postEffective}, а потрачено уже {consumed}. " +
                "Сначала верните потраченные пункты на Шаге 5.2.");

        var newFlaws = new System.Collections.Generic.Dictionary<string, int>(
            draft.Flaws ?? new System.Collections.Generic.Dictionary<string, int>(),
            StringComparer.Ordinal);
        foreach (var n in present) newFlaws.Remove(n);
        int addCost = 0;
        if (target != null && !hasTarget)
        {
            addCost = VampireMeritsFlawsCatalog.FindFlaw(target)?.Cost ?? AutoWeakBloodFlawCost(target);
            newFlaws[target] = addCost;
        }
        draft.Flaws = newFlaws;

        if (target != null)
            return Decision.Ok($"«{target}» назначено автоматически (поколение {draft.Generation}, +{addCost} к пулу Шага 5.2).");
        return Decision.Ok($"«{present[0]}» снято автоматически (поколение {draft.Generation}).");
    }

    /// <summary>
    /// Присутствующие в черновике управляемые поколенческие недостатки
    /// («Четырнадцатое/Пятнадцатое поколение»), кроме целевого.
    /// </summary>
    private static System.Collections.Generic.List<string> CollectManagedGenerationFlaws(
        VampireCharacter draft, string? target)
    {
        var present = new System.Collections.Generic.List<string>();
        if (draft?.Flaws == null) return present;
        foreach (var genFlaw in new[] { FourteenthGenerationFlawName, FifteenthGenerationFlawName })
            if (draft.Flaws.ContainsKey(genFlaw)
                && !string.Equals(genFlaw, target, StringComparison.Ordinal))
                present.Add(genFlaw);
        return present;
    }

    /// <summary>
    /// Эффективный пул Шага 5.2 после симуляции смены поколенческого авто-недостатка:
    /// все управляемые «Четырнадцатое/Пятнадцатое поколение», кроме симулируемого
    /// целевого, снимаются; недостающее целевое добавляется с ценой из каталога.
    /// </summary>
    private static int SimulatedPoolAfterAutoGenerationChange(VampireCharacter draft, string? simTarget)
    {
        int presentCost = 0;
        if (draft.Flaws != null)
            foreach (var genFlaw in new[] { FourteenthGenerationFlawName, FifteenthGenerationFlawName })
                if (draft.Flaws.TryGetValue(genFlaw, out var c)
                    && !string.Equals(genFlaw, simTarget, StringComparison.Ordinal))
                    presentCost += c;
        int addCost = 0;
        if (simTarget != null && !draft.Flaws.ContainsKey(simTarget))
            addCost = VampireMeritsFlawsCatalog.FindFlaw(simTarget)?.Cost ?? AutoWeakBloodFlawCost(simTarget);
        return VampireFinishingResolver.BaseFreebiePool
               + (FlawsCost(draft) - presentCost + addCost)
               - MeritsCost(draft);
    }

    /// <summary>
    /// Проверить, что смена поколения не упрётся в снятие/замену поколенческого
    /// авто-недостатка при перерасходе пула Шага 5.2 (важно при возврате на Шаг 1
    /// после трат 5.2). null — менять можно; иначе готовый текст ошибки для UI.
    /// </summary>
    public static string? ValidateAutoGenerationFlawChange(VampireCharacter draft, int newGeneration)
    {
        if (draft == null) return null;
        // Риск есть только при снятии/замене с падением пула: ген-флоу текущего
        // поколения меняется на целевой нового поколения (или снимается при ≤ 13).
        var simTarget = newGeneration >= AutoWeakBloodMinGeneration
            ? (newGeneration == 14 ? FourteenthGenerationFlawName : FifteenthGenerationFlawName)
            : null;
        var present = CollectManagedGenerationFlaws(draft, simTarget);
        bool targetWillBeAdded = simTarget != null
                                 && (draft.Flaws == null || !draft.Flaws.ContainsKey(simTarget));
        if (present.Count == 0 && !targetWillBeAdded) return null;
        int postEffective = SimulatedPoolAfterAutoGenerationChange(draft, simTarget);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        if (consumed <= postEffective) return null;
        var subject = present.Count > 0 ? present[0] : simTarget;
        return "Нельзя сменить поколение: недостаток «" + subject + "» снимается/заменяется автоматически, " +
               $"пул Шага 5.2 станет {postEffective}, а потрачено уже {consumed}. " +
               "Сначала верните потраченные пункты на Шаге 5.2.";
    }

    // ─── Add / Remove ──────────────────────────────────────────────

    /// <summary>
    /// Добавить Merit персонажу. Цена обязательно в диапазоне 1..7.
    /// По V20 стр. 91 — покупка идёт из свободных пунктов, и без учёта уже
    /// выбранных Merits/Flaws пул может уйти в минус. Здесь проверяется
    /// «эффективный» пул: 15 + FlawsCost − MeritsCost − ConsumedFreebies.
    /// </summary>
    public static Decision AddMerit(VampireCharacter draft, string name, int cost)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя достоинства не указано.");

        var canonical = FindCanonical(name, isMerit: true);
        if (canonical == null)
            return Decision.Fail(Failure.InvalidName,
                $"«{name}» нет в каталоге. Используйте каноническое название или добавьте в каталог.");

        if (draft.Merits.ContainsKey(canonical))
            return Decision.Fail(Failure.DuplicateMerit,
                $"«{canonical}» уже добавлено.");

        if (!VampireMeritsFlawsCatalog.IsValidCost(cost))
            return Decision.Fail(Failure.InvalidCost,
                $"Цена {cost} вне диапазона 1..7.");

        // ВАЖНО: для проверки хватает ли freebie учитываем сумму ВСЕХ Merits
        // (включая текущий), как если бы новый уже был в реестре.
        var futureMeritsCost = MeritsCost(draft) + cost;
        var futureFlawsCost = FlawsCost(draft);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        var effective = VampireFinishingResolver.BaseFreebiePool + futureFlawsCost - futureMeritsCost;
        if (consumed + cost > effective)
            return Decision.Fail(Failure.InsufficientFreebies,
                $"Не хватает freebie: нужно {cost}, осталось {Math.Max(0, effective - consumed)}.");

        var newMerits = new System.Collections.Generic.Dictionary<string, int>(
            draft.Merits ?? new System.Collections.Generic.Dictionary<string, int>(),
            StringComparer.Ordinal);
        newMerits[canonical] = cost;
        draft.Merits = newMerits;
        return Decision.Ok($"«{canonical}» добавлено (цена {cost}).");
    }

    /// <summary>
    /// Добавить Merit с ценой из каталога. Удобный метод для UI без перерасчёта.
    /// </summary>
    public static Decision AddMeritFromCatalog(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        var canonical = FindCanonical(name, isMerit: true);
        if (canonical == null)
            return Decision.Fail(Failure.InvalidName, $"«{name}» нет в каталоге.");
        var entry = VampireMeritsFlawsCatalog.FindMerit(canonical);
        return AddMerit(draft, canonical, entry!.Cost);
    }

    /// <summary>
    /// Добавить Flaw персонажу. Цена обязательно в диапазоне 1..7.
    /// По V20 стр. 91 — общая сумма цен Flaws не должна превышать 7.
    /// </summary>
    public static Decision AddFlaw(VampireCharacter draft, string name, int cost)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя недостатка не указано.");

        // Поколенческий авто-недостаток (14/15) управляется Шагом 1 и не добавляется вручную.
        var autoFlaw = AutoWeakBloodFlawName(draft);
        if (autoFlaw != null
            && autoFlaw.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase))
            return Decision.Fail(Failure.AutoManaged,
                $"«{autoFlaw}» управляется автоматически полем «Поколение» (Шаг 1, {draft.Generation}) " +
                "и не добавляется вручную. Смените поколение на Шаге 1.");

        // Лимит 7 пт (V20 стр. 91) — для добровольного выбора; авто-недостаток в нём не участвует.
        int flawsWithoutAuto = FlawsCostWithoutAutoFlaw(draft);
        if (flawsWithoutAuto + cost > MaxFlawsBonus)
            return Decision.Fail(Failure.MaxFlawsReached,
                $"Сумма недостатков не должна превышать {MaxFlawsBonus} пунктов (V20 стр. 91). " +
                $"Сейчас {flawsWithoutAuto}, пытаемся добавить ещё {cost}.");

        var canonical = FindCanonical(name, isMerit: false);
        if (canonical == null)
            return Decision.Fail(Failure.InvalidName,
                $"«{name}» нет в каталоге. Используйте каноническое название или добавьте в каталог.");

        if (draft.Flaws.ContainsKey(canonical))
            return Decision.Fail(Failure.DuplicateFlaw,
                $"«{canonical}» уже добавлено.");

        if (!VampireMeritsFlawsCatalog.IsValidCost(cost))
            return Decision.Fail(Failure.InvalidCost,
                $"Цена {cost} вне диапазона 1..7.");

        var newFlaws = new System.Collections.Generic.Dictionary<string, int>(
            draft.Flaws ?? new System.Collections.Generic.Dictionary<string, int>(),
            StringComparer.Ordinal);
        newFlaws[canonical] = cost;
        draft.Flaws = newFlaws;
        return Decision.Ok($"«{canonical}» добавлено (цена {cost}).");
    }

    /// <summary>
    /// Добавить Flaw с ценой из каталога. Удобный метод для UI без перерасчёта.
    /// </summary>
    public static Decision AddFlawFromCatalog(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        var canonical = FindCanonical(name, isMerit: false);
        if (canonical == null)
            return Decision.Fail(Failure.InvalidName, $"«{name}» нет в каталоге.");
        var entry = VampireMeritsFlawsCatalog.FindFlaw(canonical);
        return AddFlaw(draft, canonical, entry!.Cost);
    }

    /// <summary>Убрать Merit по имени. Если такого нет — NotFound.</summary>
    public static Decision RemoveMerit(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя не указано.");

        var canonical = FindCanonical(name, isMerit: true);
        if (canonical == null || !draft.Merits.ContainsKey(canonical))
            return Decision.Fail(Failure.NotFound, $"«{name}» не найдено среди достоинств.");

        var newMerits = new System.Collections.Generic.Dictionary<string, int>(
            draft.Merits, StringComparer.Ordinal);
        newMerits.Remove(canonical);
        draft.Merits = newMerits;
        return Decision.Ok($"«{canonical}» убрано.");
    }

    /// <summary>Убрать Flaw по имени. Если такого нет — NotFound.</summary>
    public static Decision RemoveFlaw(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя не указано.");

        // Поколенческий авто-недостаток (14/15) управляется Шагом 1 и не удаляется вручную.
        // «Слабая кровь» с 2026-11-02 добровольная — удаляется свободно при любом поколении.
        var autoFlaw = AutoWeakBloodFlawName(draft);
        if (autoFlaw != null
            && autoFlaw.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase))
            return Decision.Fail(Failure.AutoManaged,
                $"«{autoFlaw}» управляется автоматически полем «Поколение» (Шаг 1, {draft.Generation}) " +
                "и не удаляется вручную. Смените поколение на Шаге 1.");

        var canonical = FindCanonical(name, isMerit: false);
        if (canonical == null || !draft.Flaws.ContainsKey(canonical))
            return Decision.Fail(Failure.NotFound, $"«{name}» не найдено среди недостатков.");

        // Удаление Flaw уменьшает пул (Base + Flaws − Merits). Если траты Шага 5.2
        // уже «съели» освобождённые пункты, то после удаления Consumed станет
        // больше эффективного пула — перерасход. Требуем сначала вернуть траты.
        var postEffective = VampireFinishingResolver.BaseFreebiePool
                            + (FlawsCost(draft) - draft.Flaws[canonical])
                            - MeritsCost(draft);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        if (consumed > postEffective)
            return Decision.Fail(Failure.InsufficientFreebies,
                $"❌ Сначала верните потраченные пункты на Шаге 5.2: после удаления «{canonical}» " +
                $"пул станет {postEffective}, а потрачено уже {consumed}.");

        var newFlaws = new System.Collections.Generic.Dictionary<string, int>(
            draft.Flaws, StringComparer.Ordinal);
        newFlaws.Remove(canonical);
        draft.Flaws = newFlaws;
        return Decision.Ok($"«{canonical}» убрано.");
    }

        /// <summary>Полностью очистить Достоинства персонажа (для «Сбросить этот шаг»).</summary>
        public static void RemoveAllMerits(VampireCharacter draft)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (draft.Merits == null || draft.Merits.Count == 0) return;
            draft.Merits = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        }

        /// <summary>Полностью очистить Недостатки персонажа (для «Сбросить этот шаг»).</summary>
        public static void RemoveAllFlaws(VampireCharacter draft)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (draft.Flaws == null || draft.Flaws.Count == 0) return;
            draft.Flaws = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        }

    // ─── Helpers ───────────────────────────────────────────────────

    /// <summary>
    /// Найти каноническое имя (с учётом регистра) в каталоге.
    /// Возвращает null, если ничего не найдено.
    /// </summary>
    private static string? FindCanonical(string name, bool isMerit)
    {
        var source = isMerit
            ? (System.Collections.Generic.IEnumerable<string>)VampireMeritsFlawsCatalog.Merits.Select(m => m.Name)
            : VampireMeritsFlawsCatalog.Flaws.Select(f => f.Name);
        foreach (var n in source)
            if (n.Equals(name, StringComparison.OrdinalIgnoreCase))
                return n;
        return null;
    }
}
