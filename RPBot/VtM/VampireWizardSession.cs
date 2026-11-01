using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;

namespace RPBot.VtM;

/// <summary>
/// Шаги визарда создания персонажа VtM V20.
///
/// <para>Соответствует разделам книги «Vampire: the Masquerade V20», глава 3:</para>
/// <list type="number">
///   <item><see cref="Concept"/> — амплуа, клан, натура, маска (можно пропустить).</item>
///   <item><see cref="Attributes"/> — характеристики 7/5/3.</item>
///   <item><see cref="Abilities"/> — способности 13/9/5.</item>
///   <item><see cref="Advantages"/> — преимущества (дисциплины, факты био, добродетели).</item>
///   <item><see cref="FinishingTouches"/> — последние штрихи (человечность, воля, свободные пункты).</item>
/// </list>
/// </summary>
public enum VampireWizardStep
{
    /// <summary>Шаг 1: концепция (амплуа, клан, натура, маска, описание).</summary>
    Concept = 1,
    /// <summary>Шаг 2: характеристики 7/5/3.</summary>
    Attributes = 2,
    /// <summary>Шаг 3: способности 13/9/5.</summary>
    Abilities = 3,
    /// <summary>Шаг 4: преимущества (дисциплины, факты био, добродетели).</summary>
    Advantages = 4,
    /// <summary>
    /// Шаг 5.1 — выбор Достоинств и Недостатков (Merits/Flaws).
    /// По V20 стр. 91 сумма цен Flaws ≤ 7; Merits — без ограничений.
    /// Сделан отдельным шагом, чтобы итоговый пул Шага 5.2 уже учитывал
    /// +Flaws/−Merits. Идёт ПЕРЕД <see cref="FinishingTouches"/>.
    /// </summary>
    MeritsFlaws = 5,
    /// <summary>Шаг 5.2: последние штрихи (человечность, воля, распределение свободных пунктов, специализации).</summary>
    FinishingTouches = 6,
    /// <summary>Все шаги пройдены, черновик сохранён.</summary>
    Completed = 99,
}

/// <summary>
/// Под-шаги Шага 4 «Преимущества» (3 экрана).
/// </summary>
public enum VampireWizardAdvantagesSubStep
{
    /// <summary>Не в под-шаге (после завершения Шага 4 или до входа в него).</summary>
    None = 0,
    /// <summary>4.1 — Дисциплины.</summary>
    Disciplines = 1,
    /// <summary>4.2 — Факты биографии.</summary>
    Backgrounds = 2,
    /// <summary>4.3 — Добродетели.</summary>
    Virtues = 3,
}

/// <summary>
/// Шаги каскада распределения свободных пунктов на Шаге 5 «Последние штрихи».
/// </summary>
/// <remarks>
/// Шаг 5 имеет 6 категорий (target) и до 30+ полей (Attribute/Ability) — это
/// превышает лимит Discord на 25 опций в одном SelectMenu. Решение — каскад:
/// <list type="number">
///   <item><see cref="None"/> или <see cref="Target"/> — выбор категории (Attribute/Ability/Discipline/Background/Virtue/Humanity/Willpower).</item>
///   <item><see cref="Subgroup"/> — выбор подгруппы (для Attribute: Physical/Social/Mental; для Ability: Talents/Skills/Knowledges; для остальных категорий шаг пропускается).</item>
///   <item><see cref="Field"/> — выбор конкретного поля и знака (+/−).</item>
/// </list>
/// </remarks>
/// <summary>
/// Шаг 5.1 (Merits/Flaws): какой раздел сейчас открыт в каскадном select.
/// Используется для фильтрации второго selectmenu: показываются либо
/// только Достоинства, либо только Недостатки.
/// </summary>
public enum VampireMfKind
{
    /// <summary>Игрок открыл каталог Достоинств.</summary>
    Merit = 1,
    /// <summary>Игрок открыл каталог Недостатков.</summary>
    Flaw = 2,
}

public enum VampireFreebieCascadeStep
{
    /// <summary>Не в каскаде: показываем Step 1 (выбор категории). Начальное состояние.</summary>
    None = 0,
    /// <summary>Показываем Step 1 (выбор категории). Синоним <see cref="None"/> для семантики.</summary>
    Target = 1,
    /// <summary>Показываем Step 2 (выбор подгруппы).</summary>
    Subgroup = 2,
    /// <summary>Показываем Step 3 (выбор поля).</summary>
    Field = 3,
}

