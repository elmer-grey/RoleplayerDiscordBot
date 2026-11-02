using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace RPBot.VtM;

/// <summary>
/// Какой шаг NPC-визарда ждёт текстовый ответ в ЛС (блок G ST-инструментария).
/// </summary>
public enum VampireNpcWizardPrompt
{
    /// <summary>Ничего не ждём: можно выйти из текстового обработчика.</summary>
    None = 0,
    /// <summary>«Имя и клан»: имя, опционально клан, остальное — био.</summary>
    Concept = 1,
    /// <summary>«Характеристики»: список «Имя число».</summary>
    Attributes = 2,
    /// <summary>«Способности»: список «Имя число».</summary>
    Abilities = 3,
    /// <summary>«Дисциплины»: список «Имя число».</summary>
    Disciplines = 4,
    /// <summary>«Достоинства»: список «Название ранг».</summary>
    Merits = 5,
    /// <summary>«Изъяны»: список «Название ранг».</summary>
    Flaws = 6,
    /// <summary>«Состояние»: Воля / Точки воли / Голод / Человечность / Опыт / Здоровье.</summary>
    State = 7,
}

/// <summary>
/// Сессия упрощённого визарда создания NPC (блок G ST-инструментария).
/// </summary>
/// <remarks>
/// <para>Отдельный от игроческого <see cref="VampireWizardSession"/> лёгкий визард:
/// без капов и минимальных порогов — все шаги разблокированы по умолчанию
/// (решение владельца). Значения вводятся текстом в ЛС; навигация — кнопками
/// на меню (<see cref="VampireNpcWizardComponents"/>). Черновик хранится в
/// памяти; при рестарте бота черновик теряется (намеренно — инструмент быстрый).</para>
/// <para>Готовый NPC сохраняется привязанным к игроку НЕТ (PlayerId = 0):
/// его правка доступна /v_stedit, он не публикуется на сервер.</para>
/// </remarks>
public sealed class VampireNpcWizardSession
{
    public ulong GuildId { get; set; }

    public ulong UserId { get; set; }

    /// <summary>DM-канал, в котором открыт визард.</summary>
    public IDMChannel? DmChannel { get; set; }

    /// <summary>Инициатор визарда (для повторного открытия DM после рестарта кэша).</summary>
    public SocketUser? User { get; set; }

    /// <summary>
    /// Открыть DM-канал инициатора (по кэшу или по <see cref="User"/>).
    /// Кэшируется в <see cref="DmChannel"/>.
    /// </summary>
    public async Task<IDMChannel> GetUserChannelAsync()
    {
        if (DmChannel != null) return DmChannel;
        if (User == null)
            throw new InvalidOperationException("Пользователь визарда не сохранён — DM открыть нельзя.");
        var dm = await User.CreateDMChannelAsync();
        DmChannel = dm;
        return dm;
    }

    /// <summary>Id сообщения-меню в DM (edit-in-place при каждом изменении).</summary>
    public ulong MenuMessageId { get; set; }

    /// <summary>Какой ввод текста ждём. None → текстовый хук не активен.</summary>
    public VampireNpcWizardPrompt PendingPrompt { get; set; } = VampireNpcWizardPrompt.None;

    /// <summary>
    /// Режим визарда: false — вампир (по умолчанию), true — смертный человек.
    /// Переключается кнопкой «🚶 Человек / 🧛 Вампир» на меню (решение владельца).
    /// </summary>
    public bool IsHuman { get; set; }

    /// <summary>Черновик персонажа-NPC. PlayerId = 0 — никому не привязан.</summary>
    public VampireCharacter Draft { get; set; }

    /// <summary>Какие поля «Состояния» заданы явно (воля/голод/…) — чтобы
    /// на сохранении подставить дефолты только в нетронутые.</summary>
    public HashSet<string> StateSet { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Замок на правку черновика (кнопки/текст могут прийти одновременно).</summary>
    public object Gate { get; } = new object();

    public VampireNpcWizardSession()
    {
        Draft = new VampireCharacter
        {
            CharacterId = Guid.NewGuid(),
            PlayerId = 0,
            IsNpc = true,
            PlayerName = "",
            Generation = 13,
            Hunger = 1,
        };
    }
}

/// <summary>
/// Реестр активных NPC-визардов. Ключ — (GuildId, UserId); для текстового хука
/// в ЛС используется <see cref="GetByUser"/> (гильдию из DM не узнать).
/// </summary>
public sealed class VampireNpcWizardRegistry
{
    private static readonly VampireNpcWizardRegistry _instance = new();

    /// <summary>Одиночка реестра (по образцу <see cref="VampireWizardRegistry"/>).</summary>
    public static VampireNpcWizardRegistry Instance => _instance;

    private readonly object _lock = new();
    private readonly Dictionary<(ulong GuildId, ulong UserId), VampireNpcWizardSession> _sessions = new();

    public void Set(ulong guildId, ulong userId, VampireNpcWizardSession session)
    {
        lock (_lock) { _sessions[(guildId, userId)] = session; }
    }

    public VampireNpcWizardSession? Get(ulong guildId, ulong userId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue((guildId, userId), out var s) ? s : null;
        }
    }

    /// <summary>
    /// Найти сессию только по пользователю (из ЛС гильдию не узнать).
    /// Если визардов несколько (разные гильдии) — берём последний созданный.
    /// </summary>
    public VampireNpcWizardSession? GetByUser(ulong userId)
    {
        lock (_lock)
        {
            VampireNpcWizardSession? best = null;
            foreach (var s in _sessions.Values)
            {
                if (s.UserId != userId) continue;
                if (best == null || s.CreatedAt > best.CreatedAt) best = s;
            }
            return best;
        }
    }

    public void Remove(ulong guildId, ulong userId)
    {
        lock (_lock) { _sessions.Remove((guildId, userId)); }
    }
}