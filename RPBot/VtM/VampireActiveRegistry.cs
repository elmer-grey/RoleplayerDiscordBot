using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Хранилище активного чарника на каждого игрока, для каждой гильдии.
/// </summary>
/// <remarks>
/// <para>Используется, чтобы бот понимал, по какому именно персонажу делать бросок,
/// если у игрока несколько чарников в одной гильдии. Один игрок → один
/// активный чарник в каждой гильдии (привязка по Discord ID игрока).</para>
///
/// <para><b>Персистенция (L5):</b> реестр сохраняется на диск в файл
/// <c>%LocalAppData%\RPBot\Data\vtm_characters\vtm_active_registry.json</c>.
/// Формат — плоский словарь <c>"guildId:playerId" → characterId</c>.
/// Один файл на весь процесс (реестр пересекает гильдии). Запись атомарна
/// через <see cref="SafeJsonIO.WriteAtomicAsync"/>. При отсутствии файла
/// реестр стартует пустым (миграция не требуется).</para>
/// </remarks>
public sealed class VampireActiveRegistry
{
    private readonly ConcurrentDictionary<ulong, ConcurrentDictionary<ulong, Guid>> _byGuild
        = new();

    // Ключ: "guildId:playerId" → characterId. Дубликат _byGuild для
    // плоской сериализации (не нужно городить вложенный класс).
    private readonly ConcurrentDictionary<string, Guid> _flat = new();

    private readonly SemaphoreSlim _ioGate = new(1, 1);

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string FilePath => Path.Combine(
        BotConfig.GetDataDirectory(),
        "vtm_characters",
        "vtm_active_registry.json");

    private static readonly VampireActiveRegistry _instance = new();
    public static VampireActiveRegistry Instance => _instance;

    private bool _loaded;
    private VampireActiveRegistry() { }

    // Персистентность записи: setter'ы помечают «грязно», флаш-луп сбрасывает на диск
    // раз в секунду. Убирает потерю привязок при падении процесса (раньше SaveAsync
    // был fire-and-forget: упал процесс между Set и записью — привязка потеряна).
    private int _dirty;
    private Task? _flushLoop;
    private CancellationTokenSource? _flushCts;

    private const int FlushPeriodMs = 1000;

    /// <summary>
    /// Запустить фоновый флаш реестра (раз в <see cref="FlushPeriodMs"/> при наличии изменений).
    /// Вызывается при старте бота; идемпотентно — повторный вызов ничего не делает.
    /// </summary>
    public void StartFlushLoop()
    {
        if (_flushLoop != null) return;
        _flushCts = new CancellationTokenSource();
        _flushLoop = Task.Run(() => FlushLoopAsync(_flushCts.Token));
    }

    /// <summary>
    /// Остановить флаш-луп и ДОЖДАТЬСЯ финального флаша. Вызывается на shutdown.
    /// </summary>
    public async Task StopFlushLoopAsync()
    {
        var cts = _flushCts;
        var loop = _flushLoop;
        if (cts == null || loop == null) return;
        _flushCts = null;
        _flushLoop = null;
        cts.Cancel();
        try { await loop.ConfigureAwait(false); } catch { /* луп гасится штатно */ }
        cts.Dispose();
        // Финальный флач всех накопившихся изменений — синхронно под await.
        if (Interlocked.Exchange(ref _dirty, 0) > 0)
            await SaveAsync().ConfigureAwait(false);
    }

