using Discord;
using Discord.WebSocket;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RPBot
{
    /// <summary>
    /// Интерактивный визард создания Discord-событий из Telegram-лички (partial Program).
    /// <para>
    /// Мастер из whitelist'а <c>tg_event_wizard_users</c> начинает сессию командой
    /// «/событие» (или «/event») в личке бота. Дальше — экран с inline-кнопками:
    /// по очереди заполняются Название, Описание, Мастер (кнопки), Дата и Время
    /// (кнопки быстрого выбора или текстом), Место — строго выбор голосовой комнаты
    /// кнопками. Нажатие «Создать» показывает список будущих событий сервера
    /// («занятость»), при наложении в той же комнате ±2 часа — отдельный экран
    /// подтверждения. Событие создаётся типом Voice с выбранной комнатой; анонс,
    /// напоминания и подмена автора (EvCreatorOverrideId + перерисовка «👤 Мастер»)
    /// работают штатно. Обложка — необязательное фото, присланное во время сессии.
    /// </para>
    /// </summary>
    public partial class Program
    {
        // ======================= Типы визарда =======================

        private enum TgWizAwait { None, Name, Desc, Date, Time }

        private enum TgWizScreen { Main, Master, Place, Date, Time, Busy, CreateWarn, Cover }

        /// <summary>Сессия визанда: один черновик события на ТГ-чат.</summary>
        private sealed class TgWizSession
        {
            public ulong GuildId { get; set; }
            /// <summary>Название сервера для шапки (пусто → fallback на GuildId).</summary>
            public string GuildName { get; set; } = "";
            /// <summary>ТГ-юзер, которому принадлежит сессия (чужие нажатия отсекаются).</summary>
            public long AuthorTgId { get; set; }
            public string AuthorUsername { get; set; } = "";
            /// <summary>Экранное сообщение с inline-клавиатурой (перерисовывается editMessageText).</summary>
            public int ScreenMessageId { get; set; }
            public string Name { get; set; } = "";
            public string Desc { get; set; } = "";
            public ulong MasterId { get; set; }
            public string MasterName { get; set; } = "";
            public ulong ChannelId { get; set; }
            public string ChannelName { get; set; } = "";
            /// <summary>Дата начала (00:00, Kind Unspecified, UTC+3); время задаётся отдельно.</summary>
            public DateTime? DateLocal { get; set; }
            public TimeSpan? TimeOfDay { get; set; }
            public string? PhotoFileId { get; set; }
            public TgWizAwait Await { get; set; } = TgWizAwait.None;
            public TgWizScreen Screen { get; set; } = TgWizScreen.Main;
            /// <summary>Текст последнего экрана (дедуп editMessageText — ТГ отвечает 400 на идентичную правку).</summary>
            public string LastScreen { get; set; } = "";
            public int MasterPage { get; set; }
            public int PlacePage { get; set; }
            public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        }

        // ======================= Константы =======================

        private const int TgWizSessionTtlHours = 24;
        private const int TgWizNameMaxLen = 100;
        private const int TgWizDescMaxLen = 1000;
        private const int TgWizMaxHorizonDays = 365;
        /// <summary>Кнопок-выборов (мастера/комнаты) на страницу.</summary>
        private const int TgWizChoicesPerPage = 8;

        private const string TgWizStartHint =
            "Здесь я помогу создать <b>событие</b> (игровую сессию) и автоматически добавлю его в календарь сервера " +
            "— напоминание за час и пост о старте придут по логике события.\n\n" +
            "Для прочего (праздники, дни рождения) в календаре есть отдельное меню: <code>/календарь</code> (или <code>/calendar</code>).\n\n" +
            "Отправьте <code>/событие</code> (или <code>/event</code>) — я покажу форму с кнопками: название, описание, " +
            "мастер, дата, время, место (голосовая комната) и необязательная обложка.\n\n" +
            "Заново начать: /событие   •   Отменить: /отмена";

        // callback_data-коды (лимит ТГ — 64 байта на кнопку):
        private const string TgWizCbBack = "w:back";
        private const string TgWizCbName = "w:f_name";
        private const string TgWizCbDesc = "w:f_desc";
        private const string TgWizCbMaster = "w:f_master";
        private const string TgWizCbDate = "w:f_date";
        private const string TgWizCbTime = "w:f_time";
        private const string TgWizCbDateToday = "w:f_date_today";
        private const string TgWizCbDateTomorrow = "w:f_date_tmrw";
        private const string TgWizCbPlace = "w:f_place";
        private const string TgWizCbCover = "w:f_cover";
        private const string TgWizCbCoverReplace = "w:f_cover_rep";
        private const string TgWizCbRmCover = "w:rm_photo";
        private const string TgWizCbBusy = "w:busy";
        private const string TgWizCbCreate = "w:create";
        private const string TgWizCbCreateYes = "w:create_yes";
        private const string TgWizCbCancel = "w:cancel";
        private const string TgWizCbMasterPrev = "w:mp_rev";
        private const string TgWizCbMasterNext = "w:mp_fwd";
        private const string TgWizCbPlacePrev = "w:vp_rev";
        private const string TgWizCbPlaceNext = "w:vp_fwd";
        private const string TgWizCbDateTyped = "w:f_date_txt";
        private const string TgWizCbTimeTyped = "w:f_time_txt";
        private const string TgWizCbMasterPrefix = "wm:";
        private const string TgWizCbPlacePrefix = "wv:";
        private const string TgWizCbTimePrefix = "wt:";

        // ======================== Хранение сессий ========================

        private readonly object _tgWizLock = new();
        /// <summary>Сессии визанда по ключу ТГ-чата (только поллер-поток + лок).</summary>
        private readonly Dictionary<long, TgWizSession> _tgWizSessions = new();

        // ======================== Входная точка: личка ТГ ========================

        /// <summary>
        /// Обработчик личных ТГ-сообщений (поллер зеркала пробрасывает сюда).
        /// Ввод текстом работает только при ожидании поля (Await != None); прочее — подсказка.
        /// Не-whitelist'енный автор → тихо игнор.
        /// </summary>
        private async Task HandleTgEventWizardPrivateMessageAsync(TelegramMirrorService.TgPrivateMessage pm)
        {
            var (guildId, cfg) = ResolveTgWizWhitelistAuthor(pm.AuthorUsername);
            if (cfg == null) return;

            var svc = _telegramMirrorService;
            if (svc == null)
            {
                BotLogger.Error(LogCategory.Tg, "[tg_wizard] mirror-сервис недоступен — сообщение пропущено");
                return;
            }

            var session = TryGetTgWizSession(pm.ChatId);

            // Обложка: фото приходит вне зависимости от экрана.
            if (!string.IsNullOrWhiteSpace(pm.PhotoFileId) && session != null)
            {
                session.PhotoFileId = pm.PhotoFileId;
                if (session.Screen == TgWizScreen.Cover)
                {
                    // ФОТО на экране обложки — подтверждение и возврат на форму.
                    await TgWizGoMainAsync(svc, pm.Token, pm.ChatId, session);
                    return;
                }
                if (session.Await == TgWizAwait.None && session.Screen == TgWizScreen.Main)
                {
                    await TgWizSwapScreenAsync(svc, pm.Token, pm.ChatId, session,
                        TgWizBuildMainText(session, "🖼 Обложка сохранена.\n"), TgWizMainButtons(session));
                    return;
                }
            }

            var text = (pm.Text ?? "").Trim();
            if (text.Length == 0) return;

            if (IsTgWizCancelCommand(text))
            {
                if (session == null) return;
                await CancelTgWizAsync(svc, pm.Token, pm.ChatId, session);
                return;
            }

            if (IsTgWizStartCommand(text))
            {
                if (session != null)
                {
                    // Повторный /событие — просто показать текущий экран, черновик не сбрасываем.
                    await TgWizRedrawAsync(svc, pm.Token, pm.ChatId, session);
                    return;
                }
                session = CreateTgWizSession(guildId, pm);
                var sent = await svc.SendPrivateKeyboardAsync(pm.Token, pm.ChatId,
                    TgWizBuildMainText(session, null), TgWizMainButtons(session));
                lock (_tgWizLock)
                {
                    if (sent != 0)
                    {
                        session.ScreenMessageId = (int)sent;
                        session.LastScreen = TgWizBuildMainText(session, null);
                    }
                    // Сообщение не уходит (лимиты/ошибки ТГ) — сессию сохраняем всё равно:
                    // повторный /событие перерисует экран.
                    _tgWizSessions[pm.ChatId] = session;
                }
                return;
            }

            if (session == null)
            {
                await SendTgWizTextAsync(svc, pm.Token, pm.ChatId, TgWizStartHint);
                return;
            }

            if (IsTgWizBackCommand(text))
            {
                session.Await = TgWizAwait.None;
                await SendTgWizTextAsync(svc, pm.Token, pm.ChatId,
                    "⌨ Возврат — кнопкой «⬅ Назад» под сообщением. Текстом назад не работает.");
                return;
            }

            if (session.Await == TgWizAwait.None)
            {
                await SendTgWizTextAsync(svc, pm.Token, pm.ChatId,
                    "Сейчас ввод текстом не нужен — заполняйте кнопками под сообщением. (Отменить: /отмена)");
                return;
            }

            switch (session.Await)
            {
                case TgWizAwait.Name:
                    if (text.Length == 0)
                    {
                        await SendTgWizTextAsync(svc, pm.Token, pm.ChatId, "Название не может быть пустым.");
                        return;
                    }
                    session.Name = CutTgWizText(text, TgWizNameMaxLen);
                    session.Await = TgWizAwait.None;
                    await TgWizGoMainAsync(svc, pm.Token, pm.ChatId, session);
                    return;

                case TgWizAwait.Desc:
                    session.Desc = CutTgWizText(text, TgWizDescMaxLen);
                    session.Await = TgWizAwait.None;
                    await TgWizGoMainAsync(svc, pm.Token, pm.ChatId, session);
                    return;

                case TgWizAwait.Date:
                    await TgWizAcceptTypedDateAsync(svc, pm.Token, pm.ChatId, session, text);
                    return;

                case TgWizAwait.Time:
                    await TgWizAcceptTypedTimeAsync(svc, pm.Token, pm.ChatId, session, text);
                    return;
            }
        }

        // ======================== Входная точка: колбэки ========================

        /// <summary>Обработчик нажатий inline-кнопок визарда в ТГ-личке.</summary>
        private async Task HandleTgEventWizardCallbackAsync(TelegramMirrorService.TgCallbackQuery cbq)
        {
            var (guildId, cfg) = ResolveTgWizWhitelistAuthor(cbq.AuthorUsername);
            if (cfg == null) return;

            var svc = _telegramMirrorService;
            if (svc == null) return;

            var session = TryGetTgWizSession(cbq.ChatId);
            if (session == null || session.ScreenMessageId != cbq.MessageId)
            {
                await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "Сессия устарела. Отправьте /событие");
                return;
            }
            if (session.AuthorTgId != cbq.AuthorId)
            {
                await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "Это чужая сессия.");
                return;
            }

            await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId);

            if (cbq.Data == TgWizCbCancel)
            {
                await CancelTgWizAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbBack)
            {
                session.Await = TgWizAwait.None;
                await TgWizGoMainAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }

            if (cbq.Data == TgWizCbName)
            {
                session.Await = TgWizAwait.Name;
                await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                    TgWizPromptText(session, "название события", TgWizNameMaxLen),
                    TgWizPromptButtons());
                return;
            }
            if (cbq.Data == TgWizCbDesc)
            {
                session.Await = TgWizAwait.Desc;
                await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                    TgWizPromptText(session, "описание (многострочное)", TgWizDescMaxLen),
                    TgWizPromptButtons());
                return;
            }
            if (cbq.Data == TgWizCbDateTyped)
            {
                session.Await = TgWizAwait.Date;
                session.Screen = TgWizScreen.Date;
                await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                    TgWizPromptText(session, "дату в формате ДД.ММ.ГГГГ", 0, dateStr: session.DateLocal?.ToString("dd.MM.yyyy")),
                    TgWizPromptButtons());
                return;
            }
            if (cbq.Data == TgWizCbTimeTyped)
            {
                session.Await = TgWizAwait.Time;
                session.Screen = TgWizScreen.Time;
                await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                    TgWizPromptText(session, "время в формате ЧЧ:ММ", 0, timeStr: TgWizTimeStr(session.TimeOfDay)),
                    TgWizPromptButtons());
                return;
            }
            if (cbq.Data == TgWizCbMaster)
            {
                session.MasterPage = 0;
                session.Screen = TgWizScreen.Master;
                await TgWizShowMasterListAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbDate)
            {
                session.Await = TgWizAwait.Date;
                session.Screen = TgWizScreen.Date;
                await TgWizShowDateScreenAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbDateToday || cbq.Data == TgWizCbDateTomorrow)
            {
                var day = RPBot.Calendar.CalendarTime.NowLocal().Date
                    + (cbq.Data == TgWizCbDateToday ? TimeSpan.Zero : TimeSpan.FromDays(1));
                await TgWizAcceptDateYMDAsync(svc, cbq.Token, cbq.ChatId, session, day);
                return;
            }
            if (cbq.Data == TgWizCbTime)
            {
                session.Await = TgWizAwait.Time;
                session.Screen = TgWizScreen.Time;
                await TgWizShowTimeScreenAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data.StartsWith(TgWizCbTimePrefix, StringComparison.Ordinal))
            {
                await TgWizAcceptTypedTimeAsync(svc, cbq.Token, cbq.ChatId, session,
                    cbq.Data[TgWizCbTimePrefix.Length..]);
                return;
            }
            if (cbq.Data == TgWizCbPlace)
            {
                session.PlacePage = 0;
                session.Screen = TgWizScreen.Place;
                await TgWizShowPlaceListAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbCover)
            {
                session.Await = TgWizAwait.None;
                session.Screen = TgWizScreen.Cover;
                if (session.PhotoFileId != null)
                {
                    // Обложка уже прикреплена — предложить убрать или заменить.
                    var rowsExists = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
                    {
                        Row(
                            new TelegramMirrorService.TgInlineButton("🔄 Заменить", TgWizCbCoverReplace),
                            new TelegramMirrorService.TgInlineButton("🗑 Убрать обложку", TgWizCbRmCover)),
                        Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)),
                    };
                    await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                        "🖼 Обложка уже прикреплена. Пришлите новое фото — заменит текущее, либо уберите обложку.",
                        rowsExists);
                }
                else
                {
                    await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                        "🖼 Пришлите фото следующим сообщением — оно станет обложкой события.",
                        new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) });
                }
                return;
            }
            if (cbq.Data == TgWizCbRmCover)
            {
                session.PhotoFileId = null;
                await TgWizGoMainAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbCoverReplace)
            {
                session.PhotoFileId = null;
                session.Screen = TgWizScreen.Cover;
                await TgWizSwapScreenAsync(svc, cbq.Token, cbq.ChatId, session,
                    "🖼 Пришлите фото следующим сообщением — оно станет обложкой события.",
                    new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) });
                return;
            }
            if (cbq.Data == TgWizCbBusy)
            {
                session.Screen = TgWizScreen.Busy;
                await TgWizShowBusyScreenAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbCreate)
            {
                await TgWizHandleCreatePressedAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbCreateYes)
            {
                await TryTgWizCreateAndFinishAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }

            if (cbq.Data == TgWizCbMasterPrev || cbq.Data == TgWizCbMasterNext)
            {
                var masters = CollectTgWizMasters(guildId, cfg);
                if (masters.Count == 0)
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "Мастера не найдены.");
                    return;
                }
                var pages = Math.Max(1, (int)Math.Ceiling(masters.Count / (double)TgWizChoicesPerPage));
                session.MasterPage = cbq.Data == TgWizCbMasterPrev
                    ? (session.MasterPage - 1 + pages) % pages
                    : (session.MasterPage + 1) % pages;
                await TgWizShowMasterListAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data == TgWizCbPlacePrev || cbq.Data == TgWizCbPlaceNext)
            {
                var guild = _client?.GetGuild(guildId);
                if (guild == null) return;
                var rooms = guild.VoiceChannels
                    .OrderBy(c => c.Position).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (rooms.Count == 0)
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "На сервере нет голосовых комнат.");
                    return;
                }
                var pages = Math.Max(1, (int)Math.Ceiling(rooms.Count / (double)TgWizChoicesPerPage));
                session.PlacePage = cbq.Data == TgWizCbPlacePrev
                    ? (session.PlacePage - 1 + pages) % pages
                    : (session.PlacePage + 1) % pages;
                await TgWizShowPlaceListAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data.StartsWith(TgWizCbMasterPrefix, StringComparison.Ordinal))
            {
                if (!ulong.TryParse(cbq.Data[TgWizCbMasterPrefix.Length..], out var masterId))
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "Не понял выбор мастера.");
                    return;
                }
                var masters = CollectTgWizMasters(guildId, cfg);
                var pick = masters.FirstOrDefault(m => m.Id == masterId);
                if (pick == null)
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId,
                        "Кандидат недоступен — обновите список.");
                    await TgWizShowMasterListAsync(svc, cbq.Token, cbq.ChatId, session);
                    return;
                }
                session.MasterId = pick.Id;
                session.MasterName = pick.DisplayName;
                await TgWizGoMainAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }
            if (cbq.Data.StartsWith(TgWizCbPlacePrefix, StringComparison.Ordinal))
            {
                if (!ulong.TryParse(cbq.Data[TgWizCbPlacePrefix.Length..], out var channelId))
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId, "Не понял выбор комнаты.");
                    return;
                }
                var guild = _client?.GetGuild(guildId);
                var channel = guild?.GetVoiceChannel(channelId);
                if (channel == null)
                {
                    await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId,
                        "Комната недоступна — возможно, удалена. Обновите список.");
                    await TgWizShowPlaceListAsync(svc, cbq.Token, cbq.ChatId, session);
                    return;
                }
                session.ChannelId = channel.Id;
                session.ChannelName = channel.Name;
                await TgWizGoMainAsync(svc, cbq.Token, cbq.ChatId, session);
                return;
            }

            // Неизвестный код — просто тост.
            await svc.AnswerCallbackAsync(cbq.Token, cbq.CallbackId);
        }

        // ======================== Команды, утилиты ========================

        private static bool IsTgWizStartCommand(string text)
        {
            var t = text.Trim().TrimStart('/').ToLowerInvariant();
            return t is "событие" or "event" or "start" or "старт";
        }

        private static bool IsTgWizCancelCommand(string text)
        {
            var t = text.Trim().TrimStart('/').ToLowerInvariant();
            return t is "отмена" or "cancel" or "стоп" or "stop";
        }

        private static bool IsTgWizBackCommand(string text)
        {
            var t = text.Trim().TrimStart('/').ToLowerInvariant();
            return t is "назад" or "back" or "н" or "b";
        }

        private static string CutTgWizText(string value, int maxLen)
            => value.Length <= maxLen ? value : value[..maxLen];

        private static async Task SendTgWizTextAsync(TelegramMirrorService svc, string token, long chatId, string text)
        {
            try
            {
                await svc.SendPrivateTextAsync(token, chatId, text);
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_wizard] sendMessage error chat={chatId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Отправляет текст в личку и удаляет его через 30с (переходные уведомления визарда:
        /// «Не хватает…», «Визард закрыт…» — чтобы они не копились в чате).
        /// </summary>
        private static async Task SendTgWizTransientTextAsync(TelegramMirrorService svc, string token, long chatId, string text)
        {
            long msgId;
            try
            {
                msgId = await svc.SendPrivateTextReturningIdAsync(token, chatId, text);
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_wizard] sendMessage(transient) error chat={chatId}: {ex.GetType().Name}: {ex.Message}");
                return;
            }
            if (msgId == 0) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30));
                    await svc.DeletePrivateMessageAsync(token, chatId, (int)msgId);
                }
                catch (Exception ex)
                {
                    BotLogger.Debug(LogCategory.Tg,
                        $"[tg_wizard] автоудаление уведомления chat={chatId} msg={msgId} не удалось: {ex.Message}");
                }
            });
        }

        // ======================== Whitelist-резолв ========================

        /// <summary>
        /// Гильдия + конфиг, где автор попадает в whitelist визарда по username-паре
        /// «discord_id:@tg_username». Требуется username у ТГ-аккаунта. Без совпадения — null.
        /// </summary>
        private (ulong GuildId, ServerConfig? Cfg) ResolveTgWizWhitelistAuthor(string? authorUsername)
        {
            var authorName = (authorUsername ?? "").Trim().TrimStart('@');
            if (authorName.Length == 0) return (0, null);

            var snapshot = _serverConfigs;
            foreach (var kvp in snapshot)
            {
                var cfg = kvp.Value;
                var entries = cfg.TelegramEventWizardUserIds;
                if (entries == null || entries.Count == 0) continue;

                foreach (var raw in entries)
                {
                    var e = (raw ?? "").Trim();
                    var sep = e.IndexOf(':');
                    if (sep <= 0) continue; // только пары дают авторство; одиночный id — цель для «Мастер»
                    var handlePart = e[(sep + 1)..].Trim().TrimStart('@');
                    if (handlePart.Length == 0) continue;
                    if (!string.Equals(authorName, handlePart, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!ulong.TryParse(e[..sep], out var discordId) || discordId == 0) continue;
                    return (kvp.Key, cfg);
                }
            }
            return (0, null);
        }

        // ======================== Сессии: доступ и служебное ========================

        private TgWizSession? TryGetTgWizSession(long chatId)
        {
            lock (_tgWizLock)
            {
                PruneTgWizSessions();
                return _tgWizSessions.TryGetValue(chatId, out var s) ? s : null;
            }
        }

        private TgWizSession CreateTgWizSession(ulong guildId, TelegramMirrorService.TgPrivateMessage pm)
        {
            return new TgWizSession
            {
                GuildId = guildId,
                GuildName = _client?.GetGuild(guildId)?.Name ?? "",
                AuthorTgId = pm.AuthorId,
                AuthorUsername = pm.AuthorUsername ?? "",
            };
        }

        private void PruneTgWizSessions()
        {
            var cutoff = DateTime.UtcNow.AddHours(-TgWizSessionTtlHours);
            var stale = _tgWizSessions.Where(kv => kv.Value.CreatedAtUtc < cutoff).Select(kv => kv.Key).ToList();
            foreach (var key in stale) _tgWizSessions.Remove(key);
        }

        // ======================== Экраны ========================

        /// <summary>Главный экран: сводка черновика + кнопки полей.</summary>
        private async Task TgWizGoMainAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            session.Await = TgWizAwait.None;
            session.Screen = TgWizScreen.Main;
            if (string.IsNullOrWhiteSpace(session.GuildName))
                session.GuildName = _client?.GetGuild(session.GuildId)?.Name ?? "";
            await TgWizShowMainAsync(svc, token, chatId, session);
        }

        private async Task TgWizShowMainAsync(TelegramMirrorService svc, string token, long chatId,
            TgWizSession session, string? append = null)
        {
            await TgWizSwapScreenAsync(svc, token, chatId, session,
                TgWizBuildMainText(session, append), TgWizMainButtons(session));
        }

        private static string TgWizBuildMainText(TgWizSession session, string? append)
        {
            var sb = new StringBuilder();
            sb.AppendLine("🗓 Создание события Discord");
            sb.AppendLine($"Сервер: <b>{TgHtmlEscape(string.IsNullOrWhiteSpace(session.GuildName) ? session.GuildId.ToString() : session.GuildName)}</b>");
            sb.AppendLine();
            if (append != null) sb.AppendLine(append.TrimEnd());
            sb.AppendLine($"{TgWizMark(session.Name.Length > 0)} Название: <b>{TgWizOrPlaceholder(session.Name)}</b>");
            sb.AppendLine($"{TgWizMark(session.Desc.Length > 0)} Описание: {TgWizOrPlaceholder(session.Desc.Length > 0 ? session.Desc : null)}");
            sb.AppendLine($"{TgWizMark(session.MasterId != 0)} Мастер: <b>{TgWizOrPlaceholder(session.MasterName.Length > 0 ? session.MasterName : null)}</b>");
            sb.AppendLine($"{TgWizMark(session.ChannelId != 0)} Место: <b>{TgWizOrPlaceholder(session.ChannelName.Length > 0 ? session.ChannelName : null)}</b>");
            var dateStr = session.DateLocal?.ToString("dd.MM.yyyy") ?? "—";
            var timeStr = session.TimeOfDay != null
                ? $"{session.TimeOfDay.Value.Hours:00}:{session.TimeOfDay.Value.Minutes:00}"
                : "—";
            sb.AppendLine($"{TgWizMark(session.DateLocal != null)} Дата: <b>{dateStr}</b>");
            sb.AppendLine($"{TgWizMark(session.TimeOfDay != null)} Время: <b>{timeStr}</b>");
            sb.AppendLine($"{TgWizMark(session.PhotoFileId != null, "🖼")} Обложка: {(session.PhotoFileId != null ? "прикреплена" : "нет")}");
            sb.AppendLine();
            sb.AppendLine("Место — обязательное: голосовая комната сервера.");
            return sb.ToString();
        }

        private static string TgWizMark(bool done, string mark = "✅") => done ? mark : "▫️";

        private static string TgWizOrPlaceholder(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

        private static string TgHtmlEscape(string value)
            => System.Net.WebUtility.HtmlEncode(value ?? "");

        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgWizMainButtons(TgWizSession session)
        {
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                Row(new TelegramMirrorService.TgInlineButton("👀 Занятость", TgWizCbBusy)),
                Row(
                    new TelegramMirrorService.TgInlineButton("📝 Название", TgWizCbName),
                    new TelegramMirrorService.TgInlineButton("📄 Описание", TgWizCbDesc)),
                Row(
                    new TelegramMirrorService.TgInlineButton("👤 Мастер", TgWizCbMaster),
                    new TelegramMirrorService.TgInlineButton("📍 Место", TgWizCbPlace)),
                Row(
                    new TelegramMirrorService.TgInlineButton("📅 Дата", TgWizCbDate),
                    new TelegramMirrorService.TgInlineButton("⏰ Время", TgWizCbTime)),
            };
            if (session.PhotoFileId != null)
                rows.Add(Row(
                    new TelegramMirrorService.TgInlineButton("🖼 Обложка", TgWizCbCover),
                    new TelegramMirrorService.TgInlineButton("🗑 Убрать обложку", TgWizCbRmCover)));
            else
                rows.Add(Row(new TelegramMirrorService.TgInlineButton("🖼 Обложка", TgWizCbCover)));
            rows.Add(Row(
                new TelegramMirrorService.TgInlineButton("🚀 Создать", TgWizCbCreate),
                new TelegramMirrorService.TgInlineButton("✖ Отмена", TgWizCbCancel)));
            return rows;
        }

        private static IReadOnlyList<TelegramMirrorService.TgInlineButton> Row(params TelegramMirrorService.TgInlineButton[] buttons)
            => buttons;

        // ---------- экран мастера ----------

        private sealed record TgWizMasterCandidate(ulong Id, string DisplayName);

        private List<TgWizMasterCandidate> CollectTgWizMasters(ulong guildId, ServerConfig cfg)
        {
            var guild = _client?.GetGuild(guildId);
            if (guild == null) return new List<TgWizMasterCandidate>();

            var candidates = new Dictionary<ulong, string>();
            if (cfg.MasterRoleId.HasValue)
            {
                foreach (var u in guild.Users.Where(u => u.Roles.Any(r => r.Id == cfg.MasterRoleId.Value)))
                    candidates[u.Id] = u.DisplayName;
            }
            foreach (var key in cfg.MasterNameMap.Keys)
            {
                if (ulong.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                    && id != 0 && guild.GetUser(id) is { } u && !u.IsBot)
                    candidates[id] = u.DisplayName;
            }
            return candidates
                .Where(kv => guild.GetUser(kv.Key)?.IsBot == false)
                .OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new TgWizMasterCandidate(kv.Key, kv.Value))
                .ToList();
        }

        private async Task TgWizShowMasterListAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var cfg = ResolveTgWizConfigByGuildId(session.GuildId);
            var masters = cfg == null ? new List<TgWizMasterCandidate>() : CollectTgWizMasters(session.GuildId, cfg);
            if (masters.Count == 0)
            {
                await TgWizSwapScreenAsync(svc, token, chatId, session,
                    "Мастера на сервере не найдены (роль мастера или мастер-карта пусты).",
                    new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) });
                return;
            }

            var pages = Math.Max(1, (int)Math.Ceiling(masters.Count / (double)TgWizChoicesPerPage));
            session.MasterPage = Math.Clamp(session.MasterPage, 0, pages - 1);
            var pageItems = masters.Skip(session.MasterPage * TgWizChoicesPerPage).Take(TgWizChoicesPerPage).ToList();

            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>();
            foreach (var chunk in pageItems.Chunk(2))
                rows.Add(Row(chunk.Select(m => new TelegramMirrorService.TgInlineButton("👤 " + TgWizTrimButton(m.DisplayName, 28), TgWizCbMasterPrefix + m.Id)).ToArray()));
            var nav = new List<TelegramMirrorService.TgInlineButton>();
            if (pages > 1)
            {
                nav.Add(new TelegramMirrorService.TgInlineButton("◀", TgWizCbMasterPrev));
                nav.Add(new TelegramMirrorService.TgInlineButton($"{session.MasterPage + 1}/{pages}", TgWizCbBack));
                nav.Add(new TelegramMirrorService.TgInlineButton("▶", TgWizCbMasterNext));
            }
            nav.Add(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack));
            rows.Add(Row(nav.ToArray()));

            await TgWizSwapScreenAsync(svc, token, chatId, session,
                $"👤 Выберите мастера события (всего {masters.Count}, стр. {session.MasterPage + 1}/{pages}):", rows);
        }

        // ---------- экран места ----------

        private async Task TgWizShowPlaceListAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var guild = _client?.GetGuild(session.GuildId);
            var rooms = guild?.VoiceChannels
                .OrderBy(c => c.Position).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList()
                ?? new List<SocketVoiceChannel>();
            if (rooms.Count == 0)
            {
                await TgWizSwapScreenAsync(svc, token, chatId, session,
                    "На сервере нет голосовых комнат — событие создать нельзя (место обязательно).",
                    new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) });
                return;
            }

            var pages = Math.Max(1, (int)Math.Ceiling(rooms.Count / (double)TgWizChoicesPerPage));
            session.PlacePage = Math.Clamp(session.PlacePage, 0, pages - 1);
            var pageItems = rooms.Skip(session.PlacePage * TgWizChoicesPerPage).Take(TgWizChoicesPerPage).ToList();

            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>();
            foreach (var chunk in pageItems.Chunk(2))
                rows.Add(Row(chunk.Select(c => new TelegramMirrorService.TgInlineButton("🔇 " + TgWizTrimButton(c.Name, 28), TgWizCbPlacePrefix + c.Id)).ToArray()));
            var nav = new List<TelegramMirrorService.TgInlineButton>();
            if (pages > 1)
            {
                nav.Add(new TelegramMirrorService.TgInlineButton("◀", TgWizCbPlacePrev));
                nav.Add(new TelegramMirrorService.TgInlineButton($"{session.PlacePage + 1}/{pages}", TgWizCbBack));
                nav.Add(new TelegramMirrorService.TgInlineButton("▶", TgWizCbPlaceNext));
            }
            nav.Add(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack));
            rows.Add(Row(nav.ToArray()));

            await TgWizSwapScreenAsync(svc, token, chatId, session,
                $"📍 Выберите голосовую комнату (место обязательно, стр. {session.PlacePage + 1}/{pages}):", rows);
        }

        private static string TgWizTrimButton(string text, int maxLen)
            => text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";

        // ---------- экраны даты/времени ----------

        private async Task TgWizShowDateScreenAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var today = RPBot.Calendar.CalendarTime.NowLocal().Date;
            var tomorrow = today.AddDays(1);
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                Row(
                    new TelegramMirrorService.TgInlineButton("Сегодня " + today.ToString("dd.MM"), TgWizCbDateToday),
                    new TelegramMirrorService.TgInlineButton("Завтра " + tomorrow.ToString("dd.MM"), TgWizCbDateTomorrow)),
                Row(new TelegramMirrorService.TgInlineButton("⌨ Ввести дату текстом", TgWizCbDateTyped)),
                Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)),
            };
            await TgWizSwapScreenAsync(svc, token, chatId, session, TgWizPromptText(session, "дату", 0, dateStr: session.DateLocal?.ToString("dd.MM.yyyy")), rows);
        }

        private async Task TgWizShowTimeScreenAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
            {
                Row(
                    new TelegramMirrorService.TgInlineButton("18:00", TgWizCbTimePrefix + "18:00"),
                    new TelegramMirrorService.TgInlineButton("19:00", TgWizCbTimePrefix + "19:00"),
                    new TelegramMirrorService.TgInlineButton("20:00", TgWizCbTimePrefix + "20:00")),
                Row(
                    new TelegramMirrorService.TgInlineButton("21:00", TgWizCbTimePrefix + "21:00"),
                    new TelegramMirrorService.TgInlineButton("22:00", TgWizCbTimePrefix + "22:00"),
                    new TelegramMirrorService.TgInlineButton("23:00", TgWizCbTimePrefix + "23:00")),
                Row(new TelegramMirrorService.TgInlineButton("⌨ Ввести время текстом", TgWizCbTimeTyped)),
                Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)),
            };
            var timeStr = session.TimeOfDay != null
                ? $"{session.TimeOfDay.Value.Hours:00}:{session.TimeOfDay.Value.Minutes:00}"
                : null;
            await TgWizSwapScreenAsync(svc, token, chatId, session, TgWizPromptText(session, "время", 0, timeStr: timeStr), rows);
        }

        private async Task TgWizAcceptDateYMDAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session, DateTime day)
        {
            var now = RPBot.Calendar.CalendarTime.NowLocal();
            if (day.Date < now.Date)
            {
                session.Await = TgWizAwait.Date;
                session.Screen = TgWizScreen.Date;
                await TgWizShowDateScreenAsync(svc, token, chatId, session);
                await SendTgWizTextAsync(svc, token, chatId, "❌ Дата уже прошла — выберите сегодняшнюю или будущую.");
                return;
            }
            if (day > now.Date.AddDays(TgWizMaxHorizonDays))
            {
                session.Await = TgWizAwait.Date;
                session.Screen = TgWizScreen.Date;
                await TgWizShowDateScreenAsync(svc, token, chatId, session);
                await SendTgWizTextAsync(svc, token, chatId, $"❌ Не дальше чем на {TgWizMaxHorizonDays} дней вперёд.");
                return;
            }
            session.DateLocal = day;
            session.Await = TgWizAwait.Time;
            session.Screen = TgWizScreen.Time;
            await TgWizShowTimeScreenAsync(svc, token, chatId, session);
        }

        private async Task TgWizAcceptTypedDateAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session, string text)
        {
            var m = Regex.Match(text, @"^(\d{1,2})[.\-/](\d{1,2})[.\-/](\d{4})$");
            if (!m.Success)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Формат даты: ДД.ММ.ГГГГ (например, 14.12.2025). Попробуйте ещё или кнопкой «⬅ Назад».");
                return;
            }
            var day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var year = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (!RPBot.Calendar.CalendarTime.IsValidDate(year, month, day))
            {
                await SendTgWizTextAsync(svc, token, chatId, $"❌ Такой даты не существует: {text}. Попробуйте ещё или кнопкой «⬅ Назад».");
                return;
            }
            await TgWizAcceptDateYMDAsync(svc, token, chatId, session, new DateTime(year, month, day));
        }

        private async Task TgWizAcceptTypedTimeAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session, string text)
        {
            var parsed = RPBot.Calendar.CalendarTime.ParseTime(text);
            if (parsed == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Формат времени: ЧЧ:ММ или ЧЧ ММ (например, 19:30). Попробуйте ещё или кнопкой «⬅ Назад ».");
                return;
            }
            var (hour, minute) = parsed.Value;
            if (session.DateLocal == null)
            {
                session.Await = TgWizAwait.Date;
                session.Screen = TgWizScreen.Date;
                await TgWizShowDateScreenAsync(svc, token, chatId, session);
                await SendTgWizTextAsync(svc, token, chatId, "Сначала выберите дату.");
                return;
            }
            var start = RPBot.Calendar.CalendarTime.ComposeLocal(
                session.DateLocal.Value.Year, session.DateLocal.Value.Month, session.DateLocal.Value.Day, hour, minute);
            if (start == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Не удалось собрать дату и время. Попробуйте ещё или кнопкой «⬅ Назад».");
                return;
            }
            var now = RPBot.Calendar.CalendarTime.NowLocal();
            if (start.Value <= now)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Время уже прошло — выберите будущее (пояс UTC+3) или кнопкой «⬅ Назад».");
                return;
            }
            session.TimeOfDay = new TimeSpan(hour, minute, 0);
            await TgWizGoMainAsync(svc, token, chatId, session);
        }

        // ---------- экран занятости ----------

        private async Task TgWizShowBusyScreenAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var guild = _client?.GetGuild(session.GuildId);
            if (guild == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Сервер Discord недоступен — попробуйте позже.");
                return;
            }
            IReadOnlyCollection<IGuildScheduledEvent> events;
            try
            {
                events = await guild.GetEventsAsync();
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Tg, $"[tg_wizard] не удалось прочитать события сервера: {ex.Message}");
                events = new List<IGuildScheduledEvent>();
            }
            var upcoming = events
                .Where(e => e.StartTime.UtcDateTime >= DateTime.UtcNow.AddHours(-1) && e.StartTime.UtcDateTime <= DateTime.UtcNow.AddDays(14))
                .OrderBy(e => e.StartTime)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine("👀 Занятость сервера (ближайшие события):");
            sb.AppendLine();
            if (upcoming.Count == 0)
            {
                sb.AppendLine("Пока ни одного будущего события.");
            }
            else
            {
                foreach (var e in upcoming)
                {
                    var local = e.StartTime.UtcDateTime + RPBot.Calendar.CalendarConst.ZoneOffset;
                    var where = e.ChannelId is { } evChannelId
                        ? "📍 " + TgHtmlEscape(guild.GetChannel(evChannelId)?.Name ?? ("ID " + evChannelId))
                        : (string.IsNullOrWhiteSpace(e.Location) ? "" : "🌍 " + TgHtmlEscape(e.Location));
                    sb.AppendLine($"• {local:dd.MM HH:mm} «{TgHtmlEscape(e.Name)}» {where}");
                }
            }
            sb.AppendLine();
            sb.AppendLine("Наложения не запрещены, но мастер решает сам — при создании в занятую комнату будет предупреждение.");

            var rows = new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) };
            await TgWizSwapScreenAsync(svc, token, chatId, session, sb.ToString(), rows);
        }

        // ---------- создание ----------

        private async Task TgWizHandleCreatePressedAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(session.Name)) missing.Add("название");
            if (session.MasterId == 0) missing.Add("мастер");
            if (session.DateLocal == null) missing.Add("дата");
            if (session.TimeOfDay == null) missing.Add("время");
            if (session.ChannelId == 0) missing.Add("место (голосовая комната)");
            if (missing.Count > 0)
            {
                await SendTgWizTransientTextAsync(svc, token, chatId, "❌ Не хватает: " + string.Join(", ", missing) + ".");
                return;
            }

            var guild = _client?.GetGuild(session.GuildId);
            if (guild == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Сервер Discord недоступен — попробуйте позже.");
                return;
            }
            var channel = guild.GetVoiceChannel(session.ChannelId);
            if (channel == null)
            {
                session.ChannelId = 0;
                session.ChannelName = "";
                await SendTgWizTextAsync(svc, token, chatId, "❌ Выбранная комната удалена — выберите другое место.");
                await TgWizShowPlaceListAsync(svc, token, chatId, session);
                return;
            }

            // TgWizComposeStartUtc безопасен после валидации полей выше.
            var startUtc = TgWizComposeStartUtc(session);

            // Конфликт: та же комната в окне ±2 часа от начала события.
            var conflicts = new List<IGuildScheduledEvent>();
            try
            {
                var events = await guild.GetEventsAsync();
                var windowHours = 2;
                conflicts.AddRange(events.Where(e => e.Status != GuildScheduledEventStatus.Cancelled
                    && e.Status != GuildScheduledEventStatus.Completed
                    && e.ChannelId == session.ChannelId
                    && Math.Abs((e.StartTime.UtcDateTime - startUtc.UtcDateTime).TotalHours) < windowHours));
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Tg, $"[tg_wizard] не удалось прочитать события для конфликта: {ex.Message}");
            }

            if (conflicts.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine("⚠ В этой комнате рядом по времени уже есть события:");
                foreach (var e in conflicts.OrderBy(e => e.StartTime).Take(5))
                {
                    var local = e.StartTime.UtcDateTime + RPBot.Calendar.CalendarConst.ZoneOffset;
                    sb.AppendLine($"• {local:dd.MM HH:mm} «{TgHtmlEscape(e.Name)}»");
                }
                sb.AppendLine();
                sb.AppendLine("Создать всё равно?");
                var rows = new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
                {
                    Row(
                        new TelegramMirrorService.TgInlineButton("✅ Создать всё равно", TgWizCbCreateYes),
                        new TelegramMirrorService.TgInlineButton("✖ Отмена", TgWizCbCancel)),
                    Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)),
                };
                session.Screen = TgWizScreen.CreateWarn;
                await TgWizSwapScreenAsync(svc, token, chatId, session, sb.ToString(), rows);
                return;
            }

            await TryTgWizCreateAndFinishAsync(svc, token, chatId, session);
        }

        private async Task TryTgWizCreateAndFinishAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var guild = _client?.GetGuild(session.GuildId);
            if (guild == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Сервер Discord недоступен — попробуйте позже.");
                return;
            }
            var channel = guild.GetVoiceChannel(session.ChannelId);
            if (channel == null)
            {
                session.ChannelId = 0;
                session.ChannelName = "";
                await SendTgWizTextAsync(svc, token, chatId, "❌ Выбранная комната удалена — выберите другое место.");
                await TgWizShowPlaceListAsync(svc, token, chatId, session);
                return;
            }
            if (session.DateLocal == null || session.TimeOfDay == null)
            {
                await SendTgWizTextAsync(svc, token, chatId, "❌ Не заданы дата и время события.");
                return;
            }
            var startUtc = TgWizComposeStartUtc(session);

            IGuildScheduledEvent ev;
            try
            {
                Stream? coverStream = null;
                if (session.PhotoFileId != null)
                {
                    coverStream = await svc.DownloadPhotoToStreamAsync(token, session.PhotoFileId);
                    if (coverStream == null)
                        BotLogger.Warn(LogCategory.Tg, "[tg_wizard] обложка не скачалась — событие создаётся без обложки");
                }
                if (coverStream != null)
                {
                    using (coverStream)
                    {
                        ev = await guild.CreateEventAsync(
                            session.Name, startUtc, GuildScheduledEventType.Voice, GuildScheduledEventPrivacyLevel.Private,
                            string.IsNullOrWhiteSpace(session.Desc) ? null : session.Desc,
                            endTime: null, channelId: session.ChannelId, location: null,
                            coverImage: new Image(coverStream));
                    }
                }
                else
                {
                    ev = await guild.CreateEventAsync(
                        session.Name, startUtc, GuildScheduledEventType.Voice, GuildScheduledEventPrivacyLevel.Private,
                        string.IsNullOrWhiteSpace(session.Desc) ? null : session.Desc,
                        endTime: null, channelId: session.ChannelId, location: null);
                }
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_wizard] создание события не удалось guild={session.GuildId}: {ex.GetType().Name}: {ex.Message}");
                await SendTgWizTextAsync(svc, token, chatId, "❌ Discord не принял событие: " + ex.Message);
                return;
            }

            // Подмена автора в store-анонсах + перерисовка поля «Мастер» после отправки анонса.
            _ = Task.Run(() => TryApplyTgWizardOverrideAsync(session.GuildId, ev.Id, session.MasterId));

            var local = startUtc.UtcDateTime + RPBot.Calendar.CalendarConst.ZoneOffset;
            var link = $"https://discord.com/events/{session.GuildId}/{ev.Id}";
            // Кнопки/экранное сообщение больше не нужны — удаляем целиком, чтобы не жались.
            var screenMsgId = session.ScreenMessageId;
            if (screenMsgId != 0) await svc.DeletePrivateMessageAsync(token, chatId, screenMsgId);
            await SendTgWizTextAsync(svc, token, chatId,
                $"✅ Событие создано: «{TgHtmlEscape(session.Name)}»\n" +
                $"📅 {local:dd.MM.yyyy HH:mm} (UTC+3)\n" +
                $"📍 {TgHtmlEscape(channel.Name)}\n" +
                $"👤 Мастер: {TgHtmlEscape(session.MasterName)}\n🔗 {link}");
            BotLogger.Info(LogCategory.Tg,
                $"[tg_wizard] событие создано guild={session.GuildId} event={ev.Id} master={session.MasterId} from chat={chatId}");

            lock (_tgWizLock) _tgWizSessions.Remove(chatId);
        }

        private static DateTimeOffset TgWizComposeStartUtc(TgWizSession session)
        {
            // Вызывается только после валидации в TgWizHandleCreatePressedAsync; здесь без try/сужения.
            var start = RPBot.Calendar.CalendarTime.ComposeLocal(
                session.DateLocal!.Value.Year, session.DateLocal.Value.Month, session.DateLocal.Value.Day,
                session.TimeOfDay!.Value.Hours, session.TimeOfDay.Value.Minutes);
            return new DateTimeOffset(
                DateTime.SpecifyKind(start!.Value, DateTimeKind.Unspecified),
                RPBot.Calendar.CalendarConst.ZoneOffset);
        }

        // ======================== Перерисовка и промпты ========================

        private async Task TgWizSwapScreenAsync(TelegramMirrorService svc, string token, long chatId,
            TgWizSession session, string text, IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> rows)
        {
            // Каждый экран — новое сообщение; предыдущее экранное удаляем,
            // чтобы последним сообщением бота всегда был текущий выбор.
            var oldMsgId = session.ScreenMessageId;
            var sent = await svc.SendPrivateKeyboardAsync(token, chatId, text, rows);
            if (sent != 0)
            {
                session.ScreenMessageId = (int)sent;
                session.LastScreen = text;
                if (oldMsgId != 0 && oldMsgId != sent)
                    await svc.DeletePrivateMessageAsync(token, chatId, oldMsgId);
            }
            else if (oldMsgId != 0)
            {
                // Новое не ушло — пробуем отредактировать старое, иначе визард зависнет.
                var ok = await svc.EditPrivateMessageAsync(token, chatId, oldMsgId, text, rows);
                if (ok)
                {
                    session.LastScreen = text;
                }
            }
        }

        private async Task TgWizRedrawAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            switch (session.Screen)
            {
                case TgWizScreen.Master: await TgWizShowMasterListAsync(svc, token, chatId, session); break;
                case TgWizScreen.Place: await TgWizShowPlaceListAsync(svc, token, chatId, session); break;
                case TgWizScreen.Date: await TgWizShowDateScreenAsync(svc, token, chatId, session); break;
                case TgWizScreen.Time: await TgWizShowTimeScreenAsync(svc, token, chatId, session); break;
                case TgWizScreen.Busy: await TgWizShowBusyScreenAsync(svc, token, chatId, session); break;
                case TgWizScreen.Cover:
                    await TgWizSwapScreenAsync(svc, token, chatId, session,
                        session.PhotoFileId != null
                            ? "🖼 Обложка уже прикреплена. Пришлите новое фото — заменит текущее, либо уберите обложку."
                            : "🖼 Пришлите фото следующим сообщением — оно станет обложкой события.",
                        session.PhotoFileId != null
                            ? new List<IReadOnlyList<TelegramMirrorService.TgInlineButton>>
                              {
                                  Row(
                                      new TelegramMirrorService.TgInlineButton("🔄 Заменить", TgWizCbCoverReplace),
                                      new TelegramMirrorService.TgInlineButton("🗑 Убрать обложку", TgWizCbRmCover)),
                                  Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)),
                              }
                            : new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) });
                    break;
                default: await TgWizGoMainAsync(svc, token, chatId, session); break;
            }
        }
        private async Task CancelTgWizAsync(TelegramMirrorService svc, string token, long chatId, TgWizSession session)
        {
            var msgId = session.ScreenMessageId;
            lock (_tgWizLock) _tgWizSessions.Remove(chatId);
            if (msgId != 0) await svc.DeletePrivateMessageAsync(token, chatId, msgId);
            await SendTgWizTransientTextAsync(svc, token, chatId, "Визард закрыт. Черновик удалён.");
        }

        private static string TgWizPromptText(TgWizSession session, string field, int maxLen,
            string? dateStr = null, string? timeStr = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"✏ Введите {field}:");
            sb.AppendLine("Отправьте следующим сообщением. «⬅ Назад» — вернуться к форме (кнопкой).");
            var current = dateStr ?? timeStr;
            if (current != null) sb.AppendLine($"Сейчас задано: <b>{TgHtmlEscape(current)}</b>");
            return sb.ToString();
        }

        private static string TgWizTimeStr(TimeSpan? tod)
            => tod == null ? "—" : $"{tod.Value.Hours:00}:{tod.Value.Minutes:00}";

        private static IReadOnlyList<IReadOnlyList<TelegramMirrorService.TgInlineButton>> TgWizPromptButtons()
            => new[] { Row(new TelegramMirrorService.TgInlineButton("⬅ Назад", TgWizCbBack)) };

        private ServerConfig? ResolveTgWizConfigByGuildId(ulong guildId)
            => ServerConfigResolver != null ? ServerConfigResolver(guildId) : _serverConfigs.TryGetValue(guildId, out var cfg) ? cfg : null;

        /// <summary>Строковое представление whitelist'а для /settings list/get.</summary>
        internal static string FormatTgWizardConfigList(ServerConfig cfg)
        {
            var list = cfg.TelegramEventWizardUserIds;
            return list == null || list.Count == 0 ? "(пусто)" : string.Join(", ", list);
        }

        // ======================== Override автора + перерисовка анонса ========================

        /// <summary>
        /// Ждёт появления записи анонса (до 12 с), пишет EvCreatorOverrideId = мастер,
        /// затем ждёт отправки анонса (до 12 с) и перерисовывает поле «👤 Мастер».
        /// </summary>
        private async Task TryApplyTgWizardOverrideAsync(ulong guildId, ulong eventId, ulong masterId)
        {
            try
            {
                var store = _eventAnnouncementStore;
                if (store == null) return;

                EventAnnouncementEntry? entry = null;
                for (var i = 0; i < 24 && entry == null; i++)
                {
                    entry = store.TryGet(guildId, eventId);
                    if (entry == null) await Task.Delay(500);
                }
                if (entry == null)
                {
                    BotLogger.Warn(LogCategory.Tg,
                        $"[tg_wizard] запись анонса не появилась за 12с guild={guildId} event={eventId} — override не применён");
                    return;
                }

                entry.EvCreatorOverrideId = masterId;
                try { store.UpdateEntry(entry); }
                catch (Exception ex)
                {
                    BotLogger.Error(LogCategory.Tg,
                        $"[tg_wizard] store override error guild={guildId} event={eventId}: {ex.Message}");
                }

                for (var i = 0; i < 24; i++)
                {
                    entry = store.TryGet(guildId, eventId);
                    if (entry == null) break;
                    if (entry.AnnounceMessageId != 0)
                    {
                        if (_eventAuthorSwap != null)
                            await _eventAuthorSwap.ApplyMasterSwapAsync(entry, masterId);
                        else
                            await ReRenderTgWizardMasterFieldAsync(guildId, entry, masterId);
                        return;
                    }
                    await Task.Delay(500);
                }
                BotLogger.Info(LogCategory.Tg,
                    $"[tg_wizard] анонс не отправлен за 12с guild={guildId} event={eventId} — поле «Мастер» отрисуется анонсером с override");
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_wizard] override pipeline error guild={guildId} event={eventId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Перерисовка поля «👤 Создал»/«👤 Мастер» в уже отправленном анонсе (как HandleEventAuthorSelectAsync).</summary>
        private async Task ReRenderTgWizardMasterFieldAsync(ulong guildId, EventAnnouncementEntry entry, ulong masterId)
        {
            try
            {
                if (_client?.GetGuild(guildId) is not { } guild) return;
                if (guild.GetTextChannel(entry.AnnounceChannelId) is not { } ch) return;
                if (await ch.GetMessageAsync(entry.AnnounceMessageId) is not IUserMessage msg) return;
                if (msg.Embeds is not { } embeds || embeds.Count == 0) return;

                var embed0 = embeds.First();
                var eb = embed0.ToEmbedBuilder();
                var mention = MentionUtils.MentionUser(masterId);
                var idx = eb.Fields.FindIndex(f => f.Name == "👤 Создал" || f.Name == "👤 Мастер");
                if (idx >= 0)
                {
                    var wasInline = idx < embed0.Fields.Length && embed0.Fields[idx].Inline;
                    eb.Fields[idx] = new EmbedFieldBuilder()
                        .WithName("👤 Мастер")
                        .WithValue(mention)
                        .WithIsInline(wasInline);
                }
                else
                {
                    var f = eb.Fields.FindIndex(f2 => f2.Name == "📍 Где");
                    eb.Fields.Insert(f >= 0 ? f + 1 : eb.Fields.Count,
                        new EmbedFieldBuilder()
                            .WithName("👤 Мастер")
                            .WithValue(mention)
                            .WithIsInline(true));
                }
                await msg.ModifyAsync(m => m.Embed = eb.Build());
                BotLogger.Info(LogCategory.Tg,
                    $"[tg_wizard] поле «Мастер» перерисовано guild={guildId} event={entry.EventId} master={masterId}");
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Tg,
                    $"[tg_wizard] re-render error guild={guildId} event={entry.EventId}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
