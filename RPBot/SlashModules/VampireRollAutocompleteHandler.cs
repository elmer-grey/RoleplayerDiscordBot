using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Обработчик автокомплита для VtM slash-команд.
/// <para>Discord жёстко ограничивает <c>SlashCommandOptionBuilder.Choices</c> до 25 элементов,
/// поэтому все текстовые опции зарегистрированы с <c>WithAutocomplete(true)</c> и подсказки
/// отдаются динамически через этот обработчик.</para>
/// <para>Обслуживает команды:
/// <list type="bullet">
///   <item><c>/v_roll</c> — поля «характеристика», «навык», «дисциплина».</item>
///   <item><c>/v_damage</c> — поля «манёвр», «оружие».</item>
///   <item><c>/v_maneuver</c> — поле <c>name</c>.</item>
///   <item><c>/v_weapon</c> — поле <c>name</c>.</item>
///   <item><c>/v_armor</c> — поле <c>name</c>.</item>
///   <item><c>/v_stroll</c> — опция «пресет» (имена из файла гильдии).</item>
/// </list>
/// </para>
/// <para>Подключение: <c>Program.cs</c> подписывается на
/// <c>DiscordSocketClient.AutocompleteExecuted</c> и делегирует событие сюда.</para>
/// </summary>
public static class VampireRollAutocompleteHandler
{
    /// <summary>Жёсткий лимит Discord на подсказки в одном автокомплите.</summary>
    private const int DiscordAutocompleteLimit = 25;

    /// <summary>
    /// Вернуть до 25 подсказок для текущего поля.
    /// </summary>
    /// <remarks>
    /// Для большинства полей возвращаются обычные <see cref="AutocompleteResult"/>
    /// с одинаковыми name/value. Для справкичных команд (<c>/v_maneuver</c>,
    /// <c>/v_weapon</c>, <c>/v_armor</c>) возвращаются пары
    /// (label = русское название, value = slug), потому что обработчики команд
    /// ищут записи по <c>Key</c> (см. <see cref="VampireManeuverCatalog.FindMelee"/>
    /// и т. п.), а пользователь видит в подсказках человекочитаемое имя.
    /// </remarks>
    /// <param name="disciplineChoices">
    /// Изученные дисциплины активного чарника (имя → макс. уровень). <c>null</c> — активного
    /// чарника нет: подсказок дисциплин не будет (предлагать только реально
    /// изученные дисциплины — требование владельца 2026-10-20).
    /// </param>
    /// <param name="abilityChoices">
    /// Навыки активного чарника с хотя бы одной точкой. <c>null</c>/пусто — подсказок
    /// навыков не будет (предлагать ненакачанное нельзя — требование владельца
    /// 2026-10-20).
    /// </param>
    public static IReadOnlyList<AutocompleteResult> Suggest(
        string commandName,
        string focusedOption,
        string userInput,
        IReadOnlyList<KeyValuePair<string, int>>? disciplineChoices = null,
        IReadOnlyList<string>? abilityChoices = null)
    {
        var candidates = BuildCandidates(commandName, focusedOption, disciplineChoices, abilityChoices);
        if (candidates == null) return Array.Empty<AutocompleteResult>();

        if (string.IsNullOrWhiteSpace(userInput))
        {
            return candidates.Take(DiscordAutocompleteLimit)
                .Select(BuildResult)
                .ToList();
        }

        var lowered = userInput.Trim();
        return candidates
            .Where(c => Matches(c, lowered))
            .Take(DiscordAutocompleteLimit)
            .Select(BuildResult)
            .ToList();
    }

    private static AutocompleteResult BuildResult(ChoiceCandidate c) =>
        new AutocompleteResult(c.Label, c.Value);

