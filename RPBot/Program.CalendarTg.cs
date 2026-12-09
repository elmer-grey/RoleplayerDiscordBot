using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RPBot.Calendar;

namespace RPBot
{
    // Совпадает по типу с TelegramMirrorService.TgInlineButton.
    using TgInlineButton = TelegramMirrorService.TgInlineButton;

    /// <summary>
    /// Кнопочный Telegram-UI календаря в личке бота (partial Program).
    /// <para>
    /// Личный чат с ТГ-ботом сервера: команда «/календарь» или «календарь» открывает меню
    /// (Ближайшие / Категории / По месяцу / Мои подписки / Предложить / Справка). Экраны
    /// перерисовываются кнопками (callback_data «calk:*»), карточка события — фото+текст при
    /// наличии ImageUrl. Любой ТГ-юзер может смотреть и подписываться (подписка по chatId);
    /// заявка на событие подаётся экранным диалогом без Discord-ID, ответ о решении
    /// приходит в тот же ТГ-чат. Каждый ТГ-бот сервера обслуживает календарь своей гильдии.
    /// </para>
    /// </summary>
    public partial class Program
    {
        // ======================= Сессии =======================


        private enum TgCalAwait { None, Title, Desc, Date, Time, Category }

        private enum TgCalScreen { Home, Upcoming, Categories, CategoryList, MonthList, MonthPick, My, Propose, ProposeDesc, ProposeDate, ProposeCategory, Card, Help }

        /// <summary>Сессия меню календаря в ТГ: один зритель на ТГ-чат.</summary>
        private sealed class TgCalSession
        {
            public ulong GuildId { get; set; }
            /// <summary>Экранное сообщение с inline-клавиатурой (перерисовывается/удаляется).</summary>
            public int ScreenMessageId { get; set; }
            public long AuthorTgId { get; set; }
            public string AuthorUsername { get; set; } = "";
            public TgCalAwait Await { get; set; } = TgCalAwait.None;
            public TgCalScreen Screen { get; set; } = TgCalScreen.Home;
            /// <summary>Черновик заявки (диалог propose).</summary>
            public string AppTitle { get; set; } = "";
            public string AppDesc { get; set; } = "";
            public int AppDay { get; set; }
            public int AppMonth { get; set; }
            public int AppYear { get; set; }
            public int AppHour { get; set; } = -1;
            public int AppMinute { get; set; } = -1;
            public int AppCategory { get; set; }
            /// <summary>Последнее сообщение-ошибка (неверная дата/время) — удаляется при переходе к следующему шагу.</summary>
            public int LastErrorMsgId { get; set; }
            /// <summary>Название события из карточки (текстовый «⬅ К списку» находит экран назад).</summary>
            public string BackText { get; set; } = "home";
            public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        }

        private const int TgCalSessionTtlHours = 12;
        private const int TgCalTitleMax = 250;
        private const int TgCalDescMax = 2000;

        // callback_data-коды — с префиксом calk: (лимит ТГ 64 байта; НЕ путать с Discord cal*)
        private const string TgCalCbPrefix = "calk";
        private const string TgCalCbHome = "calk_h";
        private const string TgCalCbUpcoming = "calk_up";
        private const string TgCalCbCategories = "calk_cats";
        private const string TgCalCbMy = "calk_my";
        private const string TgCalCbPropose = "calk_pr";
        private const string TgCalCbHelp = "calk_q";
        private const string TgCalCbCancel = "calk_x";
        private const string TgCalCbCatPrefix = "calk_c:";          // + ключ категории (bday/holiday/session/other)
        private const string TgCalCbMonthPrefix = "calk_m:";        // + yyyy-mm — список месяца
        private const string TgCalCbMpPrefix = "calk_mp:";          // + yyyy-mm (◀▶ сдвиг) — pick месяца
        private const string TgCalCbEvPrefix = "calk_e:";           // + eventId — карточка
        private const string TgCalCbSubPrefix = "calk_s:";          // + eventId — цикл подписки
        private const string TgCalCbBack = "calk_b:";               // + screen-код назад: home|up|cats|cat|ml|my|pr
        private const string TgCalCbAppSend = "calk_go";
        private const string TgCalCbAppYear = "calk_y";
        private const string TgCalCbAppOnce = "calk_o";

        // ======================== Хранение сессий ========================

        private readonly object _tgCalLock = new();
        /// <summary>Сессии меню календаря по ключу ТГ-чата (только поллер-поток + лок).</summary>
        private readonly Dictionary<long, TgCalSession> _tgCalSessions = new();

        // ======================== Входная точка: личка ТГ ========================

        /// <summary>Это календарное личное сообщение: команда «/календарь»/«календарь» или есть активная сессия с вводом.</summary>
        private bool IsTgCalendarPrivateMessage(TelegramMirrorService.TgPrivateMessage pm)
        {
            var text = (pm.Text ?? "").Trim().TrimStart('/').ToLowerInvariant();
            if (text is "календарь" or "календ" or "calendar") return true;
            return TryGetTgCalSession(pm.ChatId) is { Await: not TgCalAwait.None };
        }

        /// <summary>Это календарный колбэк (префикс calk).</summary>
        private static bool IsTgCalendarCallback(TelegramMirrorService.TgCallbackQuery cbq)
            => cbq.Data.StartsWith(TgCalCbPrefix, StringComparison.Ordinal);

        /// <summary>Обработчик личных ТГ-сообщений календаря (mux пробрасывает до визарда).</summary>
        private async Task HandleTgCalendarPrivateMessageAsync(TelegramMirrorService.TgPrivateMessage pm)
        {
            var svc = _telegramMirrorService;
            if (svc == null) return;

            var token = pm.Token;
            var chatId = pm.ChatId;

            var text = (pm.Text ?? "").Trim();
            var commandLike = text.TrimStart('/').ToLowerInvariant() is "календарь" or "календ" or "calendar";
            var session = TryGetTgCalSession(chatId);

            if (commandLike)
            {
                var (guildId, cfg) = ResolveTgGuildByToken(token);
                if (guildId == 0)
                {
                    await SendTgCalTextAsync(svc, token, chatId, "Этот бот не привязан к серверу с календарём.");
                    return;
                }
                if (session == null || session.GuildId == guildId)
                    await StartTgCalSessionAsync(svc, token, chatId, guildId, pm, session);
                else
                    await StartTgCalSessionAsync(svc, token, chatId, guildId, pm, null);
                return;
            }

            // Активная сессия с ожиданием текста (диалог заявки).
            if (session == null) return;
            if (session.Await == TgCalAwait.None)
            {
                await SendTgCalTextAsync(svc, token, chatId,
                    "Меню календаря уже открыто — нажимайте кнопки под сообщением.\nЗаново: /календарь");
                return;
            }
            await TgCalAcceptTextAsync(svc, token, chatId, session, text);
        }

