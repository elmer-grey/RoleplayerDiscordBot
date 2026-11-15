using System;
using System.Collections.Concurrent;
using System.Threading;

namespace RPBot.VtM;

/// <summary>
/// Сериализованная очередь «немедленных» пересинхронизаций одного персонажа.
/// </summary>
/// <remarks>
/// Раньше каждый вызов немедленной синхронизации (кнопки воли/здоровья,
/// командные правки) создавал свой <see cref="VampireSyncService"/> и гнал
/// <c>SyncAllAsync</c> вперегонки: при серии кликов синхронизации одного и
/// того же персонажа шли внахлёст, Discord начинал троттлить, сообщения
/// падали с TimeoutException и пересылались раз за разом (лог теста
/// 2026-11-15: «обновляю 3 блок(ов)» каждые 2–6 секунд).
/// <para>
/// Теперь первый запрос занимает слот и исполняет синхронизацию сам;
/// остальные заявки, пришедшие во время прогона, не порождают новых
/// прогонов, а копятся — после завершения исполняется ровно один финальный
/// прон (побеждает последнее состояние файлов персонажа). Заявки, пришедшие
/// в гонке между финальным забором счётчика и освобождением слота,
/// перезапускают воркер (см. finally в
/// <see cref="VampireSyncHelper.RequestImmediateSyncAsync"/>).
/// </para>
/// <para>
/// Логика слота выделена в отдельный класс, чтобы покрыть её юнит-тестами:
/// настоящая сетевая работа остаётся в <see cref="VampireSyncHelper"/>.
/// </para>
/// </remarks>
internal sealed class VampireImmediateSyncQueue
{
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

    public VampireImmediateSyncQueue() { }

    /// <summary>Сколько персонажей сейчас знают историю (диагностика/тесты).</summary>
    public int TrackedCount => _entries.Count;

    /// <summary>
    /// Заявить немедленную синхронизацию персонажа. Возвращает true, если
    /// именно этот запрос занял слот и должен исполнить синхронизацию сам;
    /// false — слот занят, заявка слилась с текущим прогоном (и учтена
    /// в хвосте через <see cref="TakePending"/>).
    /// </summary>
    public bool Request(Guid characterId, ulong userId)
    {
        var entry = _entries.GetOrAdd(characterId, _ => new Entry { UserId = userId });
        entry.UserId = userId;
        if (Interlocked.CompareExchange(ref entry.Running, 1, 0) != 0)
        {
            // Слот занят: заявка уходит в хвост — после завершения текущего
            // прогона она станет одним финальным прогоном, а не отдельным.
            Interlocked.Increment(ref entry.Pending);
            return false;
        }
        return true;
    }

    /// <summary>Сколько заявок скопилось во время прогона (и обнулить счёт).</summary>
    public int TakePending(Guid characterId)
        => Interlocked.Exchange(
            ref _entries.GetOrAdd(characterId, _ => new Entry()).Pending, 0);

    /// <summary>Освободить слот воркера персонажа.</summary>
    public void Release(Guid characterId)
        => Interlocked.Exchange(
            ref _entries.GetOrAdd(characterId, _ => new Entry()).Running, 0);

    internal sealed class Entry
    {
        internal int Running;   // 0/1 — занят ли слот воркера
        internal int Pending;   // заявки, пришедшие во время прогона
        internal ulong UserId;  // чей последний запрос (лог)
    }
}
