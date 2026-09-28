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
    /// </summary>
    private static readonly string[] NameFields = { "name" };

    /// <summary>
    /// Команды, для которых поле <c>name</c> означает имя персонажа.
    /// </summary>
    private static readonly HashSet<string> SupportedCommands = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "vampire_show",
        "vampire_bind",
        "vampire_unbind",
        "vampire_send",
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

        var all = storage.ListAll();
        var input = (userInput ?? string.Empty).Trim();

        // Без ввода — возвращаем до 25 имён по алфавиту. Discord по умолчанию
        // фильтрует свой серверный фильтр, но мы и так ограничены 25-ю.
        if (input.Length == 0)
        {
            return all
                .OrderBy(c => c.CharacterName ?? "", StringComparer.OrdinalIgnoreCase)
                .Take(DiscordAutocompleteLimit)
                .Select(c => Result(c))
                .ToList();
        }

        // С вводом — приоритет по префиксу (то, что пользователь ищет),
        // потом всё остальное по алфавиту. Это согласуется с логикой
        // /vampire_list [prefix] и FindByCharacterNameSubstring.
        return all
            .Where(c => !string.IsNullOrEmpty(c.CharacterName))
            .OrderBy(c => c.CharacterName!.StartsWith(input, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(c => c.CharacterName, StringComparer.OrdinalIgnoreCase)
            .Take(DiscordAutocompleteLimit)
            .Select(c => Result(c))
            .ToList();
    }

    /// <summary>
    /// Синхронная обёртка — оставлена для совместимости с уже существующими
    /// вызовами вне Discord AutocompleteExecuted (например, при старте бота).
    /// Внутри Discord-потока НЕ использовать — именно sync-over-async был
    /// причиной TimeoutException (Cmd.log за 2026-09-28).
    /// </summary>
    public static IReadOnlyList<AutocompleteResult> Suggest(ulong guildId, string? userInput)
        => SuggestAsync(guildId, userInput).GetAwaiter().GetResult();

    private static AutocompleteResult Result(VampireCharacter c)
    {
        // Discord режет autocomplete до 100 символов на name.
        // CharacterName в норме короткий, но защитимся на всякий случай.
        var name = c.CharacterName ?? "";
        if (name.Length > 100) name = name[..100];
        return new AutocompleteResult(name, name);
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
