using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RPBot.VtM;

/// <summary>
/// Бизнес-логика Шага 4 визарда VtM V20 «Преимущества».
/// </summary>
/// <remarks>
/// <para>Три секции, идущие одна за другой в визарде:</para>
/// <list type="number">
///   <item>4.1 <b>Дисциплины</b> — 3 пункта между клановыми (для Каитифа — свободный ввод).</item>
///   <item>4.2 <b>Факты биографии</b> — 5 пунктов суммарно по рангам 1..5.</item>
///   <item>4.3 <b>Добродетели</b> — 7 пунктов сверх базы 1/1/1 (V20 стр. 89).</item>
/// </list>
/// <para>Все три кэпа одинаковые — 5 на одно поле.</para>
/// </remarks>
public static class VampireAdvantagesResolver
{
    public enum Failure
    {
        None,
        UnknownField,
        AboveCap,
        BelowMin,
        PoolExhausted,
        BackgroundAlreadyExists,
        BackgroundNotFound,
        InvalidName,
        CannotRename,
        GenerationBackgroundLocked,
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

    // ═══ Дисциплины ═══════════════════════════════════════════════════

    /// <summary>
    /// Допустимые имена для операций (Increment/Decrement/Set/Rename).
    /// Для обычных кланов — только клановые имена из каталога.
    /// Для Каитифа — каталожные слоты плюс любые ключи, уже введённые игроком
    /// через <see cref="RenameCaitiffDiscipline"/>.
    /// </summary>
    private static IReadOnlyList<string> Slots(VampireCharacter draft)
        => EffectiveDisciplineSlots(draft);

    /// <summary>
    /// Публичный аналог <see cref="Slots"/> — для UI и внешних вызовов.
    /// </summary>
    /// <remarks>
    /// Возвращает ВСЕ слоты, доступные Каитифу: каталожные плюс уже переименованные.
    /// Используется для статус-сообщения Шага 4.1 (где непереименованные слоты
    /// видны как пустые заглушки).
    /// </remarks>
    public static IReadOnlyList<string> EffectiveDisciplineSlots(VampireCharacter draft)
    {
        var catalog = VampireAdvantagesCatalog.GetDisciplineSlots(draft?.Clan);
        if (!VampireAdvantagesCatalog.IsCaitiff(draft?.Clan))
            return catalog;

        // Каитиф: каталожные слоты за вычетом переименованных плюс любые уже введённые имена.
        // Переименованный catalog-слот (например, «Дисциплина 1» → «Воздействие») больше не
        // показывается в меню — CaitiffHiddenCatalogSlots хранит «Дисциплина 1».
        var hidden = draft?.CaitiffHiddenCatalogSlots;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var combined = new List<string>();
        foreach (var name in catalog)
        {
            if (hidden != null && hidden.Contains(name)) continue;
            if (seen.Add(name)) combined.Add(name);
        }
        if (draft?.Disciplines != null)
        {
            foreach (var key in draft.Disciplines.Keys)
            {
                if (seen.Add(key)) combined.Add(key);
            }
        }
        return combined;
    }

    /// <summary>
    /// Является ли слот «непереименованным» слотом Каитифа
    /// («Дисциплина N»). Только для UI-подсказок: на таких слотах
    /// кнопки −/+ заблокированы, нужно сначала переименовать.
    /// </summary>
    public static bool IsDefaultCaitiffDisciplineSlot(VampireCharacter draft, string slotName)
    {
        if (draft == null || string.IsNullOrEmpty(slotName)) return false;
        if (!VampireAdvantagesCatalog.IsCaitiff(draft.Clan)) return false;
        var catalog = VampireAdvantagesCatalog.GetDisciplineSlots(draft.Clan);
        return catalog != null && catalog.Contains(slotName);
    }

