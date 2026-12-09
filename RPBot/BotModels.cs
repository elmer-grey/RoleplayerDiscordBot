using Discord.WebSocket;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RPBot
{
    public class ServerConfig
    {
        public ulong GuildID { get; set; }
        public ulong ModerateChannelID { get; set; }
        public ulong WelcomeChannelID { get; set; }
        public ulong GeneralRGChannelID { get; set; }
        public ulong RollChannelID { get; set; }
        /// <summary>
        /// Канал для публикации VtM-бросков (обычные кубики вампира, проверка совести,
        /// расчёт урона, бросок воли на сопротивление / игнорирование повреждений).
        /// Если 0 — VtM-броски не публикуются (бот отвечает «не задан канал для таких бросков»).
        /// </summary>
        public ulong VtMRollChannelID { get; set; }

        /// <summary>Канал, в котором хранятся листы персонажей (автопубликация при финализации визарда). 0 — не задан.</summary>
        public ulong VtMSheetChannelID { get; set; }
        public ulong StatsChannelID { get; set; }
        public ulong RecordChannelID { get; set; }
        public string WelcomeMessage { get; set; } = string.Empty;
        public string LineMessage { get; set; } = string.Empty;
        public ulong DefaultRoleID { get; set; }
        // Роль мастера на сервере, имеющая доступ к управлению игровыми сессиями и очередью
        public ulong? MasterRoleId { get; set; } = null;
// Роль "суперпользователя" на сервере, имеющая расширенные права управления ботом
public ulong? SuperUserRoleId { get; set; } = null;
        // Включить фильтр мата для этого сервера
        public bool SwearFilterEnabled { get; set; } = false;
        // Доп. список слов для фильтрации на уровне сервера (если пуст — используются BotConfig.DefaultSwearWords)
        public List<string> SwearWords { get; set; } = new List<string>();
// Включены ли игровые прогнозы/ставки и начисление костяшек на этом сервере
public bool PredictionsEnabled { get; set; } = true;
        // Использовать ли картинки при выводе бросков, если они доступны
        public bool RollPicturesEnabled { get; set; } = true;
        // Slash-команды бота, разрешаемые в созданных ботом комнатах: фича убрана —
        // PUT application command permissions запрещён бот-токену (Discord 20001);
        // владелец управляет видимостью команд через настройки интеграции Discord.
        // DEPRECATED 2026-10-19: свойство оставлено для совместимости чтения старых config.json,
        // в логике больше не используется.
        public List<string> VoiceRoomCommandNames { get; set; } = new List<string> { "roll", "roll20", "roll_pictures" };
// Голосовой канал события (event), в котором начисляются костяшки.
        // ✅ pred-parallelization: DEPRECATED — раньше на гильдии был только один прогноз,
        // привязанный к этому каналу. Теперь прогнозы работают в ЛЮБОМ voice-канале,
        // где активно событие (один event — один прогноз, несколько events — несколько).
        // Поле оставлено для обратной совместимости с конфигами и для случаев,
        // где мастер хочет явно указать «дефолтный» канал (например, для announcements).
        [Obsolete("EventVoiceChannelID устарело. Костяшки и прогнозы теперь работают в любом voice-канале, где активно событие. Поле оставлено только для обратной совместимости с конфигами.")]
        public ulong EventVoiceChannelID { get; set; }

        // === TELEGRAM (уведомления о событиях) ===
        public bool TelegramEnabled { get; set; } = false;
        public string? TelegramBotToken { get; set; } = null;
        public long TelegramChatId { get; set; } = 0;
            public int TelegramMessageThreadId { get; set; } = 0;

        // === TELEGRAM-ЗЕРКАЛО (посты канала → Discord) ===
        /// <summary>Вкл/выкл зеркалирования постов Telegram-канала в Discord (TelegramMirrorService).</summary>
        public bool TelegramMirrorEnabled { get; set; } = false;
        /// <summary>Discord-канал приёма зеркалируемых постов (текстовый или ветка).</summary>
        public ulong TelegramMirrorChannelID { get; set; } = 0;
        /// <summary>База ссылки на ТГ-канал для приписки (например https://t.me/my_channel); пусто — приписка без ссылки.</summary>
        public string? TelegramMirrorLink { get; set; } = null;

        /// <summary>
        /// Whitelist Telegram user ID (строки), которым разрешён визард создания
        /// Discord-событий из лички бота (/создать). Пусто — визард выключен.
        /// </summary>
        public List<string>? TelegramEventWizardUserIds { get; set; } = null;

        // === КАЛЕНДАРЬ (заявки на события) ===
        /// <summary>
        /// Discord ID доверенного — получателя заявок на добавление событий в календарь
        /// (0 — не задан; /settings calendar_application_admin).
        /// </summary>
        public ulong CalendarApplicationAdminId { get; set; } = 0;

        /// <summary>
        /// Маппинг Discord userId (строка) → имя мастера для Google Sheets.
        /// Если задано — используется вместо DisplayName при записи статистики.
        /// </summary>
        public Dictionary<string, string> MasterNameMap { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Включена ли авто-отправка памятки мастеру при выдаче MasterRoleId.
        /// </summary>
        public bool MasterGuideEnabled { get; set; } = true;

        /// <summary>
        /// Кастомный шаблон памятки мастеру (если пусто — используется встроенный шаблон).
        /// </summary>
        public string MasterGuideTemplate { get; set; } = string.Empty;

        /// <summary>
        /// Кулдаун повторной отправки памятки одному пользователю (часы). По умолчанию 168 часов (7 дней).
        /// </summary>
        public int MasterGuideCooldownHours { get; set; } = 168;
    }

        // Modal handling moved inside Program class

    public enum StartupType
    {
        FirstStart,
        Restart,
        Reconnect
    }

public interface IBotController
{
bool ShouldExit { get; }
bool ShouldRestart { get; }
Task RestartAsync();
Task StopAsync();

// Управление конфигурациями серверов (доступно из UI)
Task<Dictionary<ulong, ServerConfig>> GetAllServerConfigsAsync();
Task<ServerConfig?> GetServerConfigAsync(ulong guildId);
Task SetServerConfigValueAsync(ulong guildId, string key, string? value = null, ulong? channelId = null, bool? toggle = null);
Task ResetServerConfigAsync(ulong guildId);
Task ReloadServerConfigsAsync();
}

/// <summary>
/// Результат проверки здоровья системы
/// </summary>
public class SystemHealthCheck
{
public string SystemName { get; set; } = string.Empty;
public bool IsHealthy { get; set; }
public string Message { get; set; } = string.Empty;
}
}