        private async Task StartTgCalSessionAsync(TelegramMirrorService svc, string token, long chatId,
            ulong guildId, TelegramMirrorService.TgPrivateMessage pm, TgCalSession? old)
        {
            lock (_tgCalLock)
            {
                if (old != null && old.ScreenMessageId != 0)
                    _ = svc.DeletePrivateMessageAsync(token, chatId, old.ScreenMessageId);
                _tgCalSessions.Remove(chatId);
            }
            var session = new TgCalSession
            {
                GuildId = guildId,
                AuthorTgId = pm.AuthorId,
                AuthorUsername = pm.AuthorUsername ?? "",
            };
            lock (_tgCalLock)
            {
                PruneTgCalSessions();
                _tgCalSessions[chatId] = session;
            }
            var homeText = TgCalBuildHomeText(guildId);
            var sent = await svc.SendPrivateKeyboardAsync(token, chatId, homeText, TgCalHomeButtons());
            lock (_tgCalLock)
            {
                if (sent != 0)
                {
                    session.ScreenMessageId = (int)sent;
                    session.Screen = TgCalScreen.Home;
                }
            }
            BotLogger.Info(LogCategory.Tg, $"[tg_calendar] меню открыто guild={guildId} chat={chatId}");
        }

        // ======================== Обработчик колбэков ========================

        /// <summary>Нажатия inline-кнопок календаря (calk:*). Вызывается из mux до визарда.</summary>
        private async Task HandleTgCalendarCallbackAsync(TelegramMirrorService.TgCallbackQuery cbq)
        {
            var svc = _telegramMirrorService;
            if (svc == null) return;
            var token = cbq.Token;
            var chatId = cbq.ChatId;

            var session = TryGetTgCalSession(chatId);
            if (session == null || session.ScreenMessageId != cbq.MessageId)
            {
                await svc.AnswerCallbackAsync(token, cbq.CallbackId, "Меню устарело. Отправьте /календарь");
                return;
            }
            if (session.AuthorTgId != cbq.AuthorId)
            {
                await svc.AnswerCallbackAsync(token, cbq.CallbackId, "Это чужое меню.");
                return;
            }

            var data = cbq.Data;
            if (data == TgCalCbAppSend)
                await TgCalAppSubmitAsync(svc, token, chatId, session, cbq.CallbackId);
            else if (data is TgCalCbAppYear or TgCalCbAppOnce)
                await TgCalAppPickYearlyAsync(svc, token, chatId, session, cbq.CallbackId, data == TgCalCbAppYear);
            else if (data.StartsWith(TgCalCbCatPrefix, StringComparison.Ordinal))
                await TgCalGoCatAsync(svc, token, chatId, session, cbq.CallbackId, data[TgCalCbCatPrefix.Length..]);
            else if (data.StartsWith(TgCalCbMpPrefix, StringComparison.Ordinal))
                await TgCalGoMonthAsync(svc, token, chatId, session, cbq.CallbackId, data[TgCalCbMpPrefix.Length..]);
            else if (data.StartsWith(TgCalCbSubPrefix, StringComparison.Ordinal))
                await TgCalSubCycleAsync(svc, token, chatId, session, cbq.CallbackId, data[TgCalCbSubPrefix.Length..]);
            else if (data.StartsWith(TgCalCbEvPrefix, StringComparison.Ordinal))
                await TgCalGoCardAsync(svc, token, chatId, session, cbq.CallbackId, data[TgCalCbEvPrefix.Length..]);
            else if (data.StartsWith(TgCalCbBack, StringComparison.Ordinal))
                await TgCalGoBackAsync(svc, token, chatId, session, cbq.CallbackId, data[TgCalCbBack.Length..]);
            else if (data == TgCalCbHome)
                await TgCalGoScreenAsync(svc, token, chatId, session, cbq.CallbackId, TgCalScreen.Home);
            else if (data == TgCalCbUpcoming)
                await TgCalGoScreenAsync(svc, token, chatId, session, cbq.CallbackId, TgCalScreen.Upcoming);
            else if (data == TgCalCbCategories)
                await TgCalGoScreenAsync(svc, token, chatId, session, cbq.CallbackId, TgCalScreen.Categories);
            else if (data == TgCalCbMy)
                await TgCalGoScreenAsync(svc, token, chatId, session, cbq.CallbackId, TgCalScreen.My);
            else if (data == TgCalCbPropose)
                await TgCalGoProposeAsync(svc, token, chatId, session, cbq.CallbackId);
            else if (data == TgCalCbHelp)
                await TgCalGoHelpAsync(svc, token, chatId, session, cbq.CallbackId);
            else if (data == TgCalCbCancel)
            {
                var msgId = session.ScreenMessageId;
                lock (_tgCalLock) _tgCalSessions.Remove(chatId);
                if (msgId != 0) await svc.DeletePrivateMessageAsync(token, chatId, msgId);
                await SendTgCalTextAsync(svc, token, chatId, "Меню календаря закрыто. /календарь — открыть заново.");
            }
            else
                await svc.AnswerCallbackAsync(token, cbq.CallbackId);
        }

        // ======================== Экраны ========================

        private async Task TgCalGoScreenAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, TgCalScreen screen)
        {
            session.Screen = screen;
            var (text, rows) = BuildTgCalScreen(session);
            await TgCalSwapScreenAsync(svc, token, chatId, session, text, rows);
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        /// <summary>Экран → текст и клавиатура. Всё берётся из хранилища на момент нажатия.</summary>
        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) BuildTgCalScreen(TgCalSession session)
        {
            switch (session.Screen)
            {
                case TgCalScreen.Upcoming: return TgCalUpcomingView(session);
                case TgCalScreen.Categories: return TgCalCategoriesView(session);
                case TgCalScreen.CategoryList: return TgCalCategoryListView(session); // имя категории хранится в BackText
                case TgCalScreen.MonthList: return TgCalMonthListView(session);
                case TgCalScreen.MonthPick: return TgCalMonthPickView(session);
                case TgCalScreen.My: return TgCalMyView(session);
                case TgCalScreen.Help: return TgCalHelpView();
                default: return (TgCalBuildHomeText(session.GuildId), TgCalHomeButtons());
            }
        }

