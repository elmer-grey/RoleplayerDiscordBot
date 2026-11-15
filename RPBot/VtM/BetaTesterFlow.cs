using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using IUserDm = Discord.IUser;

namespace RPBot.VtM;

/// <summary>
/// Временная функция бета-теста VtM-модуля.
/// УДАЛИТЬ после завершения беты — включая вызовы, файл заданий и файл распределений.
///
/// Поток:
///   GuildMemberAdded → выдать роль BetaTesterRoleId, если её нет →
///   GuildMemberUpdated → роль присвоена (ботом или вручную ST) →
///     прочитать vtm_beta_tasks.json →
///       из каждого непустого блока выбрать 1 задачу (Random.Shared) →
///         открыть DM и отправить embed(welcome)+список →
///           append запись в vtm_beta_assignments.json.
///
/// Файлы:
///   {Data}/vtm_beta_tasks.json       — шаблон приветствия + 12 блоков задач
///   {Data}/vtm_beta_assignments.json — накопительная история распределений
/// где {Data} = BotConfig.GetDataDirectory() (учитывает RPBOT_DATA_DIR).
/// Одноразовая миграция: если файлы остались в старом месте
/// (%LOCALAPPDATA%\RPBot — жёсткий путь до единообразия путей),
/// они копируются в новый каталог при первом обращении.
/// </summary>
public static class BetaTesterFlow
{
    public const ulong BetaTesterRoleId = 1555082454874988644UL;

    private const string LegacyDataDirName = "RPBot";
    private const string TasksFileName = "vtm_beta_tasks.json";
    private const string AssignmentsFileName = "vtm_beta_assignments.json";

    internal const int ExpectedBlocksCount = 12;
    private const string TemplatePlaceholderUsername = "{username}";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Точка входа для <see cref="DiscordSocketClient.UserJoined"/>.
    /// Только выдаёт роль: рассылка заданий запускается фактом присвоения роли
    /// (см. <see cref="HandleRolesGrantedAsync"/>), чтобы срабатывала и ручная выдача.
    /// </summary>
    public static async Task HandleUserJoinedAsync(SocketGuildUser user)
    {
        if (user is null)
        {
            return;
        }

        // Анти-спам: уже выдана — ничего не делаем.
        if (user.Roles.Any(r => r.Id == BetaTesterRoleId))
        {
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] {user.Id} уже имеет роль {BetaTesterRoleId} на сервере {user.Guild.Id} — пропуск.");
            return;
        }