    /// <summary>
    /// Слоты для SelectMenu Шага 4.1: только переименованные дисциплины Каитифа
    /// (те, что реально можно редактировать). Непереименованные «Дисциплина N»
    /// нельзя начислять до переименования, поэтому в SelectMenu их не показываем.
    /// Для не-Каитифа совпадает с <see cref="EffectiveDisciplineSlots"/>.
    /// </summary>
    /// <remarks>
    /// Раньше SelectMenu показывал и «Дисциплина 1/2/3», и можно было начислять
    /// на них очки. По правилам V20 Каитиф должен назвать дисциплины — до
    /// переименования у него нет клановых дисциплин. Теперь SelectMenu пуст,
    /// пока ни одна не переименована, и наполняется по мере переименования.
    /// </remarks>
    public static IReadOnlyList<string> SelectableDisciplineSlots(VampireCharacter draft)
    {
        if (draft == null) return System.Array.Empty<string>();
        if (!VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
            return EffectiveDisciplineSlots(draft);

        // Каитиф: только переименованные (= реальные ключи draft.Disciplines).
        // Порядок стабильный: по возрастанию oldName из CaitiffDisciplineRenames,
        // потом «лишние» ключи (если такие появятся в обход визарда).
        var renames = draft.CaitiffDisciplineRenames;
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (renames != null)
        {
            // Сортируем по oldName для стабильного порядка (Дисциплина 1 → 2 → 3).
            foreach (var oldName in renames.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                var newName = renames[oldName];
                if (draft.Disciplines != null && draft.Disciplines.ContainsKey(newName))
                {
                    if (seen.Add(newName)) ordered.Add(newName);
                }
            }
        }
        // Добиваем «лишними» ключами, если они есть (например, добавлены freebie'й).
        if (draft.Disciplines != null)
        {
            foreach (var key in draft.Disciplines.Keys)
            {
                if (seen.Add(key)) ordered.Add(key);
            }
        }
        return ordered;
    }

    /// <summary>Получить значение дисциплины (Step 4.1 + freebie; 0 если не задано).</summary>
    public static int GetDisciplineValue(VampireCharacter draft, string name)
    {
        if (draft == null || string.IsNullOrEmpty(name)) return 0;
        int step = draft.Disciplines != null && draft.Disciplines.TryGetValue(name, out var v) ? Math.Max(0, v) : 0;
        int free = draft.FreebieDisciplines != null && draft.FreebieDisciplines.TryGetValue(name, out var fv) ? Math.Max(0, fv) : 0;
        return Math.Max(0, step + free);
    }

    /// <summary>Значение дисциплины только за Шаг 4.1 (без freebie).</summary>
    public static int GetStepDisciplineValue(VampireCharacter draft, string name)
    {
        if (draft?.Disciplines == null || string.IsNullOrEmpty(name)) return 0;
        return draft.Disciplines.TryGetValue(name, out var v) ? Math.Max(0, v) : 0;
    }

    private static void ApplyDisciplineValue(VampireCharacter draft, string name, int value)
        {
            if (draft.Disciplines == null) draft.Disciplines = new Dictionary<string, int>(StringComparer.Ordinal);
            draft.Disciplines[name] = Math.Max(0, value);
        }

    /// <summary>Потрачено очков на дисциплины.</summary>
    public static int TotalDisciplineSpent(VampireCharacter draft)
    {
        if (draft?.Disciplines == null) return 0;
        return draft.Disciplines.Values.Sum(v => Math.Max(0, v));
    }

    /// <summary>Остаток пула дисциплин.</summary>
    public static int RemainingDisciplinePool(VampireCharacter draft)
        => Math.Max(0, VampireAdvantagesCatalog.DisciplinePool - TotalDisciplineSpent(draft));

    /// <summary>Завершён ли Шаг 4.1.</summary>
    public static bool IsDisciplinesComplete(VampireCharacter draft)
        => TotalDisciplineSpent(draft) == VampireAdvantagesCatalog.DisciplinePool;

    /// <summary>Поднять дисциплину на 1 (только Шаг 4.1; freebie идёт в FreebieDisciplines).</summary>
    public static Decision IncrementDiscipline(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя дисциплины не указано.");
        var slots = Slots(draft);
        if (slots.Count > 0 && !slots.Contains(name))
            return Decision.Fail(Failure.UnknownField,
                $"«{name}» нет среди клановых дисциплин «{draft.Clan}». " +
                $"Доступные: {string.Join(", ", slots)}.");

        var current = GetStepDisciplineValue(draft, name);
        if (current + 1 > VampireAdvantagesCatalog.PerFieldCap)
            return Decision.Fail(Failure.AboveCap,
                $"«{name}» уже на максимуме {VampireAdvantagesCatalog.PerFieldCap}.");
        if (TotalDisciplineSpent(draft) + 1 > VampireAdvantagesCatalog.DisciplinePool)
            return Decision.Fail(Failure.PoolExhausted,
                $"Пул дисциплин ({VampireAdvantagesCatalog.DisciplinePool}) уже исчерпан.");

        ApplyDisciplineValue(draft, name, current + 1);
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Discipline ++ '{name}' {current}→{current + 1} for {draft.PlayerName}#{draft.PlayerId} clan={draft.Clan} spent={TotalDisciplineSpent(draft)}/{VampireAdvantagesCatalog.DisciplinePool}");
        return Decision.Ok($"«{name}» → {current + 1}.");
    }

    /// <summary>Опустить дисциплину на 1 (не ниже 0).</summary>
    public static Decision DecrementDiscipline(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя дисциплины не указано.");
        var current = GetStepDisciplineValue(draft, name);
        if (current <= VampireAdvantagesCatalog.MinDiscipline)
            return Decision.Fail(Failure.BelowMin,
                $"«{name}» уже на минимуме {VampireAdvantagesCatalog.MinDiscipline}.");
        ApplyDisciplineValue(draft, name, current - 1);
        if (current - 1 == 0) draft.Disciplines.Remove(name);
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Discipline -- '{name}' {current}→{current - 1} for {draft.PlayerName}#{draft.PlayerId} clan={draft.Clan} spent={TotalDisciplineSpent(draft)}/{VampireAdvantagesCatalog.DisciplinePool}");
        return Decision.Ok($"«{name}» → {current - 1}.");
    }

    /// <summary>Установить точное значение (для текстового ввода).</summary>
    public static Decision SetDisciplineValue(VampireCharacter draft, string name, int value)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя дисциплины не указано.");
        if (value < 0)
            return Decision.Fail(Failure.BelowMin, "Значение дисциплины не может быть меньше 0.");
        if (value > VampireAdvantagesCatalog.PerFieldCap)
            return Decision.Fail(Failure.AboveCap,
                $"Кэп дисциплины: {VampireAdvantagesCatalog.PerFieldCap}.");

        var slots = Slots(draft);
        if (slots.Count > 0 && !slots.Contains(name))
            return Decision.Fail(Failure.UnknownField,
                $"«{name}» нет среди клановых дисциплин «{draft.Clan}».");

        var current = GetDisciplineValue(draft, name);
        var delta = value - current;
        if (delta > 0 && TotalDisciplineSpent(draft) + delta > VampireAdvantagesCatalog.DisciplinePool)
            return Decision.Fail(Failure.PoolExhausted,
                $"Пул дисциплин ({VampireAdvantagesCatalog.DisciplinePool}) уже исчерпан.");

        if (value == 0) draft.Disciplines.Remove(name);
        else ApplyDisciplineValue(draft, name, value);
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Discipline set '{name}' {current}→{value} for {draft.PlayerName}#{draft.PlayerId} clan={draft.Clan}");
        return Decision.Ok($"«{name}» → {value}.");
    }

