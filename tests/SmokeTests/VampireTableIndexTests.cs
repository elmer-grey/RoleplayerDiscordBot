using System;
using System.Linq;
using System.Threading.Tasks;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Индекс опубликованных «Столов партии» (VampireTableIndex): per-guild JSON
/// по образцу VampireDisplayIndex — пустой файл безопасен, Register идемпотентен,
/// Unregister убирает ровно одну запись и сохраняет файл.
/// BotConfig.DataRoot перенаправляется во временный каталог базой.
/// </summary>
[Collection("BotConfig")]
public class VampireTableIndexTests : IsolatedDataTestBase
{
    public VampireTableIndexTests() : base("vtm_tables") { }

    [Fact]
    public void Constructor_ZeroGuildId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new VampireTableIndex(0));
    }

    [Fact]
    public async Task LoadAsync_NoFile_EmptyStore()
    {
        var idx = new VampireTableIndex(42);
        await idx.LoadAsync();
        Assert.Empty(idx.GetAll());
    }

    [Fact]
    public async Task Register_Duplicate_SingleEntry()
    {
        var idx = new VampireTableIndex(42);
        await idx.RegisterAsync(10, 20);
        await idx.RegisterAsync(10, 20);
        Assert.Single(idx.GetAll());
    }

    [Fact]
    public async Task Register_ZeroIds_Ignored()
    {
        var idx = new VampireTableIndex(42);
        await idx.RegisterAsync(0, 20);
        await idx.RegisterAsync(10, 0);
        Assert.Empty(idx.GetAll());
    }

    [Fact]
    public async Task Register_Persists_OnDisk()
    {
        ulong guild = 42;
        var idx = new VampireTableIndex(guild);
        await idx.RegisterAsync(10, 20);

        var reloaded = new VampireTableIndex(guild);
        await reloaded.LoadAsync();
        var all = reloaded.GetAll();
        Assert.Single(all);
        Assert.Equal(10UL, all[0].ChannelId);
        Assert.Equal(20UL, all[0].MessageId);
    }

    [Fact]
    public async Task Unregister_KnownRef_RemovesAndPersists()
    {
        ulong guild = 42;
        var idx = new VampireTableIndex(guild);
        await idx.RegisterAsync(10, 20);
        await idx.RegisterAsync(10, 21);

        Assert.True(await idx.UnregisterAsync(10, 20));
        Assert.Single(idx.GetAll());

        var reloaded = new VampireTableIndex(guild);
        await reloaded.LoadAsync();
        var left = reloaded.GetAll().Single();
        Assert.Equal(21UL, left.MessageId);
    }

    [Fact]
    public async Task Unregister_UnknownRef_ReturnsFalse()
    {
        var idx = new VampireTableIndex(42);
        Assert.False(await idx.UnregisterAsync(1, 2));
    }
}

/// <summary>
/// Автосинхронизация «Стола партии»: SyncAllAsync обновляет все
/// зарегистрированные table-сообщения гильдии и снимает с индекса
/// сообщения, которых больше нет (репорт 2026-10-28: таблица после
/// /v_stedit оставалась со старыми числами).
/// </summary>
[Collection("BotConfig")]
public class VampirePartyTableSyncTests : IsolatedDataTestBase
{
    public VampirePartyTableSyncTests() : base("vtm_tables_sync") { }

    [Fact]
    public async Task SyncAll_RegisteredTable_IsRefreshed()
    {
        var storage = new VampireStorage(42);
        var ch = NewBoundChar("Жаклин");
        await storage.UpsertAsync(ch);

        var display = new VampireDisplayIndex(42);
        var fake = new FakeDiscordMessageAccessor();
        fake.Known.Add((777UL, 888UL));

        var index = new VampireTableIndex(42);
        await index.RegisterAsync(777UL, 888UL);

        var service = new VampireSyncService(storage, display, fake);
        await service.SyncAllAsync(ch.CharacterId, userId: 123);

        var tableCall = fake.Calls.FirstOrDefault(c =>
            c.Method == nameof(FakeDiscordMessageAccessor.UpdateEmbedAndComponentsAsync)
            && c.ChannelId == 777UL && c.MessageId == 888UL);
        Assert.NotNull(tableCall);
        Assert.NotNull(tableCall!.Components);
        Assert.Single(fake.Calls.Where(c =>
            c.Method == nameof(FakeDiscordMessageAccessor.UpdateEmbedAndComponentsAsync)
            && c.ChannelId == 777UL && c.MessageId == 888UL));
    }

    [Fact]
    public async Task SyncAll_MissingTableMessage_Unregisters()
    {
        var storage = new VampireStorage(42);
        var ch = NewBoundChar("Жаклин");
        await storage.UpsertAsync(ch);

        var display = new VampireDisplayIndex(42);
        var fake = new FakeDiscordMessageAccessor();

        var index = new VampireTableIndex(42);
        await index.RegisterAsync(777UL, 888UL);

        var service = new VampireSyncService(storage, display, fake);
        await service.SyncAllAsync(ch.CharacterId, userId: 123);

        // Sync работает с собственным инстансом индекса: перечитываем файл.
        var reloaded = new VampireTableIndex(42);
        await reloaded.LoadAsync();
        Assert.Empty(reloaded.GetAll());
    }

    private static VampireCharacter NewBoundChar(string name) => new()
    {
        CharacterId = Guid.NewGuid(),
        CharacterName = name,
        PlayerId = 123,
        Hunger = 1,
        Virtues =
        {
            ["Совесть"] = 3,
            ["Самоконтроль"] = 2,
            ["Смелость"] = 4,
        },
    };
}