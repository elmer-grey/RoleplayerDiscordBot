using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using RPBot.Util;

namespace RPBot.VtM;

/// <summary>
/// Обработка упрощённого визарда NPC (блок G ST-инструментария): меню в ЛС,
/// кнопки шагов, текстовые ответы. Все шаги разблокированы, ввод без капов
/// (решение владельца). NPC сохраняется с PlayerId = 0 — не привязан ни к
/// кому, правка через /v_stedit.
/// </summary>
public static class VampireNpcWizardDmHandler
{
    /// <summary>Задержка автоудаления подсказки в ЛС (секунды).</summary>
    public const int PromptLifetimeSeconds = 300;

    /// <summary>Задержка автоудаления результата (секунды).</summary>
    public const int ResultLifetimeSeconds = 60;

    private static readonly IReadOnlyList<string> AttributeCatalog =
        VampireParameterCatalog.Physical
            .Concat(VampireParameterCatalog.Social)
            .Concat(VampireParameterCatalog.Mental)
            .ToList();

    private static readonly IReadOnlyList<string> AbilityCatalog =
        VampireParameterCatalog.Talents
            .Concat(VampireParameterCatalog.Skills)
            .Concat(VampireParameterCatalog.Knowledges)
            .ToList();

    // ─── Запуск: отправить меню ─────────────────────────────────────────

    /// <summary>Создать/переоткрыть меню NPC-визарда в DM. Возвращает сообщение-меню.</summary>
    public static async Task<IUserMessage> SendMenuAsync(
        IDMChannel dm, VampireNpcWizardSession session)
    {
        var msg = await dm.SendMessageAsync(
            embed: BuildMenuEmbed(session, awaitingStep: null),
            components: VampireNpcWizardComponents.Menu(session.IsHuman));
        session.DmChannel = dm;
        session.MenuMessageId = msg.Id;
        BotLogger.Info(LogCategory.System,
            $"[v_npc][SENT] menu user={session.UserId} guild={session.GuildId} msg={msg.Id}");
        return msg;
    }

    // ─── Кнопки меню ────────────────────────────────────────────────────

    /// <summary>Обработчик кнопок меню (маршрутизация из Program.ProcessButtonAsync).</summary>
    public static async Task HandleButtonAsync(SocketMessageComponent component)
    {
        if (!VampireNpcWizardComponents.TryParse(component.Data.CustomId, out var action))
            return; // не наша кнопка (защита от мусорных customId)

        var session = VampireNpcWizardRegistry.Instance.GetByUser(component.User.Id);
        if (session == null)
        {
            await SafeEphemeralAsync(component,
                "❌ Сессия NPC-визарда не найдена. Запустите `/v_stnpc` заново.");
            return;
        }

        switch (action)
        {
            case VampireNpcWizardAction.Save:
                await HandleSaveButtonAsync(component, session);
                return;
            case VampireNpcWizardAction.Cancel:
                await HandleCancelButtonAsync(component, session);
                return;
            case VampireNpcWizardAction.Kind:
                await HandleKindButtonAsync(component, session);
                return;
            default:
                await HandleStepButtonAsync(component, session, action);
                return;
        }
    }