    private async Task FlushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(FlushPeriodMs, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            if (Interlocked.Exchange(ref _dirty, 0) > 0)
                await SaveAsync(ct).ConfigureAwait(false);
        }
    }

    private void MarkDirty() => Interlocked.Exchange(ref _dirty, 1);

    /// <summary>Снимок всех записей (для сериализации и тестов).</summary>
    public IReadOnlyDictionary<string, Guid> Snapshot() => new Dictionary<string, Guid>(_flat);

    private static string Key(ulong guildId, ulong playerId) => $"{guildId}:{playerId}";

    /// <summary>
    /// Загрузить реестр с диска (ленивая инициализация).
    /// Безопасен при отсутствии файла.
    /// </summary>
    /// <remarks>
    /// Повторный вызов — no-op (только выставляет <see cref="_loaded"/>).
    /// Это важно: внутренний <see cref="SaveAsync"/> использует lazy-load
    /// при первом обращении из setter'а, и если бы он перезатирал
    /// уже-заполненный реестр пустым файлом, между Set и SaveAsync
    /// пропадали бы только что записанные ключи.
    /// </remarks>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;
        await _ioGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) return; // double-check под gate
            LoadFromDiskIntoFlat();
            _loaded = true;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    private void LoadFromDiskIntoFlat()
    {
        var path = FilePath;
        if (!File.Exists(path)) return;
        try
        {
            var text = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(text, _json);
            if (loaded == null) return;
            foreach (var kv in loaded)
            {
                if (!Guid.TryParse(kv.Value, out var cid)) continue;
                // Перезаливаем только ОТСУТСТВУЮЩИЕ ключи: если что-то уже
                // записали в память до первой загрузки (lazy-load из
                // SaveAsync), диск не должен откатывать свежие значения.
                if (_flat.TryAdd(kv.Key, cid))
                    AddToGuildIndexUnsafe(kv.Key, cid);
            }
        }
        catch
        {
            // Битый файл — оставляем in-memory реестр как есть, чтобы не затереть
            // данные, которые туда успели записать другие потоки до первой загрузки.
        }
    }

    /// <summary>
    /// Получить активный чарник игрока в гильдии. null — если не задан.
    /// </summary>
    public Guid? GetActiveCharacterId(ulong guildId, ulong playerId)
    {
        if (_byGuild.TryGetValue(guildId, out var byPlayer)
            && byPlayer.TryGetValue(playerId, out var charId))
        {
            return charId;
        }
        return null;
    }

    /// <summary>
    /// Установить активный чарник игрока в гильдии.
    /// </summary>
    /// <remarks>
    /// Защита от «призрачных» записей: <paramref name="guildId"/> и
    /// <paramref name="playerId"/> должны быть положительными. Запросы с
    /// нулями (например, fallback из DM-кнопок без GuildId) молча
    /// отбрасываются — иначе в реестре накапливаются пары (0,0) →
    /// (CharacterId), которые потом ломают <see cref="GetLastGuildForPlayer"/>.
    /// </remarks>
    public void SetActiveCharacterId(ulong guildId, ulong playerId, Guid characterId)
    {
        if (guildId == 0 || playerId == 0 || characterId == Guid.Empty) return;
        var key = Key(guildId, playerId);
        var byPlayer = _byGuild.GetOrAdd(guildId, _ => new ConcurrentDictionary<ulong, Guid>());
        byPlayer[playerId] = characterId;
        _flat[key] = characterId;
        MarkDirty();
    }

    /// <summary>
    /// Снять привязку (например, чарник удалён). Игрок без активного — сможет
    /// выбрать заново кнопкой.
    /// </summary>
    public void ClearActiveCharacterId(ulong guildId, ulong playerId)
    {
        if (guildId == 0 || playerId == 0) return;
        if (_byGuild.TryGetValue(guildId, out var byPlayer))
            byPlayer.TryRemove(playerId, out _);
        _flat.TryRemove(Key(guildId, playerId), out _);
        MarkDirty();
    }

    /// <summary>
    /// Снять привязку ко всем чарникам, которые ссылаются на этот id.
    /// Вызывать при удалении персонажа.
    /// </summary>
    public void ClearByCharacterId(ulong guildId, Guid characterId)
    {
        if (!_byGuild.TryGetValue(guildId, out var byPlayer)) return;
        foreach (var kv in byPlayer.ToArray())
        {
            if (kv.Value == characterId)
            {
                    byPlayer.TryRemove(kv.Key, out _);
                _flat.TryRemove(Key(guildId, kv.Key), out _);
            }
        }
        MarkDirty();
    }

    /// <summary>
    /// Найти последнюю гильдию, в которой у игрока есть активный чарник.
    /// Возвращает 0, если у игрока нет активных нигде. Используется в DM,
    /// когда кнопка листа пришла без GuildId (старый customId без поля guild).
    /// </summary>
    /// <remarks>
    /// Детерминированный выбор: возвращаем гильдию с **минимальным** id.
    /// <see cref="ConcurrentDictionary{TKey,TValue}"/> не даёт стабильного
    /// порядка перечисления, поэтому без явной сортировки результат зависел
    /// от того, что первым попалось в итератор — это ломало воспроизводимость
    /// в тестах и приводило к «прыгающим» переключениям в DM.
    /// </remarks>
    public ulong GetLastGuildForPlayer(ulong playerId)
    {
        ulong best = 0;
        foreach (var guildKvp in _byGuild)
        {
            if (!guildKvp.Value.ContainsKey(playerId)) continue;
            if (best == 0 || guildKvp.Key < best) best = guildKvp.Key;
        }
        return best;
    }

    // Внутреннее: вызывается ТОЛЬКО из LoadAsync, когда _ioGate удерживается.
    private void AddToGuildIndexUnsafe(string key, Guid cid)
    {
        var parts = key.Split(':');
        if (parts.Length != 2) return;
        if (!ulong.TryParse(parts[0], out var guildId)) return;
        if (!ulong.TryParse(parts[1], out var playerId)) return;
        var byPlayer = _byGuild.GetOrAdd(guildId, _ => new ConcurrentDictionary<ulong, Guid>());
        byPlayer.TryAdd(playerId, cid);
    }

    /// <summary>
    /// Сохранить реестр на диск атомарно. Best-effort: при ошибке логирует,
    /// но не бросает. Вызывается флаш-лупом (раз в секунду при изменениях),
    /// на shutdown через <see cref="StopFlushLoopAsync"/>, либо напрямую
    /// (тесты, критичные точки).
    /// </summary>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (!_loaded)
        {
            // До первой загрузки ничего не пишем — иначе затопчем
            // существующий файл пустым реестром.
            await LoadAsync(ct).ConfigureAwait(false);
        }
        await _ioGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Сериализуем Guid как строку (без дефисов, чтобы покороче).
            var dto = _flat.ToDictionary(kv => kv.Key, kv => kv.Value.ToString("N"));
            var json = JsonSerializer.Serialize(dto, _json);
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            await SafeJsonIO.WriteAtomicAsync(FilePath, json, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[ActiveRegistry] Не удалось сохранить реестр: {ex.GetType().Name}: {ex.Message}");
            }
            catch { /* ignore */ }
        }
        finally
        {
            _ioGate.Release();
        }
    }
}
