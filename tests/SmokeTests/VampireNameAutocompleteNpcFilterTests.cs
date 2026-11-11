using System;
using System.Linq;
using System.Threading.Tasks;
using RPBot.SlashModules;
using static RPBot.SlashModules.VampireNameAutocompleteHandler;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты фильтра NPC в автодополнении имён <see cref="VampireNameAutocompleteHandler"/>.
///
/// <para>Игрокам имена неписей не подставляются (v_show/v_bind/v_unbind/v_send),
/// мастеру в /v_stedit виден весь каталог, а /v_stlist ищет только среди NPC.</para>
/// </summary>
[Collection("BotConfig")]
public sealed class VampireNameAutocompleteNpcFilterTests : IsolatedDataTestBase
{
    public VampireNameAutocompleteNpcFilterTests() : base("vtm_name_autocomplete_npc") { }

    private static VampireStorage NewStorage()
        => new(guildId: (ulong)Math.Abs(Guid.NewGuid().GetHashCode()));

    private static VampireCharacter MakeCharacter(string charName, bool isNpc = false, bool isHuman = false) => new()
    {
        CharacterName = charName,
        CharacterId = Guid.NewGuid(),
        IsNpc = isNpc,
        IsHuman = isHuman,
    };

    [Fact]
    public async Task Suggest_PlayersOnly_ExcludesNpcs()
    {
        var storage = NewStorage();
        await storage.LoadAsync();
        await storage.UpsertAsync(MakeCharacter("Александр"));
        await storage.UpsertAsync(MakeCharacter("Мария Ковач", isNpc: true, isHuman: true));

        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "", VampireNameNpcFilter.PlayersOnly, storage);

        Assert.Equal(new[] { "Александр" }, names.Select(n => n.Name));
    }

    [Fact]
    public void Suggest_Sync_PlayerFilter_MatchesAsyncVersion()
    {
        // Sync-обёртка с явным фильтром даёт тот же результат, что async-версия.
        var storage = NewStorage();
        storage.LoadAsync().GetAwaiter().GetResult();
        storage.UpsertAsync(MakeCharacter("Александр")).GetAwaiter().GetResult();
        storage.UpsertAsync(MakeCharacter("Мария Ковач", isNpc: true, isHuman: true)).GetAwaiter().GetResult();

        var names = VampireNameAutocompleteHandler.Suggest(
            storage.GuildId, "", VampireNameNpcFilter.PlayersOnly);
        Assert.Equal(new[] { "Александр" }, names.Select(n => n.Name));
    }

    [Fact]
    public async Task Suggest_All_IncludesNpcs()
    {
        var storage = NewStorage();
        await storage.LoadAsync();
        await storage.UpsertAsync(MakeCharacter("Александр"));
        await storage.UpsertAsync(MakeCharacter("Мария Ковач", isNpc: true, isHuman: true));
        await storage.UpsertAsync(MakeCharacter("Гарпия", isNpc: true));

        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "", VampireNameNpcFilter.All, storage);

        Assert.Equal(
            new[] { "Александр", "Гарпия", "Мария Ковач" },
            names.Select(n => n.Name));
    }

    [Fact]
    public async Task Suggest_NpcOnly_ReturnsOnlyNpcs()
    {
        var storage = NewStorage();
        await storage.LoadAsync();
        await storage.UpsertAsync(MakeCharacter("Александр"));
        await storage.UpsertAsync(MakeCharacter("Мария Ковач", isNpc: true, isHuman: true));
        await storage.UpsertAsync(MakeCharacter("Гарпия", isNpc: true));

        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "", VampireNameNpcFilter.NpcOnly, storage);

        Assert.Equal(
            new[] { "Гарпия", "Мария Ковач" },
            names.Select(n => n.Name));
    }

    [Fact]
    public async Task Suggest_VampiresOnly_ExcludesHumans()
    {
        // /v_diablerie (решение владельца 2026-11-12): смертные исключены,
        // кандидаты — вампиры-игроки и вампиры-нпси.
        var storage = NewStorage();
        await storage.LoadAsync();
        await storage.UpsertAsync(MakeCharacter("Александр"));
        await storage.UpsertAsync(MakeCharacter("Мария Ковач", isNpc: true, isHuman: true));
        await storage.UpsertAsync(MakeCharacter("Гарпия", isNpc: true));

        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "", VampireNameNpcFilter.VampiresOnly, storage);

        Assert.Equal(
            new[] { "Александр", "Гарпия" },
            names.Select(n => n.Name));
    }

    [Fact]
    public async Task Suggest_PlayersOnly_InputFiltersWithinFilteredList()
    {
        var storage = NewStorage();
        await storage.LoadAsync();
        await storage.UpsertAsync(MakeCharacter("Марк"));
        await storage.UpsertAsync(MakeCharacter("Мария", isNpc: true, isHuman: true));

        // Пользователь ищет «Мар» — NPC «Мария» прячется, игрок «Марк» виден.
        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "Мар", VampireNameNpcFilter.PlayersOnly, storage);

        Assert.Equal(new[] { "Марк" }, names.Select(n => n.Name));
    }

    [Fact]
    public async Task Suggest_PlayersOnly_EmptyStorageReturnsNothing()
    {
        var storage = NewStorage();
        await storage.LoadAsync();

        var names = await VampireNameAutocompleteHandler.SuggestAsync(
            storage.GuildId, "", VampireNameNpcFilter.PlayersOnly, storage);

        Assert.Empty(names);
    }
}