    /// <summary>Установить имя Каитиф-дисциплины (например, "Анимализм").</summary>
    /// <remarks>
    /// Работает и на пустом слоте (значение 0): если ключа <paramref name="oldName"/>
    /// ещё нет в <c>draft.Disciplines</c>, он создаётся с 0 и сразу переименовывается.
    /// Это позволяет Каитифу сначала назвать дисциплины, и только потом вкладывать очки.
    /// </remarks>
    public static Decision RenameCaitiffDiscipline(VampireCharacter draft, string oldName, string newName)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (!VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
            return Decision.Fail(Failure.CannotRename,
                "Переименовывать можно только дисциплины Каитифа.");
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
            return Decision.Fail(Failure.InvalidName, "Имя дисциплины не указано.");
        var trimmedNew = newName.Trim();
        if (string.IsNullOrWhiteSpace(trimmedNew))
            return Decision.Fail(Failure.InvalidName, "Новое имя дисциплины пустое.");

        // Имя должно быть в списке доступных Каитифу слотов (или совпадать с уже существующим).
        var slots = Slots(draft);
        bool isKnownEmptySlot = slots.Contains(oldName) && !draft.Disciplines.ContainsKey(oldName);
        if (!draft.Disciplines.ContainsKey(oldName) && !isKnownEmptySlot)
            return Decision.Fail(Failure.UnknownField,
                $"«{oldName}» не найдено среди дисциплин.");

        // Новое имя: нормализуем регистр, если это имя из каталога дисциплин
        // («анимализм» → «Анимализм»). Для свободных имён Каитифа просто
        // Capitalize, чтобы в листе не висело «воздействие» с маленькой буквы.
        var normalizedNew = VampireParameterCatalog.NormalizeDiscipline(trimmedNew)
            ?? CapitalizeFirst(trimmedNew);

        // Не даём переименовать в имя, которое уже занято другой дисциплиной.
        if (draft.Disciplines.ContainsKey(normalizedNew) && normalizedNew != oldName)
            return Decision.Fail(Failure.BackgroundAlreadyExists,
                $"Дисциплина «{normalizedNew}» уже есть.");

        // Пустой слот: создаём запись с 1 и сразу переименовываем.
        // Это контракт UX-выбора для Каитифа: сначала называешь дисциплину —
        // и у неё сразу появляется 1 очко (как в Backgrounds при добавлении факта).
        // Так «Дисциплина 2/3» не пропадают из SelectMenu, и игрок может сразу
        // продолжать распределение остатка пула.
        //
        // ВАЖНО: проверяем пул ДО списания очка. Иначе при исчерпанном пуле
        // игрок переименовывал слот, очко списывалось, а защита (проверка
        // RemainingDisciplinePool при −/+) его потом блокировала. Возникал
        // «залипший» шаг 4.1 — выйти из переименования нельзя, откатить тоже.
        if (!draft.Disciplines.TryGetValue(oldName, out var value))
        {
            if (TotalDisciplineSpent(draft) + 1 > VampireAdvantagesCatalog.DisciplinePool)
                return Decision.Fail(Failure.PoolExhausted,
                    $"Пул дисциплин ({VampireAdvantagesCatalog.DisciplinePool}) уже исчерпан — нельзя создать новую запись.");
            draft.Disciplines[normalizedNew] = 1;
            // Если переименован каталожный слот Каитифа — прячем его из SelectMenu Шага 4.1.
            if (VampireAdvantagesCatalog.IsCaitiff(draft.Clan) &&
                VampireAdvantagesCatalog.GetDisciplineSlots(draft.Clan).Contains(oldName))
            {
                if (draft.CaitiffHiddenCatalogSlots == null)
                    draft.CaitiffHiddenCatalogSlots = new HashSet<string>(StringComparer.Ordinal);
                draft.CaitiffHiddenCatalogSlots.Add(oldName);
                // Записываем маппинг oldName → newName, чтобы статус Шага 4.1
                // мог показать «`Воздействие` ●○○○○» под строкой слота.
                if (draft.CaitiffDisciplineRenames == null)
                    draft.CaitiffDisciplineRenames = new Dictionary<string, string>(StringComparer.Ordinal);
                draft.CaitiffDisciplineRenames[oldName] = normalizedNew;
            }
            BotLogger.Info(LogCategory.VtM,
                $"[Wizard] Caitiff rename '{oldName}'→'{normalizedNew}' (новый слот, значение 1) for {draft.PlayerName}#{draft.PlayerId}");
            return Decision.Ok($"Слот «{oldName}» назван «{normalizedNew}» (значение 1, можно начислять дальше).");
        }

        // Слот с ненулевым значением: переименовываем, сохраняя значение.
        draft.Disciplines.Remove(oldName);
        draft.Disciplines[normalizedNew] = value;
        // Если переименован каталожный слот Каитифа — прячем его из SelectMenu Шага 4.1.
                if (VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
                {
                    // Старым именем мог быть и каталожный слот («Дисциплина 3» — первый
                    // rename), и уже переименованный («Затмени» → «Затмение»). Поэтому
                    // сначала проверяем, что oldName сам по себе каталожный слот; если
                    // нет — ищем в CaitiffDisciplineRenames, кто именно был переименован
                    // В это имя, и обновляем маппинг под новое имя (иначе статус Шага 4.1
                    // перестаёт находить слот и рисует пустую заглушку «○○○○○» вместо
                    // закрашенных точек).
                    string? catalogSlot = VampireAdvantagesCatalog.GetDisciplineSlots(draft.Clan).Contains(oldName)
                        ? oldName
                        : FindCatalogSlotForRenamedDiscipline(draft, oldName);
                    if (catalogSlot != null)
                    {
                        if (draft.CaitiffHiddenCatalogSlots == null)
                            draft.CaitiffHiddenCatalogSlots = new HashSet<string>(StringComparer.Ordinal);
                        draft.CaitiffHiddenCatalogSlots.Add(catalogSlot);
                        if (draft.CaitiffDisciplineRenames == null)
                            draft.CaitiffDisciplineRenames = new Dictionary<string, string>(StringComparer.Ordinal);
                        draft.CaitiffDisciplineRenames[catalogSlot] = normalizedNew;
                    }
                }
                BotLogger.Info(LogCategory.VtM,
                    $"[Wizard] Caitiff rename '{oldName}'→'{normalizedNew}' (kept {value}) for {draft.PlayerName}#{draft.PlayerId}");
                return Decision.Ok($"«{oldName}» → «{normalizedNew}» (сохранено значение {value}).");
            }

            /// <summary>
            /// Для уже переименованной дисциплины Каитифа (например, «Затмени») найти,
            /// какой каталожный слот («Дисциплина N») за ней закреплён. Используется
            /// при повторном переименовании, чтобы корректно обновлять
            /// <c>CaitiffDisciplineRenames</c> — иначе статус Шага 4.1 теряет
            /// привязку и не рисует дот-строку.
            /// </summary>
            private static string? FindCatalogSlotForRenamedDiscipline(VampireCharacter draft, string currentName)
            {
                if (draft.CaitiffDisciplineRenames == null) return null;
                foreach (var kv in draft.CaitiffDisciplineRenames)
                {
                    if (kv.Value == currentName) return kv.Key;
                }
                return null;
            }

    /// <summary>
    /// Сделать первую букву заглавной, остальные строчные.
    /// Делегирует <see cref="VampireCreateResolver.NormalizeTitleCase"/> для
    /// единообразия нормализации по всему модулю (Шаги 1, 4.1, 4.2).
    /// </summary>
    private static string CapitalizeFirst(string s)
        => VampireCreateResolver.NormalizeTitleCase(s);

    // ═══ Факты биографии ══════════════════════════════════════════════

    /// <summary>Получить ранг факта (Шаг 4.2 + freebie; 0 если не задан).</summary>
    public static int GetBackgroundRank(VampireCharacter draft, string name)
    {
        if (draft == null || string.IsNullOrEmpty(name)) return 0;
        int step = draft.Backgrounds != null && draft.Backgrounds.TryGetValue(name, out var v) ? Math.Max(0, v) : 0;
        int free = draft.FreebieBackgrounds != null && draft.FreebieBackgrounds.TryGetValue(name, out var fv) ? Math.Max(0, fv) : 0;
        return Math.Max(0, step + free);
    }

    /// <summary>Значение факта только за Шаг 4.2 (без freebie).</summary>
    public static int GetStepBackgroundRank(VampireCharacter draft, string name)
    {
        if (draft?.Backgrounds == null || string.IsNullOrEmpty(name)) return 0;
        return draft.Backgrounds.TryGetValue(name, out var v) ? Math.Max(0, v) : 0;
    }

    /// <summary>Потрачено очков на факты.</summary>
    public static int TotalBackgroundSpent(VampireCharacter draft)
    {
        if (draft?.Backgrounds == null) return 0;
        return draft.Backgrounds.Values.Sum(v => Math.Max(0, v));
    }

    /// <summary>Остаток пула фактов.</summary>
    public static int RemainingBackgroundPool(VampireCharacter draft)
        => Math.Max(0, VampireAdvantagesCatalog.BackgroundPool - TotalBackgroundSpent(draft));

    /// <summary>Завершён ли Шаг 4.2.</summary>
    public static bool IsBackgroundsComplete(VampireCharacter draft)
        => TotalBackgroundSpent(draft) == VampireAdvantagesCatalog.BackgroundPool;

    // ═══ Автоматический факт «Поколение» ═══════════════════════════════

    /// <summary>Является ли имя автоматическим фактом «Поколение» (без учёта регистра).</summary>
    public static bool IsGenerationBackground(string? name)
        => string.Equals(name?.Trim(), VampireAdvantagesCatalog.GenerationBackgroundName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Книжный ранг авт-факта «Поколение» для поколения (V20, фоновый раздел):
    /// 12-е → 1, 11-е → 2, 10-е → 3, 9-е → 4, 8-е → 5; при поколении ≥ 13 факта нет.
    /// </summary>
    public static int GenerationBackgroundRankFor(int generation)
        => generation > 0 && generation < 13 ? 13 - generation : 0;

    /// <summary>
    /// Проверить, что смена поколения не потребует больше очков фактов,
    /// чем осталось в пуле (важно при возврате на Шаг 1 после распределения фактов).
    /// null — менять можно; иначе готовый текст ошибки для UI.
    /// </summary>
    public static string? ValidateGenerationBackgroundChange(VampireCharacter draft, int newGeneration)
    {
        if (draft == null) return null;
        var target = GenerationBackgroundRankFor(newGeneration);
        var current = draft.Backgrounds != null
            && draft.Backgrounds.TryGetValue(VampireAdvantagesCatalog.GenerationBackgroundName, out var r)
            ? Math.Max(0, r) : 0;
        if (target <= current) return null; // убавка/удаление/без изменений — пул не нужен
        int spentWithoutAuto = TotalBackgroundSpent(draft) - current;
        if (spentWithoutAuto + target > VampireAdvantagesCatalog.BackgroundPool)
            return "Поколение " + newGeneration + " требует факт «" + VampireAdvantagesCatalog.GenerationBackgroundName +
                   "» ранг " + target + ", но пул фактов (" + VampireAdvantagesCatalog.BackgroundPool +
                   ") уже занят на " + spentWithoutAuto + " другими фактами. Снизьте или удалите лишние факты на Шаге 4.2.";
        return null;
    }

    /// <summary>
    /// Пересчитать авт-факт «Поколение» под draft.Generation: добавить ранг 13−gen
    /// (поколение 12–8), обновить при смене или удалить (поколение 13+).
    /// </summary>
    public static void SyncGenerationBackground(VampireCharacter draft)
    {
        if (draft == null) return;
        var target = GenerationBackgroundRankFor(draft.Generation);
        if (target <= 0)
        {
            draft.Backgrounds?.Remove(VampireAdvantagesCatalog.GenerationBackgroundName);
            return;
        }
        if (draft.Backgrounds == null)
            draft.Backgrounds = new Dictionary<string, int>(StringComparer.Ordinal);
        draft.Backgrounds[VampireAdvantagesCatalog.GenerationBackgroundName] = target;
    }

    /// <summary>Добавить факт с рангом 1.</summary>
    public static Decision AddBackground(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя факта не указано.");
        // Канонизируем регистр: «союзники» / «Союзники» → «Союзники».
        // Свободные имена (Каитиф) — Capitalize первой буквы.
        var normalized = VampireParameterCatalog.NormalizeBackground(name)
            ?? CapitalizeFirst(name.Trim());
        if (IsGenerationBackground(normalized))
            return Decision.Fail(Failure.GenerationBackgroundLocked,
                $"Факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» управляется полем «Поколение» на Шаге 1 и не добавляется вручную.");
        if (draft.Backgrounds == null) draft.Backgrounds = new Dictionary<string, int>(StringComparer.Ordinal);
        if (draft.Backgrounds.ContainsKey(normalized))
            return Decision.Fail(Failure.BackgroundAlreadyExists,
                $"Факт «{normalized}» уже есть.");
        if (TotalBackgroundSpent(draft) + 1 > VampireAdvantagesCatalog.BackgroundPool)
            return Decision.Fail(Failure.PoolExhausted,
                $"Пул фактов ({VampireAdvantagesCatalog.BackgroundPool}) уже исчерпан.");

        draft.Backgrounds[normalized] = 1;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Background add '{normalized}' rank=1 for {draft.PlayerName}#{draft.PlayerId} spent={TotalBackgroundSpent(draft)}/{VampireAdvantagesCatalog.BackgroundPool}");
        return Decision.Ok($"Факт «{normalized}» добавлен (ранг 1).");
    }

    /// <summary>Удалить факт.</summary>
    public static Decision RemoveBackground(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя факта не указано.");
        var trimmed = name.Trim();
        if (IsGenerationBackground(trimmed))
            return Decision.Fail(Failure.GenerationBackgroundLocked,
                $"Факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» управляется полем «Поколение» — смените поколение на Шаге 1.");
        if (draft.Backgrounds == null || !draft.Backgrounds.Remove(trimmed))
            return Decision.Fail(Failure.BackgroundNotFound, $"Факт «{trimmed}» не найден.");
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Background remove '{trimmed}' for {draft.PlayerName}#{draft.PlayerId} spent={TotalBackgroundSpent(draft)}/{VampireAdvantagesCatalog.BackgroundPool}");
        return Decision.Ok($"Факт «{trimmed}» удалён.");
    }

    /// <summary>Переименовать факт.</summary>
    public static Decision RenameBackground(VampireCharacter draft, string oldName, string newName)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
            return Decision.Fail(Failure.InvalidName, "Имя факта не указано.");
        if (draft.Backgrounds == null || !draft.Backgrounds.TryGetValue(oldName.Trim(), out var rank))
            return Decision.Fail(Failure.BackgroundNotFound, $"Факт «{oldName}» не найден.");
        if (IsGenerationBackground(oldName) || IsGenerationBackground(newName))
            return Decision.Fail(Failure.GenerationBackgroundLocked,
                $"Факт «{VampireAdvantagesCatalog.GenerationBackgroundName}» управляется полем «Поколение» и не переименовывается.");
        var newTrim = newName.Trim();
        // Если пользователь ввёл стандартный фон с другим регистром
        // («союзники» / «Союзники»), подставляем каноническое написание из каталога.
        // Свободные имена (произвольные факты Каитифа) — Capitalize первой буквы.
        var normalizedNew = VampireParameterCatalog.NormalizeBackground(newTrim)
            ?? CapitalizeFirst(newTrim);
        if (draft.Backgrounds.ContainsKey(normalizedNew) && normalizedNew != oldName.Trim())
            return Decision.Fail(Failure.BackgroundAlreadyExists,
                $"Факт «{normalizedNew}» уже есть.");
        draft.Backgrounds.Remove(oldName.Trim());
        draft.Backgrounds[normalizedNew] = rank;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Background rename '{oldName}'→'{normalizedNew}' (kept rank {rank}) for {draft.PlayerName}#{draft.PlayerId}");
        return Decision.Ok($"«{oldName}» → «{normalizedNew}».");
    }

    /// <summary>Поднять ранг факта на 1.</summary>
    public static Decision IncrementBackground(VampireCharacter draft, string name)
  {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя факта не указано.");
        var trimmed = name.Trim();
        if (IsGenerationBackground(trimmed))
            return Decision.Fail(Failure.GenerationBackgroundLocked,
                $"Ранг факта «{VampireAdvantagesCatalog.GenerationBackgroundName}» определяется поколением.");
        if (draft.Backgrounds == null || !draft.Backgrounds.TryGetValue(trimmed, out var rank))
            return Decision.Fail(Failure.BackgroundNotFound, $"Факт «{trimmed}» не найден.");
        if (rank + 1 > VampireAdvantagesCatalog.PerFieldCap)
            return Decision.Fail(Failure.AboveCap,
                $"Факт «{trimmed}» уже на максимуме {VampireAdvantagesCatalog.PerFieldCap}.");
        if (TotalBackgroundSpent(draft) + 1 > VampireAdvantagesCatalog.BackgroundPool)
            return Decision.Fail(Failure.PoolExhausted,
                $"Пул фактов ({VampireAdvantagesCatalog.BackgroundPool}) уже исчерпан.");

        draft.Backgrounds[trimmed] = rank + 1;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Background ++ '{trimmed}' {rank}→{rank + 1} for {draft.PlayerName}#{draft.PlayerId} spent={TotalBackgroundSpent(draft)}/{VampireAdvantagesCatalog.BackgroundPool}");
        return Decision.Ok($"Факт «{trimmed}» → ранг {rank + 1}.");
    }

    /// <summary>Опустить ранг факта на 1 (не ниже 1).</summary>
    public static Decision DecrementBackground(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (string.IsNullOrWhiteSpace(name))
            return Decision.Fail(Failure.InvalidName, "Имя факта не указано.");
        var trimmed = name.Trim();
        if (IsGenerationBackground(trimmed))
            return Decision.Fail(Failure.GenerationBackgroundLocked,
                $"Ранг факта «{VampireAdvantagesCatalog.GenerationBackgroundName}» определяется поколением.");
        if (draft.Backgrounds == null || !draft.Backgrounds.TryGetValue(trimmed, out var rank))
            return Decision.Fail(Failure.BackgroundNotFound, $"Факт «{trimmed}» не найден.");
        if (rank <= 1)
            return Decision.Fail(Failure.BelowMin,
                "Удалить факт с рангом 1 можно только через «Удалить».");
        draft.Backgrounds[trimmed] = rank - 1;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Background -- '{trimmed}' {rank}→{rank - 1} for {draft.PlayerName}#{draft.PlayerId} spent={TotalBackgroundSpent(draft)}/{VampireAdvantagesCatalog.BackgroundPool}");
        return Decision.Ok($"Факт «{trimmed}» → ранг {rank - 1}.");
    }

    // ═══ Добродетели ════════════════════════════════════════════════

    /// <summary>Заполнить базу 1/1/1 если ещё нет ни одной добродетели.</summary>
    public static Decision SeedVirtues(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (draft.Virtues == null) draft.Virtues = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!draft.Virtues.ContainsKey(VampireParameterCatalog.VirtueConscience))
            draft.Virtues[VampireParameterCatalog.VirtueConscience] = VampireAdvantagesCatalog.VirtueBaseConscience;
        if (!draft.Virtues.ContainsKey(VampireParameterCatalog.VirtueSelfControl))
            draft.Virtues[VampireParameterCatalog.VirtueSelfControl] = VampireAdvantagesCatalog.VirtueBaseSelfControl;
        if (!draft.Virtues.ContainsKey(VampireParameterCatalog.VirtueCourage))
            draft.Virtues[VampireParameterCatalog.VirtueCourage] = VampireAdvantagesCatalog.VirtueBaseCourage;
        return Decision.Ok("База добродетелей 1/1/1 установлена.");
    }