    private static bool Matches(ChoiceCandidate c, string lowered)
    {
        // Совпадение по value (slug) — для тех, кто знает точное название ключа.
        if (c.Value.StartsWith(lowered, StringComparison.OrdinalIgnoreCase)) return true;
        // И по label (русскому названию) — для обычного набора из автокомплита.
        if (c.Label.StartsWith(lowered, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Пара «label → value» для подсказки. У большинства полей они совпадают,
    /// у справкичных команд различаются (русское имя → slug).
    /// </summary>
    private sealed record ChoiceCandidate(string Label, string Value);

    /// <summary>
    /// Возвращает список пар (label, value) для указанного поля. Если поле
    /// неизвестно — <c>null</c>.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate>? BuildCandidates(
        string commandName,
        string focusedOption,
        IReadOnlyList<KeyValuePair<string, int>>? disciplineChoices = null,
        IReadOnlyList<string>? abilityChoices = null)
    {
        return (commandName, focusedOption) switch
        {
            ("v_roll", "характеристика") => Wrap(VampireParameterCatalog.Characteristics),
            ("v_roll", "навык") => WrapAbilities(abilityChoices),
            ("v_roll", "специализация") => BuildSpecializationCandidates(),
            ("v_roll", "дисциплина") => WrapDisciplines(disciplineChoices),
            ("v_roll", "модификатор") => BuildRollModifierCandidates(),
            ("v_roll", "броня") => BuildRollArmorCandidates(),
            ("v_damage", "манёвр") => BuildManeuverCandidates(),
            ("v_damage", "оружие") => BuildWeaponCandidates(),
            ("v_maneuver", "name") => BuildManeuverCandidates(),
            ("v_weapon", "name") => BuildWeaponCandidates(),
            ("v_armor", "name") => BuildArmorCandidates(),
            ("v_soak", "броня") => BuildArmorCandidates(),
            _ => null,
        };
    }

    /// <summary>
    /// Подсказки для поля «специализация» в <c>/v_roll</c>. Логика:
    /// <list type="number">
    ///   <item>Если игрок уже выбрал «навык» — вернуть только его специализации
    ///         активного листа (фильтр по ключу <c>Specializations</c>).</item>
    ///   <item>Иначе, если выбрана «характеристика» — специализации этой характеристики.</item>
    ///   <item>Если параметр ещё не выбран — ПУСТОЙ список (п.8 фидбека 2026-10-24:
    ///         автокомплит предлагает только соотносящиеся значения, а не весь лист).</item>
    ///   <item>Если под выбранный параметр специализаций на листе нет — тоже пусто
    ///         (раньше这里 подставлялись все специализации листа — это путало).</item>
    /// </list>
    /// <para>Поле опциональное: без выбора лист сам подставит специализацию
    /// навыка/характеристики броска, поэтому заглушек «(без специализации)»
    /// и «auto» нет (согласовано с владельцем 2026-10-20) — только реальные
    /// значения из листа.</para>
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildSpecializationCandidates()
    {
        var results = new List<ChoiceCandidate>();

        var specs = _currentSpecializations;
        if (specs == null || specs.Count == 0)
            return results;

        var filterByAbility = _currentFocusedAbility;
        var filterByCharacteristic = _currentFocusedCharacteristic;

        // П.8 фидбека: без выбранных характеристики/навыка ничего не подсказываем,
        // чтобы автокомплит предлагал только соотносящиеся значения.
        if (string.IsNullOrWhiteSpace(filterByAbility) &&
            string.IsNullOrWhiteSpace(filterByCharacteristic))
            return results;

        IEnumerable<KeyValuePair<string, string>> filtered = specs;
        if (!string.IsNullOrWhiteSpace(filterByAbility))
            filtered = specs.Where(kv =>
                string.Equals(kv.Key, filterByAbility, StringComparison.OrdinalIgnoreCase));
        else if (!string.IsNullOrWhiteSpace(filterByCharacteristic))
            filtered = specs.Where(kv =>
                string.Equals(kv.Key, filterByCharacteristic, StringComparison.OrdinalIgnoreCase));

        // П.8 фидбека: если под фильтр ничего не подошло — НЕ показываем остальные
        // специализации листа (старый запасной вариант «показать все» удалён):
        // несоотносящееся значение при выборе всё равно будет отклонёно валидацией.
        foreach (var kv in filtered.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var label = $"{kv.Key}: {kv.Value}";
            var value = $"auto:{kv.Key}:{kv.Value}";
            results.Add(new ChoiceCandidate(Truncate(label, 100), value));
        }
        return results;
    }

    /// <summary>
    /// Текущий список специализаций активного чарника (заполняется перед
    /// вызовом <see cref="Suggest"/> в <see cref="HandleAsync"/>).
    /// <c>null</c> — активного чарника нет.
    /// </summary>
    private static IReadOnlyList<KeyValuePair<string, string>>? _currentSpecializations;

    /// <summary>Имя выбранной характеристики (для фильтра подсказок).</summary>
    private static string? _currentFocusedCharacteristic;

    /// <summary>Имя выбранного навыка (для фильтра подсказок).</summary>
    private static string? _currentFocusedAbility;

    /// <summary>
    /// Усечение строки до <paramref name="max"/> символов (для совместимости
    /// со старыми рантаймами без <c>string[..max]</c>).
    /// </summary>
    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s.Substring(0, max);

    /// <summary>
    /// Подсказки для поля «дисциплина»: ТОЛЬКО реально изученные дисциплины
    /// активного листа (требование владельца 2026-10-20). Каталог здесь не
    /// подмешивается — предлагать неизученное нельзя.
    /// <para>По требованию владельца 2026-11-02: отдельный пункт НЕ «на дисциплину»,
    /// а на каждый изученный уровень 1..N — «Тауматургия (ур. 1)», «Тауматургия (ур. 2)» —
    /// и рядом короткое описание силы этого уровня из каталога дисциплин.
    /// value = «Имя (ур. K)»; уровень K парсится в RollContext.BuildPool и
    /// ограничивает кубики дисциплины в пуле (K ≤ изученного).
    /// Активного чарника нет — подсказок не будет.</para>
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> WrapDisciplines(
        IReadOnlyList<KeyValuePair<string, int>>? disciplineChoices)
    {
        if (disciplineChoices == null || disciplineChoices.Count == 0)
            return Array.Empty<ChoiceCandidate>();

        var results = new List<ChoiceCandidate>();
        foreach (var kv in disciplineChoices.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (kv.Value <= 0) continue; // неизученные не предлагаем (2026-11-02)
            for (var lvl = 1; lvl <= kv.Value; lvl++)
            {
                var value = $"{kv.Key} (ур. {lvl})";
                var hint = TryGetLevelHint(kv.Key, lvl);
                var label = hint == null ? value : $"{value} — {hint}";
                results.Add(new ChoiceCandidate(Truncate(label, 100), Truncate(value, 100)));
            }
        }
        return results;
    }

    /// <summary>
    /// Короткое описание одного уровня дисциплины для пункта автокомплита:
    /// для формулировки «Язык животных — общаться с животными…» берётся часть
    /// до «—»; для прочих («+2 кубика к проверкам Ловкости.») — до первой точки.
    /// </summary>
    private static string? TryGetLevelHint(string disciplineName, int level)
    {
        var entry = VampireHelpDisciplinesCatalog.FindByName(disciplineName);
        if (entry?.Levels == null || !entry.Levels.TryGetValue(level, out var desc)
            || string.IsNullOrWhiteSpace(desc))
            return null;
        desc = desc.Trim();
        var dash = desc.IndexOf('—');
        if (dash > 0) return desc.Substring(0, dash).Trim();
        var dot = desc.IndexOf('.');
        return dot > 0 ? desc.Substring(0, dot).Trim() : desc;
    }

    /// <summary>
    /// Подсказки для поля «навык»: ТОЛЬКО навыки с хотя бы одной точкой
    /// на листе активного чарника (требование владельца 2026-10-20).
    /// Активного чарника нет — подсказок не будет.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> WrapAbilities(
        IReadOnlyList<string>? abilityChoices)
    {
        if (abilityChoices == null || abilityChoices.Count == 0)
            return Array.Empty<ChoiceCandidate>();

        return abilityChoices
            .Select(n => new ChoiceCandidate(n, n))
            .ToList();
    }

    /// <summary>
    /// Подсказки для поля «модификатор»: боевые преимущества каталога с
    /// однозначной механикой (V20 печатные стр. 293–294).
    /// label = русское название с эффектом, value = slug.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildRollModifierCandidates()
    {
        return new List<ChoiceCandidate>
        {
            new("Атака с фланга: +1d10 к пулу", "атака_с_фланга"),
            new("Атака с тыла: +2d10 к пулу", "атака_с_тыла"),
            new("Обездвиженный противник: +2d10 к пулу", "обездвижен_противник"),
            new("Ослеплённый противник: +2d10 к пулу", "ослепленный_противник"),
        };
    }

    /// <summary>
    /// Подсказки для поля «броня» в <c>/v_roll</c>: только столбец
    /// «неудобство» (пул), защита учитывается в /v_soak.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildRollArmorCandidates()
    {
        return VampireManeuverCatalog.Armor
            .Select(a =>
            {
                var effect = a.ComfortModifier != 0
                    ? $"{a.ComfortModifier} к пулу Ловкости"
                    : "без неудобств";
                var label = $"{a.Name}: {effect}";
                return new ChoiceCandidate(Truncate(label, 100), a.Key);
            })
            .ToList();
    }

    /// <summary>
    /// Оборачивает плоский список имён в <see cref="ChoiceCandidate"/>,
    /// где label == value (используется для всех полей, кроме справкичных команд).
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> Wrap(IEnumerable<string> names) =>
        names.Select(n => new ChoiceCandidate(n, n)).ToList();

    /// <summary>
    /// Все манёвры из каталога (ближний + дистанционный бой), отсортированные по имени.
    /// label = русское название, value = slug.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildManeuverCandidates()
    {
        var candidates = new List<ChoiceCandidate>();
        foreach (var m in VampireManeuverCatalog.Melee)
            candidates.Add(new ChoiceCandidate(m.Name, m.Key));
        foreach (var m in VampireManeuverCatalog.Ranged)
            candidates.Add(new ChoiceCandidate(m.Name, m.Key));
        candidates.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return candidates;
    }

    /// <summary>
    /// Всё оружие из каталога, отсортированное по имени. label = русское название,
    /// value = slug.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildWeaponCandidates()
    {
        var candidates = new List<ChoiceCandidate>();
        foreach (var w in VampireManeuverCatalog.MeleeWeapons)
            candidates.Add(new ChoiceCandidate(w.Name, w.Key));
        foreach (var w in VampireManeuverCatalog.RangedWeapons)
            candidates.Add(new ChoiceCandidate(w.Name, w.Key));
        candidates.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return candidates;
    }

    /// <summary>
    /// Все классы брони из каталога, отсортированные по имени. label = русское
    /// название, value = slug.
    /// </summary>
    private static IReadOnlyList<ChoiceCandidate> BuildArmorCandidates()
    {
        var candidates = new List<ChoiceCandidate>();
        foreach (var a in VampireManeuverCatalog.Armor)
            candidates.Add(new ChoiceCandidate(a.Name, a.Key));
        candidates.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return candidates;
    }

    /// <summary>
    /// Полный обработчик события <see cref="DiscordSocketClient.AutocompleteExecuted"/>.
    /// Привязывается из <c>Program.cs</c>.
    /// </summary>
    public static async Task HandleAsync(SocketAutocompleteInteraction interaction)
    {
        var startUtc = DateTime.UtcNow;
        try
        {
            if (interaction?.Data?.CommandName is not (
                "v_roll" or "v_damage" or "v_stroll" or
                "v_maneuver" or "v_weapon" or "v_armor"))
                return; // нас не звали

            var focused = interaction.Data.Options.FirstOrDefault(o => o.Focused);
            if (focused == null) return;

            // Пресеты быстрого броска (/v_stroll, опция «пресет»): имена
            // из файла гильдии. Отдельная ветка, потому что загрузка стор-а
            // асинхронна, а общий конвейер Suggest синхронный.
            if (interaction.Data.CommandName == "v_stroll"
                && focused.Name == "пресет"
                && interaction.GuildId.HasValue)
            {
                var presetStore = new VampireStPresetIndex(interaction.GuildId.Value);
                await presetStore.LoadAsync();
                var lowered = (focused.Value?.ToString() ?? "").Trim();
                var presetResults = presetStore.GetAll().Values
                    .Where(p => lowered.Length == 0
                                || p.Name.StartsWith(lowered, StringComparison.OrdinalIgnoreCase)
                                || p.Name.Contains(lowered, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(DiscordAutocompleteLimit)
                    .Select(p => new AutocompleteResult(p.Name, p.Name))
                    .ToList();
                await interaction.RespondAsync(presetResults);
                return;
            }

            if (interaction.Data.CommandName == "v_stroll")
                return; // другие поля stroll автокомплит не используют

            // Сбрасываем контекст специализаций и заполняем заново —
            // на случай если ранее поле специализации уже запрашивалось.
            _currentSpecializations = null;
            _currentFocusedCharacteristic = null;
            _currentFocusedAbility = null;

            // Если запрашивают дисциплины для /v_roll — попробуем подсмотреть
            // активного чарника и предложить ТОЛЬКО реально изученные им дисциплины.
            IReadOnlyList<KeyValuePair<string, int>>? disciplineChoices = null;
            IReadOnlyList<string>? abilityChoices = null;
            if (interaction.Data.CommandName == "v_roll"
                && interaction.GuildId.HasValue)
            {
                var active = await TryResolveActiveAsync(
                    interaction.GuildId.Value, interaction.User.Id);

                // Для поля «специализация» нужен словарь специализаций листа,
                // плюс значения уже выбранных полей (фильтр подсказок).
                if (focused.Name == "специализация")
                {
                    if (active != null)
                    {
                        var dict = active.Character?.Specializations;
                        if (dict != null && dict.Count > 0)
                            _currentSpecializations = dict.ToList();
                    }
                    _currentFocusedCharacteristic = TryGetOptionString(
                        interaction, "характеристика");
                    _currentFocusedAbility = TryGetOptionString(
                        interaction, "навык");
                }

                // Дисциплины фильтруем только когда запрашивают это поле.
                if (focused.Name == "дисциплина")
                    disciplineChoices = TryResolveActiveDisciplineChoices(active);

                // Навыки: только с хотя бы одной точкой на листе.
                if (focused.Name == "навык")
                    abilityChoices = TryResolveActiveAbilityChoices(active);
            }

            var results = Suggest(
                interaction.Data.CommandName, focused.Name,
                focused.Value?.ToString() ?? "", disciplineChoices, abilityChoices);
            await interaction.RespondAsync(results);

            var elapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
            BotLogger.Info(LogCategory.Cmd,
                $"[Autocomplete:v_roll] OK cmd={interaction.Data.CommandName} " +
                $"field={focused.Name} input='{focused.Value}' " +
                $"suggested={results.Count} elapsed={elapsed:F0}ms");
        }
        catch (Exception ex)
        {
            // Автокомплит не должен ронять бота — просто молча игнорируем.
            var elapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
            BotLogger.Error(
                LogCategory.Cmd,
                $"[Autocomplete:v_roll] {ex.GetType().Name}: {ex.Message} elapsed={elapsed:F0}ms");
        }
    }

    /// <summary>
    /// Попробовать получить активного чарника. <c>null</c> если lookup не
    /// зарегистрирован или персонаж не забинден.
    /// </summary>
    private static async Task<VampireActiveContext?> TryResolveActiveAsync(
        ulong guildId, ulong userId)
    {
        try
        {
            var lookup = RollContext.ActiveCharacterLookup;
            if (lookup == null) return null;
            return await lookup(guildId, userId);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Достать уже выбранное значение опции (не focused) — для фильтрации
    /// подсказок по контексту команды.
    /// </summary>
    private static string? TryGetOptionString(
        SocketAutocompleteInteraction interaction, string optionName)
    {
        var opt = interaction.Data.Options
            .FirstOrDefault(o => string.Equals(o.Name, optionName, StringComparison.OrdinalIgnoreCase));
        return opt?.Value?.ToString();
    }

    /// <summary>
    /// Реально изученные дисциплины активного чарника (имя → уровень,
    /// Шаг 4.1 + freebie). Каитиф-переименования учитываются выборкой слотов.
    /// Неизученные (0 пт) НЕ возвращаются — предложение не изученного
    /// недопустимо (требование владельца 2026-11-02).
    /// <c>null</c> — активного чарника нет (предлагать неизученное нельзя).
    /// </summary>
    private static IReadOnlyList<KeyValuePair<string, int>>? TryResolveActiveDisciplineChoices(
        VampireActiveContext? active)
    {
        var character = active?.Character;
        if (character == null) return null;

        // SelectableDisciplineSlots возвращает реальные ключи листа
        // (для Каитифа — переименованные имена), значение — через GetDisciplineValue.
        var slots = VampireAdvantagesResolver.SelectableDisciplineSlots(character);
        if (slots.Count == 0) return Array.Empty<KeyValuePair<string, int>>();

        return slots
            .Select(name => new KeyValuePair<string, int>(
                name, VampireAdvantagesResolver.GetDisciplineValue(character, name)))
            .Where(kv => kv.Value > 0)
            .ToList();
    }

    /// <summary>
    /// Навыки активного чарника с хотя бы одной точкой (Шаг 3 + freebie),
    /// в порядке каталога таланты → навыки → знания.
    /// <c>null</c> — активного чарника нет (предлагать ненакачанное нельзя).
    /// </summary>
    private static IReadOnlyList<string>? TryResolveActiveAbilityChoices(
        VampireActiveContext? active)
    {
        var character = active?.Character;
        if (character == null) return null;

        return VampireParameterCatalog.Talents
            .Concat(VampireParameterCatalog.Skills)
            .Concat(VampireParameterCatalog.Knowledges)
            .Where(name => character.GetAbilityValue(name) > 0)
            .ToList();
    }
}
