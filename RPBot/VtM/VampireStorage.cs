using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RPBot.Util;

namespace RPBot.VtM
{
    /// <summary>
    /// Хранилище VtM-персонажей в JSON-файле на гильдию.
    /// </summary>
    /// <remarks>
    /// <para>Путь к файлу: <c>&lt;DataRoot&gt;/Data/vtm_characters/characters_{guildId}.json</c>.</para>
    /// <para><b>bB5:</b> ключ внутри файла — стабильный <see cref="VampireCharacter.CharacterId"/>
    /// (UUID). Это переживает переименование игрока в Discord, поддерживает несколько
    /// персонажей одного игрока без костыля и снимает гонки при биндинге.</para>
    /// <para>Старый формат (ключ <c>PlayerName</c>) читается через миграцию в
    /// <see cref="LoadAsync"/> и тут же переписывается на GUID.</para>
    /// <para>Запись идёт через <see cref="SafeJsonIO.WriteAtomicAsync"/> — при падении
    /// процесса прежний файл остаётся валидным.</para>
    /// <para>Внутри гильдии запись защищена <see cref="SemaphoreSlim"/>, чтобы
    /// одновременные <c>/v_set</c> с разных каналов не потеряли обновления.</para>
    /// </remarks>
    public sealed class VampireStorage
    {
        private readonly string _filePath;
        private readonly SemaphoreSlim _gate = new(1, 1);

        // Флаг «файл не смог загрузиться (битый JSON)»: до рестарта процесса
        // запись на диск заблокирована, чтобы пустой восстановленный реестр
        // не перетёр данные на диске. См. LoadAsync / SaveCoreAsync.
        private bool _loadFailed;