    /// <summary>Получить значение добродетели (с авто-посевом базы 1).</summary>
    public static int GetVirtueValue(VampireCharacter draft, string name)
    {
        if (draft == null || string.IsNullOrEmpty(name)) return 0;
        if (draft.Virtues == null || !draft.Virtues.TryGetValue(name, out var v))
            return VampireAdvantagesCatalog.MinVirtue;
        return Math.Max(VampireAdvantagesCatalog.MinVirtue, v);
    }

    /// <summary>Потрачено очков сверх базы (1/1/1) — то, что игрок добавил из пула.</summary>
    public static int TotalVirtueSpent(VampireCharacter draft)
    {
        int sum = 0;
        foreach (var name in VampireParameterCatalog.Virtues)
            sum += Math.Max(0, GetVirtueValue(draft, name) - VampireAdvantagesCatalog.MinVirtue);
        return sum;
    }

    /// <summary>Остаток пула добродетелей.</summary>
    public static int RemainingVirtuePool(VampireCharacter draft)
        => Math.Max(0, VampireAdvantagesCatalog.VirtuePool - TotalVirtueSpent(draft));

    /// <summary>Завершён ли Шаг 4.3.</summary>
    public static bool IsVirtuesComplete(VampireCharacter draft)
        => TotalVirtueSpent(draft) == VampireAdvantagesCatalog.VirtuePool;

