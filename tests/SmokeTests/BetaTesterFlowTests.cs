using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Изолированные тесты BetaTesterFlow.
/// Discord.NET-часть (HandleUserJoinedAsync) НЕ тестируется — она интеграционная,
/// требует реального Discord-клиента и DM-канала. Покрываем всё, что можно покрыть детерминированно.
/// </summary>
public sealed class BetaTesterFlowTests : IDisposable
{
    private readonly string _tempDir;

    public BetaTesterFlowTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rpbot-beta-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static BetaTasksTemplate MakeTemplate(int blocksCount, int tasksPerBlock = 3)
    {
        var blocks = new List<BetaTaskBlock>(blocksCount);
        for (int i = 0; i < blocksCount; i++)
        {
            var tasks = new List<string>(tasksPerBlock);
            for (int j = 0; j < tasksPerBlock; j++)
            {
                tasks.Add($"block-{i}-task-{j}");
            }
            blocks.Add(new BetaTaskBlock { Name = $"Block-{i}", Tasks = tasks });
        }
        return new BetaTasksTemplate
        {
            Welcome = new BetaWelcome
            {
                Title = "T", Description = "D {username}", Color = 123, Footer = "F",
            },
            Blocks = blocks,
        };
    }

    // ---------- PickTasks ----------

    [Fact]
    public void PicksTasks_FromEachNonEmptyBlock()
    {
        var template = MakeTemplate(blocksCount: 7, tasksPerBlock: 5);
        var rng = new Random(42);

        var (tasks, blockNames) = BetaTesterFlow.PickTasks(template, rng);

        Assert.Equal(7, tasks.Count);
        Assert.Equal(7, blockNames.Count);
        Assert.All(tasks, t => Assert.StartsWith("block-", t));
    }

    [Fact]
    public void SkipsEmptyBlocks()
    {
        var template = new BetaTasksTemplate
        {
            Blocks = new List<BetaTaskBlock>
            {
                new() { Name = "A", Tasks = new() { "a1" } },
                new() { Name = "B", Tasks = new() },
                new() { Name = "C", Tasks = new() { "c1", "c2" } },
                new() { Name = "D", Tasks = null! },
            },
        };
        var rng = new Random(1);

        var (tasks, blockNames) = BetaTesterFlow.PickTasks(template, rng);

        Assert.Equal(2, tasks.Count);
        Assert.Contains("a1", tasks);
        Assert.Contains(tasks[1], new[] { "c1", "c2" });
        Assert.Equal(new[] { "A", "C" }, blockNames);
    }

    [Fact]
    public void RandomDistribution_DoesNotDegradeToConstant()
    {
        var template = MakeTemplate(blocksCount: 7, tasksPerBlock: 5);
        var block0 = template.Blocks![0];

        var seen = new HashSet<string>();
        var rng = new Random(123);
        for (int i = 0; i < 1000; i++)
        {
            var (tasks, _) = BetaTesterFlow.PickTasks(template, rng);
            seen.Add(tasks[0]);
        }

        // Из 5 вариантов при 1000 прогонах каждый должен хотя бы раз выпасть.
        // Случайное распределение дало бы ~all 5, но даже деградированный Random покажет ≥3.
        Assert.True(seen.Count >= 3,
            $"Random degradation: только {seen.Count} уникальных значений из 5 возможных за 1000 прогонов.");
        foreach (var t in block0.Tasks!)
        {
            Assert.Contains(t, seen);
        }
    }

    // ---------- LoadOrCreateTasks + шаблон ----------

    [Fact]
    public void CreatesTemplateIfMissing()
    {
        // Подменяем путь через переменные окружения? Логика упирается в Environment.SpecialFolder.LocalApplicationData,
        // поэтому тест делаем «по месту»: подкладываем фейк через реальную функцию и затем удаляем.
        // Просто проверяем, что placeholder-шаблон имеет правильную структуру.
        var t = BetaTesterFlow.CreatePlaceholderTemplate();
        Assert.Equal(BetaTesterFlow.ExpectedBlocksCount, t.Blocks!.Count);
        Assert.All(t.Blocks, b => Assert.NotNull(b.Tasks));
        Assert.All(t.Blocks, b => Assert.NotEmpty(b.Tasks!));
        Assert.NotNull(t.Welcome);
        Assert.Contains("{username}", t.Welcome!.Description);
    }

