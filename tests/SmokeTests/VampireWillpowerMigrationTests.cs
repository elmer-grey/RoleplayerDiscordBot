using System;
using System.Threading.Tasks;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Миграция легаси-воли при загрузке хранилища
/// (VampireStorage.EnsureWillpowerOnLoad): чарники, созданные до того, как
/// запас очков воли стал инициализироваться (WillpowerPointsInitialized),
/// при первом LoadAsync подтягиваются к потолку (Смелость + бонус) — иначе
/// лист с треком ✕/□ и таблица показывали легаси-дефолт или пустой трек.
/// Решение владельца 2026-10-29: «подтянуть уже сформированные чарники».
/// </summary>
[Collection("BotConfig")]
public class VampireWillpowerMigrationTests : IsolatedDataTestBase
{
    public VampireWillpowerMigrationTests() : base("vtm_willpower_migration") { }

    private static VampireCharacter NewLegacyChar(string name) => new()
    {
        CharacterId = Guid.NewGuid(),
        CharacterName = name,
        PlayerId = 0,
        Willpower = 5, // легаси raw, никем не выставляется у новых
        WillpowerPoints = 5, // легаси-дефолт, Initialized = false
        Virtues =
        {
            ["Совесть"] = 3,
            ["Самоконтроль"] = 2,
            ["Смелость"] = 4,
        },
    };

    [Fact]
    public async Task Load_MigratesLegacyWillpowerToCeiling()
    {
        var guild = 42UL;
        var ch = NewLegacyChar("Легаси Виктор");

        // Первый storage: пишем чарник в файл как есть (легаси).
        {
            var storage = new VampireStorage(guild);
            await storage.UpsertAsync(ch);
        }

        // Второй storage: загрузка с диска должна подтянуть волю к потолку.
        var reloaded = new VampireStorage(guild);
        await reloaded.LoadAsync();
        var fetched = reloaded.GetByCharacterId(ch.CharacterId);
        Assert.NotNull(fetched);
        Assert.True(fetched!.WillpowerPointsInitialized);
        // Потолок = Смелость 4 + бонус 0 = 4 (не легаси-пятёрка).
        Assert.Equal(4, fetched.WillpowerPoints);
    }

    [Fact]
    public async Task Load_InitializedChar_NotTouched()
    {
        var guild = 42UL;
        var ch = NewLegacyChar("Сознательно правленый");
        ch.WillpowerPointsInitialized = true;
        ch.WillpowerPoints = 2; // потрачено

        {
            var storage = new VampireStorage(guild);
            await storage.UpsertAsync(ch);
        }

        var reloaded = new VampireStorage(guild);
        await reloaded.LoadAsync();
        var fetched = reloaded.GetByCharacterId(ch.CharacterId);
        Assert.NotNull(fetched);
        Assert.True(fetched!.WillpowerPointsInitialized);
        Assert.Equal(2, fetched.WillpowerPoints);
    }
}