        /// <summary>Один ряд кнопок (элемент общего списка рядов).</summary>
        private static List<TelegramMirrorService.TgInlineButton> TgCalRow(params TelegramMirrorService.TgInlineButton[] buttons)
            => new(buttons);

        private async Task TgCalGoMonthAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, string ym)
        {
            if (!TgCalTryParseYm(ym, out var y, out var m))
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Не удалось определить месяц.");
                return;
            }
            session.Screen = TgCalScreen.MonthList;
            session.BackText = $"{y:D4}-{m:D2}";
            var (text, rows) = TgCalMonthListView(session);
            await TgCalSwapScreenAsync(svc, token, chatId, session, text, rows);
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        private async Task TgCalGoHelpAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId)
        {
            session.Screen = TgCalScreen.Help;
            var (text, rows) = TgCalHelpView();
            await TgCalSwapScreenAsync(svc, token, chatId, session, text, rows);
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        private async Task TgCalGoCardAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, string eventId)
        {
            var store = _calendarStore;
            if (store == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Календарь недоступен.");
                return;
            }
            var e = store.FindEvent(session.GuildId, eventId);
            if (e == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Событие уже не существует (удалено).");
                return;
            }
            session.Await = TgCalAwait.None;
            await svc.AnswerCallbackAsync(token, callbackId);
            await TgCalShowCardAsync(svc, token, chatId, session, e);
        }

        private async Task TgCalGoBackAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, string code)
        {
            session.Await = TgCalAwait.None;
            switch (code)
            {
                case "up": await TgCalGoScreenAsync(svc, token, chatId, session, callbackId, TgCalScreen.Upcoming); break;
                case "cats": await TgCalGoScreenAsync(svc, token, chatId, session, callbackId, TgCalScreen.Categories); break;
                case "cat": await TgCalGoCatAsync(svc, token, chatId, session, callbackId, session.BackText); break;
                case "ml": await TgCalGoMonthAsync(svc, token, chatId, session, callbackId, session.BackText); break;
                case "my": await TgCalGoScreenAsync(svc, token, chatId, session, callbackId, TgCalScreen.My); break;
                case "pr": await TgCalGoProposeAsync(svc, token, chatId, session, callbackId); break;
                default: await TgCalGoScreenAsync(svc, token, chatId, session, callbackId, TgCalScreen.Home); break;
            }
        }

        // ======================== Вид: главное меню ========================

        private string TgCalBuildHomeText(ulong guildId)
        {
            var store = _calendarStore;
            var guildName = _client?.GetGuild(guildId)?.Name ?? guildId.ToString();
            var active = 0;
            if (store != null && store.TryGet(guildId) is { } data)
            {
                var nowLocal = CalendarTime.NowLocal();
                active = data.Events.Count(e => e.NextOccurrence(nowLocal) != null || e.IsYearly);
            }
            var sb = new StringBuilder();
            sb.AppendLine("📅 <b>Меню календаря</b>");
            sb.AppendLine($"Сервер: <b>{TgHtmlEscape(guildName)}</b> · событий активных: {active}");
            sb.AppendLine();
            sb.AppendLine("Просмотр и подписки на события. Время всех событий — <b>UTC+3</b> (московское).");
            sb.AppendLine("События Discord и ТГ-визарда попадают сюда автоматически.");
            sb.AppendLine();
            sb.AppendLine("Открыть заново: <code>/календарь</code> или <code>/calendar</code>.");
            sb.AppendLine();
            sb.AppendLine("Выберите раздел: <i>(под сообщением)</i>");
            return sb.ToString();
        }

        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgCalHomeButtons()
        {
            return new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                TgCalRow(
                    new TgInlineButton("⏰ Ближайшие", TgCalCbUpcoming),
                    new TgInlineButton("📚 Категории", TgCalCbCategories)),
                TgCalRow(
                    new TgInlineButton("🗓 По месяцу", $"{TgCalCbMpPrefix}{CalendarTime.NowLocal():yyyy-MM}"),
                    new TgInlineButton("🔔 Мои подписки", TgCalCbMy)),
                TgCalRow(new TgInlineButton("➕ Предложить событие", TgCalCbPropose)),
                TgCalRow(
                    new TgInlineButton("❓ Как это работает", TgCalCbHelp),
                    new TgInlineButton("✖ Закрыть", TgCalCbCancel)),
            };
        }

        // ======================== Вид: ближайшие ========================

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalUpcomingView(TgCalSession session)
        {
            var store = _calendarStore;
            if (store == null) return ("Календарь недоступен.", TgCalBackRow("home"));
            var data = store.GetOrAdd(session.GuildId);
            var nowLocal = CalendarTime.NowLocal();
            var events = data.Events
                .Where(e => !e.IsPrivate)
                .Select(e => (e, occ: e.NextOccurrence(nowLocal)))
                .Where(x => x.occ != null)
                .OrderBy(x => x.occ!.LocalAt)
                .Take(10)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine("⏰ <b>Ближайшие события</b>");
            sb.AppendLine();
            if (events.Count == 0)
                sb.AppendLine("<i>Предстоящих событий нет.</i>");
            else
                foreach (var (e, occ) in events)
                    sb.Append(TgCalEventLine(e, occ!, session.AuthorTgId));
            return (sb.ToString(), TgCalListButtons(session, events, "home"));
        }

        // ======================== Вид: категории ========================

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalCategoriesView(TgCalSession session)
        {
            var store = _calendarStore;
            if (store == null) return ("Календарь недоступен.", TgCalBackRow("home"));
            var data = store.GetOrAdd(session.GuildId);
            var nowLocal = CalendarTime.NowLocal();
            int Count(CalendarCategory c) => data.Events
                .Where(e => e.Category == c && !e.IsPrivate)
                .Count(e => e.NextOccurrence(nowLocal) != null || e.IsYearly);

            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                TgCalRow(
                    new($"🎂 Дни рождения ({Count(CalendarCategory.Birthday)})", $"{TgCalCbCatPrefix}bday"),
                    new($"🎉 Праздники ({Count(CalendarCategory.Holiday)})", $"{TgCalCbCatPrefix}holiday")),
                TgCalRow(
                    new($"🎲 Сессии ({Count(CalendarCategory.Session)})", $"{TgCalCbCatPrefix}session"),
                    new($"📎 Другое ({Count(CalendarCategory.Other)})", $"{TgCalCbCatPrefix}other")),
            };
            rows.Add(TgCalBackRowSingle("home"));
            var sb = new StringBuilder();
            sb.AppendLine("📚 <b>Категории событий</b>");
            sb.AppendLine();
            sb.AppendLine("Выберите категорию — покажу список; в каждом событии — карточка и кнопка напоминания.");
            return (sb.ToString(), rows);
        }

        // ======================== Вид: список категории ========================

        private static CalendarCategory? TgCalCategoryFromKey(string? key) => key switch
        {
            "bday" => CalendarCategory.Birthday,
            "holiday" => CalendarCategory.Holiday,
            "session" => CalendarCategory.Session,
            "other" => CalendarCategory.Other,
            _ => null,
        };

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalCategoryListView(TgCalSession session)
        {
            var store = _calendarStore;
            var cat = TgCalCategoryFromKey(session.BackText) ?? CalendarCategory.Other;
            if (store == null) return ("Календарь недоступен.", TgCalBackRow("cats"));
            var data = store.GetOrAdd(session.GuildId);
            var nowLocal = CalendarTime.NowLocal();
            var events = data.Events
                .Where(e => e.Category == cat)
                .Where(e => !e.IsPrivate)
                .Select(e => (e, occ: e.NextOccurrence(nowLocal)))
                .Where(x => x.occ != null || x.e.IsYearly)
                .OrderBy(x => x.occ?.LocalAt ?? DateTime.MaxValue)
                .Take(10)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"<b>{TgCalCatBadge(cat)} {TgHtmlEscape(CalendarViews.CategoryName(cat))} — список</b>");
            sb.AppendLine();
            if (events.Count == 0)
                sb.AppendLine("<i>В этой категории пока ничего нет.</i>");
            else
                foreach (var (e, occ) in events)
                    sb.Append(TgCalEventLine(e, occ!, session.AuthorTgId));
            return (sb.ToString(), TgCalListButtons(session, events, "cats"));
        }

        // ======================== Вид: месяц и выбор месяца ========================

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalMonthListView(TgCalSession session)
        {
            var store = _calendarStore;
            if (!TgCalTryParseYm(session.BackText, out var y, out var m))
                return (TgCalBuildHomeText(session.GuildId), TgCalHomeButtons());
            if (store == null) return ("Календарь недоступен.", TgCalBackRow("home"));
            var data = store.GetOrAdd(session.GuildId);

            var events = data.Events
                .Where(e => e.Month == m && (e.IsYearly || e.Year == y))
                .Where(e => e.VisibleInYear(y))
                .Where(e => !e.IsPrivate)
                .Select(e => (e, occ: MakeOcc(e, y)))
                .OrderBy(x => x.occ.LocalAt)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"🗓 <b>{CalendarTime.MonthName(m)} {y}</b> (UTC+3)");
            sb.AppendLine();
            if (events.Count == 0)
                sb.AppendLine("<i>В этом месяце событий нет.</i>");
            else
                foreach (var (e, occ) in events)
                    sb.Append(TgCalEventLine(e, occ, session.AuthorTgId));

            var (prevY, prevM) = m == 1 ? (y - 1, 12) : (y, m - 1);
            var (nextY, nextM) = m == 12 ? (y + 1, 1) : (y, m + 1);
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                TgCalRow(
                    new("◀️", $"{TgCalCbMpPrefix}{prevY:D4}-{prevM:D2}"),
                    new("Сегодня", $"{TgCalCbMpPrefix}{CalendarTime.NowLocal():yyyy-MM}"),
                    new("▶️", $"{TgCalCbMpPrefix}{nextY:D4}-{nextM:D2}")),
                new[] { new TelegramMirrorService.TgInlineButton("🏠 В меню", TgCalCbHome) },
            };
            return (sb.ToString(), rows);
        }

        private static CalendarOccurrence MakeOcc(CalendarEvent e, int browseYear)
            => e.IsYearly
                ? new CalendarOccurrence(new DateTime(browseYear, e.Month, e.Day, e.Hour, e.Minute, 0), browseYear == CalendarTime.NowLocal().Year ? $"{browseYear:D4}-{e.Month:D2}-{e.Day:D2}" : "")
                : new CalendarOccurrence(new DateTime(e.Year, e.Month, e.Day, e.Hour, e.Minute, 0), $"{e.Year:D4}-{e.Month:D2}-{e.Day:D2}");

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalMonthPickView(TgCalSession session)
        {
            return TgCalMonthListView(session);
        }

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalMyView(TgCalSession session)
        {
            var store = _calendarStore;
            if (store == null) return ("Календарь недоступен.", TgCalBackRow("home"));
            var data = store.GetOrAdd(session.GuildId);
            var nowLocal = CalendarTime.NowLocal();
            var mine = data.Events
                .Where(e => e.FindSubscriptionTg(session.AuthorTgId) is { HasAnyLead: true })
                .Select(e => (e, occ: e.NextOccurrence(nowLocal), sub: e.FindSubscriptionTg(session.AuthorTgId)))
                .OrderBy(x => x.occ != null ? 0 : 1)
                .ThenBy(x => x.occ?.LocalAt ?? DateTime.MaxValue)
                .Take(10)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine("🔔 <b>Мои подписки</b> (ТГ-чат)");
            sb.AppendLine();
            if (mine.Count == 0)
                sb.AppendLine("Вы ни на что не подписаны. Напоминание ставится кнопкой 🔔 в карточке события.");
            else
                foreach (var (e, occ, sub) in mine)
                {
                    var when = occ != null ? TgHtmlEscape(CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly)) : "наступлений нет";
                    sb.AppendLine($"<b>{TgHtmlEscape(e.Title)}</b>");
                    if (e.IsMirror)
                    {
                        // Зеркало /event: напоминание за час приходит по логике события, не календаря.
                        sb.AppendLine($" └ 🕐 {when} ·🎫 событие Discord: напоминание за час — по его логике");
                    }
                    else
                    {
                        sb.AppendLine($" └ 🕐 {when} · 🔔 {TgHtmlEscape(sub!.LeadLabel)}");
                    }
                    sb.AppendLine();
                }
            return (sb.ToString(), TgCalListButtons(session, mine.Select(x => (x.e, x.occ!)).ToList(), "home"));
        }

        // ======================== Вид: карточка события ========================

        /// <summary>Карточка события: при ImageUrl — sendPhoto, иначе текст. Кнопка подписки циклом.</summary>
        private async Task TgCalShowCardAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, CalendarEvent e)
        {
            var occ = e.NextOccurrence(CalendarTime.NowLocal());
            var caption = TgCalBuildCardCaption(e, occ);
            var rows = TgCalCardButtons(session, e);
            session.Screen = TgCalScreen.Card;
            // Запоминаем, откуда пришли: «⬅ К списку» выбирается по BackText.
            var sent = !string.IsNullOrWhiteSpace(e.ImageUrl)
                ? await svc.SendPrivatePhotoAsync(token, chatId, e.ImageUrl, caption, rows)
                : await svc.SendPrivateKeyboardAsync(token, chatId, caption, rows);
            if (sent != 0)
                await TgCalSwapScreenMessageAsync(svc, token, chatId, session, (int)sent);
            else if (!string.IsNullOrWhiteSpace(e.ImageUrl))
            {
                // Фото не ушло (битый URL/лимиты) — текстовый фолбэк.
                var fallback = await svc.SendPrivateKeyboardAsync(token, chatId, caption, rows);
                if (fallback != 0)
                    await TgCalSwapScreenMessageAsync(svc, token, chatId, session, (int)fallback);
            }
        }

        /// <summary>Текстовое описание карточки (HTML, лимиты ТГ 1024 для caption).</summary>
        private string TgCalBuildCardCaption(CalendarEvent e, CalendarOccurrence? occ)
        {
            var when = occ != null
                ? TgHtmlEscape(CalendarTime.FormatWithZone(occ.LocalAt, e.IsYearly))
                : "наступлений нет";
            var sb = new StringBuilder();
            sb.AppendLine($"📅 <b>{TgHtmlEscape(e.Title)}</b>");
            sb.AppendLine($"🕐 {when}");
            sb.AppendLine($"🏷 {TgHtmlEscape(CalendarViews.CategoryName(e.Category))} · ID <code>{TgHtmlEscape(e.Id)}</code>");
            if (e.IsMirror)
                sb.AppendLine("🎫 Событие Discord/визарда: напоминание за час приходит по логике события — календарная кнопка 🔔 не действует.");
            if (!string.IsNullOrWhiteSpace(e.Description))
            {
                var d = e.Description.Length > 700 ? e.Description[..697] + "…" : e.Description;
                sb.AppendLine();
                sb.AppendLine(TgHtmlEscape(d));
            }
            return sb.ToString();
        }

        /// <summary>Кнопки карточки: цикл подписки + навигация к списку/домой. Для зеркал /event подписка disable.</summary>
        private IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgCalCardButtons(TgCalSession session, CalendarEvent e)
        {
            var backCode = session.BackText.Length > 0 ? TgCalNormalizeBackCode(session.BackText) : "up";
            List<IReadOnlyList<TelegramMirrorService.TgInlineButton>> list;
            if (e.IsMirror)
            {
                // Зеркало /event: календарные напоминания не обслуживаются (EventOps шлёт свои).
                list = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>();
            }
            else
            {
                var sub = e.FindSubscriptionTg(session.AuthorTgId);
                var label = sub is { HasAnyLead: true } ? $"🔔 Напоминание: {sub.LeadLabel}" : "🔔 Напоминание: нет";
                list = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
                {
                    TgCalRow(new TgInlineButton(label, $"{TgCalCbSubPrefix}{e.Id}")),
                };
            }
            list.Add(TgCalRow(
                new TgInlineButton("⬅ К списку", $"{TgCalCbBack}{backCode}"),
                new TgInlineButton("🏠 Меню", TgCalCbHome)));
            return list;
        }

        /// <summary>BackText-категория → корректный код кнопки «к списку».</summary>
        private static string TgCalNormalizeBackCode(string backText)
        {
            if (backText is "home" or "up" or "my" or "pr") return backText;
            if (TgCalCategoryFromKey(backText) != null) return $"cat";
            if (TgCalTryParseYm(backText, out _, out _)) return $"ml";
            return "home";
        }

        // ======================== Подписка (цикл) ========================

        /// <summary>Цикл подписки ТГ-чата: нет → день → час → день+час → нет.</summary>
        private async Task TgCalSubCycleAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, string eventId)
        {
            var store = _calendarStore;
            if (store == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Календарь недоступен.");
                return;
            }
            var e = store.FindEvent(session.GuildId, eventId);
            if (e == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Событие уже не существует (удалено).");
                return;
            }
            if (e.IsMirror)
            {
                // Зеркало /event: календарные напоминания не обслуживаются (EventOps шлёт свои).
                await svc.AnswerCallbackAsync(token, callbackId,
                    "🎫 Это событие Discord/визарда — напоминание за час приходит по логике события. Календарное 🔔 для него не действует.");
                return;
            }
            var chat = session.AuthorTgId != 0 ? session.AuthorTgId : chatId;
            var sub = e.FindSubscriptionTg(chat);
            var next = (sub is { HasAnyLead: true }) switch
            {
                false => new CalendarSubscription { TgChatId = chat, LeadDay = true },
                _ when sub!.LeadDay && !sub.LeadHour => new CalendarSubscription { TgChatId = chat, LeadHour = true },
                _ when sub.LeadHour && !sub.LeadDay => new CalendarSubscription { TgChatId = chat, LeadDay = true, LeadHour = true },
                _ => null, // день+час → отписка
            };
            e.Subscriptions.RemoveAll(s => s.Matches(0, chat));
            if (next != null) e.Subscriptions.Add(next);
            store.Update();
            await svc.AnswerCallbackAsync(token, callbackId, next != null
                ? $"🔔 «{TgCalCut(e.Title, 30)}»: напоминание {next.LeadLabel}"
                : $"🔕 «{TgCalCut(e.Title, 30)}»: напоминания отключены");
            BotLogger.Info(LogCategory.Tg, $"[tg_calendar] sub guild={session.GuildId} id={e.Id} chat={chat} lead={next?.LeadLabel ?? "нет"}");
            // Перерисовка кнопки в карточке/списке.
            if (session.Screen == TgCalScreen.Card)
                await TgCalShowCardAsync(svc, token, chatId, session, e);
        }

        // ======================== Заявка (propose) ========================

        private async Task TgCalGoProposeAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId)
        {
            var store = _calendarStore;
            var hasApprover = false;
            var cfg = ResolveTgWizConfigByGuildId(session.GuildId)
                ?? (ServerConfigResolver != null ? ServerConfigResolver(session.GuildId) : null);
            hasApprover = (cfg?.CalendarApplicationAdminId ?? 0) != 0 || (_calendarStore?.TryGet(session.GuildId)?.ApprovalUserId ?? 0) != 0;
            session.Screen = TgCalScreen.Propose;
            session.Await = TgCalAwait.Title;
            var sb = new StringBuilder();
            sb.AppendLine("➕ <b>Предложить событие</b>");
            if (!hasApprover)
            {
                sb.AppendLine();
                sb.AppendLine("<i>Сейчас заявки не принимаются: не назначен доверенный, который их рассматривает.</i>");
            }
            else
            {
                sb.AppendLine();
                sb.AppendLine("Напишите <b>название</b> события следующим сообщением — я задам остальные вопросы.");
                sb.AppendLine("<i>Отменить: кнопка ✖ или /отмена</i>");
            }
            await TgCalSwapScreenAsync(svc, token, chatId, session, sb.ToString(), TgCalBackOnlyRow());
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        private async Task TgCalAcceptTextAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string text)
        {
            switch (session.Await)
            {
                case TgCalAwait.Title:
                    if (text.Length == 0)
                    {
                        await SendTgCalErrorAsync(svc, token, chatId, session, "Название не может быть пустым. Напишите его следующим сообщением.");
                        return;
                    }
                    session.AppTitle = TgCalCut(text, TgCalTitleMax);
                    session.Await = TgCalAwait.Desc;
                    session.Screen = TgCalScreen.ProposeDesc;
                    await TgCalDeleteLastErrorAsync(svc, token, chatId, session);
                    await TgCalSwapScreenAsync(svc, token, chatId, session,
                        TgCalProposePrompt(session, "описание (можно многострочное; «-» — без описания)"), TgCalBackOnlyRow());
                    return;

                case TgCalAwait.Desc:
                    session.AppDesc = text.Trim() is "-" or "—" ? "" : TgCalCut(text, TgCalDescMax);
                    session.Await = TgCalAwait.Date;
                    session.Screen = TgCalScreen.ProposeDate;
                    await TgCalDeleteLastErrorAsync(svc, token, chatId, session);
                    await TgCalSwapScreenAsync(svc, token, chatId, session,
                        TgCalProposePrompt(session, "дату в формате ДД.ММ или ДД.ММ.ГГГГ (тип повтора выберем кнопкой)"), TgCalBackOnlyRow());
                    return;

                case TgCalAwait.Date:
                    if (!TgCalTryParseDate(text, out var day, out var month, out var year))
                    {
                        await SendTgCalErrorAsync(svc, token, chatId, session,
                            "Не понял дату. Пришлите в формате ДД.ММ (или ДД.ММ.ГГГГ), например <code>25.10</code>.");
                        return;
                    }
                    session.AppDay = day;
                    session.AppMonth = month;
                    session.AppYear = year;
                    session.Await = TgCalAwait.Time;
                    await TgCalDeleteLastErrorAsync(svc, token, chatId, session);
                    await TgCalSwapScreenAsync(svc, token, chatId, session,
                        TgCalProposePrompt(session, "время в формате ЧЧ:ММ (UTC+3), например <code>18:30</code>"), TgCalBackOnlyRow());
                    return;

                case TgCalAwait.Time:
                    var tm = CalendarTime.ParseTime(text);
                    if (tm == null)
                    {
                        await SendTgCalErrorAsync(svc, token, chatId, session,
                            "Не понял время. Пришлите в формате ЧЧ:ММ (часы 0-23, минуты 0-59).");
                        return;
                    }
                    session.AppHour = tm.Value.hour;
                    session.AppMinute = tm.Value.minute;
                    session.Await = TgCalAwait.None;
                    session.Screen = TgCalScreen.ProposeCategory;
                    await TgCalDeleteLastErrorAsync(svc, token, chatId, session);
                    await TgCalAskCategoryAsync(svc, token, chatId, session);
                    return;
            }
        }

        private async Task TgCalAskCategoryAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session)
        {
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                TgCalRow(
                    new("🎂 День рождения", $"{TgCalCbCatPrefix}bday"),
                    new("🎉 Праздник", $"{TgCalCbCatPrefix}holiday")),
                TgCalRow(
                    new("🎲 Сессия", $"{TgCalCbCatPrefix}session"),
                    new("📎 Другое", $"{TgCalCbCatPrefix}other")),
                new[] { new TelegramMirrorService.TgInlineButton("✖ Отменить", TgCalCbCancel) },
            };
            await TgCalSwapScreenAsync(svc, token, chatId, session,
                "🏷 <b>Выберите категорию</b> события:", rows);
        }

        /// <summary>В списке категорий ключ мог прийти из экрана категорий (категории нет) — тут это выбор категории заявки.</summary>
        private async Task TgCalGoCatAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, string key)
        {
            var cat = TgCalCategoryFromKey(key);
            if (cat == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Категория неизвестна.");
                return;
            }
            // Диалог заявки: категория — финальный шаг.
            if (session.Screen == TgCalScreen.ProposeCategory)
            {
                session.AppCategory = (int)cat.Value;
                await TgCalAppConfirmAsync(svc, token, chatId, session, callbackId);
                return;
            }
            session.Screen = TgCalScreen.CategoryList;
            session.BackText = key;
            var (text, rows) = TgCalCategoryListView(session);
            await TgCalSwapScreenAsync(svc, token, chatId, session, text, rows);
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        /// <summary>Экран подтверждения заявки: дата/время/категория + выбор ежегодности (кнопкой, независимо от года — п.13).</summary>
        private async Task TgCalAppConfirmAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId)
        {
            session.Await = TgCalAwait.None;
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                TgCalRow(
                    new("♻️ Ежегодное", TgCalCbAppYear),
                    new("📅 Одноразовое", TgCalCbAppOnce)),
                new[] { new TelegramMirrorService.TgInlineButton("✖ Отменить", TgCalCbCancel) },
            };
            // Одноразовое без указанного года: подставляем текущий/следующий год (выбор остаётся у пользователя).
            var dateShown = session.AppYear == 0
                ? $"{session.AppDay:00}.{session.AppMonth:00} (год выберется ниже)"
                : $"{session.AppDay:00}.{session.AppMonth:00}.{session.AppYear:0000}";
            var text =
                "📋 <b>Проверьте заявку</b>\n\n" +
                $"Название: <b>{TgHtmlEscape(session.AppTitle)}</b>\n" +
                (session.AppDesc.Length > 0 ? $"Описание: {TgHtmlEscape(TgCalCut(session.AppDesc, 300))}\n" : "") +
                $"Дата: <b>{dateShown}</b>\n" +
                $"Время: <b>{session.AppHour:00}:{session.AppMinute:00} UTC+3</b>\n" +
                $"Категория: <b>{TgHtmlEscape(CalendarViews.CategoryName((CalendarCategory)session.AppCategory))}</b>\n\n" +
                "Это событие будет <b>ежегодным</b> или одноразовым?";
            await TgCalSwapScreenAsync(svc, token, chatId, session, text, rows);
            await svc.AnswerCallbackAsync(token, callbackId, "Остался последний выбор");
        }

        private async Task TgCalAppPickYearlyAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId, bool yearly)
        {
            if (yearly) session.AppYear = 0;
            // Одноразовое без года — подставляем текущий год (заявка с датой в этом году).
            if (!yearly && session.AppYear == 0) session.AppYear = CalendarTime.NowLocal().Year;
            await svc.AnswerCallbackAsync(token, callbackId);
            await TgCalAppSubmitAsync(svc, token, chatId, session, callbackId);
        }

        /// <summary>Отправка собранной заявки в CalendarCommands (карточка доверенному в Discord).</summary>
        private async Task TgCalAppSubmitAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string callbackId)
        {
            var commands = _calendarCommands;
            if (commands == null)
            {
                await svc.AnswerCallbackAsync(token, callbackId, "Календарь недоступен.");
                return;
            }
            var nowLocal = CalendarTime.NowLocal();
            if (session.AppYear != 0)
            {
                // Одноразовое: дата в прошлом этого года — переносим на следующий год;
                // дата в прошлом прошлом году — тоже.
                if (new DateTime(session.AppYear, session.AppMonth, session.AppDay) < nowLocal.Date)
                    session.AppYear = session.AppYear == nowLocal.Year ? nowLocal.Year + 1 : session.AppYear;
                if (!CalendarTime.IsValidDate(session.AppYear, session.AppMonth, session.AppDay))
                {
                    await SendTgCalErrorAsync(svc, token, chatId, session,
                        $"Дата {session.AppDay:00}.{session.AppMonth:00}.{session.AppYear:0000} не существует (например 29.02 в невисокосный год). Нажмите ✖ и создайте заявку заново.");
                    await svc.AnswerCallbackAsync(token, callbackId);
                    return;
                }
            }
            var app = new CalendarApplication
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Title = session.AppTitle,
                Description = session.AppDesc,
                Day = session.AppDay,
                Month = session.AppMonth,
                Year = session.AppYear,
                Hour = session.AppHour < 0 ? 0 : session.AppHour,
                Minute = session.AppMinute < 0 ? 0 : session.AppMinute,
                Category = (CalendarCategory)session.AppCategory,
                RequestorDiscordId = 0,
                RequestorTgChatId = chatId,
                RequestorTgHandle = session.AuthorUsername,
                CreatedAtUtc = DateTime.UtcNow,
            };
            var (ok, reason) = await commands.SubmitTgApplicationAsync(session.GuildId, app);
            if (ok)
            {
                var msgId = session.ScreenMessageId;
                lock (_tgCalLock) _tgCalSessions.Remove(chatId);
                if (msgId != 0) await svc.DeletePrivateMessageAsync(token, chatId, msgId);
            }
            await SendTgCalTextAsync(svc, token, chatId, reason);
            await svc.AnswerCallbackAsync(token, callbackId);
        }

        private static string TgCalProposePrompt(TgCalSession session, string what)
        {
            var sb = new StringBuilder();
            sb.AppendLine("➕ <b>Заявка на событие</b>");
            sb.AppendLine($"Название: <b>{TgHtmlEscape(session.AppTitle)}</b>");
            sb.AppendLine();
            sb.AppendLine($"✏ Пришлите {what} следующим сообщением.");
            sb.AppendLine("<i>Отменить: ✖ ниже или /отмена</i>");
            return sb.ToString();
        }

        // ======================== Виды: справка ========================

        private (string Text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> Rows) TgCalHelpView()
        {
            var sb = new StringBuilder();
            sb.AppendLine("❓ <b>Календарь — как пользоваться</b>");
            sb.AppendLine();
            sb.AppendLine("👁 <b>Просмотр:</b> «⏰ Ближайшие», «📚 Категории» или «🗓 По месяцу» — всё кнопками.");
            sb.AppendLine("🔔 <b>Подписка:</b> откройте событие в списке — кнопка «Напоминание» работает циклом: нет → за день → за час → день+час → нет.");
            sb.AppendLine("⏰ <b>Напоминание</b> придёт в этот ТГ-чат за 24 ч и/или за 1 ч до начала.");
            sb.AppendLine("📅 <b>Пост «сегодня — событие»</b> публикуется в момент начала (подписка не нужна).");
            sb.AppendLine("➕ <b>Своё событие:</b> «Предложить событие» — заявку рассмотрит доверенный, ответ придёт сюда.");
            sb.AppendLine("♻️ Даты без года — ежегодные события; с годом — одноразовые.");
            sb.AppendLine("🎫 События с бейджем 🎫 созданы через Discord /event или ТГ-визард: напоминание за час приходит по логике события — календарное 🔔 для них не действует.");
            return (sb.ToString(), TgCalBackOnlyRow());
        }

        // ======================== Кнопки списков и навигация ========================

        /// <summary>Кнопки списка: событие (подробности) строкой на событие + навигация назад.</summary>
        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgCalListButtons(
            TgCalSession session, List<(CalendarEvent e, CalendarOccurrence? occ)> events, string backCode)
        {
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>();
            foreach (var (e, _) in events.Take(10))
            {
                var occ = e.NextOccurrence(CalendarTime.NowLocal());
                var when = occ != null ? $"{occ.LocalAt:dd.MM HH:mm}" : $"{e.Day:00}.{e.Month:00} ♻";
                rows.Add(TgCalRow(new TgInlineButton($"{when} · {TgCalCut(e.Title, 42)}", $"{TgCalCbEvPrefix}{e.Id}")));
            }
            rows.Add(TgCalBackRowSingle(backCode));
            return rows;
        }

        /// <summary>Строка списка: бейдж/название/дата/ID + статус подписки чата.</summary>
        private string TgCalEventLine(CalendarEvent e, CalendarOccurrence occ, long tgChatId)
        {
            var date = e.IsYearly ? $"{occ.LocalAt:dd.MM} ♻" : $"{occ.LocalAt:dd.MM.yyyy}";
            var sb = new StringBuilder();
            sb.Append($"<b>{date} {occ.LocalAt:HH:mm}</b> — {TgHtmlEscape(TgCalCut(e.Title, 60))}");
            var badge = TgCalCatBadge(e.Category);
            if (badge.Length > 0) sb.Append(' ').Append(badge);
            if (e.IsMirror) sb.Append(" 🎫");
            sb.Append(" · <code>").Append(TgHtmlEscape(e.Id)).Append("</code>\n");
            var sub = tgChatId != 0 ? e.FindSubscriptionTg(tgChatId) : null;
            sb.Append(" └ 🔔 напоминание: ").Append(sub is { HasAnyLead: true } ? TgHtmlEscape(sub.LeadLabel) : "нет")
              .AppendLine();
            return sb.ToString();
        }

        private static string TgCalCatBadge(CalendarCategory category) => category switch
        {
            CalendarCategory.Birthday => "🎂",
            CalendarCategory.Holiday => "🎉",
            CalendarCategory.Session => "🎲",
            CalendarCategory.Other => "📎",
            _ => "",
        };

        private static IReadOnlyList<TelegramMirrorService.TgInlineButton> TgCalBackRowSingle(string code)
            => new[] { new TelegramMirrorService.TgInlineButton("🏠 В меню", $"{TgCalCbBack}{code}") };

        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgCalBackRow(string code)
            => new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>> { TgCalBackRowSingle(code) };

        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgCalBackOnlyRow()
            => new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                new[] { new TelegramMirrorService.TgInlineButton("🏠 В меню", TgCalCbHome) },
                new[] { new TelegramMirrorService.TgInlineButton("✖ Отменить", TgCalCbCancel) },
            };

        // ======================== Перерисовка экранов ========================

        /// <summary>Каждый экран — новое сообщение; предыдущее экранное удаляем (образец TgWizSwapScreenAsync).</summary>
        private async Task TgCalSwapScreenAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> rows)
        {
            var oldMsgId = session.ScreenMessageId;
            var sent = await svc.SendPrivateKeyboardAsync(token, chatId, text, rows);
            if (sent != 0)
            {
                session.ScreenMessageId = (int)sent;
                if (oldMsgId != 0 && oldMsgId != sent)
                    await svc.DeletePrivateMessageAsync(token, chatId, oldMsgId);
            }
            else if (oldMsgId != 0)
            {
                // Новое не ушло — пробуем отредактировать старое, иначе меню зависнет.
                var ok = await svc.EditPrivateMessageAsync(token, chatId, oldMsgId, text, rows);
                if (!ok) { /* старое сообщение остаётся — пользователь перезапустит командой */ }
            }
        }

        /// <summary>Смена экранного сообщения без отправки нового (карточка-фото уже отправлена).</summary>
        private async Task TgCalSwapScreenMessageAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, int newMsgId)
        {
            var oldMsgId = session.ScreenMessageId;
            session.ScreenMessageId = newMsgId;
            if (oldMsgId != 0 && oldMsgId != newMsgId)
                await svc.DeletePrivateMessageAsync(token, chatId, oldMsgId);
        }

        /// <summary>Отправить временный текст-ошибку: он записывается в сессию и удаляется при следующем шаге (п.12).</summary>
        private async Task SendTgCalErrorAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session, string text)
        {
            await TgCalDeleteLastErrorAsync(svc, token, chatId, session);
            var sent = await svc.SendPrivateTextReturningIdAsync(token, chatId, text);
            session.LastErrorMsgId = (int)sent;
        }

        /// <summary>Удалить предыдущее сообщение-ошибку, если было.</summary>
        private async Task TgCalDeleteLastErrorAsync(TelegramMirrorService svc, string token, long chatId,
            TgCalSession session)
        {
            if (session.LastErrorMsgId != 0)
            {
                try { await svc.DeletePrivateMessageAsync(token, chatId, session.LastErrorMsgId); }
                catch { }
                session.LastErrorMsgId = 0;
            }
        }

        private static async Task SendTgCalTextAsync(TelegramMirrorService svc, string token, long chatId, string text)
        {
            try { await svc.SendPrivateTextAsync(token, chatId, text); }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_calendar] sendMessage error chat={chatId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ======================== Утилиты ========================

        private TgCalSession? TryGetTgCalSession(long chatId)
        {
            lock (_tgCalLock)
            {
                PruneTgCalSessions();
                return _tgCalSessions.TryGetValue(chatId, out var s) ? s : null;
            }
        }

        private void PruneTgCalSessions()
        {
            var cutoff = DateTime.UtcNow.AddHours(-TgCalSessionTtlHours);
            var stale = _tgCalSessions.Where(kv => kv.Value.CreatedAtUtc < cutoff).Select(kv => kv.Key).ToList();
            foreach (var key in stale) _tgCalSessions.Remove(key);
        }

        /// <summary>Гильдия по токену ТГ-бота: конфиг, у которого TelegramBotToken совпадает.</summary>
        private (ulong GuildId, ServerConfig? Cfg) ResolveTgGuildByToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return (0, null);
            foreach (var kvp in _serverConfigs)
            {
                if (string.Equals(kvp.Value.TelegramBotToken, token, StringComparison.Ordinal))
                    return (kvp.Key, kvp.Value);
            }
            return (0, null);
        }

        private static string TgCalCut(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

        /// <summary>«25.10» → день/месяц текущего года (или следующего, если уже прошло); «25.10.2027» → с годом; год 0 → 0 (ежегодное).</summary>
        private static bool TgCalTryParseDate(string input, out int day, out int month, out int year)
        {
            day = month = year = 0;
            var parts = (input ?? "").Trim().Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length is not (2 or 3)) return false;
            if (!int.TryParse(parts[0], out day) || !int.TryParse(parts[1], out month)) return false;
            if (day < 1 || day > 31) return false;
            if (month < 1 || month > 12) return false;
            if (parts.Length == 2)
            {
                year = 0; // ежегодное
                return true;
            }
            if (!int.TryParse(parts[2], out year)) return false;
            if (year is < 2020 or > 2126) return false;
            var now = CalendarTime.NowLocal();
            // Одноразовая без года уже позади в этом году — берём следующий.
            if (new DateTime(year, month, day) < now.Date && year == now.Year)
                year = now.Year + 1;
            return CalendarTime.IsValidDate(year, month, day);
        }

        private static bool TgCalTryParseYm(string? ym, out int year, out int month)
        {
            year = month = 0;
            if (string.IsNullOrWhiteSpace(ym)) return false;
            var parts = ym.Split('-');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], out year) || !int.TryParse(parts[1], out month)) return false;
            return year is >= 2020 and <= 2126 && month is >= 1 and <= 12;
        }
    }
}