/// <summary>
/// Состояние визарда создания персонажа в памяти.
///
/// <para>Сессия живёт, пока игрок проходит визард; при выходе из бота
/// или завершении сессии — удаляется. Уникальный ключ — (GuildId, PlayerId);
/// на каждую гильдию у игрока может быть только один активный визард.</para>
/// </summary>
/// <remarks>
/// <para>Черновик <see cref="Draft"/> обновляется по мере прохождения шагов.
/// На последнем шаге вызывается <c>VampireStorage.CommitDraftAsync</c> для
/// финального сохранения персонажа в JSON-файл гильдии.</para>
/// </remarks>
public sealed class VampireWizardSession
{
    /// <summary>Discord guild ID, в которой запущен визард.</summary>
    public ulong GuildId { get; set; }

    /// <summary>Discord user ID игрока, проходящего визард.</summary>
    public ulong PlayerId { get; set; }

    /// <summary>Discord username игрока (для отображения и для бинда в лист).</summary>
    public string PlayerName { get; set; } = "";

    /// <summary>Текущий шаг визарда.</summary>
    public VampireWizardStep Step { get; set; } = VampireWizardStep.Concept;

    /// <summary>
    /// Под-шаг внутри Шага 4 «Преимущества». Дисциплины / Факты / Добродетели.
    /// Игнорируется на других шагах.
    /// </summary>
    public VampireWizardAdvantagesSubStep AdvantagesSubStep { get; set; } = VampireWizardAdvantagesSubStep.Disciplines;

    /// <summary>Черновик персонажа — обновляется по мере прохождения шагов.</summary>
    public VampireCharacter Draft { get; set; } = new VampireCharacter();

    /// <summary>ID сообщения в DM, в котором визард общается с игроком. Меняется при каждом обновлении UI.</summary>
    public ulong? DmMessageId { get; set; }

    /// <summary>ID канала DM, в котором идёт визард.</summary>
    public ulong DmChannelId { get; set; }

    /// <summary>
    /// ID сообщения с открытой контекстной справкой («ℹ️ Справка») в DM.
    /// null — справка закрыта. Используется для тоггла: повторное нажатие
    /// кнопки закрывает это же сообщение, а не открывает дубликат.
    /// </summary>
    public ulong? StepHelpMessageId { get; set; }

    /// <summary>Шаг, на котором справка была открыта — для авто-закрытия при переходе на другой шаг.</summary>
    public VampireWizardStep StepHelpStep { get; set; } = VampireWizardStep.Concept;

    /// <summary>Подшаг Шага 4, на котором справка была открыта (для авто-закрытия при смене экрана 4.1→4.2→4.3).</summary>
    public VampireWizardAdvantagesSubStep StepHelpSubStep { get; set; } = VampireWizardAdvantagesSubStep.None;

    /// <summary>
    /// Защита от гонки двойного клика «ℹ️ Справка»: <c>true</c>, пока идёт
    /// отправка сообщения справки. Только в памяти (персистится через
    /// <see cref="VampireWizardPersistence"/> поле не имеет смысла после рестарта).
    /// </summary>
    public bool StepHelpSendInProgress { get; set; }

    /// <summary>
    /// Кеш DM-канала (<see cref="IDMChannel"/>) для текущей сессии. Заполняется
    /// лениво при первом обращении и переиспользуется во всех hot paths визарда.
    /// <para>Без кеша каждый обработчик кнопки Шага 1 / 2 / 3 / 4 / 5
    /// заново вызывает <c>CreateDMChannelAsync</c> (200–400 мс на каждый
    /// вызов). На медленном DM-канале или под нагрузкой два подряд таких
    /// вызова могут не уложиться в 3-сек окно Discord — игрок видит
    /// «Приложение не ответило вовремя», хотя реально бот отвечает.</para>
    /// </summary>
    /// <remarks>
    /// Хранится в <c>object?</c> — чтобы сессия оставалась пригодной для
    /// потенциальной сериализации и не тянула в зависимости
    /// <c>Discord.WebSocket</c>. Кастинг в <c>IDMChannel</c> — на месте
    /// использования. Сбрасывается при удалении сессии (вместе с ней).
    /// </remarks>
    public object? DmChannelCache { get; set; }

