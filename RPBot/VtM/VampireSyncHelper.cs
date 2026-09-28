using System;
using System.Threading.Tasks;

namespace RPBot.VtM;

/// <summary>
/// Глобальная точка входа для «дебаунс-пересинхронизации» VtM-сообщений,
/// доступная из любого handler-класса без зависимости от instance-полей
/// <c>Program</c>.
/// <para>
/// <see cref="Bind"/> вызывается один раз из <c>Program</c> при инициализации
/// Discord-клиента. После этого любой handler-кнопки/модалки может звать
/// <see cref="RequestDebounceAsync"/> после <c>UpsertAsync</c>, чтобы
/// синхронизация листа и открытых DM-блоков произошла один раз (с дебаунсом),
/// а не лавиной отдельных вызовов.</para>
/// </summary>
/// <remarks>
/// Если клиент ещё не создан (<see cref="Bind"/> не вызывался) — методы тихо
/// отваливаются. Сим-блоки остаются источником правды, пересинхронизация
/// произойдёт позже по следующему действию.
/// </remarks>
public static class VampireSyncHelper
{
    private static IDiscordMessageAccessor? _accessor;

    /// <summary>
    /// Привязать актуальный accessor (вызывается из Program при старте).
    /// </summary>
    public static void Bind(IDiscordMessageAccessor accessor)
    {
        _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
    }

    /// <summary>Сбросить привязку (для тестов и при перезапуске клиента).</summary>
    public static void Reset() => _accessor = null;

    /// <summary>
    /// Запланировать debounce-пересинхронизацию для одного чарника.
    /// Безопасно вызывать параллельно из разных handler'ов: одинаковые
    /// <paramref name="characterId"/> сольются в один реальный sync.
    /// </summary>
    public static async Task RequestDebounceAsync(
        ulong guildId, Guid characterId, ulong userId)
    {
        if (characterId == Guid.Empty) return;
        if (_accessor == null) return;

        try
        {
            var storage = await VampireStorageCache.GetAsync(guildId).ConfigureAwait(false);
            var displayIndex = new VampireDisplayIndex(guildId);
            await displayIndex.LoadAsync().ConfigureAwait(false);
            var debouncer = VampireSyncCache.Get(guildId,
                _ => new VampireSyncService(storage, displayIndex, _accessor));
            debouncer.Request(characterId, userId);
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.Discord,
                $"[vtm-debounce-helper] {ex.GetType().Name}: {ex.Message}"); } catch { }
        }
    }

    /// <summary>
    /// Немедленная (без debounce) синхронизация листа и DM-блоков персонажа.
    /// Используется в местах, где игрок ожидает мгновенной обратной связи
    /// (например, кнопки «Сопротивление/Восстановление воли», «+/- здоровье»):
    /// раньше debounce 1.5 сек оставлял впечатление «кнопка нажата — embed не
    /// обновился», и игрок успевал нажать ещё раз и получить дубль блока.
    /// <para>Ошибки сети проглатываются — следующий клик попробует снова.</para>
    /// </summary>
    public static async Task RequestImmediateSyncAsync(
        ulong guildId, Guid characterId, ulong userId)
    {
        if (characterId == Guid.Empty) return;
        if (_accessor == null) return;

        try
        {
            var storage = await VampireStorageCache.GetAsync(guildId).ConfigureAwait(false);
            var displayIndex = new VampireDisplayIndex(guildId);
            await displayIndex.LoadAsync().ConfigureAwait(false);
            var service = new VampireSyncService(storage, displayIndex, _accessor);
            await service.SyncAllAsync(characterId, userId, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try { BotLogger.Warn(LogCategory.Discord,
                $"[vtm-immediate-sync] {ex.GetType().Name}: {ex.Message}"); } catch { }
        }
    }
}