        // 1. Выдать роль.
        SocketRole? role = null;
        try
        {
            role = user.Guild.GetRole(BetaTesterRoleId);
            if (role is null)
            {
                BotLogger.Error(LogCategory.Beta,
                    $"[BetaTester] Роль {BetaTesterRoleId} не найдена на сервере {user.Guild.Id} ({user.Guild.Name}).");
                return;
            }
            await user.AddRoleAsync(role);
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] Роль {role.Name} ({role.Id}) выдана пользователю {user.Id} на сервере {user.Guild.Id}.");
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Ошибка выдачи роли {BetaTesterRoleId} для {user.Id} на {user.Guild.Id}: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        // Рассылка заданий запускается событием GuildMemberUpdated, которое
        // Discord пришлёт на сам факт присвоения роли.
    }

    /// <summary>
    /// Точка входа для <see cref="DiscordSocketClient.GuildMemberUpdated"/>.
    /// Срабатывает на факт присвоения роли <see cref="BetaTesterRoleId"/>:
    /// автоматически (при входе пользователя, см. <see cref="HandleUserJoinedAsync"/>)
    /// или вручную (ST/админ) — перезаход на сервер не нужен.
    /// </summary>
    public static async Task HandleRolesGrantedAsync(Cacheable<SocketGuildUser, ulong> before, SocketGuildUser after)
    {
        if (after is null)
        {
            return;
        }

        // Присвоение = роли раньше не было и теперь она появилась. Если before
        // недоступен — консервативно пропускаем (исключает ложный дубль рассылки).
        var beforeUser = await GetBeforeUserAsync(before, after);
        if (beforeUser is null)
        {
            return;
        }
        if (beforeUser.Roles.Any(r => r.Id == BetaTesterRoleId))
        {
            return;
        }
        if (!after.Roles.Any(r => r.Id == BetaTesterRoleId))
        {
            return;
        }

        await SendTasksAsync(after);
    }

    private static async Task<SocketGuildUser?> GetBeforeUserAsync(Cacheable<SocketGuildUser, ulong> before, SocketGuildUser after)
    {
        try
        {
            return await before.GetOrDownloadAsync();
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] Не удалось получить прежнее состояние {after.Id} ({after.Guild.Id}): {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    // ---------- Рассылка заданий ----------

    private static async Task SendTasksAsync(SocketGuildUser user)
    {
        // 1. Прочитать задания.
        var template = LoadOrCreateTasks();
        if (template is null || template.Blocks is null || template.Blocks.Count == 0)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Шаблон заданий отсутствует или пуст — DM пользователю {user.Id} НЕ отправлено. " +
                $"Заполни {Path.Combine(GetDataDir(), TasksFileName)} и перезапусти бота.");
            return;
        }

        // 2. Собрать список задач: по 1 из непустого блока.
        var (tasks, blockNames) = PickTasks(template);
        if (tasks.Count == 0)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] Ни одного непустого блока в {TasksFileName} — DM пользователю {user.Id} не отправлено.");
            return;
        }
        if (blockNames.Count < ExpectedBlocksCount)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] Ожидалось {ExpectedBlocksCount} блоков, непустых — {blockNames.Count}. " +
                $"DM пользователю {user.Id} отправляется с неполным списком.");
        }

        // 3. Открыть DM и отправить embed + список.
        var displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;
        var dm = await TryCreateDmAsync(user);
        if (dm is null)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] DM-канал для {user.Id} не открыт (ЛС закрыты или DMs disabled). DM не отправлено.");
            return;
        }

        var embed = BuildWelcomeEmbed(template.Welcome, displayName);

        // Лимит Discord — 2000 символов на сообщение: список из 13 заданий
        // в один DM не влезает, шлём последовательно несколькими сообщениями.
        var chunks = SplitTaskListIntoMessages(tasks);
        chunks[0] = TaskListHeader + chunks[0];

        try
        {
            // Сначала welcome-embed, затем список заданий: внутри одного сообщения
            // embed Discord рендерит ниже текста, а нужен порядок «приветствие → задания».
            await dm.SendMessageAsync(embed: embed);
            for (int i = 0; i < chunks.Count; i++)
            {
                await dm.SendMessageAsync(chunks[i]);
            }
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] DM отправлен пользователю {user.Id} ({displayName}) на {user.Guild.Id}: блоков={blockNames.Count}, задач={tasks.Count}, сообщений={chunks.Count + 1}.");
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Ошибка отправки DM пользователю {user.Id}: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        // 4. Append распределение.
        TryAppendAssignment(user.Id, displayName, tasks, blockNames);
    }

    // ---------- Выбор задач ----------

    internal static (List<string> tasks, List<string> blockNames) PickTasks(BetaTasksTemplate template, Random? rng = null)
    {
        var pickedTasks = new List<string>();
        var pickedBlocks = new List<string>();
        var source = rng ?? Random.Shared;

        foreach (var block in template.Blocks)
        {
            if (block is null || block.Tasks is null || block.Tasks.Count == 0)
            {
                continue;
            }
            var idx = source.Next(block.Tasks.Count);
            pickedTasks.Add(block.Tasks[idx]);
            pickedBlocks.Add(string.IsNullOrWhiteSpace(block.Name) ? "(без имени)" : block.Name);
        }
        return (pickedTasks, pickedBlocks);
    }

    // ---------- Нарезка списка заданий ----------

    private const int TaskMessageLimit = 1900;
    private const string TaskListHeader = "**Твои задания на этот заход:**\n\n";

    /// <summary>
    /// Нарезка нумерованного списка заданий на сообщения по лимиту Discord (2000).
    /// Разрезы — только между заданиями; если само задание длиннее лимита,
    /// оно грубо режется по частям.
    /// </summary>
    internal static List<string> SplitTaskListIntoMessages(List<string> tasks)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < tasks.Count; i++)
        {
            var item = $"**{i + 1}.** {tasks[i]}";
            var separator = current.Length == 0 ? string.Empty : "\n";
            if (current.Length + separator.Length + item.Length > TaskMessageLimit)
            {
                if (current.Length > 0)
                {
                    chunks.Add(current.ToString());
                }
                current.Clear();
                current.Append(item);
                continue;
            }
            current.Append(separator).Append(item);
        }
        if (current.Length > 0)
        {
            chunks.Add(current.ToString());
        }

        // Чанк может превысить лимит только когда в нём одиночное сверхдлинное задание.
        for (int i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].Length <= TaskMessageLimit)
            {
                continue;
            }
            var oversized = chunks[i];
            var parts = new List<string>();
            for (int pos = 0; pos < oversized.Length; pos += TaskMessageLimit)
            {
                parts.Add(oversized.Substring(pos, Math.Min(TaskMessageLimit, oversized.Length - pos)));
            }
            chunks.RemoveAt(i);
            chunks.InsertRange(i, parts);
        }
        return chunks;
    }

    // ---------- Embed ----------

    internal static Embed BuildWelcomeEmbed(BetaWelcome? welcome, string displayName)
    {
        var title = string.IsNullOrWhiteSpace(welcome?.Title) ? "Бета-тест VtM-модуля" : welcome!.Title;
        var description = (welcome?.Description ?? "Привет, {username}! Тебе выпали задания ниже.").Replace(
            TemplatePlaceholderUsername, displayName, StringComparison.Ordinal);
        var colorValue = welcome?.Color ?? 0x6F1AB1;

        var eb = new EmbedBuilder()
            .WithTitle(title)
            .WithDescription(description)
            .WithColor(new Color((uint)colorValue))
            .WithCurrentTimestamp();
                var footer = welcome?.Footer;
                if (!string.IsNullOrWhiteSpace(footer))
                {
                    eb.WithFooter(footer);
                }
                return eb.Build();
            }

    // ---------- Файлы ----------

    /// <summary>
    /// Каталог бета-файлов — общий data-каталог бота (учитывает RPBOT_DATA_DIR).
    /// Прежний жёсткий %LOCALAPPDATA%\RPBot ломался на Linux-инсталляциях
    /// с ProtectHome=read-only (EROFS на записи истории распределений).
    /// </summary>
    internal static string GetDataDir() => BotConfig.GetDataDirectory();

    /// <summary>Старый каталог (%LOCALAPPDATA%\RPBot) — источник одноразовой миграции.</summary>
    private static string GetLegacyDataDir()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, LegacyDataDirName);
    }

    /// <summary>
    /// Одноразовый перенос файла из устаревшего каталога: если в новом месте
    /// файла нет, а в старом лежит настоящий (не плейсхолдер) файл — копируем.
    /// Вызывается перед каждым обращением к путям, после миграции — no-op.
    /// </summary>
    private static void MigrateLegacyFile(string fileName)
    {
        try
        {
            var newPath = Path.Combine(GetDataDir(), fileName);
            if (File.Exists(newPath)) return;
            var legacyPath = Path.Combine(GetLegacyDataDir(), fileName);
            if (!File.Exists(legacyPath) || new FileInfo(legacyPath).Length == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.Copy(legacyPath, newPath, overwrite: false);
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] Миграция {fileName}: {legacyPath} → {newPath}.");
        }
        catch (Exception ex)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] Не удалось мигрировать {fileName}: {ex.GetType().Name}: {ex.Message}.");
        }
    }

    internal static string GetTasksPath()
    {
        MigrateLegacyFile(TasksFileName);
        return Path.Combine(GetDataDir(), TasksFileName);
    }

    internal static string GetAssignmentsPath()
    {
        MigrateLegacyFile(AssignmentsFileName);
        return Path.Combine(GetDataDir(), AssignmentsFileName);
    }

    internal static BetaTasksTemplate? LoadOrCreateTasks()
    {
        var path = GetTasksPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (!File.Exists(path))
        {
            // Создаём шаблон с плейсхолдерами, чтобы бот не падал.
            var template = CreatePlaceholderTemplate();
            try
            {
                File.WriteAllText(path, JsonSerializer.Serialize(template, JsonOpts), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                BotLogger.Error(LogCategory.Beta,
                    $"[BetaTester] Не удалось создать шаблон {path}: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Шаблон {path} не найден — создан плейсхолдер. " +
                $"Заполни блоки задач и перезапусти бота.");
            return null;
        }

        try
        {
            using var fs = File.OpenRead(path);
            var loaded = JsonSerializer.Deserialize<BetaTasksTemplate>(fs, JsonOpts);
            if (loaded is null)
            {
                BotLogger.Error(LogCategory.Beta, $"[BetaTester] {path} пуст или содержит null.");
                return null;
            }
            return loaded;
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Ошибка чтения {path}: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    internal static BetaTasksTemplate CreatePlaceholderTemplate()
    {
        var blocks = new List<BetaTaskBlock>(ExpectedBlocksCount);
        for (int i = 0; i < ExpectedBlocksCount; i++)
        {
            blocks.Add(new BetaTaskBlock
            {
                Name = $"Блок {i + 1}",
                Tasks = new List<string> { $"Задание-плейсхолдер для блока {i + 1}" },
            });
        }
        return new BetaTasksTemplate
        {
            Welcome = new BetaWelcome
            {
                Title = "Бета-тест VtM",
                Description = "Привет, {username}! Ниже — случайный набор заданий. Пройди каждый и отпишись о результатах.",
                Color = 0x6F1AB1,
                Footer = "Временная функция. Будет удалена после завершения беты.",
            },
            Blocks = blocks,
        };
    }

    internal static void TryAppendAssignment(ulong userId, string userName, List<string> tasks, List<string> blockNames, string? pathOverride = null)
    {
            var path = pathOverride ?? GetAssignmentsPath();
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var list = new List<BetaAssignment>();
            if (File.Exists(path))
            {
                try
                {
                    using var fs = File.OpenRead(path);
                    var existing = JsonSerializer.Deserialize<List<BetaAssignment>>(fs, JsonOpts);
                    if (existing is not null)
                    {
                        list.AddRange(existing);
                    }
                }
                catch (Exception ex)
                {
                    BotLogger.Warn(LogCategory.Beta,
                        $"[BetaTester] Не удалось разобрать существующий {path}: {ex.GetType().Name}: {ex.Message}. " +
                        $"Создаю новый.");
                }
            }

            list.Add(new BetaAssignment
            {
                UserId = userId.ToString(),
                UserName = userName,
                AssignedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                BlockNames = blockNames,
                Tasks = tasks,
            });

            File.WriteAllText(path, JsonSerializer.Serialize(list, JsonOpts), new UTF8Encoding(false));
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] Распределение записано в {path} (всего записей: {list.Count}).");
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Ошибка записи {path} для {userId}: {ex.GetType().Name}: {ex.Message}. " +
                $"DM уже отправлен, история потеряна.");
        }
    }

    private static async Task<IDMChannel?> TryCreateDmAsync(SocketGuildUser user)
    {
        try
        {
                // SocketGuildUser наследует IUser, у которого есть CreateDMChannelAsync().
                return await ((IUserDm)user).CreateDMChannelAsync();
            }
            catch (Exception ex)
            {
                BotLogger.Warn(LogCategory.Beta,
                    $"[BetaTester] CreateDMChannelAsync для {user.Id} бросил {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
}

// ---- DTO ----

public sealed class BetaTasksTemplate
{
    [JsonPropertyName("welcome")]
    public BetaWelcome? Welcome { get; set; }

    [JsonPropertyName("blocks")]
    public List<BetaTaskBlock>? Blocks { get; set; }
}

public sealed class BetaWelcome
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("color")]
    public int Color { get; set; }

    [JsonPropertyName("footer")]
    public string? Footer { get; set; }
}

public sealed class BetaTaskBlock
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("tasks")]
    public List<string>? Tasks { get; set; }
}

public sealed class BetaAssignment
{
    [JsonPropertyName("user_id")]
    public string? UserId { get; set; }

    [JsonPropertyName("user_name")]
    public string? UserName { get; set; }

    [JsonPropertyName("assigned_at")]
    public string? AssignedAt { get; set; }

    [JsonPropertyName("block_names")]
    public List<string>? BlockNames { get; set; }

    [JsonPropertyName("tasks")]
    public List<string>? Tasks { get; set; }
}
