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
///   GuildMemberAdded → проверка роли BetaTesterRoleId →
///     если роли нет → AddRoleAsync →
///       прочитать vtm_beta_tasks.json →
///         из каждого непустого блока выбрать 1 задачу (Random.Shared) →
///           открыть DM и отправить embed(welcome)+список →
///             append запись в vtm_beta_assignments.json.
///
/// Файлы:
///   %LOCALAPPDATA%\RPBot\Data\vtm_beta_tasks.json       — шаблон приветствия + 7 блоков задач
///   %LOCALAPPDATA%\RPBot\Data\vtm_beta_assignments.json — накопительная история распределений
/// </summary>
public static class BetaTesterFlow
{
    public const ulong BetaTesterRoleId = 1555082454874988644UL;

    private const string DataDirName = "RPBot";
    private const string TasksFileName = "vtm_beta_tasks.json";
    private const string AssignmentsFileName = "vtm_beta_assignments.json";

    private const int ExpectedBlocksCount = 7;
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
    /// Все ошибки и анти-спам обрабатываются здесь, чтобы вызывающий код остался простым.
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

        // 2. Прочитать задания.
        var template = LoadOrCreateTasks();
        if (template is null || template.Blocks is null || template.Blocks.Count == 0)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Шаблон заданий отсутствует или пуст — DM пользователю {user.Id} НЕ отправлено. " +
                $"Заполни {Path.Combine(GetDataDir(), TasksFileName)} и перезапусти бота.");
            return;
        }

        // 3. Собрать список задач: по 1 из непустого блока.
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

        // 4. Открыть DM и отправить embed + список.
        var displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;
        var dm = await TryCreateDmAsync(user);
        if (dm is null)
        {
            BotLogger.Warn(LogCategory.Beta,
                $"[BetaTester] DM-канал для {user.Id} не открыт (ЛС закрыты или DMs disabled). DM не отправлено.");
            return;
        }

        var embed = BuildWelcomeEmbed(template.Welcome, displayName);
        var sb = new StringBuilder();
        sb.AppendLine("**Твои задания на этот заход:**");
        sb.AppendLine();
        for (int i = 0; i < tasks.Count; i++)
        {
            sb.Append("**").Append(i + 1).Append(".** ").AppendLine(tasks[i]);
        }

        try
        {
            await dm.SendMessageAsync(embed: embed, text: sb.ToString());
            BotLogger.Info(LogCategory.Beta,
                $"[BetaTester] DM отправлен пользователю {user.Id} ({displayName}) на {user.Guild.Id}: блоков={blockNames.Count}, задач={tasks.Count}.");
        }
        catch (Exception ex)
        {
            BotLogger.Error(LogCategory.Beta,
                $"[BetaTester] Ошибка отправки DM пользователю {user.Id}: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        // 5. Append распределение.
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

    internal static string GetDataDir()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, DataDirName);
    }

    internal static string GetTasksPath() => Path.Combine(GetDataDir(), TasksFileName);
    internal static string GetAssignmentsPath() => Path.Combine(GetDataDir(), AssignmentsFileName);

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
                Description = "Привет, {username}! Ниже — случайный набор из 7 блоков. Пройди каждый и отпишись о результатах.",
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