        private static readonly JsonSerializerOptions _json = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new VampireBackgroundsJsonConverter() },
        };

        // CharacterId (Guid) → VampireCharacter. bB5: заменили PlayerName на стабильный UUID.
        private Dictionary<Guid, VampireCharacter> _characters = new();
        // Вторичный индекс PlayerId → CharacterId (для поиска по Discord user ID).
        private Dictionary<ulong, Guid> _byPlayerId = new();
        // CharacterId → PlayerName (для совместимости со старыми вызывающими, кому нужно
        // по UUID получить имя — например, для логов и embed-ответов).
        private Dictionary<Guid, string> _byCharacterIdPlayerName = new();

        public VampireStorage(ulong guildId)
        {
            GuildId = guildId;
            var dataDir = BotConfig.GetDataDirectory();
            var vtmDir = Path.Combine(dataDir, "vtm_characters");
            Directory.CreateDirectory(vtmDir);
            _filePath = Path.Combine(vtmDir, $"characters_{guildId}.json");
        }

        /// <summary>GuildId этого хранилища. Нужен для обращений в <see cref="VampireActiveRegistry"/>.</summary>
        public ulong GuildId { get; }

        /// <summary>Путь к JSON-файлу. Для диагностики и тестов.</summary>
        public string FilePath => _filePath;

        /// <summary>
        /// Глобальный callback, который вызывается после успешных
        /// <see cref="UpsertAsync"/>, <see cref="BindAsync"/>, <see cref="UnbindAsync"/>
        /// (и любых других операций, меняющих состав/имена персонажей).
        /// Принимает guildId — этого достаточно, чтобы сбросить per-guild кеш
        /// автокомплита (VampireNameAutocompleteHandler.InvalidateGuildCache).
        /// <para>Используется, чтобы не тащить ссылку на
        /// <c>SlashModules.VampireNameAutocompleteHandler</c> прямо в
        /// <c>VampireStorage</c> (потенциальная циклическая зависимость
        /// между namespace'ами).</para>
        /// </summary>
        public static Action<ulong>? InvalidatedHook;

        /// <summary>Загрузить всех персонажей гильдии с диска.</summary>
        /// <remarks>
        /// Поддерживает два формата:
        /// <list type="number">
        /// <item><b>Новый</b> — <c>Dictionary&lt;Guid, VampireCharacter&gt;</c>;</item>
        /// <item><b>Старый (bB5-)</b> — <c>Dictionary&lt;string PlayerName, VampireCharacter&gt;</c>;
        /// мигрируется автоматически (CharacterId генерируется, если был пустой),
        /// и файл тут же переписывается на новый формат.</item>
        /// </list>
        /// Битый JSON не валит бота — стартуем с пустого словаря (как и раньше).
        /// </remarks>
        public async Task LoadAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                _loadFailed = false;
                if (!File.Exists(_filePath))
                {
                    _characters = new Dictionary<Guid, VampireCharacter>();
                    return;
                }
                try
                {
                    var text = await File.ReadAllTextAsync(_filePath, ct).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        _characters = new Dictionary<Guid, VampireCharacter>();
                        return;
                    }

                    // Сначала пробуем новый формат (Guid-ключи).
                    Dictionary<Guid, VampireCharacter>? loaded = null;
                    bool migrated = false;
                    try
                    {
                        loaded = JsonSerializer.Deserialize<Dictionary<Guid, VampireCharacter>>(text, _json);
                    }
                    catch (JsonException)
                    {
                        // Старый формат (string-ключи PlayerName) — мигрируем.
                        loaded = MigrateFromPlayerNameFormat(text, out migrated);
                    }

                    if (loaded == null)
                    {
                        loaded = new Dictionary<Guid, VampireCharacter>();
                    }

                    _characters = new Dictionary<Guid, VampireCharacter>(loaded);

                    // Доп. миграции (UUID/здоровье/freebie) — даже если формат уже новый.
                    var charMigrated = EnsureCharacterIds(_characters);
                    var freebieMigrated = VampireFreebieSplitMigration.Migrate(_characters);
                    var healthMigrated = EnsureHealthOnLoad(_characters);
                    var willpowerMigrated = EnsureWillpowerOnLoad(_characters);
                    var disciplineKeyMigrated = VampireDisciplineKeyNormalization.Normalize(_characters);

                    RebuildPlayerIdIndex();

                    var anyChange = migrated || charMigrated > 0 || freebieMigrated > 0 || healthMigrated > 0 || willpowerMigrated > 0
                                    || disciplineKeyMigrated > 0;
                    if (anyChange)
                    {
                        // Сохраняем, чтобы новый формат/UUID/здоровье попали на диск, а жили только в RAM.
                        try
                        {
                            await SaveCoreAsync(ct).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            // Поля в RAM уже мигрированы, но на диске — старая версия.
                            // Блокируем запись: следующее «пустое» сохранение затёрло бы файл.
                            _loadFailed = true;
                            BotLogger.Error(LogCategory.VtM,
                                $"[VampireStorage:{GuildId}] Миграции не записались на диск: {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Битый JSON: стартуем с пустого словаря, но (1) оставляем .corrupt-копию
                    // для ручного восстановления и (2) блокируем SaveAsync до рестарта,
                    // иначе следующее же изменение персонажа перетёрло бы файл пустым реестром.
                    _loadFailed = true;
                    _characters = new Dictionary<Guid, VampireCharacter>();
                    BackupCorruptFile();
                    BotLogger.Error(LogCategory.VtM,
                        $"[VampireStorage:{GuildId}] Битый JSON в {_filePath}: {ex.GetType().Name}: {ex.Message}. " +
                        "Запись заблокирована до перезапуска, повреждённый файл скопирован в *.corrupt-*");
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Прочитать старый формат <c>Dictionary&lt;string PlayerName, VampireCharacter&gt;</c>
        /// и преобразовать в новый <c>Dictionary&lt;Guid, VampireCharacter&gt;</c>.
        /// </summary>
        /// <remarks>
        /// Для каждого персонажа без <c>CharacterId</c> генерируется новый UUID —
        /// это безопасно, потому что старые листы ещё не используют <c>CharacterId</c>
        /// для кнопок (они появились вместе с bB5). При коллизии UUID (ничтожная
        /// вероятность) — генерируется новый.
        /// </remarks>
        private static Dictionary<Guid, VampireCharacter> MigrateFromPlayerNameFormat(
            string text, out bool migrated)
        {
            migrated = true;
            var old = JsonSerializer.Deserialize<Dictionary<string, VampireCharacter>>(text, _json)
                      ?? new Dictionary<string, VampireCharacter>();
            var fresh = new Dictionary<Guid, VampireCharacter>();
            foreach (var ch in old.Values)
            {
                if (ch == null) continue;
                if (ch.CharacterId == Guid.Empty) ch.CharacterId = Guid.NewGuid();
                // Защита от крайне маловероятной коллизии UUID при миграции.
                while (fresh.ContainsKey(ch.CharacterId)) ch.CharacterId = Guid.NewGuid();
                fresh[ch.CharacterId] = ch;
            }
            return fresh;
        }

        /// <summary>Сохранить текущий снэпшот на диск атомарно.</summary>
        public async Task SaveAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await SaveCoreAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Ядро записи JSON: вызывать ТОЛЬКО при удерживаемом <see cref="_gate"/>
        /// (SemaphoreSlim не рекурсивна — SaveAsync из UpsertAsync под gate дал бы дедлок).
        /// </summary>
        /// <remarks>
        /// При <see cref="_loadFailed"/> запись отклоняется: пустой восстановленный
        /// после сбоя реестр не должен перетирать файл на диске. Снятие блокировки —
        /// только через следующую успешную <see cref="LoadAsync"/> (рестарт процесса).
        /// </remarks>
        private async Task SaveCoreAsync(CancellationToken ct)
        {
            if (_loadFailed)
            {
                BotLogger.Warn(LogCategory.VtM,
                    $"[VampireStorage:{GuildId}] Запись отклонена: файл {_filePath} ранее не загрузился. " +
                    "Восстанови данные из *.corrupt-* копии и перезапусти бота.");
                return;
            }

            var json = JsonSerializer.Serialize(_characters, _json);
            await SafeJsonIO.WriteAtomicAsync(_filePath, json, ct).ConfigureAwait(false);
        }

        /// <summary>Скопировать повреждённый файл в *.corrupt-* (best effort, для ручного восстановления).</summary>
        private void BackupCorruptFile()
        {
            try
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var backupPath = _filePath + $".corrupt-{stamp}";
                File.Copy(_filePath, backupPath, overwrite: false);
                BotLogger.Warn(LogCategory.VtM,
                    $"[VampireStorage:{GuildId}] Повреждённый файл сохранён как {backupPath}");
            }
            catch (Exception ex)
            {
                try
                {
                    BotLogger.Warn(LogCategory.VtM,
                        $"[VampireStorage:{GuildId}] Не удалось создать *.corrupt-* копию: {ex.Message}");
                }
                catch { /* лог — best effort */ }
            }
        }

        /// <summary>
        /// Найти персонажа по Discord user ID (ulong). Возвращает null, если такого ID нет.
        /// </summary>
        public VampireCharacter? GetByPlayerId(ulong playerId)
        {
            if (playerId == 0) return null;
            _gate.Wait();
            try
            {
                if (_byPlayerId.TryGetValue(playerId, out var id))
                {
                    return _characters.TryGetValue(id, out var c) ? c : null;
                }
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Сколько чарников принадлежит игроку. Используется для решения,
        /// показывать ли кнопку «Активный персонаж» (см. bug 34).
        /// </summary>
        /// <remarks>
        /// Линейный скан по <c>_characters</c>, но инвалидация кэша
        /// (см. <see cref="ListAll"/>) и так делает сканирование под
        /// <c>_gate</c>, так что O(N) — приемлемо: чарников на сервере
        /// обычно &lt; 100. Метод нужен вместо ListAll+Count, чтобы
        /// не выделять List&lt;&gt; на каждом вызове листа.
        /// </remarks>
        public int CountByPlayerId(ulong playerId)
        {
            if (playerId == 0) return 0;
            _gate.Wait();
            try
            {
                int n = 0;
                foreach (var c in _characters.Values)
                {
                    if (c != null && c.PlayerId == playerId) n++;
                }
                return n;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Сколько сохранённых чарников принадлежит игроку, ЗА исключением
        /// конкретного CharacterId. Нужен PublishFinalSheetAsync: к моменту
        /// публикации листа драфт мог быть уже сохранён (п.27 — сохранение
        /// сразу после ввода имени, а также при загрузке аватарки), и наивный
        /// счёт считал бы сам новый персонаж «прежним» — на ПЕРВОМ персонаже
        /// показывалась бы лишняя фраза про «Активный персонаж»
        /// (п.12 фидбека 2026-10-25).
        /// </summary>
        public int CountByPlayerIdExcluding(ulong playerId, Guid excludeCharacterId)
        {
            if (playerId == 0) return 0;
            _gate.Wait();
            try
            {
                int n = 0;
                foreach (var c in _characters.Values)
                {
                    if (c != null && c.PlayerId == playerId && c.CharacterId != excludeCharacterId) n++;
                }
                return n;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Найти персонажа по его стабильному UUID (CharacterId). Возвращает null,
        /// если такого Id нет в индексе.
        /// </summary>
        public VampireCharacter? GetByCharacterId(Guid characterId)
        {
            if (characterId == Guid.Empty) return null;
            _gate.Wait();
            try
            {
                _characters.TryGetValue(characterId, out var c);
                return c;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Найти первого персонажа по отображаемому нику игрока (PlayerName).
        /// Линейный поиск, только для тестов и миграций. Использовать
        /// <see cref="GetByPlayerId"/> / <see cref="GetByCharacterId"/> в проде.
        /// </summary>
        internal VampireCharacter? FindByPlayerName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName)) return null;
            _gate.Wait();
            try
            {
                foreach (var c in _characters.Values)
                {
                    if (c == null) continue;
                    if (string.Equals(c.PlayerName, playerName, StringComparison.Ordinal))
                        return c;
                }
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Перестроить вторичный индекс PlayerId → CharacterId (вызывать после Load и при ручных правках).
        /// </summary>
        private void RebuildPlayerIdIndex()
        {
            _byPlayerId.Clear();
            _byCharacterIdPlayerName.Clear();
            foreach (var (id, c) in _characters)
            {
                if (c == null) continue;
                if (c.PlayerId != 0)
                {
                    // Если у одного игрока стало два чарника — побеждает последний записанный.
                    // Это сигнал оператору, что надо разрулить руками; обычно такого не бывает,
                    // потому что Wizard запрещает второй визард, пока не закрыт первый.
                    _byPlayerId[c.PlayerId] = id;
                }
                _byCharacterIdPlayerName[id] = c.PlayerName ?? "";
            }
        }

        /// <summary>
        /// Проставить CharacterId персонажам без него (страховка для миграции).
        /// Возвращает количество персонажей, получивших новый UUID.
        /// </summary>
        private static int EnsureCharacterIds(Dictionary<Guid, VampireCharacter> characters)
        {
            int migrated = 0;
            var fixes = new List<KeyValuePair<Guid, Guid>>();
            foreach (var (id, c) in characters)
            {
                if (c == null) continue;
                if (c.CharacterId == Guid.Empty)
                {
                    var fresh = Guid.NewGuid();
                    while (characters.ContainsKey(fresh)) fresh = Guid.NewGuid();
                    c.CharacterId = fresh;
                    fixes.Add(new KeyValuePair<Guid, Guid>(id, fresh));
                    migrated++;
                }
                else if (c.CharacterId != id)
                {
                    // Идентификатор в записи не совпадает с ключом — синхронизируем ключ.
                    fixes.Add(new KeyValuePair<Guid, Guid>(id, c.CharacterId));
                }
            }
            foreach (var (oldKey, newKey) in fixes)
            {
                if (oldKey == newKey) continue;
                if (characters.TryGetValue(oldKey, out var c))
                {
                    characters.Remove(oldKey);
                    characters[newKey] = c;
                }
            }
            return migrated;
        }

        /// <summary>
        /// Миграция: для всех загруженных с диска персонажей
        /// проинициализировать шкалу здоровья, если её нет.
        /// Нужно для чарников, сохранённых до того, как
        /// <c>BuildTestCharacter</c> и <c>EnsureHealth</c>
        /// стали задавать <c>Health</c> явно.
        /// Возвращает количество персонажей, получивших
        /// свежую шкалу.
        /// </summary>
        public int EnsureHealthOnLoad(Dictionary<Guid, VampireCharacter> characters)
        {
            if (characters == null) return 0;
            int migrated = 0;
            foreach (var c in characters.Values)
            {
                if (c == null) continue;
                if (c.Health == null)
                {
                    VampireFinishingResolver.EnsureHealth(c);
                    migrated++;
                }
            }
            return migrated;
        }

        /// <summary>
        /// Миграция: однократно привести запас очков воли легаси-чарников к
        /// потолку (Смелость + WillpowerBonus) — то же, что делает
        /// <see cref="VampireCharacter.EnsureWillpowerPointsValid"/> при первом
        /// обращении к кнопке «Воля»/стedit, но сразу при загрузке, чтобы лист
        /// (трек ✕/□) и таблица показывали корректный остаток у всех давно
        /// сформированных чарников, а не только у тех, кто трогал волю.
        /// Уже инициализированные (Initialized=true) не трогаются.
        /// Возвращает количество подтянутых персонажей.
        /// </summary>
        public int EnsureWillpowerOnLoad(Dictionary<Guid, VampireCharacter> characters)
        {
            if (characters == null) return 0;
            int migrated = 0;
            foreach (var c in characters.Values)
            {
                if (c == null) continue;
                if (!c.WillpowerPointsInitialized)
                {
                    c.EnsureWillpowerPointsValid();
                    migrated++;
                }
            }
            return migrated;
        }

        /// <summary>Создать или перезаписать персонажа. Возвращает true, если создан новый.</summary>
        public async Task<bool> UpsertAsync(VampireCharacter character, CancellationToken ct = default)
        {
            if (character == null) throw new ArgumentNullException(nameof(character));
            if (character.CharacterId == Guid.Empty)
                throw new ArgumentException("CharacterId обязателен", nameof(character));

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                bool isNew = !_characters.ContainsKey(character.CharacterId);

                // Если у обновлённого персонажа есть PlayerId, индексируем.
                if (character.PlayerId != 0)
                {
                    _byPlayerId[character.PlayerId] = character.CharacterId;
                }
                _byCharacterIdPlayerName[character.CharacterId] = character.PlayerName ?? "";

                _characters[character.CharacterId] = character;

                // Персистентность: без записи здесь любые изменения персонажа
                // (мораль, воля, урон, опыт, био…) жили только в RAM до ближайшей
                // публикации листа и терялись при рестарте процесса.
                await SaveCoreAsync(ct).ConfigureAwait(false);

                // Состав/имена могли поменяться — per-guild кеш автокомплита
                // имён нужно сбросить. Делаем best effort.
                try { InvalidatedHook?.Invoke(GuildId); } catch { }

                return isNew;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Удалить персонажа по UUID. Возвращает true, если что-то удалено.</summary>
        public async Task<bool> RemoveAsync(Guid characterId, CancellationToken ct = default)
        {
            if (characterId == Guid.Empty) return false;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_characters.TryGetValue(characterId, out var existing))
                {
                    UnregisterIndices(existing);
                    // M9: синхронизируем активный регистр, чтобы лист
                    // удалённого персонажа не показывал «Активный». До этого
                    // фикса UnbindAsync чистил, а RemoveAsync — нет, что
                    // оставляло «зомби»-активного в VampireActiveRegistry
                    // до перезапуска бота.
                    try { VampireActiveRegistry.Instance.ClearByCharacterId(GuildId, characterId); }
                    catch { /* best effort — реестр может быть недоступен в тестах */ }

                    _characters.Remove(characterId);
                    await SaveCoreAsync(ct).ConfigureAwait(false);
                    return true;
                }

                return false;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Сохранить черновик из визарда как готового персонажа.
        /// </summary>
        public Task<bool> UpsertDraftAsync(VampireCharacter draft, CancellationToken ct = default)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (draft.CharacterId == Guid.Empty)
                draft.CharacterId = Guid.NewGuid();
            if (string.IsNullOrEmpty(draft.PlayerName))
                throw new ArgumentException("PlayerName обязателен у draft", nameof(draft));
            if (string.IsNullOrEmpty(draft.CharacterName))
            {
                draft.CharacterName = draft.PlayerName;
            }

            // Автообновление HelpNotes: справка привязана к реальным значениям
            // персонажа, поэтому собираем её при каждом сохранении черновика.
            draft.HelpNotes = VampireHelpBundleBuilder.Build(draft);

            return UpsertAsync(draft, ct);
        }

        /// <summary>Найти персонажа по имени (CharacterName). Case-insensitive.</summary>
        /// <returns>0 или 1 персонажа; при >1 — исключение <see cref="InvalidOperationException"/>.</returns>
        public VampireCharacter? FindByCharacterName(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName)) return null;
            _gate.Wait();
            try
            {
                int matches = 0;
                VampireCharacter? found = null;
                foreach (var c in _characters.Values)
                {
                    if (string.Equals(c.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
                    {
                        matches++;
                        found = c;
                    }
                }
                if (matches > 1)
                    throw new InvalidOperationException(
                        $"Несколько персонажей с именем '{characterName}' ({matches} шт.)");
                return found;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Все персонажи с указанным CharacterName (для диагностики коллизий имён).</summary>
        public IReadOnlyList<VampireCharacter> FindAllByCharacterName(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName)) return Array.Empty<VampireCharacter>();
            _gate.Wait();
            try
            {
                var list = new List<VampireCharacter>();
                foreach (var c in _characters.Values)
                {
                    if (string.Equals(c.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
                        list.Add(c);
                }
                return list;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Найти персонажа по части имени (substring, case-insensitive).
        /// Используется командой <c>/v_show</c> — описание параметра <c>name</c>
        /// обещает «часть имени», а <see cref="FindByCharacterName"/> требует
        /// точное совпадение и используется в bind/unbind, где точность критична.
        /// </summary>
        /// <returns>
        /// 0 персонажей — не нашли;
        /// 1 — нашли, возвращаем;
        /// &gt;1 — кидаем <see cref="InvalidOperationException"/> с диагностическим сообщением,
        /// содержащим список кандидатов (короткие имена). Это лучше, чем «silent first match»,
        /// который бы показал не того.
        /// Приоритет: сначала exact-match (case-insensitive), затем substring сортируется
        /// по совпадению в начале имени, потом по имени.
        /// </returns>
        public VampireCharacter? FindByCharacterNameSubstring(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName)) return null;
            var needle = characterName.Trim();

            _gate.Wait();
            try
            {
                var exact = new List<VampireCharacter>();
                foreach (var c in _characters.Values)
                {
                    if (string.Equals(c.CharacterName, needle, StringComparison.OrdinalIgnoreCase))
                        exact.Add(c);
                }
                if (exact.Count == 1) return exact[0];
                if (exact.Count > 1)
                    throw new InvalidOperationException(BuildAmbiguousMessage(needle, exact));

                var partials = new List<VampireCharacter>();
                foreach (var c in _characters.Values)
                {
                    if (c.CharacterName != null
                        && c.CharacterName.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    {
                        partials.Add(c);
                    }
                }
                if (partials.Count == 0) return null;
                if (partials.Count == 1) return partials[0];
                partials.Sort((a, b) =>
                {
                    var aStart = a.CharacterName!.StartsWith(needle, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    var bStart = b.CharacterName!.StartsWith(needle, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    if (aStart != bStart) return aStart - bStart;
                    return string.Compare(a.CharacterName, b.CharacterName, StringComparison.OrdinalIgnoreCase);
                });
                if (partials[0].CharacterName!.StartsWith(needle, StringComparison.OrdinalIgnoreCase)
                    && !partials[1].CharacterName!.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                {
                    return partials[0];
                }
                throw new InvalidOperationException(BuildAmbiguousMessage(needle, partials));
            }
            finally
            {
                _gate.Release();
            }
        }

        private static string BuildAmbiguousMessage(string needle, IReadOnlyList<VampireCharacter> candidates)
        {
            var names = candidates.Select(c => c.CharacterName ?? "<без имени>").ToArray();
            return $"По запросу «{needle}» найдено несколько персонажей: "
                + string.Join(", ", names) + ". Уточните имя.";
        }

        /// <summary>
        /// Результат <see cref="BindAsync"/> и <see cref="UnbindAsync"/> —
        /// дискриминированный исход, потому что при отказе нужна причина
        /// для embed-ответа команды.
        /// </summary>
        public enum BindResultKind
        {
            Ok,
            NotFound,
            AlreadyBoundToSame,
            AlreadyBoundToOther,
            InvalidUserId,
        }

        public readonly record struct BindResult(
            BindResultKind Kind,
            VampireCharacter? Character,
            ulong CurrentPlayerId,
            string Message);

        /// <summary>
        /// Привязать Discord-пользователя к персонажу (по CharacterName).
        /// </summary>
        /// <remarks>
        /// <para>Сначала ищет персонажа по <see cref="VampireCharacter.CharacterName"/>
        /// (case-insensitive). Если найдено несколько — возвращает
        /// <see cref="BindResultKind.NotFound"/> с пояснением (команда должна
        /// уточнить у ST).</para>
        /// <para>Правила:</para>
        /// <list type="bullet">
        /// <item>userId == 0 → <see cref="BindResultKind.InvalidUserId"/>.</item>
        /// <item>Уже привязан к этому же userId → <see cref="BindResultKind.AlreadyBoundToSame"/>
        /// (no-op, ошибка не отдаётся).</item>
        /// <item>Уже привязан к другому userId → <see cref="BindResultKind.AlreadyBoundToOther"/>;
        /// сначала нужно <see cref="UnbindAsync"/>.</item>
        /// </list>
        /// </remarks>
        public async Task<BindResult> BindAsync(string characterName, ulong userId, CancellationToken ct = default)
        {
            if (userId == 0)
                return new BindResult(BindResultKind.InvalidUserId, null, 0, "userId == 0");

            VampireCharacter? ch;
            try
            {
                ch = FindByCharacterName(characterName);
            }
            catch (InvalidOperationException ex)
            {
                return new BindResult(BindResultKind.NotFound, null, 0, ex.Message);
            }
            if (ch == null)
                return new BindResult(BindResultKind.NotFound, null, 0, $"«{characterName}» не найден");

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ch.PlayerId == userId)
                {
                    return new BindResult(
                        BindResultKind.AlreadyBoundToSame, ch, userId,
                        "уже привязан к этому игроку");
                }
                if (ch.PlayerId != 0 && ch.PlayerId != userId)
                {
                    return new BindResult(
                        BindResultKind.AlreadyBoundToOther, ch, ch.PlayerId,
                        $"уже привязан к <@{ch.PlayerId}>; сначала /v_unbind");
                }

                ch.PlayerId = userId;
                _byPlayerId[userId] = ch.CharacterId;

                await SaveCoreAsync(ct).ConfigureAwait(false);

                try { InvalidatedHook?.Invoke(GuildId); } catch { /* кеш — best effort */ }

                return new BindResult(BindResultKind.Ok, ch, userId, "привязано");
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Отменить привязку Discord-пользователя от персонажа (по CharacterName).
        /// </summary>
        public async Task<BindResult> UnbindAsync(string characterName, CancellationToken ct = default)
        {
            VampireCharacter? ch;
            try
            {
                ch = FindByCharacterName(characterName);
            }
            catch (InvalidOperationException ex)
            {
                return new BindResult(BindResultKind.NotFound, null, 0, ex.Message);
            }
            if (ch == null)
                return new BindResult(BindResultKind.NotFound, null, 0, $"«{characterName}» не найден");

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ch.PlayerId == 0)
                {
                    return new BindResult(
                        BindResultKind.AlreadyBoundToSame, ch, 0,
                        "привязки и так нет");
                }

                ulong old = ch.PlayerId;
                ch.PlayerId = 0;
                if (_byPlayerId.TryGetValue(old, out var guid) && guid == ch.CharacterId)
                {
                    _byPlayerId.Remove(old);
                }
                try { VampireActiveRegistry.Instance.ClearByCharacterId(GuildId, ch.CharacterId); }
                catch (Exception ex)
                {
                    try { BotLogger.Warn(LogCategory.Discord,
                        $"[vtm-unbind] ClearByCharacterId failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
                }

                await SaveCoreAsync(ct).ConfigureAwait(false);

                try { InvalidatedHook?.Invoke(GuildId); } catch { /* кеш — best effort */ }

                return new BindResult(BindResultKind.Ok, ch, 0, $"снято (был <@{old}>)");
            }
            finally
            {
                _gate.Release();
            }
        }

        private void UnregisterIndices(VampireCharacter c)
        {
            if (c == null) return;
            if (c.PlayerId != 0
                && _byPlayerId.TryGetValue(c.PlayerId, out var guid)
                && guid == c.CharacterId)
            {
                _byPlayerId.Remove(c.PlayerId);
            }
            if (c.CharacterId != Guid.Empty)
            {
                _byCharacterIdPlayerName.Remove(c.CharacterId);
            }
        }

        /// <summary>Все персонажи гильдии (для /v_list).</summary>
        public IReadOnlyList<VampireCharacter> ListAll()
        {
            _gate.Wait();
            try
            {
                return new List<VampireCharacter>(_characters.Values);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Установить или обновить одно поле <c>Attributes</c> персонажа и сразу сохранить.
        /// Возвращает true, если персонаж существует и обновление прошло.
        /// </summary>
        public async Task<bool> SetAttributeAsync(
            Guid characterId,
            string attributeName,
            int value,
            CancellationToken ct = default)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("characterId обязателен", nameof(characterId));
            if (string.IsNullOrEmpty(attributeName))
                throw new ArgumentException("attributeName обязателен", nameof(attributeName));
            if (value < 0 || value > 5)
                throw new ArgumentOutOfRangeException(nameof(value), value, "0..5");

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!_characters.TryGetValue(characterId, out var ch))
                    return false;

                ch.Attributes[attributeName] = value;
                await SaveCoreAsync(ct).ConfigureAwait(false);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Установить Hunger (1..5).</summary>
        public async Task<bool> SetHungerAsync(
            Guid characterId,
            int hunger,
            CancellationToken ct = default)
        {
            if (characterId == Guid.Empty)
                throw new ArgumentException("characterId обязателен", nameof(characterId));
            if (hunger < 1 || hunger > 5)
                throw new ArgumentOutOfRangeException(nameof(hunger), hunger, "1..5");

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!_characters.TryGetValue(characterId, out var ch))
                    return false;
                ch.Hunger = hunger;
                // Ярость V5 уходит при Голоде ≤ 1 (насытился).
                VampireHungerFrenzy.SweepFrenzyState(ch);
                await SaveCoreAsync(ct).ConfigureAwait(false);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