    /// <summary>
    /// Получить DM-канал пользователя, используя кеш <see cref="DmChannelCache"/>.
    /// Если кеш пустой — открывает новый и сохраняет. Не делает никаких
    /// дополнительных проверок «жив ли канал» — Discord API сам кинет
    /// исключение, если канал закрыт; в этом случае кеш инвалидируется наверху.
    /// </summary>
    public async Task<IDMChannel> GetOrCreateDmChannelAsync(IUser user)
    {
        if (DmChannelCache is IDMChannel cached) return cached;
        var dm = await user.CreateDMChannelAsync();
        DmChannelCache = dm;
        DmChannelId = dm.Id;
        return dm;
    }

    /// <summary>
    /// Поле, которое бот ждёт от игрока следующим текстовым сообщением.
    /// null — никакое поле не запрошено.
    /// </summary>
    public string? PendingField { get; set; }

    /// <summary>
    /// ID ephemeral-сообщения бота с подсказкой «Введите …» (см. <c>AskAndStoreAsync</c>).
    /// Используется для мгновенного удаления, как только игрок ответил текстом и
    /// бот поставил ✅ на user-message — чтобы DM не захламлялся подсказками.
    /// </summary>
    public ulong? PendingAskMessageId { get; set; }

    /// <summary>
    /// ID сообщений бота с ошибками валидации (например, «❌ Неверный клан»),
    /// привязанных к текущему <see cref="PendingField"/>. Хранятся до тех пор,
    /// пока игрок не введёт корректное значение или не нажмёт другую кнопку —
    /// тогда все они удаляются разом, чтобы DM не пух от повторных ошибок.
    /// </summary>
    public List<ulong> PendingErrorMessageIds { get; } = new();

    /// <summary>
    /// Лок-объект для сериализации мутаций <see cref="Draft"/> в пределах одной сессии.
    /// <para>Discord отдаёт interaction'ы последовательно в пределах одного юзера,
    /// но в редких случаях (двойной клик, быстрая прокрутка) два обработчика
    /// могут одновременно трогать <see cref="VampireCharacter"/>, поля которого —
    /// обычные <c>Dictionary</c> (не thread-safe). Без локов возможны
    /// <c>KeyNotFoundException</c> / <c>InvalidOperationException</c> / потерянные
    /// обновления.</para>
    /// <para>Правило: <c>lock (session.Gate)</c> ставим только на короткий
    /// синхронный участок «прочитал draft → изменил → записал». Долгие
    /// <c>await</c>-операции (Discord API) — снаружи лока, иначе залипнет.</para>
    /// </summary>
    public object Gate { get; } = new object();

    /// <summary>
    /// Грязный флаг: <c>true</c>, если сессию нужно записать на диск.
    /// Выставляется через <see cref="MarkDirty"/> после любой мутации
    /// <c>Draft</c> или полей сессии. Сбрасывается в <c>FlushAsync</c>
    /// реестра после успешной записи. Фоновый flush-loop
    /// (<c>VampireWizardFlushLoopAsync</c>) периодически пишет все
    /// грязные сессии; явный вызов <c>FlushIfDirtyAsync</c> после
    /// каждого перехода между шагами гарантирует, что файл
    /// <c>sessions.json</c> всегда отражает актуальное состояние —
    /// даже если игрок не успел нажать следующую кнопку.
    /// </summary>
    public void MarkDirty() => VampireWizardRegistry.Instance.MarkDirty(GuildId, PlayerId);

