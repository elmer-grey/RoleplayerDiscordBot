using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.VtM;

namespace RPBot.SlashModules;

/// <summary>
/// Автодополнение для команды <c>/vampire_show name</c> (и других
/// <c>/vampire_*</c>, где нужен поиск по имени персонажа).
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
///   <item>Источник данных — in-memory кеш <see cref="VampireStorageCache"/>,
///     никакого I/O на каждый keystroke.</item>
///   <item>Возвращаем до 25 имён, отсортированных по совпадению префикса
///     (то, что начнётся с ввода, идёт первым).</item>
///   <item>Если autocomplete не помогло — пользователь использует
///     <c>/vampire_list [prefix]</c>, который показывает полный список.</item>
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
    /// <para><c>персонаж</c> — опция <c>/vampire_stedit</c> (блок D).</para>
    /// </summary>
    private static readonly string[] NameFields = { "name", "персонаж" };

    // Кеш уже собранного списка имён на гильдию. Пересобирается при Bind/Unbind
    // и UpsertAsync через InvalidateGuildCache; между этими событиями — O(1) lookup.
    // Ключ — guildId. Значение — снимок имён, отсортированный без учёта регистра.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string[]> _nameCache = new();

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
    /// </summary>
    private static readonly HashSet<string> SupportedCommands = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "vampire_show",
        "vampire_bind",
        "vampire_unbind",
        "vampire_send",
        "vampire_stedit",
    };

    /// <summary>
    /// Возвращает до 25 подсказок имён персонажей. Async-версия: не блокирует
    /// поток на I/O в <see cref="VampireStorageCache.GetAsync"/>, что раньше
    /// приводило к Discord TimeoutException при медленном диске / блокировке файла.
    /// </summary>
    /// <param name="guildId">ID гильдии, в которой ищем персонажей.</param>
    /// <param name="userInput">То, что пользователь набрал на момент вызова.</param>
    public static async Task<IReadOnlyList<AutocompleteResult>> SuggestAsync(ulong guildId, string? userInput)
    {
        // Хранилище может быть ещё не загружено в кеш, но это редкий случай
        // (первый вызов команды после старта бота). В этом случае возвращаем
        // пустой список — пользователь увидит «нет подсказок» и попробует
        // /vampire_list.
        if (!_cacheContainsGuild(guildId))
            return Array.Empty<AutocompleteResult>();

        VampireStorage? storage;
        try
        {
            // Раньше: .GetAwaiter().GetResult() — синхронный wait блокировал
            // пул потоков и приводил к таймаутам. Теперь настоящий async —
            // если I/O случится (промах кеша), он не съест 3-секундный лимит.
            storage = await VampireStorageCache.GetAsync(guildId);
        }
        catch
        {
            return Array.Empty<AutocompleteResult>();
        }
        if (storage == null)
            return Array.Empty<AutocompleteResult>();

        var input = (userInput ?? string.Empty).Trim();

        // Один раз собрали список имён — кладём в per-guild кеш. На следующем
        // keystroke возвращаем готовый массив. Инвалидация — через InvalidateGuildCache
        // из мест, где состав персонажей меняется (Bind/Unbind/Upsert/Forget).
        var names = _nameCache.GetOrAdd(guildId, _ =>
            storage.ListAll()
                .Select(c => c.CharacterName ?? "")
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToArray());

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
        // /vampire_list [prefix] и FindByCharacterNameSubstring.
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
    public static IReadOnlyList<AutocompleteResult> Suggest(ulong guildId, string? userInput)
        => SuggestAsync(guildId, userInput).GetAwaiter().GetResult();

    /// <summary>
    /// Подсказки «имя» для /vampire_stedit: список каталога согласно опции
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

            // Ветвь /vampire_stedit «имя»: подсказки из каталогов согласно опции
            // «поле» (атрибут/навык/дисциплина/достоинство/изъян/добродетели).
            if (commandName.Equals("vampire_stedit", StringComparison.OrdinalIgnoreCase)
                && focused.Name == "имя")
            {
                var fieldToken = interaction.Data.Options
                    .FirstOrDefault(o => o.Name == "поле")?.Value?.ToString() ?? "";
                var catResults = SuggestCatalog(fieldToken, focused.Value?.ToString());
                await interaction.RespondAsync(catResults);

                var catElapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
                BotLogger.Info(LogCategory.Cmd,
                    $"[Autocomplete:vampire_stedit_name] OK поле='{fieldToken}' " +
                    $"input='{focused.Value}' suggested={catResults.Count} " +
                    $"elapsed={catElapsed:F0}ms");
                return;
            }

            if (!NameFields.Contains(focused.Name)) return;

            // guildId может быть null в DM, но наши команды серверные —
            // если null, всё равно попробуем, fallback на пустой список.
            ulong guildId = interaction.GuildId ?? 0;
            // Раньше тут был VampireStorageCache.GetAsync(...).GetAwaiter().GetResult()
            // — синхронное ожидание Task'а блокировало поток и приводило к
            // TimeoutException в Discord (3-секундный лимит autocomplete).
            // Теперь настоящий await: если в кеше нет, возвращаем пустой список,
            // а пользователь дойдёт через /vampire_list.
            var results = await SuggestAsync(guildId, focused.Value?.ToString() ?? "");
            // Discord принимает IResponder, RespondAsync работает.
            await interaction.RespondAsync(results);

            var elapsed = (DateTime.UtcNow - startUtc).TotalMilliseconds;
            BotLogger.Info(LogCategory.Cmd,
                $"[Autocomplete:vampire_name] OK cmd={commandName} field={focused.Name} " +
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

    // ─── Доступ к кешу через рефлексию, чтобы не светить внутренности ──
    //
    // VampireStorageCache — internal static. Прямой доступ из этого
    // файла невозможен (другая сборка). Используем минимальную рефлексию
    // вокруг _byGuild — кеш устроен так:
    //
    //   internal static class VampireStorageCache {
    //       private static readonly Dictionary<ulong, VampireStorage> _byGuild;
    //       public static Task<VampireStorage> GetAsync(ulong) { ... }
    //   }
    //
    // Нам нужен ТОЛЬКО in-memory кеш (без I/O). I/O в GetAsync может
    // подвесить autocomplete дольше 3 сек, поэтому сначала проверяем
    // наличие в кеше через рефлексию, и только потом вызываем GetAsync.

    private static bool _cacheContainsGuild(ulong guildId)
    {
        var cache = _getCacheDict();
        if (cache == null) return false;
        return cache.Contains(guildId);
    }

    private static System.Collections.IDictionary? _getCacheDict()
    {
        // Кеш — internal static. Достаём поле через рефлексию ОДИН раз
        // и кэшируем FieldInfo. Так быстрее, чем дёргать GetField каждый раз.
        var field = _cacheField ??= typeof(VampireStorageCache).GetField(
            "_byGuild",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        return field?.GetValue(null) as System.Collections.IDictionary;
    }

    private static System.Reflection.FieldInfo? _cacheField;
}