    /// <summary>
    /// Кнопка «🚶 Человек / 🧛 Вампир»: переключить создаваемое существо
    /// (по умолчанию — вампир; решение владельца). Черновик остаётся.
    /// </summary>
    private static async Task HandleKindButtonAsync(
        SocketMessageComponent component, VampireNpcWizardSession session)
    {
        lock (session.Gate)
        {
            session.IsHuman = !session.IsHuman;
            session.PendingPrompt = VampireNpcWizardPrompt.None;
        }

        var mode = session.IsHuman ? "человека" : "вампира";
        BotLogger.Info(LogCategory.System,
            $"[v_npc][KIND] user={session.UserId} guild={session.GuildId} now={mode}");

        try
        {
            await component.UpdateAsync(props =>
            {
                props.Embed = BuildMenuEmbed(session, awaitingStep: null);
                props.Components = VampireNpcWizardComponents.Menu(session.IsHuman);
            });
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_npc] Переключение вида: меню не обновилось: {ex.Message}");
        }
    }

    private static async Task HandleStepButtonAsync(
        SocketMessageComponent component, VampireNpcWizardSession session,
        VampireNpcWizardAction action)
    {
        var promptKind = action switch
        {
            VampireNpcWizardAction.Concept => VampireNpcWizardPrompt.Concept,
            VampireNpcWizardAction.Attributes => VampireNpcWizardPrompt.Attributes,
            VampireNpcWizardAction.Abilities => VampireNpcWizardPrompt.Abilities,
            VampireNpcWizardAction.Disciplines => VampireNpcWizardPrompt.Disciplines,
            VampireNpcWizardAction.Merits => VampireNpcWizardPrompt.Merits,
            VampireNpcWizardAction.Flaws => VampireNpcWizardPrompt.Flaws,
            VampireNpcWizardAction.State => VampireNpcWizardPrompt.State,
            _ => VampireNpcWizardPrompt.None,
        };

        var stepName = PromptTitle(promptKind);
        lock (session.Gate)
        {
            session.PendingPrompt = promptKind;
        }

        // Ack кнопки обновлением меню (edit-in-place, в описании — подсказка).
        try
        {
            await component.UpdateAsync(props =>
            {
                props.Embed = BuildMenuEmbed(session, awaitingStep: stepName);
                props.Components = VampireNpcWizardComponents.Menu(session.IsHuman);
            });
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_npc] UpdateAsync меню не удался: {ex.Message}");
        }

        // Подсказка с форматом — обычным сообщением в DM (автоудаление).
        try
        {
            var dm = session.DmChannel ?? await component.User.CreateDMChannelAsync();
            session.DmChannel = dm;
            var prompt = await dm.SendMessageAsync(PromptText(promptKind, session.IsHuman));
            WizardMessageCleaner.ScheduleAsync(prompt, PromptLifetimeSeconds);
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_npc] Подсказка не отправлена: {ex.Message}");
        }

        BotLogger.Info(LogCategory.System,
            $"[v_npc][STEP] user={session.UserId} guild={session.GuildId} step={stepName}");
    }

    private static async Task HandleSaveButtonAsync(
        SocketMessageComponent component, VampireNpcWizardSession session)
    {
        string? error = null;
        lock (session.Gate)
        {
            var name = (session.Draft.CharacterName ?? "").Trim();
            if (name.Length == 0)
                error = "Сначала дай NPC имя — кнопка «1️⃣ Имя и клан».";
        }

        if (error != null)
        {
            await SafeEphemeralAsync(component, "❌ " + error);
            return;
        }

        lock (session.Gate)
        {
            VampireNpcWizardParser.FinalizeStateDefaults(session);
        }

        VampireCharacter saved;
        try
        {
            var storage = await VampireStorageCache.GetAsync(session.GuildId);
            if (storage == null)
            {
                await SafeEphemeralAsync(component,
                    "❌ Хранилище персонажей недоступно. Попробуй ещё раз позже.");
                return;
            }
            lock (session.Gate)
            {
                saved = session.Draft;
            }
            await storage.UpsertAsync(saved);
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.System,
                $"[v_npc] Сохранение NPC не удалось: {ex.GetType().Name}: {ex.Message}");
            await SafeEphemeralAsync(component, "❌ Не удалось сохранить NPC. Попробуй ещё раз.");
            return;
        }

        VampireNpcWizardRegistry.Instance.Remove(session.GuildId, session.UserId);

        var savedName = saved.CharacterName;
        BotLogger.Info(LogCategory.System,
            $"[v_npc][SAVED] user={session.UserId} guild={session.GuildId} " +
            $"name='{savedName}' char={saved.CharacterId} playerId=0");

        // Меню → финальное сообщение (и через минуту — автоудаление).
        var eb = new EmbedBuilder
        {
            Title = "✅ NPC сохранён",
            Color = VampireSheetEmbed.DefaultColor,
            Description = $"**{savedName}** записан в хранилище сервера без привязки к игроку.\n" +
                "Правка всех полей — `/v_stedit`; лист в ЛС — кнопка «Описание» на листе.\n" +
                "Панель партии ведёт подсуд только привязанных — NPC туда не попадает.",
        };

        try
        {
            await component.UpdateAsync(props =>
            {
                props.Embed = eb.Build();
                props.Components = new ComponentBuilder().Build();
            });
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System, $"[v_npc] Финальное меню не обновилось: {ex.Message}");
        }

        await ScheduleMenuCleanupAsync(session, ResultLifetimeSeconds);
    }

    private static async Task HandleCancelButtonAsync(
        SocketMessageComponent component, VampireNpcWizardSession session)
    {
        VampireNpcWizardRegistry.Instance.Remove(session.GuildId, session.UserId);
        BotLogger.Info(LogCategory.System,
            $"[v_npc][CANCELLED] user={session.UserId} guild={session.GuildId}");

        var eb = new EmbedBuilder
        {
            Title = "Визард NPC отменён",
            Color = Color.DarkerGrey,
            Description = "Черновик удалён. Запустить заново — `/v_stnpc`.",
        };
        try
        {
            await component.UpdateAsync(props =>
            {
                props.Embed = eb.Build();
                props.Components = new ComponentBuilder().Build();
            });
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System, $"[v_npc] Отменяющее меню не обновилось: {ex.Message}");
        }

        await ScheduleMenuCleanupAsync(session, 10);
    }

    // ─── Текстовые ответы ───────────────────────────────────────────────

    /// <summary>
    /// Хук для Program.HandleCommandAsync (ветка DM). True — сообщение
    /// съедено визардом.
    /// </summary>
    public static async Task<bool> TryHandleTextAsync(SocketUserMessage message)
    {
        if (!(message.Channel is IDMChannel)) return false;
        if (message.Author.IsBot) return false;

        var session = VampireNpcWizardRegistry.Instance.GetByUser(message.Author.Id);
        if (session == null) return false;
        if (session.PendingPrompt == VampireNpcWizardPrompt.None) return false;

        var text = (message.Content ?? string.Empty).Trim();
        if (text.Length == 0) return false;

        var prompt = session.PendingPrompt;
        BotLogger.Info(LogCategory.System,
            $"[v_npc][INPUT] user={session.UserId} guild={session.GuildId} " +
            $"prompt={prompt} len={text.Length}");

        List<string>? notes = null;
        string? errorMessage = null;

        lock (session.Gate)
        {
            errorMessage = ParseAndApply(session, prompt, text, out notes);
            if (errorMessage == null)
            {
                session.PendingPrompt = VampireNpcWizardPrompt.None;
            }
        }

        if (errorMessage != null)
        {
            // Перезапрос: prompt остаётся активным.
            try
            {
                var err = await message.Channel.SendMessageAsync(
                    "❌ Не понял часть ввода — пришли шаг ещё раз целиком.\n" + errorMessage);
                WizardMessageCleaner.ScheduleAsync(err, 20);
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.System,
                    $"[v_npc] Ошибка не отправлена: {ex.Message}");
            }
            try { await message.AddReactionAsync(new Emoji("❌")); } catch { }
            return true;
        }

        foreach (var note in notes ?? new List<string>())
        {
            try
            {
                var ack = await message.Channel.SendMessageAsync(note);
                WizardMessageCleaner.ScheduleAsync(ack, 15);
            }
            catch { }
        }
        try { await message.AddReactionAsync(new Emoji("✅")); } catch { }

        await RefreshMenuAsync(session);
        return true;
    }

    /// <summary>
    /// Разобрать текст и применить к черновику. Возвращает текст ошибки
    /// (null — ок). Вызывается под <see cref="VampireNpcWizardSession.Gate"/>.
    /// </summary>
    private static string? ParseAndApply(
        VampireNpcWizardSession session, VampireNpcWizardPrompt prompt,
        string text, out List<string>? notes)
    {
        notes = null;
        var draft = session.Draft;

        switch (prompt)
        {
            case VampireNpcWizardPrompt.Concept:
            {
                var error = VampireNpcWizardParser.ParseConcept(
                    text, out var name, out var clan, out var bio,
                    isHuman: session.IsHuman);
                if (error != null) return error;
                draft.CharacterName = name!;
                if (clan != null) draft.Clan = clan;
                if (bio != null) draft.Bio = bio;
                return null;
            }
            case VampireNpcWizardPrompt.Attributes:
            {
                var parsed = new VampireNpcParsedList();
                VampireNpcWizardParser.ParseIntoList(text, AttributeCatalog, allowUnknownNames: false, parsed);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyNameValueList(parsed, draft);
                return null;
            }
            case VampireNpcWizardPrompt.Abilities:
            {
                var parsed = new VampireNpcParsedList();
                VampireNpcWizardParser.ParseIntoList(text, AbilityCatalog, allowUnknownNames: false, parsed);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyNameValueList(parsed, draft);
                return null;
            }
            case VampireNpcWizardPrompt.Disciplines:
            {
                var parsed = new VampireNpcParsedList();
                VampireNpcWizardParser.ParseIntoList(
                    text, VampireParameterCatalog.AllDisciplines, allowUnknownNames: true, parsed);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyDisciplines(parsed, draft);
                return null;
            }
            case VampireNpcWizardPrompt.Merits:
            {
                var parsed = new VampireNpcParsedList();
                VampireNpcWizardParser.ParseMeritsFlaws(text, parsed);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyMeritsFlaws(parsed, draft, isMerit: true);
                return null;
            }
            case VampireNpcWizardPrompt.Flaws:
            {
                var parsed = new VampireNpcParsedList();
                VampireNpcWizardParser.ParseMeritsFlaws(text, parsed);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyMeritsFlaws(parsed, draft, isMerit: false);
                return null;
            }
            case VampireNpcWizardPrompt.State:
            {
                var parsed = new VampireNpcParsedState();
                VampireNpcWizardParser.ParseState(text, parsed, isHuman: session.IsHuman);
                if (parsed.HasErrors) return FormatErrors(parsed.Errors);
                VampireNpcWizardParser.ApplyState(parsed, draft);
                var keys = VampireNpcWizardParser.ExplicitStateKeys(parsed);
                foreach (var key in keys) session.StateSet.Add(key);
                notes = StateNotes(parsed, draft);
                return null;
            }
            default:
                return "Неизвестный шаг визарда.";
        }
    }

    private static string FormatErrors(List<string> errors)
    {
        var lines = errors.Take(5).Select(e => "• " + e);
        return string.Join("\n", lines);
    }

    private static List<string> StateNotes(VampireNpcParsedState parsed, VampireCharacter draft)
    {
        var notes = new List<string>();
        if (parsed.WillpowerPoints is { } pts)
        {
#pragma warning disable CS0618
            var ceiling = VampireFinishingResolver.ComputeWillpower(draft);
#pragma warning restore CS0618
            if (pts > ceiling && ceiling >= 0)
                notes.Add($"ℹ️ Точки воли {pts} прижмутся к отображаемой Воле ({ceiling}) при сохранении.");
        }
        return notes;
    }

    // ─── Меню: embed и подсказки ────────────────────────────────────────

    /// <summary>Показать текущий черновик в открытом меню (edit-in-place).</summary>
    private static async Task RefreshMenuAsync(VampireNpcWizardSession session)
    {
        var menu = await GetMenuMessageAsync(session);
        if (menu == null) return;
        try
        {
            await menu.ModifyAsync(props =>
            {
                props.Embed = BuildMenuEmbed(session, awaitingStep: null);
                props.Components = VampireNpcWizardComponents.Menu(session.IsHuman);
            });
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System,
                $"[v_npc] Меню не обновилось: {ex.Message}");
        }
    }

    private static async Task<IUserMessage?> GetMenuMessageAsync(VampireNpcWizardSession session)
    {
        if (session.MenuMessageId == 0) return null;
        try
        {
            var dm = session.DmChannel ?? await session.GetUserChannelAsync();
            session.DmChannel = dm;
            return await dm.GetMessageAsync(session.MenuMessageId) as IUserMessage;
        }
        catch
        {
            return null;
        }
    }

    private static async Task ScheduleMenuCleanupAsync(VampireNpcWizardSession session, int seconds)
    {
        try
        {
            var menu = await GetMenuMessageAsync(session);
            if (menu != null)
                WizardMessageCleaner.ScheduleAsync(menu, seconds);
        }
        catch { }
    }

    /// <summary>Embed меню-визарда: инструкция + сводка черновика.</summary>
    public static Embed BuildMenuEmbed(VampireNpcWizardSession session, string? awaitingStep)
    {
        var modeLine = session.IsHuman
            ? "Сейчас создаёшь **смертного человека**: клан, дисциплины и Голод неприменимы."
            : "Сейчас создаёшь **вампира**. Меняется кнопкой «🧛 Вампир / 🚶 Человек».";
        var description = "Упрощённый визард NPC: **без ограничений** — можно ставить " +
            "больше 3 точек в навыках, больше 3 в дисциплинах, пропуская любые шаги. " +
            "Жми кнопку шага, затем пришли текст в ЛС.\n" +
            modeLine + "\n" +
            "Готовый NPC сохраняется в хранилище сервера **без привязки к игроку**.\n";
        if (awaitingStep != null)
            description += $"\n⏳ **Жду текст в ЛС — шаг «{awaitingStep}»**.";

        var eb = new EmbedBuilder
        {
            Title = session.IsHuman ? "🚶 Создание NPC-человека" : "🧛 Создание NPC-вампира",
            Description = description,
            Color = VampireSheetEmbed.DefaultColor,
        };
        eb.WithFooter(session.IsHuman
            ? "VtM V20 · смертный NPC · Голод нет · дефолты: Воля 5, Человечность 7"
            : "VtM V20 · NPC-визард · дефолты: Голод 1, Воля 5, Человечность 7");

        eb.AddField(BuildSummaryField(session));
        return eb.Build();
    }

    /// <summary>Поле-сводка черновика NPC.</summary>
    private static EmbedFieldBuilder BuildSummaryField(VampireNpcWizardSession session)
    {
        lock (session.Gate)
        {
            var draft = session.Draft;
            var sb = new System.Text.StringBuilder();

            var name = (draft.CharacterName ?? "").Trim();
            sb.Append("👤 Имя: ").AppendLine(name.Length > 0 ? name : "_не задано_");
            if (session.IsHuman)
            {
                sb.AppendLine("🚶 Вид: смертный человек");
            }
            else
            {
                sb.Append("🧛 Клан: ")
                  .AppendLine((draft.Clan ?? "").Trim().Length > 0 ? draft.Clan!.Trim() : "_не задан_");
            }
            if ((draft.Bio ?? "").Length > 0)
            {
                var bio = draft.Bio!.Trim();
                var shortBio = bio.Length > 60 ? bio.Substring(0, 60) + "…" : bio;
                sb.Append("📜 Био: ").AppendLine(shortBio);
            }

            var attrs = AttributeCatalog
                .Select(n => (n, draft.GetAttributeValue(n)))
                .Where(t => t.Item2 > 0)
                .ToList();
            sb.Append("⚔️ Характеристики: ").AppendLine(
                attrs.Count > 0
                    ? string.Join(", ", attrs.Select(t => $"{t.n} {t.Item2}"))
                    : "_не заданы_");

            var abilities = AbilityCatalog
                .Select(n => (n, draft.GetAttributeValue(n)))
                .Where(t => t.Item2 > 0)
                .ToList();
            sb.Append("🎓 Способности: ").AppendLine(
                abilities.Count > 0
                    ? string.Join(", ", abilities.Select(t => $"{t.n} {t.Item2}"))
                    : "_не заданы_");

            if (!session.IsHuman && draft.Disciplines.Count > 0)
                sb.Append("🩸 Дисциплины: ").AppendLine(string.Join(", ",
                    draft.Disciplines.Select(kv => $"{kv.Key} {kv.Value}")));
            if (draft.Merits.Count > 0)
                sb.Append("✨ Достоинства: ").AppendLine(string.Join(", ",
                    draft.Merits.Select(kv => $"{kv.Key} {kv.Value}")));
            if (draft.Flaws.Count > 0)
                sb.Append("😈 Изъяны: ").AppendLine(string.Join(", ",
                    draft.Flaws.Select(kv => $"{kv.Key} {kv.Value}")));

            var healthLine = VampireTableEmbed.BuildHealthLine(draft);
            if (session.IsHuman)
            {
                sb.Append("⚙️ Состояние: Воля ")
                  .Append(VampireFinishingResolver.ComputeWillpower(draft))
                  .AppendLine();
            }
            else
            {
                sb.Append("⚙️ Состояние: Воля ")
                  .Append(VampireFinishingResolver.ComputeWillpower(draft))
                  .Append(", Голод ").Append(draft.Hunger)
                  .Append(", Человечность ")
                  .Append(VampireFinishingResolver.ComputeHumanity(draft))
                  .AppendLine();
            }
            sb.AppendLine(healthLine);

            var value = sb.ToString();
            if (value.Length > 1024)
                value = value.Substring(0, 1021) + "…";
            return new EmbedFieldBuilder
            {
                Name = "Черновик",
                Value = value,
                IsInline = false,
            };
        }
    }

    /// <summary>Текст подсказки для шага (отправляется обычным сообщением в DM).</summary>
    internal static string PromptText(VampireNpcWizardPrompt prompt, bool isHumanPrompt = false)
    {
        switch (prompt)
        {
            case VampireNpcWizardPrompt.Concept:
                if (isHumanPrompt)
                    return "Пришли имя создателя и краткое описание смертного:\n" +
                        "первая строка — **имя**, со второй — био (у человека клана нет).\n\n" +
                        "Пример:\n```\nМария Ковач\nПатологоанатом городского морга, знает дежурного копа\n```";
                return "Пришли имя и клан одним сообщением:\n" +
                    "первая строка — **имя**, вторая — **клан** (допустимы «—» или " +
                    "«без клана»), весь остальной текст — био.\n\n" +
                    "Пример:\n```\nМаркус\nГангрел\nСедой бродяга из пригородов\n```";
            case VampireNpcWizardPrompt.Attributes:
                return "Перечисли характеристики и значения — имена должны совпадать с листом:\n" +
                    CatalogLine(AttributeCatalog) + "\n\n" +
                    "Пример:\n```\nСила 4, Ловкость 3, Выносливость 2\nВосприятие 3, Интеллект 4, Смекалка 2\n```\n" +
                    $"Принимаю от 0 до {VampireNpcWizardParser.MaxDots} " +
                    "(книжная шкала — 1..5; выше — для старейшин и boss-NPC).";
            case VampireNpcWizardPrompt.Abilities:
                return "Перечисли способности и значения:\n" +
                    CatalogLine(AbilityCatalog) + "\n\n" +
                    "Пример:\n```\nАтлетика 3, Бдительность 2, Убеждение 4\n```";
            case VampireNpcWizardPrompt.Disciplines:
                return "Перечисли дисциплины и уровни:\n" +
                    CatalogLine(VampireParameterCatalog.AllDisciplines) + "\n\n" +
                    "Пример:\n```\nПотентность 2, Анимализм 1\n```\n" +
                    "Нестандартные имена (уникальные дисциплины старейшин) — тоже можно: " +
                    "просто напиши имя и уровень. 0 — убрать дисциплину.";
            case VampireNpcWizardPrompt.Merits:
                return "Перечисли достоинства: «Название ранг» (название произвольное).\n" +
                    "Пример:\n```\nРепутация Тореадора 2, Языки 3\n```\n" +
                    $"Ранг — от 0 до {VampireNpcWizardParser.MaxMfRank} (0 — удалить).";
            case VampireNpcWizardPrompt.Flaws:
                return "Перечисли изъяны: «Название ранг».\n" +
                    "Пример:\n```\nМедленная закалка врагов 1, Дурная слава 2\n```\n" +
                    $"Ранг — от 0 до {VampireNpcWizardParser.MaxMfRank} (0 — удалить).";
            case VampireNpcWizardPrompt.State:
                if (isHumanPrompt)
                    return "Перечисли поля состояния смертного — что нужно, остальное возьмут дефолты:\n" +
                        "• **Воля** n — постоянная Воля\n" +
                        "• **Точки воли** n — текущий запас (по умолчанию = Воля)\n" +
                        "• **Человечность** n — мораль смертного (опционально)\n" +
                        "• **Опыт** n\n" +
                        "• **Здоровье лёгкий/тяжёлый/губительный** n — отметки урона\n\n" +
                        "Пример:\n```\nВоля 4, Опыт 0\nЗдоровье лёгкий 2\n```\n" +
                        "Дефолты без ввода: Воля 5 · Опыт 0 · шкала пуста. Голод смертному не нужен.";
                return "Перечисли поля состояния — что нужно, остальное возьмут книжные дефолты:\n" +
                    "• **Воля** n — постоянная Воля (бонус над Смелостью)\n" +
                    "• **Точки воли** n — текущий запас (по умолчанию = Воля)\n" +
                    "• **Голод** 0–5 (0 = без голода: кровавых пометок нет; 1–5 — механика Зверя)\n" +
                    "• **Человечность** n · **Опыт** n\n" +
                    "• **Совесть** n, **Самоконтроль** n, **Смелость** n — добродетели\n" +
                    "• **Здоровье лёгкий/тяжёлый/губительный** n — отметки урона\n\n" +
                    "Пример:\n```\nВоля 7, Голод 2, Человечность 6\nСовесть 2, Самоконтроль 2, Смелость 3\nЗдоровье лёгкий 2\n```\n" +
                    "Дефолты без ввода: Воля 5 · Голод 1 · Человечность 7 · Опыт 0 · шкала пуста.";
            default:
                return "Неизвестный шаг.";
        }
    }

    private static string PromptTitle(VampireNpcWizardPrompt prompt) => prompt switch
    {
        VampireNpcWizardPrompt.Concept => "Имя и клан",
        VampireNpcWizardPrompt.Attributes => "Характеристики",
        VampireNpcWizardPrompt.Abilities => "Способности",
        VampireNpcWizardPrompt.Disciplines => "Дисциплины",
        VampireNpcWizardPrompt.Merits => "Достоинства",
        VampireNpcWizardPrompt.Flaws => "Изъяны",
        VampireNpcWizardPrompt.State => "Состояние",
        _ => "шаг",
    };

    /// <summary>Все имена каталога одной строкой через запятую.</summary>
    private static string CatalogLine(IReadOnlyList<string> catalog)
        => string.Join(", ", catalog) + ".";

    /// <summary>Ephemeral-ответ, глотающий сетевые ошибки (кнопка могла истечь).</summary>
    private static async Task SafeEphemeralAsync(SocketMessageComponent component, string text)
    {
        try
        {
            await component.RespondAsync(text, ephemeral: !component.IsDmInteraction());
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.System, $"[v_npc] Ephemeral не отправлен: {ex.Message}");
        }
    }
}