    /// <summary>Сохранить сессию на диск, если она грязная. Идемпотентно.</summary>
    public async Task FlushIfDirtyAsync(CancellationToken ct = default)
    {
        if (!VampireWizardRegistry.Instance.IsDirty(GuildId, PlayerId)) return;
        await VampireWizardRegistry.Instance.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Шаг 4.1: если задано — бот ждёт новое имя для дисциплины Каитифа.
    /// Хранит старое имя.
    /// </summary>
    public string? PendingDisciplineRename { get; set; }

    /// <summary>
    /// Шаг 4.2: «add» — ждём имя нового факта; иначе — старое имя факта для переименования.
    /// </summary>
    public string? PendingBackgroundOp { get; set; }

    /// <summary>
    /// Шаг 5 (Freebie): true — бот ждёт имя нового факта биографии, который
    /// будет добавлен через <c>AllocateFreebie(Background, field)</c>, а не
    /// через <c>AddBackground</c>. Иначе игрок получал «Пул фактов исчерпан»,
    /// потому что AddBackground проверяет обычный пул Шага 4.2, а не freebie-пул.
    /// </summary>
    public bool PendingFinishingBackgroundName { get; set; }

    /// <summary>Ключ сессии (GuildId, PlayerId).</summary>
    public (ulong Guild, ulong Player) Key => (GuildId, PlayerId);

    /// <summary>
    /// Шаг 2: индекс «страницы» (группы) атрибутов: 0=Физ, 1=Соц, 2=Мент.
    /// По умолчанию 0 (Физ). Сбрасывается только при сбросе прогресса шага.
    /// </summary>
    public int AttrPageIndex { get; set; } = 0;

    /// <summary>
    /// Шаг 2: имя атрибута, который сейчас «выбран» (через SelectMenu) для
    /// редактирования кнопками −/+. null — ничего не выбрано.
    /// </summary>
    public string? AttrSelected { get; set; }

    /// <summary>
    /// Шаг 3: индекс активной группы способностей: 0=Таланты, 1=Навыки, 2=Знания.
    /// По умолчанию 0 (Таланты). Сбрасывается только при сбросе прогресса шага.
    /// </summary>
    public int AbilityGroupIndex { get; set; } = 0;

    /// <summary>
    /// Шаг 3: имя способности в активной группе, которая сейчас «выбрана»
    /// (через SelectMenu) для редактирования кнопками −/+. null — ничего не выбрано.
    /// </summary>
    public string? AbilitySelected { get; set; }

    /// <summary>
    /// Шаг 4.1: имя дисциплины, которая сейчас «выбрана» (через SelectMenu)
    /// для редактирования кнопками − ранг / + ранг. null — ничего не выбрано.
    /// </summary>
    public string? DisciplineSelected { get; set; }

    /// <summary>
    /// Шаг 4.2: имя факта биографии, который сейчас «выбран» (через SelectMenu)
    /// для редактирования кнопками − ранг / + ранг / ✎ переименовать / 🗑 удалить.
    /// null — ничего не выбрано.
    /// </summary>
    public string? BackgroundSelected { get; set; }

    /// <summary>
    /// Шаг 4.3: имя добродетели, которая сейчас «выбрана» (через SelectMenu)
    /// для редактирования кнопками − / +. null — ничего не выбрано.
    /// </summary>
    public string? VirtueSelected { get; set; }

    /// <summary>Шаг 5: текущий шаг каскада распределения свободных пунктов.</summary>
    public VampireFreebieCascadeStep FreebieCascadeStep { get; set; } = VampireFreebieCascadeStep.None;

    /// <summary>Шаг 5: выбранный target (категория свободного пункта). null = не выбран.</summary>
    public VampireFinishingResolver.FreebieTarget? FinishingTarget { get; set; }

    /// <summary>Шаг 5: выбранная подгруппа (например, "Physical" для Attribute, "Talents" для Ability). null = не выбрана.</summary>
    public string? FinishingSubgroup { get; set; }

    /// <summary>Шаг 5.1: ключ выбранного для удаления Достоинства/Недостатка (формат: "merit:Имя" или "flaw:Имя"). null = ничего не выбрано.</summary>
    public string? MfSelectedForRemoval { get; set; }

        /// <summary>Шаг 5.1: какой раздел сейчас открыт (Merit / Flaw / None).
        /// Управляет содержимым каскадного selectmenu каталога. Nullable —
        /// null означает, что игрок ещё не открыл ни один каталог.</summary>
        public VampireMfKind? MfSelectedKind { get; set; }

        /// <summary>
        /// Шаг 5.1 (mfsearch): хеш имени пункта последней открытой карточки поиска
        /// (8 hex-символов SHA-256 вместе с customId кнопки). Кнопка карточки валидна,
        /// пока не открыта другая карточка. <b>Session-only</b>: после рестарта
        /// карточки не восстанавливаются — хеш-проверка «fail-closed».
        /// </summary>
        public string? MfCardHash { get; set; }

        /// <summary>Шаг 5.1 (mfsearch): тип пункта последней карточки («merit»/«flaw»). Session-only.</summary>
        public string? MfCardKind { get; set; }

        /// <summary>Шаг 5.1 (mfsearch): каноническое имя пункта последней карточки. Session-only.</summary>
        public string? MfCardName { get; set; }

        /// <summary>
        /// Флаг «публикация финального листа уже запущена». Защита от
        /// двойного нажатия «💾 Сохранить» (двойной лист в DM). Сбрасывается,
        /// если публикация не началась (нет имени/аватарки — flow уходит
        /// на ввод). <b>Session-only</b>: после рестарта флаг не нужен —
        /// публикация в любом случае не переживает рестарт процесса.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool PublishInProgress { get; set; }

        /// <summary>Шаг 5.1: активный блок каталога ДиН (0-based). Каталог
        /// разбит на блоки по 22 пункта, т.к. лимит Discord SelectMenu — 25 опций.
        /// Навигация «◀ Пред. блок» / «▶ След. блок» меняет это поле.</summary>
        public int MfPage { get; set; }

        /// <summary>
        /// Момент, когда сессия была восстановлена с диска после рестарта бота
        /// (UTC). null — сессия либо ещё не поднималась с диска, либо игрок
        /// уже продолжил работу (сбросится при первом действии).
        /// <para>Используется только для UI-уведомления "Найдена резервная
        /// копия листа". В файл sessions.json НЕ пишется — после рестарта
        /// сессия всё равно считается "свежей" в глазах игрока.</para>
        /// <para><b>Session-only</b>: по дизайну <see cref="JsonIgnoreAttribute"/>
        /// применяется намеренно — флаг теряется при рестарте бота.
        /// Не пытайтесь «починить» это, засунув в персист; иначе
        /// перенесёте «залогированное» состояние восстановления в новый
        /// процесс и получите дубль UI-сообщения.</para>
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? RecoveredAtUtc { get; set; }

        /// <summary>
        /// Момент, когда игрок нажал «Нет» в prompt'е восстановления (UTC).
        /// Используется для отсчёта DeclinedTtl: через 7 дней черновик
        /// удаляется при следующем рестарте бота. Хранится только в памяти —
        /// если бот упадёт в течение этих 7 дней, отсчёт начнётся заново
        /// с момента восстановления (приблизительно).
        /// </summary>
        /// <remarks>
        /// <b>Session-only</b> (<see cref="JsonIgnoreAttribute"/>). Это
        /// сделано намеренно, чтобы после рестарта пользователь снова
        /// увидел prompt восстановления, а не «подавленное» решение.
        /// </remarks>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? DeclinedAtUtc { get; set; }
    }

/// <summary>
/// Потокобезопасный реестр активных визардов по (GuildId, PlayerId).
/// Хранится в памяти процесса (на время жизни бота).
/// </summary>
/// <remarks>
/// При старте бота реестр восстанавливает все активные сессии с диска
/// через <see cref="LoadFromDiskAsync"/>. При любых мутациях сессии
/// (<see cref="MarkDirty"/>) фоновый flush сохраняет реестр на диск —
/// чтобы рестарт бота или дисконнект Discord не теряли прогресс игрока.
/// </remarks>
public sealed class VampireWizardRegistry
{
    private static readonly VampireWizardRegistry _instance = new();
    public static VampireWizardRegistry Instance => _instance;

