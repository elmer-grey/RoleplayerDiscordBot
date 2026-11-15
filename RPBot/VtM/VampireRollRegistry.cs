using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace RPBot.VtM
{
    /// <summary>
    /// Хранилище «последний бросок кубов» по <c>userId</c>.
    /// </summary>
    /// <remarks>
    /// Используется кнопками переброса по воле и повторной попытки:
    ///   • при броске кубов в <c>/v_roll</c> сюда пишется regular/hunger/bundle и messageId;
    ///   • при нажатии на «Переброс 1/2/3» handler читает запись и применяет <see cref="WillpowerReroll"/>;
    ///   • при нажатии на «🔁 Повторить» handler читает запись и применяет <see cref="VampireRepeatReroll"/>;
    ///   • TTL — 1 минута (см. DefaultTtl); при перебросе/повторе запись не удаляется,
    ///     а перезаписывается (раньше удалялась — кнопки после действия отвечали
    ///     «снапшот истёк», фидбек 2026-11-14);
    ///   • маркеры RepeatUsed/RerollUsed (решение владельца 2026-11-15): каждая из
    ///     кнопок «Повторить» и «Переброс за волю» доступна один раз на всю жизнь
    ///     кнопок под сообщением (ролл→повтор→переброс или ролл→переброс→повтор =
    ///     дальше ни одной кнопки действия). При перезаписи маркеры переносятся.
    ///
    /// Класс не зависит от Discord и может быть покрыт юнит-тестами.
    /// </remarks>
    public sealed class VampireRollRegistry
    {
        /// <summary>TTL последнего броска — 1 минута (по согласованию 2026-09-27:
        /// раньше было 15 сек, из-за чего кнопки переброса истекли раньше, чем
        /// игрок успевал выбрать количество кубиков в SelectMenu).</summary>
        public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(1);

        private readonly TimeSpan _ttl;
        private readonly ConcurrentDictionary<ulong, Entry> _byUser = new();

        public VampireRollRegistry() : this(DefaultTtl) { }

        public VampireRollRegistry(TimeSpan ttl)
        {
            if (ttl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ttl), "TTL должен быть > 0.");
            _ttl = ttl;
        }

        /// <summary>
        /// Сохранить результат броска для пользователя.
        /// </summary>
        /// <remarks>
        /// Гибрид V20 + V5: <paramref name="regularDice"/> — обычные кубы,
        /// <paramref name="hungerDice"/> — голодные (V5). Специализация (V20)
        /// удваивает десятки ТОЛЬКО в <paramref name="regularDice"/>.
        /// <paramref name="difficulty"/> — сложность проверки; используется повторной
        /// попыткой (V20 стр. 286: новая сложность = difficulty + 1).
        /// </remarks>
        public void Record(
            ulong userId,
            ulong messageId,
            int[] regularDice,
            int[] hungerDice,
            string? specialization,
            int poolSize,
            int difficulty,
            bool isMessy = false,
            string? checkLine = null,
            bool repeatUsed = false,
            bool rerollUsed = false)
        {
            if (regularDice == null) throw new ArgumentNullException(nameof(regularDice));
            if (hungerDice == null) throw new ArgumentNullException(nameof(hungerDice));
            if (regularDice.Length == 0 && hungerDice.Length == 0)
                throw new ArgumentException("Пул пуст.", nameof(regularDice));
            if (difficulty < 2)
                throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty,
                    "Сложность должна быть ≥ 2.");

            _byUser[userId] = new Entry(
                messageId,
                regularDice,
                hungerDice,
                specialization,
                poolSize,
                difficulty,
                DateTime.UtcNow,
                isMessy,
                checkLine,
                repeatUsed,
                rerollUsed);
        }

        /// <summary>
        /// Прочитать запись, если она существует и не истёк TTL.
        /// </summary>
        /// <returns>true, если запись валидна; иначе <paramref name="entry"/> = null.</returns>
        public bool TryGet(ulong userId, out VampireRollSnapshot? entry)
        {
            entry = null;
            if (!_byUser.TryGetValue(userId, out var raw)) return false;
            if (raw == null) return false;
            if (DateTime.UtcNow - raw.RecordedAt > _ttl)
            {
                _byUser.TryRemove(userId, out _);
                return false;
            }
            entry = new VampireRollSnapshot(
                raw.MessageId,
                raw.RegularDice,
                raw.HungerDice,
                raw.Specialization,
                raw.PoolSize,
                raw.Difficulty,
                raw.RecordedAt,
                raw.CheckLine)
            {
                IsMessy = raw.IsMessy,
                RepeatUsed = raw.RepeatUsed,
                RerollUsed = raw.RerollUsed,
            };
            return true;
        }

        /// <summary>
        /// Удалить запись (после переброса или «Готово»).
        /// </summary>
        public void Forget(ulong userId)
        {
            _byUser.TryRemove(userId, out _);
        }

        /// <summary>Очистить всё (для тестов).</summary>
        public void Clear() => _byUser.Clear();

        /// <summary>Сколько сейчас активных записей (включая просроченные).</summary>
        public int Count => _byUser.Count;

        private sealed class Entry
        {
            public ulong MessageId { get; }
            public int[] RegularDice { get; }
            public int[] HungerDice { get; }
            public string? Specialization { get; }
            public int PoolSize { get; }
            public int Difficulty { get; }
            public DateTime RecordedAt { get; }
            public bool IsMessy { get; }
            public string? CheckLine { get; }

            /// <summary>Повторная попытка уже исполнена: кнопка «Повторить»
            /// больше не предлагается — она доступна один раз на всю жизнь
            /// кнопок под сообщением (решение владельца 2026-11-15).</summary>
            public bool RepeatUsed { get; }

            /// <summary>Переброс за волю уже исполнен: кнопка «Переброс»
            /// больше не предлагается — одна кнопка = одно использование
            /// (решение владельца 2026-11-15).</summary>
            public bool RerollUsed { get; }

            public Entry(ulong messageId, int[] regularDice, int[] hungerDice,
                string? specialization, int poolSize, int difficulty,
                DateTime recordedAt, bool isMessy, string? checkLine = null,
                bool repeatUsed = false, bool rerollUsed = false)
            {
                MessageId = messageId;
                RegularDice = regularDice;
                HungerDice = hungerDice;
                Specialization = specialization;
                PoolSize = poolSize;
                Difficulty = difficulty;
                RecordedAt = recordedAt;
                IsMessy = isMessy;
                CheckLine = checkLine;
                RepeatUsed = repeatUsed;
                RerollUsed = rerollUsed;
            }
        }
    }

    /// <summary>
    /// Снимок последнего броска для переброса по воле и повторной попытки.
    /// </summary>
    /// <remarks>
    /// Гибрид V20+V5: V5-разбиение на regular/hunger + V20-специализация.
    /// Специализация действует только на regular-кубы (не на hunger).
    /// <see cref="Difficulty"/> — сложность исходной проверки; повторная попытка
    /// (V20 стр. 286) вычисляет новую сложность как <c>Difficulty + 1</c>.
    /// </remarks>
    public sealed record VampireRollSnapshot(
        ulong MessageId,
        int[] RegularDice,
        int[] HungerDice,
        string? Specialization,
        int PoolSize,
        int Difficulty,
        DateTime RecordedAt,
        string? CheckLine = null)
    {
        /// <summary>Сколько regular-кубиков доступно для переброса.</summary>
        public int RegularCount => RegularDice?.Length ?? 0;

        /// <summary>Сколько голодных кубиков (не перебрасываются за волю).</summary>
        public int HungerCount => HungerDice?.Length ?? 0;

        /// <summary>
        /// Кровавый ли исходный бросок (🩸 Messy Triumph / Messy Failure)?
        /// Если <c>true</c>, переброс за волю и повторная попытка запрещены —
        /// кровавый исход фиксируется сразу и не пересматривается.
        /// </summary>
        public bool IsMessy { get; init; }

        /// <summary>Повторная попытка уже исполнена: кнопка «Повторить»
        /// при возврате из picker'а («Назад») не предлагается — она доступна
        /// один раз на всю жизнь кнопок под сообщением.</summary>
        public bool RepeatUsed { get; init; }

        /// <summary>Переброс за волю уже исполнен: кнопка «Переброс»
        /// не предлагается — одна кнопка = одно использование.</summary>
        public bool RerollUsed { get; init; }
    }
}