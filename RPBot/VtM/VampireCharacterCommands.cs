using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.SlashModules;
using RPBot.Util;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Slash-команды модуля VtM, отвечающие за управление персонажами:
///<list type="bullet">
///   <item><c>/v_bind &lt;name&gt; [user]</c> — привязать к игроку (ST only).</item>
///   <item><c>/v_unbind &lt;name&gt;</c> — отвязать (ST only).</item>
///   <item><c>/v_show &lt;name&gt; [user] [where]</c> — лист в DM/публично.</item>
///   <item><c>/v_send &lt;name&gt; [user]</c> — принудительно в DM (ST only).</item>
///   <item><c>/v_create</c> — открыть визард в ЛС.</item>
/// </list>
/// Выделено из <see cref="VampireCommands"/> (бывший VtMCommands.cs)
/// для уменьшения размера файла.
/// </summary>
internal sealed class VampireCharacterCommands
{
    /// <summary>
    /// Считается ли сессия «настоящим черновиком» для кнопки «Продолжить создание»
    /// в меню выбора <c>/v_create</c>.
    /// </summary>
    /// <remarks>
    /// Возвращает true, только если:
    /// <list type="bullet">
    ///   <item>сессия существует и не помечена как <see cref="VampireWizardStep.Completed"/>;</item>
    ///   <item>у неё есть <see cref="VampireWizardSession.Draft"/>;</item>
    ///   <item>и игрок уже ввёл имя (иначе это «призрак», который нельзя
    ///         продолжить с шага 5.1 без потери контекста).</item>
    /// </list>
    /// L12: выделено в static helper, чтобы можно было юнит-тестировать
    /// без поднятия Discord-стека. Раньше условие было inline в HandleCreateAsync
    /// и проверялось только end-to-end — bug 34 (draft не финализировался)
    /// прошёл мимо регрессий.
    /// </remarks>
    internal static bool IsRealDraft(VampireWizardSession? session)
    {
        return session != null
            && session.Step != VampireWizardStep.Completed
            && session.Draft != null
            && !string.IsNullOrWhiteSpace(session.Draft.CharacterName ?? "");
    }

