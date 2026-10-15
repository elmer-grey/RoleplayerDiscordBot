using System;
using System.IO;
using System.Threading.Tasks;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

[Collection("BotConfig")]
public class VampireStorageTests : IsolatedDataTestBase
{
    public VampireStorageTests() : base("vtm_storage") { }

    private VampireStorage NewStorage(ulong guildId = 123)
        => new VampireStorage(guildId);

    [Fact]
    public async Task LoadAsync_NoFile_ReturnsEmpty()
    {
        var s = NewStorage();
        await s.LoadAsync();
        Assert.Empty(s.ListAll());
    }

    [Fact]
    public async Task UpsertAsync_NewCharacter_ReturnsTrue()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var isNew = await s.UpsertAsync(new VampireCharacter
        {
            PlayerName = "alice",
            CharacterName = "Vamp1",
            Hunger = 2,
            CharacterId = Guid.NewGuid()
        });
        Assert.True(isNew);
        Assert.Single(s.ListAll());
        Assert.Equal("Vamp1", s.FindByPlayerName("alice")!.CharacterName);
    }

        [Fact]
        public async Task UpsertAsync_WithPlayerId_BuildsSecondaryIndex()
        {
            var s = NewStorage();
            await s.LoadAsync();
            await s.UpsertAsync(new VampireCharacter
            {
                PlayerName = "alice",
                PlayerId = 12345UL,
                CharacterName = "Vamp1",
                CharacterId = Guid.NewGuid()
            });

            var byId = s.GetByPlayerId(12345UL);
            Assert.NotNull(byId);
            Assert.Equal("alice", byId!.PlayerName);
            Assert.Equal("Vamp1", byId.CharacterName);
        }

        [Fact]
        public async Task GetByPlayerId_Zero_ReturnsNull()
        {
            var s = NewStorage();
            await s.LoadAsync();
            Assert.Null(s.GetByPlayerId(0));
        }

        [Fact]
        public async Task GetByPlayerId_Unknown_ReturnsNull()
        {
            var s = NewStorage();
            await s.LoadAsync();
            await s.UpsertAsync(new VampireCharacter { PlayerName = "alice", PlayerId = 11, CharacterName = "A", CharacterId = Guid.NewGuid() });
            Assert.Null(s.GetByPlayerId(99));
        }

        [Fact]
        public async Task RemoveAsync_ClearsSecondaryIndex()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var alice = new VampireCharacter { PlayerName = "alice", PlayerId = 11, CharacterName = "A", CharacterId = Guid.NewGuid() };
            await s.UpsertAsync(alice);
            Assert.NotNull(s.GetByPlayerId(11));

            await s.RemoveAsync(alice.CharacterId);
            Assert.Null(s.GetByPlayerId(11));
        }

        [Fact]
        public async Task LoadAsync_RestoresPlayerIdIndex()
        {
            var s1 = NewStorage(guildId: 444);
            await s1.LoadAsync();
            await s1.UpsertAsync(new VampireCharacter
            {
                PlayerName = "zoe",
                PlayerId = 999UL,
                CharacterName = "Зоя",
                CharacterId = Guid.NewGuid()
            });
            await s1.SaveAsync();

            var s2 = NewStorage(guildId: 444);
            await s2.LoadAsync();
            Assert.NotNull(s2.GetByPlayerId(999UL));
            Assert.Equal("Зоя", s2.GetByPlayerId(999UL)!.CharacterName);
        }

    [Fact]
    public async Task UpsertAsync_Existing_ReturnsFalse()
    {
        var s = NewStorage();
        await s.LoadAsync();
            var id = Guid.NewGuid();
            await s.UpsertAsync(new VampireCharacter { PlayerName = "alice", CharacterName = "Old", CharacterId = id });
            var isNew = await s.UpsertAsync(new VampireCharacter { PlayerName = "alice", CharacterName = "New", CharacterId = id });
            Assert.False(isNew);
            Assert.Equal("New", s.FindByPlayerName("alice")!.CharacterName);
    }

    [Fact]
    public async Task RemoveAsync_Existing_ReturnsTrue()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var alice = new VampireCharacter { PlayerName = "alice", CharacterName = "V", CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(alice);
        Assert.True(await s.RemoveAsync(alice.CharacterId));
        Assert.Null(s.FindByPlayerName("alice"));
    }

    [Fact]
    public async Task RemoveAsync_Missing_ReturnsFalse()
    {
        var s = NewStorage();
        await s.LoadAsync();
        Assert.False(await s.RemoveAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SaveAsync_WritesValidJson()
    {
        var s = NewStorage(guildId: 777);
        await s.LoadAsync();
        await s.UpsertAsync(new VampireCharacter
        {
            PlayerName = "bob",
            CharacterName = "Боб",
            Hunger = 3,
            Attributes = new() { ["Сила"] = 2 },
            CharacterId = Guid.NewGuid()
        });
        await s.SaveAsync();

        var path = Path.Combine(BotConfig.GetDataDirectory(), "vtm_characters", "characters_777.json");
        Assert.True(File.Exists(path));
        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("\"Боб\"", text);
        Assert.Contains("\"Сила\"", text);
        Assert.Contains("\"hunger\": 3", text);
        // Новый формат: ключ — это UUID, не PlayerName. Поэтому поле playerName
        // может встречаться внутри персонажа, но сам ключ-ник отсутствует.
        var json = System.Text.Json.JsonDocument.Parse(text);
        var root = json.RootElement;
        int guidKeys = 0;
        foreach (var prop in root.EnumerateObject())
        {
            if (System.Guid.TryParse(prop.Name, out _)) guidKeys++;
        }
        Assert.Equal(1, guidKeys);
    }

    [Fact]
    public async Task LoadAsync_RestoresAfterReopen()
    {
        var s1 = NewStorage(guildId: 555);
        await s1.LoadAsync();
        await s1.UpsertAsync(new VampireCharacter
        {
            PlayerName = "carol",
            CharacterName = "Каролина",
            Hunger = 4,
            CharacterId = Guid.NewGuid()
        });
        await s1.SaveAsync();

        var s2 = NewStorage(guildId: 555);
        await s2.LoadAsync();
        var ch = s2.FindByPlayerName("carol");
        Assert.NotNull(ch);
        Assert.Equal("Каролина", ch!.CharacterName);
        Assert.Equal(4, ch.Hunger);
    }

    [Fact]
    public async Task SetAttributeAsync_UpdatesAndPersists()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var dave = new VampireCharacter { PlayerName = "dave", CharacterName = "Д", CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(dave);

        Assert.True(await s.SetAttributeAsync(dave.CharacterId, "Сила", 4));
        Assert.Equal(4, s.FindByPlayerName("dave")!.Attributes["Сила"]);

        var s2 = NewStorage();
        await s2.LoadAsync();
        Assert.Equal(4, s2.FindByPlayerName("dave")!.Attributes["Сила"]);
    }

    [Fact]
    public async Task SetAttributeAsync_MissingPlayer_ReturnsFalse()
    {
        var s = NewStorage();
        await s.LoadAsync();
        Assert.False(await s.SetAttributeAsync(Guid.NewGuid(), "Сила", 2));
    }

    [Fact]
    public async Task SetAttributeAsync_OutOfRange_Throws()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var eve = new VampireCharacter { PlayerName = "eve", CharacterName = "Е", CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(eve);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => s.SetAttributeAsync(eve.CharacterId, "Сила", 6));
    }

    [Fact]
    public async Task SetHungerAsync_Updates()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var fred = new VampireCharacter { PlayerName = "fred", CharacterName = "Ф", Hunger = 1, CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(fred);

        Assert.True(await s.SetHungerAsync(fred.CharacterId, 5));
        Assert.Equal(5, s.FindByPlayerName("fred")!.Hunger);
    }

    [Fact]
    public async Task SetHungerAsync_Zero_Throws()
    {
        var s = NewStorage();
        await s.LoadAsync();
        var fred = new VampireCharacter { PlayerName = "fred", CharacterName = "Ф", CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(fred);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => s.SetHungerAsync(fred.CharacterId, 0));
    }

    [Fact]
    public async Task Concurrent_LoadSave_NoCorruption()
    {
        var s = NewStorage(guildId: 999);
        await s.LoadAsync();
        var g = new VampireCharacter { PlayerName = "g", CharacterName = "G", CharacterId = Guid.NewGuid() };
        await s.UpsertAsync(g);

        // 50 параллельных SetAttributeAsync — SemaphoreSlim должен сериализовать.
        var tasks = new Task[50];
        for (int i = 0; i < 50; i++)
        {
            int v = i % 6; // 0..5
            tasks[i] = s.SetAttributeAsync(g.CharacterId, $"Attr{i}", v);
        }
        await Task.WhenAll(tasks);

        var ch = s.FindByPlayerName("g")!;
        Assert.Equal(50, ch.Attributes.Count);
        for (int i = 0; i < 50; i++)
            Assert.Equal(i % 6, ch.Attributes[$"Attr{i}"]);
    }

        // ─── UUID (CharacterId) ──────────────────────────────────────────

        [Fact]
        public async Task UpsertAsync_RequiresCharacterId()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var c = new VampireCharacter { PlayerName = "alice", CharacterName = "A" };
            // Guid.Empty недопустим — caller обязан задать CharacterId заранее
            // (визард через UpsertDraftAsync сгенерирует Guid, если забыли).
            await Assert.ThrowsAsync<ArgumentException>(
                () => s.UpsertAsync(c));
        }

        [Fact]
        public async Task UpsertDraftAsync_AutoAssignsCharacterId_WhenEmpty()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var c = new VampireCharacter { PlayerName = "alice", CharacterName = "A" };
            Assert.Equal(Guid.Empty, c.CharacterId);

            await s.UpsertDraftAsync(c);

            Assert.NotEqual(Guid.Empty, c.CharacterId);
            Assert.Equal(c.CharacterId, s.FindByPlayerName("alice")!.CharacterId);
        }

        [Fact]
        public async Task UpsertAsync_PreservesExistingCharacterId()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var preset = Guid.NewGuid();

            var c = new VampireCharacter { PlayerName = "alice", CharacterName = "A", CharacterId = preset };
            await s.UpsertAsync(c);

            Assert.Equal(preset, s.FindByPlayerName("alice")!.CharacterId);
        }

        [Fact]
        public async Task GetByCharacterId_ReturnsCharacter()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var preset = Guid.NewGuid();
            await s.UpsertAsync(new VampireCharacter
            {
                PlayerName = "bob",
                CharacterName = "B",
                CharacterId = preset
            });

            var ch = s.GetByCharacterId(preset);
            Assert.NotNull(ch);
            Assert.Equal("bob", ch!.PlayerName);
        }

        [Fact]
        public async Task GetByCharacterId_Empty_ReturnsNull()
        {
            var s = NewStorage();
            await s.LoadAsync();
            Assert.Null(s.GetByCharacterId(Guid.Empty));
        }

        [Fact]
        public async Task GetByCharacterId_Unknown_ReturnsNull()
        {
            var s = NewStorage();
            await s.LoadAsync();
            await s.UpsertAsync(new VampireCharacter { PlayerName = "alice", CharacterName = "A", CharacterId = Guid.NewGuid() });
            Assert.Null(s.GetByCharacterId(Guid.NewGuid()));
        }

        [Fact]
        public async Task RemoveAsync_ClearsCharacterIdIndex()
        {
            var s = NewStorage();
            await s.LoadAsync();
            var preset = Guid.NewGuid();
            var alice = new VampireCharacter { PlayerName = "alice", CharacterId = preset };
            await s.UpsertAsync(alice);
            Assert.NotNull(s.GetByCharacterId(preset));

            await s.RemoveAsync(preset);
            Assert.Null(s.GetByCharacterId(preset));
        }

        [Fact]
        public async Task LoadAsync_MigratesCharactersWithoutId()
        {
            var s1 = NewStorage(guildId: 200);
            await s1.LoadAsync();
            // Запишем «старый» персонаж без characterId, отредактировав JSON
            // в формате { "characterId": { ... } } — CharacterId служит ключом.
            await File.WriteAllTextAsync(s1.FilePath, "{\"00000000-0000-0000-0000-000000000001\":{\"playerName\":\"eve\",\"characterName\":\"Е\"}}");
            s1 = NewStorage(guildId: 200);
            await s1.LoadAsync();

            var ch = s1.FindByPlayerName("eve");
            Assert.NotNull(ch);
            Assert.NotEqual(Guid.Empty, ch!.CharacterId);
            // И должен индексироваться.
            Assert.NotNull(s1.GetByCharacterId(ch.CharacterId));
        }

        [Fact]
        public async Task LoadAsync_RestoresCharacterIdIndex()
        {
            var s1 = NewStorage(guildId: 300);
            await s1.LoadAsync();
            var preset = Guid.NewGuid();
            await s1.UpsertAsync(new VampireCharacter
            {
                PlayerName = "hugo",
                CharacterName = "H",
                CharacterId = preset
            });
            await s1.SaveAsync();

            var s2 = NewStorage(guildId: 300);
            await s2.LoadAsync();
            Assert.Equal(preset, s2.GetByCharacterId(preset)!.CharacterId);
            Assert.Equal("hugo", s2.GetByCharacterId(preset)!.PlayerName);
        }

        [Fact]
        public async Task LoadAsync_MigratesFromPlayerNameFormat()
        {
            var s1 = NewStorage(guildId: 400);
            await s1.LoadAsync();
            // Эмулируем "старый" формат: ключом был PlayerName.
            // Подсовываем плоский JSON без поля characterId — миграция должна
            // сгенерировать CharacterId автоматически.
            await File.WriteAllTextAsync(s1.FilePath, "{\"jade\":{\"playerName\":\"jade\",\"characterName\":\"Ж\"}}");
            s1 = NewStorage(guildId: 400);
            await s1.LoadAsync();

            var ch = s1.FindByPlayerName("jade");
            Assert.NotNull(ch);
            Assert.NotEqual(Guid.Empty, ch!.CharacterId);
            Assert.Equal("Ж", ch.CharacterName);
            // Файл перезаписан в новом формате — можно сразу читать по CharacterId.
            Assert.NotNull(s1.GetByCharacterId(ch.CharacterId));
        }

        [Fact]
        public void DefaultCharacterId_IsEmpty()
        {
            // Контракт: новые инстансы начинают с Empty — генерация только в storage.
            var c = new VampireCharacter();
            Assert.Equal(Guid.Empty, c.CharacterId);
        }

        // ─── Персистентность Upsert/Remove (раньше изменения жили только в RAM) ───

        [Fact]
        public async Task UpsertAsync_PersistsToDisk()
        {
            var s1 = NewStorage(guildId: 501);
            await s1.LoadAsync();
            var ch = new VampireCharacter
            {
                PlayerName = "iris",
                PlayerId = 77UL,
                CharacterName = "Ирис",
                CharacterId = Guid.NewGuid()
            };
            await s1.UpsertAsync(ch);

            // Новый инстанс того же пути обязан вернуть персонажа без явного SaveAsync.
            var s2 = NewStorage(guildId: 501);
            await s2.LoadAsync();
            var loaded = s2.GetByCharacterId(ch.CharacterId);
            Assert.NotNull(loaded);
            Assert.Equal("Ирис", loaded!.CharacterName);
        }

        [Fact]
        public async Task RemoveAsync_PersistsToDisk()
        {
            var s1 = NewStorage(guildId: 502);
            await s1.LoadAsync();
            var ch = new VampireCharacter
            {
                PlayerName = "kate",
                PlayerId = 78UL,
                CharacterName = "Kate",
                CharacterId = Guid.NewGuid()
            };
            await s1.UpsertAsync(ch);

            await s1.RemoveAsync(ch.CharacterId);

            var s2 = NewStorage(guildId: 502);
            await s2.LoadAsync();
            Assert.Null(s2.GetByCharacterId(ch.CharacterId));
        }

        [Fact]
        public async Task LoadAsync_CorruptJson_NoSilentOverwrite()
        {
            var guildId = 503UL;
            var path = Path.Combine(
                BotConfig.GetDataDirectory(), "vtm_characters", $"characters_{guildId}.json");

            // Директорию создаёт конструктор хранения; кладём туда битый JSON.
            var s = NewStorage(guildId);
            File.WriteAllText(path, "{ this is not json");

            await s.LoadAsync();
            Assert.Empty(s.ListAll());

            // Копия повреждённого файла сохранена рядом (для ручного восстановления).
            // Без маски поиска: GetFiles("*.json*") в Windows не матчит "xxx.json.corrupt-...".
            var dir = Path.GetDirectoryName(path)!;
            var all = Directory.GetFiles(dir);
            Assert.Contains(all, f => Path.GetFileName(f).Contains(".corrupt-"));

            // Запись заблокирована: Upsert+Save не перетирают битый файл пустым реестром.
            await s.UpsertAsync(new VampireCharacter
            {
                PlayerName = "x",
                CharacterName = "X",
                CharacterId = Guid.NewGuid()
            });
            Assert.True(File.ReadAllText(path).StartsWith("{ this is not json"),
                "SaveAsync не должен перезаписывать файл после неудачной загрузки");
        }
    }