    private readonly Dictionary<(ulong, ulong), VampireWizardSession> _byKey = new();
    private readonly HashSet<(ulong, ulong)> _dirty = new();
    private readonly object _gate = new();

    internal VampireWizardRegistry() { }

    /// <summary>Пометить сессию как грязную — она будет записана при следующем Flush.</summary>
    public void MarkDirty(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            _dirty.Add((guildId, playerId));
        }
    }

    /// <summary>Есть ли грязные сессии (любые).</summary>
    public bool HasAnyDirty()
    {
        lock (_gate)
        {
            return _dirty.Count > 0;
        }
    }

    /// <summary>Проверить, грязная ли конкретная сессия.</summary>
    public bool IsDirty(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            return _dirty.Contains((guildId, playerId));
        }
    }

    /// <summary>Получить сессию или null, если её нет.</summary>
    public VampireWizardSession? Get(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            return _byKey.TryGetValue((guildId, playerId), out var s) ? s : null;
        }
    }

    /// <summary>Найти любую сессию по userId (по всем гильдиям).</summary>
    public VampireWizardSession? GetByUser(ulong userId)
    {
        lock (_gate)
        {
            foreach (var kv in _byKey)
            {
                if (kv.Value.PlayerId == userId) return kv.Value;
            }
            return null;
        }
    }

    /// <summary>
    /// Найти сессию пользователя по конкретному персонажу (characterId из customId
    /// кнопки/select-меню). Устраняет гонку «первая попавшаяся сессия» при наличии
    /// у игрока визардов в нескольких гильдиях: каждая DM-кнопка несёт characterId
    /// своей сессии, поэтому резолв всегда точный.
    /// </summary>
    public VampireWizardSession? GetByCharacter(ulong userId, Guid characterId)
    {
        if (characterId == Guid.Empty) return GetByUser(userId);
        lock (_gate)
        {
            foreach (var kv in _byKey)
            {
                if (kv.Value.PlayerId == userId
                    && kv.Value.Draft.CharacterId == characterId)
                {
                    return kv.Value;
                }
            }
        }
        return null;
    }

    /// <summary>Зарегистрировать новую сессию. Перезаписывает, если уже была.</summary>
    public void Set(ulong guildId, ulong playerId, VampireWizardSession session)
    {
        if (session == null) throw new ArgumentNullException(nameof(session));
        session.GuildId = guildId;
        session.PlayerId = playerId;
        lock (_gate)
        {
            _byKey[(guildId, playerId)] = session;
        }
    }

    /// <summary>Удалить сессию по (guildId, playerId). Возвращает true, если было что удалять.</summary>
    /// <remarks>
    /// Удалённый ключ помечается грязным: иначе при пустом <c>_dirty</c>
    /// фоновый flush не перезапишет файл, и sessions.json навсегда останется
    /// с завершённой сессией — «зомби», которая при каждом рестарте
    /// восстанавливается (<c>LoadFromDiskAsync</c>) и начинает отвечать
    /// подсказками «жду кнопку» на любые сообщения в ЛС.
    /// </remarks>
    public bool Remove(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            if (_byKey.Remove((guildId, playerId)))
            {
                _dirty.Add((guildId, playerId));
                return true;
            }
            return false;
        }
    }

    /// <summary>Удалить все сессии указанного пользователя (по всем гильдиям). Возвращает true, если что-то удалили.</summary>
    public bool RemoveByUser(ulong userId)
    {
        lock (_gate)
        {
            var keys = _byKey.Where(kv => kv.Value.PlayerId == userId)
                              .Select(kv => kv.Key)
                              .ToList();
            if (keys.Count == 0) return false;
            foreach (var k in keys)
            {
                _byKey.Remove(k);
                _dirty.Add(k); // см. <see cref="Remove"/>
            }
            return true;
        }
    }

    /// <summary>Проверить наличие сессии.</summary>
    public bool Contains(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            return _byKey.ContainsKey((guildId, playerId));
        }
    }

    /// <summary>
    /// Снять копию всех сессий (для персистенса). Возвращаемый список —
    /// «тонкие» ссылки на те же объекты; мутировать поля сессии под
    /// внешним lock'ом безопасно.
    /// </summary>
    public List<VampireWizardSession> Snapshot()
    {
        lock (_gate)
        {
            return _byKey.Values.ToList();
        }
    }

    /// <summary>
    /// Загрузить все сессии с диска. Существующие сессии с тем же ключом
    /// перезаписываются. Возвращает количество восстановленных сессий
    /// (срезанные зомби-сессии не учитываются).
    /// </summary>
    public async Task<int> LoadFromDiskAsync(CancellationToken ct = default)
    {
        var persistence = new VampireWizardPersistence();
        var loaded = await persistence.LoadAllAsync(ct).ConfigureAwait(false);
        if (loaded.Count == 0) return 0;

        var recoveredAt = DateTime.UtcNow;
        var skipped = new List<(ulong, ulong)>();
        var filtered = new List<KeyValuePair<(ulong, ulong), VampireWizardSession>>
            (loaded.Count);
        foreach (var kv in loaded)
        {
            var s = kv.Value;
            var d = s.Draft;
            if (d != null && d.Step5Finalized
                && string.IsNullOrEmpty(s.PendingField)
                && string.IsNullOrEmpty(s.PendingDisciplineRename)
                && string.IsNullOrEmpty(s.PendingBackgroundOp)
                && !s.PendingFinishingBackgroundName)
            {
                // Зомби-сессия: визард заморозил Шаг 5 и не ждёт ни одного
                // текстового ввода. Живая сессия на этом отрезке всегда ждёт
                // текст (специализации/имя — PendingField). Такую сессию
                // оставила в файле старая версия Remove — она не помечала
                // файл грязным и FlushAsync пропускал запись при пустом
                // _dirty. Лист уже опубликован (персонаж в storage), так что
                // сессию не восстанавливаем, а при следующем flush она
                // исчезнет из sessions.json (прочие восстановленные сессии
                // помечаются грязной ниже).
                skipped.Add(kv.Key);
                continue;
            }
            filtered.Add(kv);
        }
        if (skipped.Count > 0)
        {
            BotLogger.Info(LogCategory.VtM,
                $"[Wizard] LoadFromDiskAsync: пропущено завершённых (зомби-)сессий: " +
                $"{skipped.Count} ({string.Join(", ", skipped.Select(k => $"{k.Item2}@{k.Item1}"))}).");
        }

        lock (_gate)
        {
            foreach (var kv in filtered)
            {
                // Шаг 5.1: при рестарте бота сбрасываем выбор раздела —
                // пользователь должен явно выбрать «Достоинства» / «Недостатки»
                // заново. Это нужно, чтобы:
                //   - placeholder первого SelectMenu был нейтральным «Выберите раздел»;
                //   - второе меню с конкретными пунктами было заблокировано до явного выбора.
                kv.Value.MfSelectedKind = null;
                // Помечаем сессию как «восстановленную после рестарта» —
                // используется только для UI-уведомления игроку, что
                // найдена резервная копия листа. Сбрасывается при первом
                // действии игрока (см. ClearRecoveredFlagOnTouch).
                kv.Value.RecoveredAtUtc = recoveredAt;
                _byKey[kv.Key] = kv.Value;
                // Помечаем грязной, чтобы при следующем FlushAsync сброс
                // раздела записался на диск (иначе после рестарта бота
                // значение вернётся к сохранённому).
                _dirty.Add(kv.Key);
            }
        }
        return filtered.Count;
    }

    /// <summary>
    /// Снять флаг <see cref="VampireWizardSession.RecoveredAtUtc"/> с
    /// сессии. Вызывается при первом действии игрока после рестарта —
    /// чтобы повторно не отправлять уведомление о восстановлении.
    /// </summary>
    public void ClearRecoveredFlag(ulong guildId, ulong playerId)
    {
        lock (_gate)
        {
            if (_byKey.TryGetValue((guildId, playerId), out var s) && s.RecoveredAtUtc.HasValue)
            {
                s.RecoveredAtUtc = null;
            }
        }
    }

    /// <summary>
    /// Сохранить все грязные сессии на диск (атомарно). Если ни одна
    /// сессия не помечена как грязная — пропускает запись целиком
    /// (чтобы не перезаписывать файл при отсутствии изменений).
    /// Файл маленький (десятки сессий максимум), атомарная запись через
    /// <see cref="SafeJsonIO.WriteAtomicAsync"/> не повредит прежний файл
    /// даже при крэше процесса во время записи.
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        List<VampireWizardSession> snapshot;
        List<(ulong GuildId, ulong PlayerId)> dirtyKeys;
        lock (_gate)
        {
            if (_dirty.Count == 0) return; // идемпотентность: нечего писать
            dirtyKeys = _dirty.ToList();
            // Берём только грязные сессии (но пишем все активные — проще
            // и в файле всегда полный актуальный снимок).
            snapshot = _byKey.Values.ToList();
        }
        var persistence = new VampireWizardPersistence();
        await persistence.SaveAllAsync(snapshot, ct).ConfigureAwait(false);

        // dirty-ключи снимаем ТОЛЬКО после успешной записи: если SaveAllAsync
        // упал (диск/IO), флаги остаются — фоновый flush-loop повторит попытку,
        // тогда как прежний код чистил _dirty до записи и тихо терял изменения
        // до следующей мутации сессии.
        lock (_gate)
        {
            foreach (var key in dirtyKeys) _dirty.Remove(key);
        }
    }
}