    /// <summary>Поднять добродетель на 1.</summary>
    public static Decision IncrementVirtue(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (!VampireParameterCatalog.Virtues.Contains(name))
            return Decision.Fail(Failure.UnknownField,
                $"«{name}» — не базовая добродетель VtM V20. " +
                $"Допустимо: {string.Join(", ", VampireParameterCatalog.Virtues)}.");
        SeedVirtues(draft);
        var current = draft.Virtues[name];
        if (current + 1 > VampireAdvantagesCatalog.PerFieldCap)
            return Decision.Fail(Failure.AboveCap,
                $"Добродетель «{name}» уже на максимуме {VampireAdvantagesCatalog.PerFieldCap}.");
        if (TotalVirtueSpent(draft) + 1 > VampireAdvantagesCatalog.VirtuePool)
            return Decision.Fail(Failure.PoolExhausted,
                $"Пул добродетелей ({VampireAdvantagesCatalog.VirtuePool}) уже исчерпан.");

        draft.Virtues[name] = current + 1;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Virtue ++ '{name}' {current}→{current + 1} for {draft.PlayerName}#{draft.PlayerId} spent={TotalVirtueSpent(draft)}/{VampireAdvantagesCatalog.VirtuePool}");
        return Decision.Ok($"«{name}» → {current + 1}.");
    }