    /// <summary><c>/v_bind</c>.</summary>
    public async Task HandleBindAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }
        // Пункт 11: права рассказчика больше не проверяются — пользователь сказал,
        // что ботом могут пользоваться те, у кого нет ни Administrator, ни ManageRoles.
        // При желании админ сервера может ограничить видимость команд
        // через ServerConfig ролями в Discord.

        var name = VampireCommandHelpers.GetString(command, "name");
        var userOpt = VampireCommandHelpers.GetUser(command, "user");

        if (string.IsNullOrWhiteSpace(name))
        {
            await command.RespondAsync("Укажите имя персонажа.", ephemeral: !command.IsDmInteraction());
            return;
        }

        // «user» помечен как опциональный (по умолчанию — вызывающий). Если
        // не передан или Discord не отдал IUser — подставляем самого автора команды.
        ulong targetUserId = userOpt.HasValue ? userOpt.Value.id : command.User.Id;

        var storage = await VampireStorageCache.GetAsync(guildId.Value);
        var result = await storage.BindAsync(name, targetUserId);

        await command.RespondAsync(
            embed: VampireCommandHelpers.BindResultToEmbed(result, targetUserId),
            ephemeral: !command.IsDmInteraction());
    }

    /// <summary><c>/v_unbind</c>.</summary>
    public async Task HandleUnbindAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }
        // Пункт 11: права рассказчика больше не проверяются.

        var name = VampireCommandHelpers.GetString(command, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            await command.RespondAsync("Укажите имя персонажа.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var storage = await VampireStorageCache.GetAsync(guildId.Value);
        var result = await storage.UnbindAsync(name);

        // Если персонаж существовал (Ok или AlreadyBoundToSame) — попробуем удалить
        // все сообщения с его листом и блоками, чтобы после unbind у бывшего игрока
        // и в публичном канале не висели «осиротевшие» embed'ы. Делаем best effort:
        // ошибки Discord (MessageNotFoundException и прочие) глотаем, в лог пишем warn.
        if (result.Character != null
            && (result.Kind == VampireStorage.BindResultKind.Ok
                || result.Kind == VampireStorage.BindResultKind.AlreadyBoundToSame))
        {
            await TryDeleteCharacterMessagesAsync(
                guildId.Value, result.Character.CharacterId);
        }

        string text = result.Kind switch
        {
            VampireStorage.BindResultKind.Ok => $"✅ «{name}» отвязан. {result.Message}",
            VampireStorage.BindResultKind.NotFound => $"❌ {result.Message}",
            VampireStorage.BindResultKind.AlreadyBoundToSame => $"ℹ️ {result.Message}",
            _ => $"❓ Неизвестный исход: {result.Message}",
        };
        await command.RespondAsync(text, ephemeral: !command.IsDmInteraction());
    }

    /// <summary>
    /// Пройтись по <see cref="VampireDisplayIndex"/> для гильдии и удалить все
    /// сообщения, относящиеся к указанному персонажу. После — забыть записи
    /// персонажа в индексе. Доступ к Discord идёт через
    /// <see cref="VampireSyncHelper"/> (статический accessor), чтобы не
    /// тянуть зависимость через конструктор <see cref="VampireCharacterCommands"/>.
    /// <para>Все ошибки глотаются: цель — гигиена, а не драма. В логе пишется
    /// количество удалённых/пропущенных сообщений.</para>
    /// </summary>
    private static async Task TryDeleteCharacterMessagesAsync(ulong guildId, Guid characterId)
    {
        if (characterId == Guid.Empty) return;
        var displayIndex = new VampireDisplayIndex(guildId);
        try
        {
            await displayIndex.LoadAsync();
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Discord,
                $"[vtm-unbind] LoadAsync display index failed for {characterId}: " +
                $"{ex.GetType().Name}: {ex.Message}");
            return;
        }

        var messages = displayIndex.GetMessages(characterId.ToString("N"));
        if (messages == null || messages.Count == 0)
        {
            BotLogger.Info(LogCategory.Discord,
                $"[vtm-unbind] Нет зарегистрированных сообщений для {characterId} — очистка не требуется.");
            return;
        }

        var accessor = _TryGetAccessor();
        if (accessor == null)
        {
            BotLogger.Warn(LogCategory.Discord,
                "[vtm-unbind] Discord accessor не привязан (VampireSyncHelper.Bind не звался). " +
                $"Очищу только индекс для {characterId}.");
            await displayIndex.ForgetAsync(characterId.ToString("N"));
            return;
        }

        int deleted = 0, missing = 0, errors = 0;
        foreach (var refr in messages)
        {
            try
            {
                var handle = await accessor.TryGetHandleAsync(refr.ChannelId, refr.MessageId, CancellationToken.None);
                if (handle == null)
                {
                    missing++;
                    await displayIndex.UnregisterAsync(refr.ChannelId, refr.MessageId);
                    continue;
                }
                try
                {
                    await accessor.DeleteAsync(handle.Value, CancellationToken.None);
                    deleted++;
                }
                catch (MessageNotFoundException)
                {
                    missing++;
                }
                await displayIndex.UnregisterAsync(refr.ChannelId, refr.MessageId);
            }
            catch (Exception ex)
            {
                errors++;
                BotLogger.Warn(LogCategory.Discord,
                    $"[vtm-unbind] Delete failed for {refr.ChannelId}/{refr.MessageId}: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        await displayIndex.ForgetAsync(characterId.ToString("N"));
        BotLogger.Info(LogCategory.Discord,
            $"[vtm-unbind] Очистка сообщений для {characterId}: deleted={deleted}, missing={missing}, errors={errors}");
    }

    /// <summary>
    /// Достать accessor через рефлексию (VampireSyncHelper._accessor — приватное
    /// статическое поле). Это позволяет <see cref="VampireCharacterCommands"/>
    /// оставаться без конструкторных зависимостей, но при этом пользоваться
    /// тем же экземпляром <see cref="DiscordSocketMessageAccessor"/>, что и остальной код.
    /// </summary>
    private static IDiscordMessageAccessor? _TryGetAccessor()
    {
        try
        {
            var field = typeof(VampireSyncHelper).GetField(
                "_accessor",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return field?.GetValue(null) as IDiscordMessageAccessor;
        }
        catch
        {
            return null;
        }
    }

    /// <summary><c>/v_show</c> (DM-вариант; top-level <c>/v_show</c> показывает в канале).</summary>
    public async Task HandleShowAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var name = VampireCommandHelpers.GetString(command, "name");
        var userOpt = VampireCommandHelpers.GetUser(command, "user");
        var whereRaw = VampireCommandHelpers.GetString(command, "where");
                // Баг fix 2026-09-27: для top-level /v_show (без where-параметра) по умолчанию
                // публикуем лист в текущем канале (как и сказано в описании команды «без кнопок»).
                // Для DM-варианта (/v_send) — Dm по умолчанию.
                var mode = string.Equals(whereRaw, "dm", StringComparison.OrdinalIgnoreCase)
                    ? VampireShowResolver.Mode.Dm
                    : VampireShowResolver.Mode.Public;

        var mention = userOpt.HasValue && command.Channel is IGuildChannel gc
            ? $"<@{userOpt.Value.id}>"
            : null;

        var storage = await VampireStorageCache.GetAsync(guildId.Value);

        var decision = VampireShowResolver.Resolve(
            storage,
            mode,
            name,
            userOpt?.id,
            mention);

        if (decision.FailureCode != VampireShowResolver.Failure.None)
        {
            await command.RespondAsync(decision.Message, ephemeral: !command.IsDmInteraction());
            return;
        }

        var character = decision.Character!;
        var displayIndex = new VampireDisplayIndex(guildId.Value);
        await displayIndex.LoadAsync();

        if (mode == VampireShowResolver.Mode.Dm)
        {
            await SendSheetToDmAsync(command, character, displayIndex, guildId.Value);
        }
        else
        {
            await SendSheetPublicAsync(command, character, displayIndex, guildId.Value);
        }
    }

    /// <summary><c>/v_send</c>.</summary>
    public async Task HandleSendAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }
        // Пункт 11: права рассказчика больше не проверяются.

        var name = VampireCommandHelpers.GetString(command, "name");
        var userOpt = VampireCommandHelpers.GetUser(command, "user");
        var storage = await VampireStorageCache.GetAsync(guildId.Value);

        var decision = VampireShowResolver.Resolve(
            storage,
            VampireShowResolver.Mode.Dm,
            name,
            userOpt?.id,
            userOpt.HasValue && command.Channel is IGuildChannel gc ? $"<@{userOpt.Value.id}>" : null);

        if (decision.FailureCode != VampireShowResolver.Failure.None)
        {
            await command.RespondAsync(decision.Message, ephemeral: !command.IsDmInteraction());
            return;
        }

        var displayIndex = new VampireDisplayIndex(guildId.Value);
        await displayIndex.LoadAsync();
        await SendSheetToDmAsync(command, decision.Character!, displayIndex, guildId.Value);
    }

            /// <summary><c>/v_list [prefix] [all]</c> — список привязанных персонажей на сервере.
            /// Опциональный аргумент <c>prefix</c> фильтрует по началу имени (case-insensitive).
            /// С <c>all:true</c> — также показывает отвязанных (полезно ST для очистки хвостов).
            /// Это альтернатива substring-поиску в <c>/v_show name</c> — здесь
            /// результат полный, детерминированный и не зависит от таймаутов Discord autocomplete.</summary>
            public async Task HandleListAsync(SocketSlashCommand command)
            {
                var guildId = command.GuildId;
                if (!guildId.HasValue)
                {
                    await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
                    return;
                }

                var prefix = VampireCommandHelpers.GetString(command, "prefix");
                var showAllOpt = command.Data.Options
                    .FirstOrDefault(o => string.Equals(o.Name, "all", StringComparison.OrdinalIgnoreCase));
                var showAll = showAllOpt?.Value is bool b && b;
                var storage = await VampireStorageCache.GetAsync(guildId.Value);
                var all = storage.ListAll();

                IEnumerable<VampireCharacter> filtered = all;
                if (!showAll)
                {
                    // По умолчанию показываем только привязанных — иначе отвязанные
                    // «хвосты» после /v_unbind захламляют список.
                    filtered = filtered.Where(c => c.PlayerId != 0);
                }
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    var p = prefix.Trim();
                    filtered = filtered.Where(c =>
                        c.CharacterName != null
                        && c.CharacterName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                }

                var list = filtered
                    .OrderBy(c => c.CharacterName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (list.Count == 0)
                {
                    var msg = string.IsNullOrWhiteSpace(prefix)
                        ? (showAll
                            ? "На этом сервере пока нет персонажей."
                            : "Нет привязанных персонажей. Передай `all:true`, чтобы увидеть отвязанных.")
                        : $"По префиксу «{prefix}» персонажи не найдены.";
                    await command.RespondAsync(msg, ephemeral: !command.IsDmInteraction());
                    return;
                }

                // Discord embed-лимит Value — 1024 символа. На каждого персонажа — одна строка.
                // При больших гильдиях показываем первые ~30 и говорим «и ещё N».
                const int MaxShown = 30;
                var shown = list.Take(MaxShown).ToList();
                var hidden = list.Count - shown.Count;

                var lines = shown.Select(c =>
                {
                    var player = string.IsNullOrWhiteSpace(c.PlayerName) ? "_без игрока_" : DiscordMarkdown.EscapeText(c.PlayerName);
                    var clan = string.IsNullOrWhiteSpace(c.Clan) ? "" : $" ({c.Clan})";
                    return $"• **{c.CharacterName}**{clan} — {player}";
                });

                var body = string.Join("\n", lines);
                if (hidden > 0)
                    body += $"\n\n_…и ещё {hidden}. Уточните префикс, чтобы сузить._";

                string header;
                if (!string.IsNullOrWhiteSpace(prefix))
                    header = $"📜 Персонажи по префиксу «{prefix}» ({list.Count}):";
                else if (showAll)
                    header = $"📜 Все персонажи на этом сервере ({list.Count}):";
                else
                    header = $"📜 Привязанные персонажи ({list.Count}):";

                var eb = new EmbedBuilder
                {
                    Title = "Список персонажей",
                    Color = VampireSheetEmbed.DefaultColor,
                    Description = body,
                };

                await command.RespondAsync(embed: eb.Build(), ephemeral: !command.IsDmInteraction());
            }

            /// <summary><c>/v_show &lt;name&gt;</c>.</summary>
    public async Task HandleShowPublicAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var name = VampireCommandHelpers.GetString(command, "name");
        var storage = await VampireStorageCache.GetAsync(guildId.Value);

        var decision = VampireShowResolver.Resolve(
            storage,
            VampireShowResolver.Mode.Public,
            name,
            null,
            null);

        if (decision.FailureCode != VampireShowResolver.Failure.None)
        {
            await command.RespondAsync(decision.Message, ephemeral: !command.IsDmInteraction());
            return;
        }

        var displayIndex = new VampireDisplayIndex(guildId.Value);
        await displayIndex.LoadAsync();
        await SendSheetPublicAsync(command, decision.Character!, displayIndex, guildId.Value);
    }

    /// <summary><c>/v_create</c> — открыть визард в ЛС.</summary>
    /// <remarks>
    /// Команда может занимать больше 3 секунд (открытие DM-канала +
    /// рендер первого экрана визарда), поэтому сразу делаем
    /// <c>DeferAsync</c> — Discord не таймаутит «Приложение не отвечает».
    /// В конце отвечаем через <c>FollowupAsync</c> (т.к. после Defer
    /// первичный <c>RespondAsync</c> уже нельзя).
    /// </remarks>
    public async Task HandleCreateAsync(SocketSlashCommand command)
    {
        // DeferAsync сразу — иначе Discord через 3 сек покажет
        // «Приложение не отвечает» (CreateDMChannelAsync + рендер
        // первого экрана в ЛС могут занять >3 сек на медленном канале).
        // Но: если Defer падает (типично 10062 «Unknown interaction» —
        // токен уже невалиден), то FollowupAsync в конце упадёт с
        // 10015 «Unknown Webhook». Запоминаем флаг и в конце выбираем
        // между FollowupAsync (если Defer прошёл) и RespondAsync (если
        // нет; если и он не сработает — молча выходим: DM-сообщение
        // визарда юзер всё равно получит).
        bool deferSucceeded;
        try
        {
            await command.DeferAsync(ephemeral: !command.IsDmInteraction());
            deferSucceeded = true;
        }
        catch (Exception deferEx)
        {
            BotLogger.Warn(LogCategory.Cmd, $"[VampireCreate] DeferAsync failed: {deferEx.Message}");
            deferSucceeded = false;
        }

        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await RespondOrFollowupAsync(command, deferSucceeded, "Команда доступна только на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        // Игрок явно запустил /v_create — больше не считаем его
        // сессию «восстановленной после рестарта», даже если он до этого
        // получил prompt «Найдена резервная копия листа» и проигнорировал.
        VampireWizardRegistry.Instance.ClearRecoveredFlag(guildId.Value, command.User.Id);

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null)
        {
            await RespondOrFollowupAsync(command, deferSucceeded, "Не удалось получить гильдию для запуска визарда.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var user = guild.GetUser(command.User.Id);
        if (user == null)
        {
            await RespondOrFollowupAsync(command, deferSucceeded, "Не удалось определить пользователя на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        // ── Меню выбора: продолжить / новый / перерендерить готового ─────
        // Раньше при наличии драфта или готового персонажа /v_create
        // сразу слал в визард либо отказывал текстом. Теперь — embed с
        // тремя рядами кнопок:
        //   • «Продолжить создание» (только если есть драфт).
        //   • «Создать нового» (всегда; если драфт уже есть, добавляем
        //     предупреждение, что текущий драфт будет потерян).
        //   • «Перерендеровать готового <имя>» (по кнопке на каждого
        //     привязанного персонажа игрока на этом гилде).
        // Если ничего нет (ни драфта, ни готового) — молча идём дальше
        // по старой логике (открываем DM визарда).
        var wizardSession = VampireWizardRegistry.Instance.Get(guildId.Value, user.Id);
        // L12: контракт «настоящего черновика» — см. IsRealDraft. Выделено
        // в helper, чтобы можно было покрыть юнит-тестом (bug 34 прокрался
        // именно потому, что условие было inline).
        bool hasDraft = IsRealDraft(wizardSession);
        BotLogger.Info(LogCategory.Cmd,
            $"[VampireCreate] user={command.User.Id} guild={guildId.Value} " +
            $"session={(wizardSession == null ? "null" : $"step={wizardSession.Step} name='{wizardSession.Draft?.CharacterName ?? ""}' char={wizardSession.Draft?.CharacterId} step5Finalized={wizardSession.Draft?.Step5Finalized}")} " +
            $"hasDraft={hasDraft}");
        // Готовые (привязанные) персонажи игрока на этом гилде.
        List<VampireCharacter> readyCharacters = new();
        try
        {
            var directStorage0 = await VampireStorageCache.GetAsync(guildId.Value);
            // Ищем всех персонажей этого игрока (по PlayerId), даже если
            // несколько — для тестов/создания нескольких героев.
            readyCharacters = directStorage0
                .ListAll()
                .Where(c => c.PlayerId == command.User.Id)
                .OrderBy(c => c.CharacterName ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex0)
        {
            BotLogger.Warn(LogCategory.Cmd,
                $"[VampireCreate] Не удалось получить список готовых персонажей: " +
                $"{ex0.GetType().Name}: {ex0.Message}");
        }

        if (hasDraft || readyCharacters.Count > 0)
        {
            BotLogger.Info(LogCategory.VtM,
                $"[VCreate] → отправляю choice-меню (hasDraft={hasDraft} ready={readyCharacters.Count} " +
                $"user={command.User.Id} guild={guildId.Value})");
            await SendCreateChoiceMenuAsync(
                command, deferSucceeded, guildId.Value, user,
                hasDraft, readyCharacters);
            return;
        }

        // Защита от «возрождения» старой сессии после рестарта бота.
        // Если у игрока уже есть привязанный активный лист персонажа на этом
        // гилде (или, что эквивалентно, восстановленная сессия в шаге Completed)
        // — повторно в визард его тащить нельзя: он и так в игре, плюс визард
        // видел бы шаг 5.1 «с нуля» (см. лог Cmd.log за сегодня).
        if (RollContext.ActiveCharacterLookup is { } activeLookup)
        {
            var active = await activeLookup(guildId.Value, command.User.Id);
            if (active?.Character != null)
            {
                BotLogger.Info(LogCategory.Cmd,
                    $"[VampireCreate] Отказ: у пользователя {command.User.Id} уже есть активный лист " +
                    $"«{active.Character.CharacterName}» на гилде {guildId.Value}.");
                await RespondOrFollowupAsync(command, deferSucceeded,
                    $"У тебя уже есть готовый персонаж «{active.Character.CharacterName}». " +
                    "Используй `/v_show`, чтобы посмотреть лист, или `/v_unbind`, " +
                    "чтобы отвязать и создать нового.",
                    ephemeral: !command.IsDmInteraction());
                return;
            }
        }

        // Страховка: если ActiveCharacterLookup не настроен или не вернул запись,
        // проверим напрямую через VampireStorage. Если у пользователя уже есть
        // готовый лист в хранилище — не должны пускать в визард с шага 5.1.
        try
        {
            var directStorage = await VampireStorageCache.GetAsync(guildId.Value);
            var existingChar = directStorage.GetByPlayerId(command.User.Id);
            if (existingChar != null)
            {
                BotLogger.Info(LogCategory.Cmd,
                    $"[VampireCreate] Отказ (страховка): у пользователя {command.User.Id} уже есть " +
                    $"лист «{existingChar.CharacterName}» в VampireStorage на гилде {guildId.Value}.");
                await RespondOrFollowupAsync(command, deferSucceeded,
                    $"У тебя уже есть готовый персонаж «{existingChar.CharacterName}». " +
                    "Используй `/v_show`, чтобы посмотреть лист, или `/v_unbind`, " +
                    "чтобы отвязать и создать нового.",
                    ephemeral: !command.IsDmInteraction());
                return;
            }
        }
        catch (Exception storageEx)
        {
            BotLogger.Warn(LogCategory.Cmd,
                $"[VampireCreate] Страховочная проверка VampireStorage не удалась: " +
                $"{storageEx.GetType().Name}: {storageEx.Message}");
        }

        var existing = wizardSession;
        // Восстановленная сессия, которая уже завершена (Completed) — это
        // рудимент после рестарта бота. Если у пользователя больше нет
        // активного листа (например, /v_unbind его отвязал), то имеет
        // смысл сбросить зависшую Completed-сессию и начать заново.
        // Если же активный лист есть — мы уже ушли в «Отказ» выше.
        var wasCompletedAndGhost = existing != null
            && existing.Step == VampireWizardStep.Completed;
        var isFreshStart = existing == null || wasCompletedAndGhost;
        if (wasCompletedAndGhost)
        {
            BotLogger.Info(LogCategory.Cmd,
                $"[VampireCreate] Сессия в шаге Completed для {command.User.Id} на гилде {guildId.Value} " +
                "сброшена — пользователь снова зашёл в визард без активного листа.");
            existing = null;
        }
        BotLogger.Info(LogCategory.VtM,
            $"[VCreate] старт визарда: {(isFreshStart ? "fresh" : "resume")} " +
            $"user={command.User.Id} guild={guildId.Value} " +
            $"existingChar={(existing?.Draft != null ? existing.Draft.CharacterId.ToString() : "-")} " +
            $"existingStep={(existing != null ? existing.Step.ToString() : "-")}");
        if (isFreshStart)
        {
            existing = new VampireWizardSession
            {
                Step = VampireWizardStep.Concept,
                Draft = new VampireCharacter
                {
                    CharacterId = Guid.NewGuid(),
                    PlayerId = user.Id,
                    PlayerName = user.Username,
                    Generation = 13,
                    Hunger = 1,
                },
            };
            VampireWizardRegistry.Instance.Set(guildId.Value, user.Id, existing);
        }
        else
        {
            // Перезапуск поверх существующего визарда: запоминаем старое DmMessageId,
            // чтобы попытаться удалить его после открытия канала (удаление сообщения
            // требует уже открытого DM-канала).
        }

        IDMChannel? dm;
        try
        {
            // CreateDMChannelAsync помечен как возвращающий IDMChannel? в Discord.NET —
            // на практике всегда возвращает значение, но для CS8602 явно аннотируем
            // локальную переменную как nullable и проверяем ниже.
            dm = await user.CreateDMChannelAsync();
            if (dm == null)
            {
                await RespondOrFollowupAsync(command, deferSucceeded,
                    "Не удалось открыть личные сообщения: Discord вернул пустой канал. " +
                    "Разблокируйте ЛС в настройках Discord и повторите.",
                    ephemeral: !command.IsDmInteraction());
                return;
            }
            // После if-return компилятор всё ещё не считает dm non-null
            // (flow analysis не сшивает через ранний return в try-блоке).
            IDMChannel dmLocal = dm;
            existing!.DmChannelId = dmLocal.Id;
            existing!.DmChannelCache = dmLocal;
        }
        catch (Exception ex)
        {
            await RespondOrFollowupAsync(command, deferSucceeded,
                $"Не удалось открыть личные сообщения: {ex.Message}. " +
                "Разблокируйте ЛС в настройках Discord и повторите.",
                ephemeral: !command.IsDmInteraction());
            return;
        }
        // Flow-анализ компилятора не сшивает состояние через return внутри try —
        // повторно утверждаем non-null после успешного прохождения блока.
        IDMChannel dmChannel = dm!;

        // Если у сессии сохранился прошлый DmMessageId — пробуем удалить его,
        // чтобы DM не пух от устаревших экранов визарда после повторного /v_create.
        // Если сообщение уже недоступно (удалено вручную, бот перезапускался с
        // устаревшим id) — молча обнуляем id и работаем с новым сообщением.
        if (!isFreshStart && existing.DmMessageId.HasValue)
        {
            try
            {
                var oldMsg = await dmChannel.GetMessageAsync(existing.DmMessageId.Value);
                if (oldMsg != null) await oldMsg.DeleteAsync();
            }
            catch (Exception)
            {
                // Сообщение уже удалено/недоступно — ничего не делаем.
            }
            finally
            {
                existing.DmMessageId = null;
                existing.PendingAskMessageId = null;
                existing.PendingErrorMessageIds.Clear();
            }
        }

        // Доп. страховка: в DM могли остаться «осиротевшие» экраны визарда
        // от старых версий бота (когда DmMessageId не персистился между
        // рестартами). Идём по последним 20 сообщениям DM и удаляем все
        // embed'ы от бота, чей заголовок похож на «Шаг N…» — они точно
        // от визарда и в текущем сеансе больше не нужны.
        //
        // Делается ТОЛЬКО при перезапуске поверх существующей сессии
        // (isFreshStart == false) — на первом старте DM пуст, чистить
        // нечего.
        if (!isFreshStart)
        {
            await CleanupOrphanedWizardScreensAsync(dmChannel);
        }

        try
        {
            await VampireWizardDmHandler.RenderCurrentStepAsync(dmChannel, existing);
        }
        catch (Exception ex)
        {
            await RespondOrFollowupAsync(command, deferSucceeded,
                $"Ошибка при отправке экрана визарда в ЛС: {ex.Message}",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        await RespondOrFollowupAsync(command, deferSucceeded,
            "📨 Продолжение создания персонажа — в личных сообщениях с ботом.",
            ephemeral: true);
    }

    /// <summary>
    /// <summary>
    /// Префикс customId для кнопок меню выбора, которое <see cref="HandleCreateAsync"/>
    /// показывает, если у пользователя уже есть драфт или готовые персонажи.
    /// Обрабатываются в <c>Program.cs</c> (там же, где и остальные кнопки VtM).
    /// </summary>
    public static class CreateChoice
    {
        public const string Prefix = "vtm_create_choice";

        public const string ActionContinue = "continue";
        public const string ActionNew = "new";
        public const string ActionRerender = "rerender";

        public static string BuildId(string action) => $"{Prefix}:{action}";
        public static string BuildRerenderId(Guid characterId) => $"{Prefix}:{ActionRerender}:{characterId:N}";

        public static bool TryParse(string customId, out string action, out Guid characterId)
        {
            action = string.Empty;
            characterId = Guid.Empty;
            if (string.IsNullOrEmpty(customId)) return false;
            if (!customId.StartsWith(Prefix + ":", StringComparison.Ordinal)) return false;
            var parts = customId.Split(':', 3);
            if (parts.Length < 2) return false;
            action = parts[1];
            if (action == ActionRerender)
            {
                if (parts.Length < 3) return false;
                return Guid.TryParseExact(parts[2], "N", out characterId);
            }
            return true;
        }
    }

    /// <summary>
    /// Показать embed с тремя рядами кнопок: «Продолжить создание»,
    /// «Создать нового», «Перерендерить готового &lt;имя&gt;». Вызывается
    /// из <see cref="HandleCreateAsync"/>, когда у игрока уже есть или
    /// драфт, или готовые персонажи.
    /// </summary>
    private static async Task SendCreateChoiceMenuAsync(
        SocketSlashCommand command,
        bool deferSucceeded,
        ulong guildId,
        SocketGuildUser user,
        bool hasDraft,
        IReadOnlyList<VampireCharacter> readyCharacters)
    {
        var cb = new ComponentBuilder();
        int row = 0;

        if (hasDraft)
        {
            cb.WithButton(
                "📝 Продолжить создание",
                CreateChoice.BuildId(CreateChoice.ActionContinue),
                ButtonStyle.Primary,
                row: row);
            row++;
        }

        // «Создать нового» — всегда, чтобы можно было завести второго/третьего
        // персонажа для теста. С предупреждением, если драфт уже есть.
        var newLabel = hasDraft
            ? "⚠️ Создать нового (черновик будет потерян)"
            : "➕ Создать нового персонажа";
        cb.WithButton(
            newLabel,
            CreateChoice.BuildId(CreateChoice.ActionNew),
            ButtonStyle.Success,
            row: row);
        row++;

        // По кнопке на каждого готового — перерендер его листа.
        // Discord лимит — 25 кнопок на сообщение, в пересчёте на 5 в ряд
        // это 5 рядов; обычно у игрока 1-2 персонажа, так что проблемы нет.
        foreach (var c in readyCharacters)
        {
            if (row >= 5) break; // защитный лимит
            var label = string.IsNullOrWhiteSpace(c.Clan)
                ? $"🔄 Перерендерить «{c.CharacterName}»"
                : $"🔄 Перерендерить «{c.CharacterName}» ({c.Clan})";
            cb.WithButton(
                label,
                CreateChoice.BuildRerenderId(c.CharacterId),
                ButtonStyle.Secondary,
                row: row);
            row++;
        }

        // Описание embed'а: что именно доступно.
        var descLines = new List<string>();
        if (hasDraft) descLines.Add("📝 Есть незаконченный черновик — можно продолжить с текущего шага.");
        if (readyCharacters.Count > 0)
        {
            descLines.Add(readyCharacters.Count == 1
                ? "🎭 У тебя уже есть готовый персонаж — можно перерендерить его лист."
                : $"🎭 У тебя есть {readyCharacters.Count} готовых персонажа — выбери, какого перерендерить.");
        }
        if (hasDraft)
            descLines.Add("⚠️ Создание нового **сбросит** текущий черновик.");
        var description = string.Join("\n", descLines);

        var eb = new EmbedBuilder
        {
            Title = "Создание персонажа VtM",
            Color = VampireSheetEmbed.DefaultColor,
            Description = description,
        };

        // Старое choice-меню игрока (если ещё живо) — снимаем кнопки до
        // отправки нового: иначе после повторного /v_create висят два меню,
        // и клик по устаревшему сбрасывает сессию нового визарда.
        try { await VampireCreateChoiceMenuLedger.TryDeactivateForUserAsync(user.Id); }
        catch { /* best-effort */ }

        try
        {
            if (deferSucceeded)
            {
                var sent = await command.FollowupAsync(
                    embed: eb.Build(),
                    components: cb.Build(),
                    ephemeral: !command.IsDmInteraction());
                // Фиксируем токен интеракции и msgId меню: это единственный
                // способ потом снять кнопки с ephemeral-followup (PATCH через
                // interaction token; после 15 минут токен мёртв — но и кнопки
                // к тому времени уже не срабатывают).
                VampireCreateChoiceMenuLedger.Register(
                    command.ApplicationId,
                    command.Token,
                    sent?.Id ?? 0,
                    user.Id, guildId);
                BotLogger.Info(LogCategory.VtM,
                    $"[VCreateChoice] меню отправлена msg={sent?.Id.ToString() ?? "-"} appId={command.ApplicationId} " +
                    $"user={user.Id} guild={guildId} rows={row}");
            }
            else
            {
                await command.RespondAsync(
                    embed: eb.Build(),
                    components: cb.Build(),
                    ephemeral: !command.IsDmInteraction());
                BotLogger.Info(LogCategory.VtM,
                    $"[VCreateChoice] меню отправлена (respond, defer был неудачен) " +
                    $"user={user.Id} guild={guildId} rows={row}");
            }
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Cmd,
                $"[VampireCreate] SendCreateChoiceMenu failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Ответить пользователю либо через FollowupAsync (если Defer прошёл),
    /// либо через первичный RespondAsync (если Defer упал). Любые ошибки
    /// сети глотаются — DM-сообщение визарда юзер уже получил/увидит.
    /// </summary>
    private static async Task RespondOrFollowupAsync(SocketSlashCommand command, bool deferSucceeded, string text, bool ephemeral)
    {
        try
        {
            if (deferSucceeded)
            {
                await command.FollowupAsync(text, ephemeral: ephemeral);
            }
            else
            {
                await command.RespondAsync(text, ephemeral: ephemeral);
            }
        }
        catch (Exception ex)
        {
            // 10062/10015 — токен протух; ничего не сделать, юзер
            // увидит «Приложение не отвечает» или сообщение в DM.
            BotLogger.Warn(LogCategory.Cmd, $"[VampireCreate] RespondOrFollowup failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Удалить «осиротевшие» экраны визарда в DM, оставшиеся от старых
    /// версий бота (когда <c>DmMessageId</c> не сохранялся между рестартами
    /// и предыдущие экраны визарда оставались висеть в DM).
    ///
    /// <para>Идём по последним <c>20</c> сообщениям DM и удаляем те, которые
    /// похожи на экран визарда: автор — бот, и есть embed с заголовком
    /// «Шаг N…». Обычные текстовые сообщения бота (ephemeral/followup
    /// всплывают в канале, не в DM) не трогаем.</para>
    ///
    /// <para>Делается ТОЛЬКО при перезапуске поверх существующей сессии
    /// (<c>isFreshStart == false</c>) — на первом старте DM пуст.</para>
    ///
    /// <para>Любые сетевые ошибки глотаются: если DM уже подчищен
    /// пользователем или бот потерял права — это не критично,
    /// <see cref="RenderCurrentStepAsync"/> всё равно отрисует свежий экран.</para>
    /// </summary>
    private static async Task CleanupOrphanedWizardScreensAsync(IDMChannel dm)
    {
        if (dm == null) return;

        System.Collections.Generic.IEnumerable<IMessage> recent;
        try
        {
            recent = await dm.GetMessagesAsync(limit: 20).FlattenAsync().ConfigureAwait(false);
        }
        catch
        {
            return;
        }

        int removed = 0;
        foreach (var msg in recent)
        {
            try
            {
                if (msg.Author.IsBot != true) continue;
                if (msg is not IUserMessage um) continue;
                if (um.Embeds == null || um.Embeds.Count == 0) continue;

                bool looksLikeWizardScreen = false;
                foreach (var embed in um.Embeds)
                {
                    var title = embed.Title;
                    if (!string.IsNullOrEmpty(title)
                        && title.StartsWith("Шаг ", StringComparison.Ordinal))
                    {
                        looksLikeWizardScreen = true;
                        break;
                    }
                }
                if (!looksLikeWizardScreen) continue;

                await um.DeleteAsync();
                removed++;
            }
            catch
            {
                // Уже удалили или нет прав — пропускаем.
            }
        }

        if (removed > 0)
            BotLogger.Info(LogCategory.VtM,
                $"[VampireCreate] Очищено {removed} устаревших экранов визарда в DM.");
    }

    // ── Private helpers (sheet DM/public) ─────────────────────────────────────

    private static async Task SendSheetToDmAsync(
        SocketSlashCommand command,
        VampireCharacter character,
        VampireDisplayIndex displayIndex,
        ulong guildId)
    {
        ulong recipientId = command.User.Id;
        var userOpt = VampireCommandHelpers.GetUser(command, "user");
        if (userOpt.HasValue) recipientId = userOpt.Value.id;

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null)
        {
            await command.RespondAsync("Не удалось получить гильдию для отправки в личку.", ephemeral: !command.IsDmInteraction());
            return;
        }

        var recipient = guild.GetUser(recipientId);
        if (recipient == null)
        {
            await command.RespondAsync($"<@{recipientId}> не найден на сервере.", ephemeral: !command.IsDmInteraction());
            return;
        }

        IUserMessage dmMessage;
        try
        {
            var dm = await recipient.CreateDMChannelAsync();
            var storage = await VampireStorageCache.GetAsync(guildId);
            var (showToggle, isActive) = VampireSheetComponents.ResolveActiveToggle(
                storage, guildId, character);

            // L4: если у персонажа уже есть зарегистрированный лист в DM —
            // удаляем его, чтобы не плодить дубли при повторных вызовах
            // /v_send. Старое сообщение могло уже быть удалено вручную;
            // в этом случае просто убираем регистрацию через UnregisterAsync.
            var oldSheet = displayIndex.GetDmSheetWithButtons(
                character.CharacterId.ToString("N"));
            if (oldSheet != null)
            {
                try
                {
                    var oldCh = await dm.GetMessageAsync(oldSheet.MessageId);
                    if (oldCh is IUserMessage oldUm) await oldUm.DeleteAsync();
                }
                catch
                {
                    /* сообщение уже удалено — не критично */
                }
                await displayIndex.UnregisterAsync(oldSheet.ChannelId, oldSheet.MessageId);
            }

            dmMessage = await dm.SendMessageAsync(
                embed: VampireSheetEmbed.Build(character),
                components: VampireSheetComponents.Build(
                    character,
                    showActiveToggle: showToggle,
                    isActive: isActive,
                    showExperienceButton: true,
                    showFrenzyButton: true,
                    showBlushButton: true,
                    guildId: guildId));
        }
        catch (Exception ex)
        {
            await command.RespondAsync(
                $"Не удалось отправить личное сообщение <@{recipientId}>: {ex.Message}",
                ephemeral: !command.IsDmInteraction());
            return;
        }

        await displayIndex.RegisterAsync(
            character.CharacterId.ToString("N"),
            dmMessage.Channel.Id,
            dmMessage.Id,
            SheetMessageKind.DmSheetWithButtons);
        await displayIndex.SaveAsync();

        await command.RespondAsync(
            $"✉️ Лист «{character.CharacterName}» отправлен в личку <@{recipientId}>.\n" +
            "Под листом кнопки Описание / Воля / Здоровье — нажатие переключает блоки.",
            ephemeral: !command.IsDmInteraction());
    }

    private static async Task SendSheetPublicAsync(
        SocketSlashCommand command,
        VampireCharacter character,
        VampireDisplayIndex displayIndex,
        ulong guildId)
    {
        var msg = await command.Channel.SendMessageAsync(embed: VampireSheetEmbed.Build(character));

        // Под листом — тем же сообщением-цепочкой отправляем описание + аватар
        // (embed «Описание» = Bio + ThumbnailUrl-аватар; null, если пусты).
        // По содержимому это дубликат DM-блока «Описание», чтобы на сервере
        // не приходилось отдельно звать бота в личку.
        // Приватные блоки «Инвентарь»/«Известные факты» на сервер не выводятся —
        // они видны только в личном блоке «Описание».
        var desc = VampireDescriptionEmbed.Build(character, includePrivate: false);
        if (desc != null)
            await command.Channel.SendMessageAsync(embed: desc);

        await displayIndex.RegisterAsync(
            character.CharacterId.ToString("N"),
            msg.Channel.Id,
            msg.Id,
            SheetMessageKind.PublicSheet);
        await displayIndex.SaveAsync();

        await command.RespondAsync($"📜 Лист «{character.CharacterName}» опубликован.", ephemeral: true);
    }
}
