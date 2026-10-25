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
        /// <summary>Пункт управляется автоматически (например, «Слабая кровь» при поколении 14–15).</summary>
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
    /// Сумма цен Flaws без авто-недостатка «Слабая кровь»: лимит 7 пт (V20 стр. 91)
    /// регламентирует добровольный выбор, а слабокровие определяется поколением (Шаг 1).
    /// </summary>
    public static int FlawsCostWithoutAutoWeakBlood(VampireCharacter draft)
    {
        int cost = FlawsCost(draft);
        if (!AutoWeakBloodActive(draft)) return cost;
        var canonical = FindCanonical(WeakBloodFlawName, isMerit: false);
        if (canonical != null && draft.Flaws != null
            && draft.Flaws.TryGetValue(canonical, out var weakCost))
            cost -= weakCost;
        return cost;
    }

    /// <summary>Максимум freebie-пунктов, которые можно получить за Flaw (V20 стр. 91).</summary>
    /// <remarks>
    /// V20 (точная цитата): «количество недостатков ограничено семью свободными пунктами
    /// (что означает, что общий запас свободных пунктов персонажа при желании можно
    /// увеличить до 22)». То есть лимит на сумму цен Flaws, а не на их количество.
    /// </remarks>
    public const int MaxFlawsBonus = 7;

    // ─── Слабокровие (авто-недостаток «Слабая кровь») ──────────────

    /// <summary>Каноническое имя недостатка «Слабая кровь» (V20, Приложение: 4 пт Физ).</summary>
    public const string WeakBloodFlawName = "Слабая кровь";

    /// <summary>Цена недостатка «Слабая кровь» (fallback, если каталог недоступен).</summary>
    public const int WeakBloodFlawCost = 4;

    /// <summary>Минимальное поколение, при котором слабокровие назначается автоматически (V20 стр. 31; V5 стр. 140–141).</summary>
    public const int AutoWeakBloodMinGeneration = 14;

    /// <summary>Активно ли авто-слабокровие для черновика (поколение 14–15).</summary>
    public static bool AutoWeakBloodActive(VampireCharacter draft)
        => draft != null && draft.Generation >= AutoWeakBloodMinGeneration;

    /// <summary>
    /// Синхронизировать авто-недостаток «Слабая кровь» с полем «Поколение» (аналог
    /// <see cref="VampireAdvantagesResolver.SyncGenerationBackground"/>): при поколении
    /// 14–15 недостаток ставится автоматически (+4 пт к пулу Шага 5.2), при поколении
    /// ≤ 13 — снимается. Автопоставка обходит лимит 7 пт за недостатки (V20 стр. 91
    /// регламентирует добровольный выбор; слабокровие определяется поколением).
    /// </summary>
    /// <remarks>
    /// Снятие при смене поколения проверяет перерасход пула Шага 5.2 так же, как
    /// <see cref="RemoveFlaw"/>: если траты Шага 5.2 уже съели освобождаемые пункты,
    /// возвращается Fail — сначала верните траты.
    /// </remarks>
    public static Decision SyncWeakBloodFlaw(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        var canonical = FindCanonical(WeakBloodFlawName, isMerit: false);
        if (canonical == null)
            return Decision.Ok(); // каталог недоступен и без флаа — нечего синхронизировать
        bool has = draft.Flaws != null && draft.Flaws.ContainsKey(canonical);

        if (draft.Generation >= AutoWeakBloodMinGeneration)
        {
            if (has) return Decision.Ok();
            int cost = VampireMeritsFlawsCatalog.FindFlaw(canonical)?.Cost ?? WeakBloodFlawCost;
            var newFlaws = new System.Collections.Generic.Dictionary<string, int>(
                draft.Flaws ?? new System.Collections.Generic.Dictionary<string, int>(),
                StringComparer.Ordinal);
            newFlaws[canonical] = cost;
            draft.Flaws = newFlaws;
            return Decision.Ok($"«{canonical}» назначено автоматически (поколение {draft.Generation}, +{cost} к пулу Шага 5.2).");
        }

        if (!has) return Decision.Ok();
        // Пул Шага 5.2 упадёт — проверяем перерасход так же, как в RemoveFlaw.
        int weakCost = draft.Flaws![canonical];
        int postEffective = VampireFinishingResolver.BaseFreebiePool
                            + (FlawsCost(draft) - weakCost)
                            - MeritsCost(draft);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        if (consumed > postEffective)
            return Decision.Fail(Failure.InsufficientFreebies,
                $"Нельзя сменить поколение: недостаток «{canonical}» снимается автоматически, " +
                $"пул Шага 5.2 станет {postEffective}, а потрачено уже {consumed}. " +
                "Сначала верните потраченные пункты на Шаге 5.2.");
        var removed = new System.Collections.Generic.Dictionary<string, int>(
            draft.Flaws!, StringComparer.Ordinal);
        removed.Remove(canonical);
        draft.Flaws = removed;
        return Decision.Ok($"«{canonical}» снято автоматически (поколение {draft.Generation}).");
    }

    /// <summary>
    /// Проверить, что смена поколения не упрётся в снятие авто-недостатка «Слабая кровь»
    /// при перерасходе пула Шага 5.2 (важно при возврате на Шаг 1 после трат 5.2).
    /// null — менять можно; иначе готовый текст ошибки для UI.
    /// </summary>
    public static string? ValidateWeakBloodFlawChange(VampireCharacter draft, int newGeneration)
    {
        if (draft == null) return null;
        // Риск только при снятии: текущее поколение 14–15, новое ≤ 13, авто-флаа присутствует.
        if (draft.Generation < AutoWeakBloodMinGeneration || newGeneration >= AutoWeakBloodMinGeneration)
            return null;
        var canonical = FindCanonical(WeakBloodFlawName, isMerit: false);
        if (canonical == null || draft.Flaws == null
            || !draft.Flaws.TryGetValue(canonical, out var weakCost))
            return null;
        int postEffective = VampireFinishingResolver.BaseFreebiePool
                            + (FlawsCost(draft) - weakCost)
                            - MeritsCost(draft);
        var consumed = VampireFinishingResolver.ConsumedFreebies(draft);
        if (consumed <= postEffective) return null;
        return $"Нельзя сменить поколение: недостаток «{canonical}» снимается автоматически, " +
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

        // Авто-недостаток «Слабая кровь» при поколении 14–15 управляется Шагом 1 и не удаляется вручную.
        if (WeakBloodFlawName.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase)
            && AutoWeakBloodActive(draft))
            return Decision.Fail(Failure.AutoManaged,
                $"«{WeakBloodFlawName}» управляется автоматически полем «Поколение» (Шаг 1, 14–15) " +
                "и не удаляется вручную. Смените поколение на Шаге 1.");

        // Лимит 7 пт (V20 стр. 91) — для добровольного выбора; авто-«Слабая кровь» в нём не участвует.
        int flawsWithoutAuto = FlawsCostWithoutAutoWeakBlood(draft);
        if (flawsWithoutAuto + cost > MaxFlawsBonus)
            return Decision.Fail(Failure.MaxFlawsReached,
                $"Сумма Flaws не должна превышать {MaxFlawsBonus} пунктов (V20 стр. 91). " +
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

        // Авто-недостаток «Слабая кровь» при поколении 14–15 управляется Шагом 1 и не удаляется вручную.
        if (WeakBloodFlawName.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase)
            && AutoWeakBloodActive(draft))
            return Decision.Fail(Failure.AutoManaged,
                $"«{WeakBloodFlawName}» управляется автоматически полем «Поколение» (Шаг 1, 14–15) " +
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
