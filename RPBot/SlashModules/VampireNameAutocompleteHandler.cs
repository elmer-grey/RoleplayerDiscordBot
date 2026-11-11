using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Автодополнение для команды <c>/v_show name</c> (и других
/// <c>/v_*</c>, где нужен поиск по имени персонажа).
/// </summary>
/// <remarks>
/// <para>Discord жёстко ограничивает autocomplete:</para>
/// <list type="bullet">
///   <item>≤ 25 вариантов на ответ.</item>
///   <item>≤ 3 секунды на ответ (на самом деле лучше ≤ 500 мс,
///     иначе Discord отрезает или показывает пустой список).</item>
///   <item>Серверная фильтрация по префиксу: если ты прислал «Мария»,
///     а пользователь набрал «дра», Discord её спрячет сам.</item>
///   <item>Вызывается на каждый символ ввода.</item>
/// </list>
/// <para>Поэтому:</para>
/// <list type="bullet">
///   <item>Источник данных — кеш <see cref="VampireStorageCache"/>: hits даются
///     без I/O; единственная загрузка происходит на первом промахе (обычно
///     первый keystroke после старта бота) и делится всеми ждущими.</item>
///   <item>Возвращаем до 25 имён, отсортированных по совпадению префикса
///     (то, что начнётся с ввода, идёт первым).</item>
///   <item>Если autocomplete не помогло — пользователь использует
///     <c>/v_list [prefix]</c>, который показывает полный список.</item>
/// </list>
/// <para>Привязка к <see cref="DiscordSocketClient.AutocompleteExecuted"/> —
/// в <c>Program.cs</c>.</para>
/// </remarks>
public static class VampireNameAutocompleteHandler
{
    /// <summary>Лимит Discord на подсказки в одном автокомплите.</summary>
    private const int DiscordAutocompleteLimit = 25;

    /// <summary>
    /// Поля имён, для которых мы предоставляем автодополнение именами
    /// персонажей текущей гильдии.
    /// <para><c>персонаж</c> — опции <c>/v_stedit</c> и <c>/v_stlist</c> (блоки D/G).</para>
    /// </summary>
    private static readonly string[] NameFields = { "name", "персонаж", "атакующий", "жертва" };

    /// <summary>
    /// Кого показывать в автодополнении имён (решение владельца 2026-11-03):
    /// NPC скрыты от игроков, чтобы не раскрывать сценарные заготовки.
    /// </summary>
    public enum VampireNameNpcFilter
    {
        /// <summary>Игроки без NPC (v_show, v_bind, v_unbind, v_send).</summary>
        PlayersOnly,
        /// <summary>Всё, включая NPC (v_stedit).</summary>
        All,
        /// <summary>Только NPC (v_stlist).</summary>
        NpcOnly,
        /// <summary>
        /// Только вампиры, без смертных (v_diablerie, решение владельца
        /// 2026-11-12: смертные в диаблери не участвуют — выпить можно кровь,
        /// но команду на них не вызывают).
        /// </summary>
        VampiresOnly,
    }

    // Кеш уже собранных списков имён на гильдию. Пересобирается при Bind/Unbind
    // и UpsertAsync через InvalidateGuildCache; между этими событиями — O(1) lookup.
    // Ключ — guildId; три списка (все / игроки / NPC) собираются за один проход.
    private sealed record GuildNames(string[] All, string[] Players, string[] Npc, string[] Vampires);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, GuildNames> _nameCache = new();

    /// <summary>
    /// Сбросить кеш имён для гильдии. Вызывайте после Bind/Unbind/Upsert/Forget,
    /// иначе пользователь увидит устаревший autocomplete (или не увидит нового
    /// персонажа). Безопасно звать из любого потока.
    /// </summary>
    public static void InvalidateGuildCache(ulong guildId)
    {
        _nameCache.TryRemove(guildId, out _);
    }

    /// <summary>
    /// Сбросить весь кеш. Используется в тестах и при полной перезагрузке.
    /// </summary>
    public static void InvalidateAllCaches() => _nameCache.Clear();

    /// <summary>
    /// Команды, для которых поле <c>name</c> означает имя персонажа.
    /// <para>Фильтр NPC: игрокам <c>/v_show</c>, <c>/v_bind</c>, <c>/v_unbind</c>,
    /// <c>/v_send</c> NPC НЕ показываются; <c>/v_stedit</c> — все;
    /// <c>/v_stlist</c> — только NPC.</para>
    /// </summary>
    private static readonly HashSet<string> SupportedCommands = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "v_show",
        "v_bind",
        "v_unbind",
        "v_send",
        "v_stedit",
        "v_stlist",
        "v_diablerie", // мастер-инструмент: опции «атакующий»/«жертва» видят всех
    };

    /// <summary>
    /// Возвращает до 25 подсказок имён персонажей. Async-версия: не блокирует
    /// поток на I/O в <see cref="VampireStorageCache.GetAsync"/>, что раньше
    /// приводило к Discord TimeoutException при медленном диске / блокировке файла.
    /// </summary>
    /// <param name="guildId">ID гильдии, в которой ищем персонажей.</param>
    /// <param name="userInput">То, что пользователь набрал на момент вызова.</param>
    /// <param name="filter">Кого показывать: игроки / всё / только NPC.</param>
    public static async Task<IReadOnlyList<AutocompleteResult>> SuggestAsync(
        ulong guildId, string? userInput,
        VampireNameNpcFilter filter = VampireNameNpcFilter.PlayersOnly,
        VampireStorage? storageOverride = null)
    {
        VampireStorage? storage;
        try
        {
            // Хит кеша — микросекунды без I/O (Lazy уже загружен). Промах — одна
            // асинхронная загрузка JSON: параллельные keystrokes делят ОДИН task
            // (Lazy ExecutionAndPublication), так что 3-секундный лимит Discord
            // не рвётся. Раньше тут была рефлексия с ранним выходом «нет в кеше →
            // пустой список»: после рестарта автокомплит был первым касанием кеша
            // и никогда его не прогревал — молча отдавал 0 подсказок, пока кеш
            // не трогнет какая-нибудь полноценная команда
            // (Cmd.log 2026-10-29 21:05, suggested=0 ×4).
            // storageOverride — для тестов (реальный кеш завязан на DataFolder).
            storage = storageOverride ?? await VampireStorageCache.GetAsync(guildId);
        }
        catch
        {
            return Array.Empty<AutocompleteResult>();
        }
        if (storage == null)
            return Array.Empty<AutocompleteResult>();

        var input = (userInput ?? string.Empty).Trim();

        // Один раз собрали три списка имён — кладём в per-guild кеш. На следующем
        // keystroke возвращаем готовый массив. Инвалидация — через InvalidateGuildCache
        // из мест, где состав персонажей меняется (Bind/Unbind/Upsert/Forget).
        var entry = _nameCache.GetOrAdd(guildId, _ =>
        {
            var pairs = storage.ListAll()
                .Where(c => !string.IsNullOrWhiteSpace(c.CharacterName))
                .Select(c => (Name: c.CharacterName!, Npc: c.IsNpc, Human: c.IsHuman))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new GuildNames(
                pairs.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                pairs.Where(p => !p.Npc).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                pairs.Where(p => p.Npc).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                pairs.Where(p => !p.Human).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        });

        var names = filter switch
        {
            VampireNameNpcFilter.All => entry.All,
            VampireNameNpcFilter.NpcOnly => entry.Npc,
            VampireNameNpcFilter.VampiresOnly => entry.Vampires,
            _ => entry.Players,
        };

        // Без ввода — возвращаем до 25 имён по алфавиту. Discord по умолчанию
        // фильтрует свой серверный фильтр, но мы и так ограничены 25-ю.
        if (input.Length == 0)
        {
            return names
                .Take(DiscordAutocompleteLimit)
                .Select(n => new AutocompleteResult(n, n))
                .ToList();
        }

        // С вводом — приоритет по префиксу (то, что пользователь ищет),
        // потом всё остальное по алфавиту. Это согласуется с логикой
        // /v_list [prefix] и FindByCharacterNameSubstring.
        var prefixHits = new List<string>(DiscordAutocompleteLimit);
        var otherHits = new List<string>(DiscordAutocompleteLimit);
        foreach (var n in names)
        {
            if (n.StartsWith(input, StringComparison.OrdinalIgnoreCase))
            {
                if (prefixHits.Count < DiscordAutocompleteLimit) prefixHits.Add(n);
            }
            else if (otherHits.Count < DiscordAutocompleteLimit)
            {
                otherHits.Add(n);
            }
            if (prefixHits.Count >= DiscordAutocompleteLimit && otherHits.Count >= DiscordAutocompleteLimit)
                break;
        }
        var ordered = prefixHits.Concat(otherHits).Take(DiscordAutocompleteLimit);
        return ordered.Select(n => new AutocompleteResult(n, n)).ToList();
    }

    /// <summary>
    /// Синхронная обёртка — оставлена для совместимости с уже существующими
    /// вызовами вне Discord AutocompleteExecuted (например, при старте бота).
    /// Внутри Discord-потока НЕ использовать — именно sync-over-async был
    /// причиной TimeoutException (Cmd.log за 2026-09-28).
    /// </summary>
    public static IReadOnlyList<AutocompleteResult> Suggest(
        ulong guildId, string? userInput,
        VampireNameNpcFilter filter = VampireNameNpcFilter.PlayersOnly)
        => SuggestAsync(guildId, userInput, filter).GetAwaiter().GetResult();

    /// <summary>
    /// Подсказки «имя» для /v_stedit: список каталога согласно опции
    /// «поле». Фильтр по вводу с приоритетом префикса, лимит 25.
    /// </summary>
    public static IReadOnlyList<AutocompleteResult> SuggestCatalog(
        string? fieldToken, string? userInput)
    {
        var catalog = (fieldToken ?? "").Trim().ToLowerInvariant() switch
        {
            "атрибут" => VampireParameterCatalog.Physical
                .Concat(VampireParameterCatalog.Social)
                .Concat(VampireParameterCatalog.Mental),
            "навык" => VampireParameterCatalog.Talents
                .Concat(VampireParameterCatalog.Skills)
                .Concat(VampireParameterCatalog.Knowledges),
            "дисциплина" => VampireParameterCatalog.AllDisciplines,
            "достоинство" => VampireMeritsFlawsCatalog.Merits.Select(m => m.Name),
            "изъян" => VampireMeritsFlawsCatalog.Flaws.Select(f => f.Name),
            "совесть" or "самоконтроль" or "смелость" =>
                new[] { VampireParameterCatalog.VirtueConscience,
                        VampireParameterCatalog.VirtueSelfControl,
                        VampireParameterCatalog.VirtueCourage },
            _ => Enumerable.Empty<string>(),
        };

        var input = (userInput ?? "").Trim();
        var ordered = input.Length == 0
            ? catalog.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            : catalog
                .OrderBy(n => n.StartsWith(input, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase);

        return ordered
            .Take(DiscordAutocompleteLimit)
            .Select(n => new AutocompleteResult(n, n))
            .ToList();
    }

    /// <summary>
    /// Полный обработчик события <see cref="DiscordSocketClient.AutocompleteExecuted"/>.
    /// Привязывается из <c>Program.cs</c> в дополнение к
    /// <see cref="VampireRollAutocompleteHandler.HandleAsync"/>.
    /// </summary>
    public static async Task HandleAsync(SocketAutocompleteInteraction interaction)
    {
        var startUtc = DateTime.UtcNow;
        try
        {
            if (interaction == null || interaction.Data == null) return;
            var commandName = interaction.Data.CommandName;
            if (!SupportedCommands.Contains(commandName)) return;

            var focused = interaction.Data.Options.FirstOrDefault(o => o.Focused);
            if (focused == null) return;

            // Ветвь /v_stedit «имя»: подсказки из каталогов согласно опции
            // «поле» (атрибут/навык/дисциплина/достоинство/изъян/добродетели).
            if (commandName.Equals("v_stedit", StringComparison.OrdinalIgnoreCase)
                && focused.Name == "имя")
            {
                var fieldToken = interaction.Data.Options
                    .FirstOrDefault(o => o.Name == "поле")?.Value?.ToString() ?? "";
                var catResults = SuggestCatalog(fieldToken, focused.Value?.ToString());
                await interaction.RespondAsync(catResults);

                var catElapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
                BotLogger.Info(LogCategory.Cmd,
                    $"[Autocomplete:v_stedit_name] OK поле='{fieldToken}' " +
                    $"input='{focused.Value}' suggested={catResults.Count} " +
                    $"elapsed={catElapsed:F0}ms");
                return;
            }

            if (!NameFields.Contains(focused.Name)) return;

            // Кого показываем (решение владельца): игрокам NPC скрыты
            // (v_show/v_bind/v_unbind/v_send); stedit — всё; stlist — только
            // NPC; diablerie — только вампиры (смертные исключены).
            var npcFilter = commandName switch
            {
                "v_stedit" => VampireNameNpcFilter.All,
                "v_diablerie" => VampireNameNpcFilter.VampiresOnly,
                "v_stlist" => VampireNameNpcFilter.NpcOnly,
                _ => VampireNameNpcFilter.PlayersOnly,
            };

            // guildId может быть null в DM, но наши команды серверные —
            // если null, всё равно попробуем, fallback на пустой список.
            ulong guildId = interaction.GuildId ?? 0;
            // Раньше тут был VampireStorageCache.GetAsync(...).GetAwaiter().GetResult()
            // — синхронное ожидание Task'а блокировало поток и приводило к
            // TimeoutException в Discord (3-секундный лимит autocomplete).
            // Теперь настоящий await: если в кеше нет, возвращаем пустой список,
            // а пользователь дойдёт через /v_list.
            var results = await SuggestAsync(guildId, focused.Value?.ToString() ?? "", npcFilter);
            // Discord принимает IResponder, RespondAsync работает.
            await interaction.RespondAsync(results);

            var elapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
            BotLogger.Info(LogCategory.Cmd,
                $"[Autocomplete:v_name] OK cmd={commandName} field={focused.Name} " +
                $"input='{focused.Value}' suggested={results.Count} elapsed={elapsed:F0}ms");
        }
        catch (Exception ex)
        {
            var elapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
            // Autocomplete не должен ронять бота — тихо игнорируем.
            BotLogger.Error(
                LogCategory.Cmd,
                $"[VampireNameAutocomplete] {ex.GetType().Name}: {ex.Message} elapsed={elapsed:F0}ms");
        }
    }

    // ─── Прогрев кеша ────────────────────────────────────────────────
    //
    // Репозиторий-хранилище кешируется в internal static VampireStorageCache
    // (Lazy<Task<>), а его загрузка происходит один раз на гильдию независимо
    // от числа одновременных обращений. Отдельная проверка «есть ли гильдия
    // в кеше» перед вызовом GetAsync не нужна и вредна: она превращает первый
    // после старта автокомплит в вечный пустой ответ.
}