    /// <summary>Опустить добродетель на 1 (не ниже 1 — база).</summary>
    public static Decision DecrementVirtue(VampireCharacter draft, string name)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        if (!VampireParameterCatalog.Virtues.Contains(name))
            return Decision.Fail(Failure.UnknownField, $"«{name}» — не базовая добродетель VtM V20.");
        SeedVirtues(draft);
        var current = draft.Virtues[name];
        if (current <= VampireAdvantagesCatalog.MinVirtue)
            return Decision.Fail(Failure.BelowMin,
                $"«{name}» уже на базе {VampireAdvantagesCatalog.MinVirtue}.");
        draft.Virtues[name] = current - 1;
        BotLogger.Info(LogCategory.VtM,
            $"[Wizard] Virtue -- '{name}' {current}→{current - 1} for {draft.PlayerName}#{draft.PlayerId} spent={TotalVirtueSpent(draft)}/{VampireAdvantagesCatalog.VirtuePool}");
        return Decision.Ok($"«{name}» → {current - 1}.");
    }

    // ═══ Сброс ════════════════════════════════════════════════════════

    /// <summary>Сбросить прогресс Шага 4 (клан и Generation сохраняются).</summary>
    public static Decision ResetProgress(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        draft.Disciplines = new Dictionary<string, int>(StringComparer.Ordinal);
        draft.Backgrounds = new Dictionary<string, int>(StringComparer.Ordinal);
        // Авт-факт «Поколение» восстанавливается: он определяется геном, а не игроком.
        SyncGenerationBackground(draft);
        // Каитиф: полный сброс — очищаем также скрытые слоты и маппинг
        // переименований, чтобы можно было начать распределение заново.
        if (VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
        {
            draft.CaitiffHiddenCatalogSlots = new HashSet<string>(StringComparer.Ordinal);
            draft.CaitiffDisciplineRenames = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        ResetVirtues(draft);
        return Decision.Ok("Прогресс Шага 4 сброшен.");
    }

    /// <summary>Сбросить только дисциплины (Шаг 4.1). Клановые слоты Каитифа остаются, значения = 0.</summary>
    /// <remarks>
    /// Для Каитифа дополнительно очищаем <c>CaitiffHiddenCatalogSlots</c> и
    /// <c>CaitiffDisciplineRenames</c>, чтобы после сброса все три каталожных
    /// слота «Дисциплина 1/2/3» снова были доступны для переименования.
    /// Раньше скрытые слоты оставались скрытыми — игрок не мог начать сначала.
    /// </remarks>
    public static Decision ResetDisciplines(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        // Если клан не Каитиф — обнуляем все значения, ключи оставляем
        // (для не-Каитиф ключи выставляются заново при следующем рендере).
        if (draft.Disciplines == null)
        {
            draft.Disciplines = new Dictionary<string, int>(StringComparer.Ordinal);
        }
        else
        {
            foreach (var key in draft.Disciplines.Keys.ToList())
            {
                draft.Disciplines[key] = 0;
            }
        }
        // Для Каитифа: возвращаем скрытые слоты и маппинг переименований.
        // Это позволяет игроку начать распределение дисциплин заново.
        if (VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
        {
            draft.CaitiffHiddenCatalogSlots = new HashSet<string>(StringComparer.Ordinal);
            draft.CaitiffDisciplineRenames = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        return Decision.Ok("Дисциплины сброшены (значения = 0).");
    }

    /// <summary>Сбросить только факты биографии (Шаг 4.2). Удаляет все добавленные факты.</summary>
    public static Decision ResetBackgrounds(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        draft.Backgrounds = new Dictionary<string, int>(StringComparer.Ordinal);
        // Авт-факт «Поколение» восстанавливается: он определяется геном, а не игроком.
        SyncGenerationBackground(draft);
        return Decision.Ok("Факты биографии сброшены.");
    }

    /// <summary>Сбросить только добродетели (Шаг 4.3) к базовому состоянию 1/1/1.</summary>
    public static Decision ResetVirtues(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        // SeedVirtues не перезаписывает уже засеянные ключи, поэтому здесь ставим значения принудительно.
        if (draft.Virtues == null) draft.Virtues = new Dictionary<string, int>(StringComparer.Ordinal);
        draft.Virtues[VampireParameterCatalog.VirtueConscience]  = VampireAdvantagesCatalog.VirtueBaseConscience;
        draft.Virtues[VampireParameterCatalog.VirtueSelfControl] = VampireAdvantagesCatalog.VirtueBaseSelfControl;
        draft.Virtues[VampireParameterCatalog.VirtueCourage]      = VampireAdvantagesCatalog.VirtueBaseCourage;
        return Decision.Ok("Добродетели сброшены к 1/1/1.");
    }

    /// <summary>Сбросить вообще всё (для команды «Сбросить всё» — возврат к Шагу 4).</summary>
    public static Decision ResetAll(VampireCharacter draft)
    {
        if (draft == null) throw new ArgumentNullException(nameof(draft));
        ResetProgress(draft);
        return Decision.Ok("Преимущества сброшены.");
    }

    // ═══ Статус-сообщения ════════════════════════════════════════════

    /// <summary>Шаг 4.1 — Дисциплины.</summary>
    public static string BuildDisciplinesStatusMessage(VampireCharacter draft)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"**Шаг 4.1 — Дисциплины** (распределите " +
                      $"{VampireAdvantagesCatalog.DisciplinePool} пункта преимуществ; максимум {VampireAdvantagesCatalog.PerFieldCap}):");
        if (draft == null || string.IsNullOrEmpty(draft.Clan))
        {
            sb.AppendLine("_Сначала выберите клан на Шаге 1._");
            return sb.ToString();
        }

        var slots = Slots(draft);
        sb.AppendLine($"Клан: **{draft.Clan}** {(VampireAdvantagesCatalog.IsCaitiff(draft.Clan) ? "(Каитиф — свободный ввод)" : "")}");
        // Для Каитифа показываем ВСЕ три каталожных слота в фиксированном порядке.
        // Переименованный слот (например, "Дисциплина 1" → "Воздействие") отображается
        // под НОВЫМ именем со своим значением; непереименованные — как пустые заглушки.
        // Маппинг oldName → newName хранится в CaitiffDisciplineRenames (заполняется
        // при RenameCaitiffDiscipline). Раньше при первом же переименовании
        // «Дисциплина 2/3» исчезали из статуса, что вводило игрока в заблуждение.
        if (VampireAdvantagesCatalog.IsCaitiff(draft.Clan))
        {
            var hidden = draft.CaitiffHiddenCatalogSlots;
            var renames = draft.CaitiffDisciplineRenames;
            foreach (var slotName in slots)
            {
                // Строим обратный маппинг newName → oldName — для отображения
                // переименованного слота под НОВЫМ именем в цикле по EffectiveDisciplineSlots.
                // Без этого условие ниже не находило бы переименование, потому что
                // hidden/renames хранят oldName ("Дисциплина 1"), а slotName здесь — уже
                // новое имя ("Воздействие"). Это и был баг "● не закрашиваются для
                // переименованных дисциплин Каитифа".
                string? oldNameForThis = null;
                if (renames != null)
                {
                    foreach (var kv in renames)
                    {
                        if (kv.Value == slotName) { oldNameForThis = kv.Key; break; }
                    }
                }
                bool isRenamed = hidden != null && oldNameForThis != null && hidden.Contains(oldNameForThis);
                                if (isRenamed)
                                {
                                    // Используем GetDisciplineValue — учитывает и Шаг 4.1 (Disciplines),
                                    // и Шаг 5 (FreebieDisciplines). Раньше читалось напрямую из
                                    // draft.Disciplines[slotName], и при наличии freebie-добавки
                                    // дот-строка не досчитывала одну закрашенную точку
                                    // (SelectMenu брал объединённое значение, статус-текст — нет).
                                    int v = VampireAdvantagesResolver.GetDisciplineValue(draft, slotName);
                                    sb.Append("`").Append(PadRight(slotName, NameColumnWidth))
                                      .Append("` ").AppendLine(Dots(v, VampireAdvantagesCatalog.PerFieldCap));
                                }
                else
                {
                    // Непереименованный каталожный слот — пустая заглушка.
                    sb.Append("`").Append(PadRight(slotName, NameColumnWidth))
                      .Append("` ").AppendLine(Dots(0, VampireAdvantagesCatalog.PerFieldCap));
                }
            }
        }
        else
        {
            foreach (var s in slots)
            {
                int v = GetDisciplineValue(draft, s);
                sb.Append("`").Append(PadRight(s, NameColumnWidth))
                  .Append("` ").AppendLine(Dots(v, VampireAdvantagesCatalog.PerFieldCap));
            }
        }
        sb.Append("Распределено: **").Append(TotalDisciplineSpent(draft))
          .Append("** / **").Append(VampireAdvantagesCatalog.DisciplinePool).AppendLine("**");
        return sb.ToString();
    }

    /// <summary>Шаг 4.2 — Факты биографии.</summary>
    public static string BuildBackgroundsStatusMessage(VampireCharacter draft)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"**Шаг 4.2 — Факты биографии** " +
                      $"(распределите {VampireAdvantagesCatalog.BackgroundPool} пунктов; максимум {VampireAdvantagesCatalog.PerFieldCap}):");
        // draft?.Backgrounds != null — допустимо null-персонаж: метод вернёт
        // «—» и пустое распределение, а TotalBackgroundSpent(null) == 0.
        if (draft?.Backgrounds is { Count: > 0 } bg)
        {
            foreach (var kv in bg)
            {
                int rank = Math.Max(1, kv.Value);
                // Авт-факт «Поколение» помечаем: он задаётся поколением (Шаг 1), пул расходует.
                var mark = VampireAdvantagesResolver.IsGenerationBackground(kv.Key) ? " *(авто — Шаг 1)*" : "";
                sb.Append("• ").Append(kv.Key).Append(' ').Append(Dots(rank, VampireAdvantagesCatalog.PerFieldCap)).Append(mark).AppendLine();
            }
        }
        else
        {
            sb.AppendLine("`—`");
        }
        sb.Append("Распределено: **").Append(TotalBackgroundSpent(draft!))
          .Append("** / **").Append(VampireAdvantagesCatalog.BackgroundPool).AppendLine("**");
        return sb.ToString();
    }

