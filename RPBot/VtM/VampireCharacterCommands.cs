using System;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.SlashModules;
using RPBot.VtM;

namespace RPBot;

/// <summary>
/// Slash-команды модуля VtM, отвечающие за управление персонажами:
///<list type="bullet">
///   <item><c>/vampire_bind &lt;name&gt; [user]</c> — привязать к игроку (ST only).</item>
///   <item><c>/vampire_unbind &lt;name&gt;</c> — отвязать (ST only).</item>
///   <item><c>/vampire_show &lt;name&gt; [user] [where]</c> — лист в DM/публично.</item>
///   <item><c>/vampire_send &lt;name&gt; [user]</c> — принудительно в DM (ST only).</item>
///   <item><c>/vampire_create</c> — открыть визард в ЛС.</item>
/// </list>
/// Выделено из <see cref="VampireCommands"/> (бывший VtMCommands.cs)
/// для уменьшения размера файла.
/// </summary>
internal sealed class VampireCharacterCommands
{
    /// <summary><c>/vampire_bind</c>.</summary>
    public async Task HandleBindAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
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
            await command.RespondAsync("Укажите имя персонажа.", ephemeral: true);
            return;
        }
        if (!userOpt.HasValue)
        {
            await command.RespondAsync("Укажите пользователя (`user`).", ephemeral: true);
            return;
        }

        var storage = await VampireStorageCache.GetAsync(guildId.Value);
        var result = await storage.BindAsync(name, userOpt.Value.id);

        await command.RespondAsync(
            embed: VampireCommandHelpers.BindResultToEmbed(result, userOpt.Value.id),
            ephemeral: true);
    }

    /// <summary><c>/vampire_unbind</c>.</summary>
    public async Task HandleUnbindAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
            return;
        }
        // Пункт 11: права рассказчика больше не проверяются.

        var name = VampireCommandHelpers.GetString(command, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            await command.RespondAsync("Укажите имя персонажа.", ephemeral: true);
            return;
        }

        var storage = await VampireStorageCache.GetAsync(guildId.Value);
        var result = await storage.UnbindAsync(name);

        string text = result.Kind switch
        {
            VampireStorage.BindResultKind.Ok => $"✅ «{name}» отвязан. {result.Message}",
            VampireStorage.BindResultKind.NotFound => $"❌ {result.Message}",
            VampireStorage.BindResultKind.AlreadyBoundToSame => $"ℹ️ {result.Message}",
            _ => $"❓ Неизвестный исход: {result.Message}",
        };
        await command.RespondAsync(text, ephemeral: true);
    }

    /// <summary><c>/vampire_show</c> (DM-вариант; top-level <c>/vampire_show</c> показывает в канале).</summary>
    public async Task HandleShowAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
            return;
        }

        var name = VampireCommandHelpers.GetString(command, "name");
        var userOpt = VampireCommandHelpers.GetUser(command, "user");
        var whereRaw = VampireCommandHelpers.GetString(command, "where");
                // Баг fix 2026-09-27: для top-level /vampire_show (без where-параметра) по умолчанию
                // публикуем лист в текущем канале (как и сказано в описании команды «без кнопок»).
                // Для DM-варианта (/vampire_send) — Dm по умолчанию.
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
            await command.RespondAsync(decision.Message, ephemeral: true);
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

    /// <summary><c>/vampire_send</c>.</summary>
    public async Task HandleSendAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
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
            await command.RespondAsync(decision.Message, ephemeral: true);
            return;
        }

        var displayIndex = new VampireDisplayIndex(guildId.Value);
        await displayIndex.LoadAsync();
        await SendSheetToDmAsync(command, decision.Character!, displayIndex, guildId.Value);
    }

            /// <summary><c>/vampire_list [prefix]</c> — список всех персонажей на сервере.
            /// Опциональный аргумент <c>prefix</c> фильтрует по началу имени (case-insensitive).
            /// Это альтернатива substring-поиску в <c>/vampire_show name</c> — здесь
            /// результат полный, детерминированный и не зависит от таймаутов Discord autocomplete.</summary>
            public async Task HandleListAsync(SocketSlashCommand command)
            {
                var guildId = command.GuildId;
                if (!guildId.HasValue)
                {
                    await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
                    return;
                }

                var prefix = VampireCommandHelpers.GetString(command, "prefix");
                var storage = await VampireStorageCache.GetAsync(guildId.Value);
                var all = storage.ListAll();

                IEnumerable<VampireCharacter> filtered = all;
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    var p = prefix.Trim();
                    filtered = all.Where(c =>
                        c.CharacterName != null
                        && c.CharacterName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                }

                var list = filtered
                    .OrderBy(c => c.CharacterName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (list.Count == 0)
                {
                    var msg = string.IsNullOrWhiteSpace(prefix)
                        ? "На этом сервере пока нет персонажей."
                        : $"По префиксу «{prefix}» персонажи не найдены.";
                    await command.RespondAsync(msg, ephemeral: true);
                    return;
                }

                // Discord embed-лимит Value — 1024 символа. На каждого персонажа — одна строка.
                // При больших гильдиях показываем первые ~30 и говорим «и ещё N».
                const int MaxShown = 30;
                var shown = list.Take(MaxShown).ToList();
                var hidden = list.Count - shown.Count;

                var lines = shown.Select(c =>
                {
                    var player = string.IsNullOrWhiteSpace(c.PlayerName) ? "_без игрока_" : c.PlayerName;
                    var clan = string.IsNullOrWhiteSpace(c.Clan) ? "" : $" ({c.Clan})";
                    return $"• **{c.CharacterName}**{clan} — {player}";
                });

                var body = string.Join("\n", lines);
                if (hidden > 0)
                    body += $"\n\n_…и ещё {hidden}. Уточните префикс, чтобы сузить._";

                var header = string.IsNullOrWhiteSpace(prefix)
                    ? $"📜 Персонажи на этом сервере ({list.Count}):"
                    : $"📜 Персонажи по префиксу «{prefix}» ({list.Count}):";

                var eb = new EmbedBuilder
                {
                    Title = "Список персонажей",
                    Color = VampireSheetEmbed.DefaultColor,
                    Description = body,
                };

                await command.RespondAsync(embed: eb.Build(), ephemeral: true);
            }

            /// <summary><c>/vampire_show &lt;name&gt;</c>.</summary>
    public async Task HandleShowPublicAsync(SocketSlashCommand command)
    {
        var guildId = command.GuildId;
        if (!guildId.HasValue)
        {
            await command.RespondAsync("Команда доступна только на сервере.", ephemeral: true);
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
            await command.RespondAsync(decision.Message, ephemeral: true);
            return;
        }

        var displayIndex = new VampireDisplayIndex(guildId.Value);
        await displayIndex.LoadAsync();
        await SendSheetPublicAsync(command, decision.Character!, displayIndex, guildId.Value);
    }

    /// <summary><c>/vampire_create</c> — открыть визард в ЛС.</summary>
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
            await command.DeferAsync(ephemeral: true);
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
            await RespondOrFollowupAsync(command, deferSucceeded, "Команда доступна только на сервере.", ephemeral: true);
            return;
        }

        // Игрок явно запустил /vampire_create — больше не считаем его
        // сессию «восстановленной после рестарта», даже если он до этого
        // получил prompt «Найдена резервная копия листа» и проигнорировал.
        VampireWizardRegistry.Instance.ClearRecoveredFlag(guildId.Value, command.User.Id);

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null)
        {
            await RespondOrFollowupAsync(command, deferSucceeded, "Не удалось получить гильдию для запуска визарда.", ephemeral: true);
            return;
        }

        var user = guild.GetUser(command.User.Id);
        if (user == null)
        {
            await RespondOrFollowupAsync(command, deferSucceeded, "Не удалось определить пользователя на сервере.", ephemeral: true);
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
                    "Используй `/vampire_show`, чтобы посмотреть лист, или `/vampire_unbind`, " +
                    "чтобы отвязать и создать нового.",
                    ephemeral: true);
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
                    "Используй `/vampire_show`, чтобы посмотреть лист, или `/vampire_unbind`, " +
                    "чтобы отвязать и создать нового.",
                    ephemeral: true);
                return;
            }
        }
        catch (Exception storageEx)
        {
            BotLogger.Warn(LogCategory.Cmd,
                $"[VampireCreate] Страховочная проверка VampireStorage не удалась: " +
                $"{storageEx.GetType().Name}: {storageEx.Message}");
        }

        var existing = VampireWizardRegistry.Instance.Get(guildId.Value, user.Id);
        // Восстановленная сессия, которая уже завершена (Completed) — это
        // рудимент после рестарта бота. Если у пользователя больше нет
        // активного листа (например, /vampire_unbind его отвязал), то имеет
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
                    ephemeral: true);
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
                ephemeral: true);
            return;
        }
        // Flow-анализ компилятора не сшивает состояние через return внутри try —
        // повторно утверждаем non-null после успешного прохождения блока.
        IDMChannel dmChannel = dm!;

        // Если у сессии сохранился прошлый DmMessageId — пробуем удалить его,
        // чтобы DM не пух от устаревших экранов визарда после повторного /vampire_create.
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
                ephemeral: true);
            return;
        }

        await RespondOrFollowupAsync(command, deferSucceeded,
            "📨 Продолжение создания персонажа — в личных сообщениях с ботом.",
            ephemeral: true);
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
            await command.RespondAsync("Не удалось получить гильдию для отправки в личку.", ephemeral: true);
            return;
        }

        var recipient = guild.GetUser(recipientId);
        if (recipient == null)
        {
            await command.RespondAsync($"<@{recipientId}> не найден на сервере.", ephemeral: true);
            return;
        }

        IUserMessage dmMessage;
        try
        {
            var dm = await recipient.CreateDMChannelAsync();
            var storage = await VampireStorageCache.GetAsync(guildId);
            var (showToggle, isActive) = VampireSheetComponents.ResolveActiveToggle(
                storage, guildId, character);
            dmMessage = await dm.SendMessageAsync(
                embed: VampireSheetEmbed.Build(character),
                components: VampireSheetComponents.Build(
                    character,
                    showActiveToggle: showToggle,
                    isActive: isActive,
                    showExperienceButton: true,
                    showFrenzyButton: true,
                    guildId: guildId));
        }
        catch (Exception ex)
        {
            await command.RespondAsync(
                $"Не удалось отправить личное сообщение <@{recipientId}>: {ex.Message}",
                ephemeral: true);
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
            ephemeral: true);
    }

    private static async Task SendSheetPublicAsync(
        SocketSlashCommand command,
        VampireCharacter character,
        VampireDisplayIndex displayIndex,
        ulong guildId)
    {
        var msg = await command.Channel.SendMessageAsync(embed: VampireSheetEmbed.Build(character));

        await displayIndex.RegisterAsync(
            character.CharacterId.ToString("N"),
            msg.Channel.Id,
            msg.Id,
            SheetMessageKind.PublicSheet);
        await displayIndex.SaveAsync();

        await command.RespondAsync($"📜 Лист «{character.CharacterName}» опубликован.", ephemeral: true);
    }
}