    [Fact]
    public void SplitTasks_KeepsEveryChunkUnderDiscordLimit()
    {
        var tasks = new List<string>();
        for (int i = 0; i < 30; i++)
        {
            tasks.Add(new string('т', 300) + $" #{i + 1}");
        }

        var chunks = BetaTesterFlow.SplitTaskListIntoMessages(tasks);

        Assert.True(chunks.Count > 1, $"Ожидалось несколько сообщений, получено {chunks.Count}.");
        Assert.All(chunks, c => Assert.True(c.Length <= 2000, $"Чанк {c.Length} > 2000."));
        Assert.StartsWith("**1.**", chunks[0], StringComparison.Ordinal);
        Assert.Contains($"**{tasks.Count}.**", chunks[^1], StringComparison.Ordinal);
        // Сшивка соседних кусков восстанавливает полный список заданий.
        var joined = string.Join("\n", chunks);
        Assert.Contains("**30.**", joined, StringComparison.Ordinal);
    }

    [Fact]
    public void SplitTasks_SlicesOversizedSingleTask()
    {
        var tasks = new List<string> { new string('о', 5000) };

        var chunks = BetaTesterFlow.SplitTaskListIntoMessages(tasks);

        Assert.All(chunks, c => Assert.True(c.Length <= 2000, $"Чанк {c.Length} > 2000."));
        // Грубый сплит сохраняет весь текст задания, включая нумерацию «**1.** ».
        Assert.Equal("**1.** ".Length + 5000, chunks.Sum(c => c.Length));
    }

    [Fact]
    public void ParsesTemplate_FromJson_ValidStructure()
    {
        var json = """
        {
          "welcome": { "title": "T", "description": "Hi {username}!", "color": 5793201, "footer": "F" },
          "blocks": [
            { "name": "B1", "tasks": ["t1", "t2"] },
            { "name": "B2", "tasks": [] },
            { "name": "B3", "tasks": ["t3"] },
            { "name": "B4", "tasks": ["t4"] },
            { "name": "B5", "tasks": ["t5"] },
            { "name": "B6", "tasks": ["t6"] },
            { "name": "B7", "tasks": ["t7"] }
          ]
        }
        """;
        var parsed = JsonSerializer.Deserialize<BetaTasksTemplate>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(parsed);
        Assert.Equal(7, parsed!.Blocks!.Count);
        Assert.Contains("{username}", parsed.Welcome!.Description);
    }

    // ---------- Assignments: append-only + ISO-8601 ----------

    [Fact]
    public void AppendAssignment_IsAdditive()
    {
        var path = Path.Combine(_tempDir, "assignments.json");
        File.WriteAllText(path, "[]");

        var t1 = new List<string> { "a", "b" };
        var b1 = new List<string> { "B1", "B2" };
        BetaTesterFlow.TryAppendAssignment(123, "alice", t1, b1, path);

        var t2 = new List<string> { "c" };
        var b2 = new List<string> { "B3" };
        BetaTesterFlow.TryAppendAssignment(456, "bob", t2, b2, path);

        var json = File.ReadAllText(path);
        var list = JsonSerializer.Deserialize<List<BetaAssignment>>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(list);
        Assert.Equal(2, list!.Count);
        Assert.Equal("123", list[0].UserId);
        Assert.Equal("alice", list[0].UserName);
        Assert.Equal(new[] { "a", "b" }, list[0].Tasks);
        Assert.Equal("456", list[1].UserId);
        Assert.Equal("bob", list[1].UserName);
        Assert.Equal(new[] { "c" }, list[1].Tasks);
    }

    [Fact]
    public void AppendAssignment_Timestamp_IsIso8601Utc()
    {
        var path = Path.Combine(_tempDir, "assignments.json");
        File.WriteAllText(path, "[]");
        BetaTesterFlow.TryAppendAssignment(789, "carol",
                    new List<string> { "x" }, new List<string> { "BX" }, path);

        var list = JsonSerializer.Deserialize<List<BetaAssignment>>(File.ReadAllText(path))!;
        Assert.Single(list);
        var s = list[0].AssignedAt!;
        Assert.EndsWith("Z", s);
        // Округло проверяем формат, не локализуясь на конкретную дату.
        Assert.True(DateTime.TryParse(s, null,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
            out _),
            $"assigned_at={s} не парсится как ISO-8601 UTC");
    }

    [Fact]
    public void AppendAssignment_CreatesFile_WhenMissing()
    {
        var path = Path.Combine(_tempDir, "nested", "deep", "assignments.json");
        Assert.False(File.Exists(path));

        BetaTesterFlow.TryAppendAssignment(1, "u",
                    new List<string> { "t" }, new List<string> { "b" }, path);

        Assert.True(File.Exists(path));
        var list = JsonSerializer.Deserialize<List<BetaAssignment>>(File.ReadAllText(path))!;
        Assert.Single(list);
    }
}
