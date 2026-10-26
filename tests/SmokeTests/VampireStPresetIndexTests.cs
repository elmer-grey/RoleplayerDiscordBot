using System;
using System.Linq;
using System.Threading.Tasks;
using RPBot;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Хранилище пресетов быстрого броска (/vampire_stpreset, блок B
/// ST-инструментария): per-guild JSON по образцу VampireDmBlockIndex —
/// загрузка при отсутствии файла безопасна, AddAsync — upsert, DeleteAsync
/// возвращает false для чужого имени, файл реально пишется на диск.
/// BotConfig.DataRoot перенаправляется во временный каталог базой.
/// </summary>
[Collection("BotConfig")]
public class VampireStPresetIndexTests : IsolatedDataTestBase
{
    public VampireStPresetIndexTests() : base("vtm_stpreset") { }

    private VampireStPresetIndex NewIndex(ulong guildId = 42)
        => new VampireStPresetIndex(guildId);

    private static StPreset Sample(string name = "Взлом двери", int pool = 6)
        => new StPreset
        {
            Name = name,
            Pool = pool,
            Hunger = 0,
            Difficulty = 6,
            Specialization = "Двери",
            Label = "Погоня",
        };

    [Fact]
    public void Constructor_ZeroGuildId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new VampireStPresetIndex(0));
    }

    [Fact]
    public async Task LoadAsync_NoFile_EmptyStore()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        Assert.Empty(idx.GetAll());
        Assert.Null(idx.Get("взлом"));
    }

    [Fact]
    public async Task Add_IsUpsert_NameCaseInsensitive()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        await idx.AddAsync(Sample("Взлом двери", pool: 6));
        await idx.AddAsync(Sample("Взлом двери", pool: 9));

        Assert.Equal(1, idx.GetAll().Count);
        var preset = idx.Get("взлом двери");
        Assert.NotNull(preset);
        Assert.Equal(9, preset!.Pool);
    }

    [Fact]
    public async Task GetAll_PreservesOriginalNameSpelling()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        await idx.AddAsync(Sample("Погоня", pool: 4));

        var all = idx.GetAll();
        Assert.Equal(1, all.Count);
        Assert.True(all.ContainsKey("погоня"));
        Assert.Equal("Погоня", all.Values.Single().Name);
    }

    [Fact]
    public async Task Delete_RemovesPreset_ReturnsFalseForMissing()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        await idx.AddAsync(Sample("Погоня", pool: 4));

        // Регистронезависимое удаление.
        Assert.True(await idx.DeleteAsync("по гоня".Replace(" ", "")));
        Assert.False(await idx.DeleteAsync("Погоня"));
        Assert.Empty(idx.GetAll());
    }

    [Fact]
    public async Task SaveAndReLoad_PresetsSurviveRestart()
    {
        const ulong guildId = 777;
        var first = NewIndex(guildId);
        await first.LoadAsync();
        await first.AddAsync(new StPreset
        {
            Name = "Сторож", Pool = 5, Hunger = 2, Difficulty = 7,
            Specialization = "", Label = "Ночной дозор",
        });
        await first.AddAsync(new StPreset { Name = "Толпа", Pool = 10, Hunger = 0 });

        var second = NewIndex(guildId);
        await second.LoadAsync();

        var crowd = second.Get("толпа");
        Assert.NotNull(crowd);
        Assert.Equal(10, crowd!.Pool);
        Assert.Equal(0, crowd.Hunger);
        Assert.Equal(6, crowd.Difficulty);
        Assert.Equal("", crowd.Specialization);

        var guard = second.Get("Сторож");
        Assert.NotNull(guard);
        Assert.Equal(5, guard!.Pool);
        Assert.Equal(2, guard.Hunger);
        Assert.Equal(7, guard.Difficulty);
        Assert.Equal("Ночной дозор", guard.Label);
    }

    [Fact]
    public async Task Add_WithoutName_Throws()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        await Assert.ThrowsAsync<ArgumentException>(
            () => idx.AddAsync(new StPreset { Name = "  ", Pool = 3 }));
    }

    [Fact]
    public async Task Add_AfterDelete_FileReflectsRemoval()
    {
        var idx = NewIndex();
        await idx.LoadAsync();
        await idx.AddAsync(Sample("Дверь"));
        var filePath = idx.FilePath;

        await idx.DeleteAsync("Дверь");
        var second = NewIndex(42);
        await second.LoadAsync();
        Assert.Null(second.Get("дверь"));
        Assert.True(System.IO.File.Exists(filePath));
    }
}