    /// <summary>Шаг 4.3 — Добродетели.</summary>
    public static string BuildVirtuesStatusMessage(VampireCharacter draft)
    {
        SeedVirtues(draft);
        var sb = new StringBuilder();
        sb.AppendLine($"**Шаг 4.3 — Добродетели** " +
                      $"(база 1/1/1, пул {VampireAdvantagesCatalog.VirtuePool} сверху, максимум {VampireAdvantagesCatalog.PerFieldCap}):");
        foreach (var v in VampireParameterCatalog.Virtues)
        {
            int value = GetVirtueValue(draft, v);
            sb.Append("`").Append(PadRight(v, NameColumnWidth)).Append("` ").AppendLine(Dots(value, VampireAdvantagesCatalog.PerFieldCap));
        }
        sb.Append("Распределено сверху: **").Append(TotalVirtueSpent(draft))
          .Append("** / **").Append(VampireAdvantagesCatalog.VirtuePool).AppendLine("**");
        sb.AppendLine($"Человечность = Совесть + Самоконтроль = " +
                      $"{GetVirtueValue(draft, VampireParameterCatalog.VirtueConscience) + GetVirtueValue(draft, VampireParameterCatalog.VirtueSelfControl)}");
        sb.Append("Воля = Смелость = **").Append(GetVirtueValue(draft, VampireParameterCatalog.VirtueCourage)).AppendLine("**");
        return sb.ToString();
    }

    // ═══ Внутренние хелперы ══════════════════════════════════════════

    /// <summary>
    /// Ширина столбца имён в статус-сообщениях (в символах). 15 — достаточно для
    /// «Стремительность» (15 кириллических символов) без обрезки.
    /// </summary>
    private const int NameColumnWidth = 15;

    private static string PadRight(string s, int total)
    {
        if (s == null) return new string(' ', total);
        // Поддержка UTF-8 по визуальной ширине — НЕ идеальна без пересчёта глифов,
        // но для 1-столбцовой таблицы в Discord достаточно.
        if (s.Length >= total) return s.Substring(0, total);
        return s + new string(' ', total - s.Length);
    }

    private static string Dots(int filled, int total)
    {
        filled = Math.Clamp(filled, 0, total);
        return new string('●', filled) + new string('○', total - filled);
    }
}
