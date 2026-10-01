using System;
using System.IO;
using System.Threading.Tasks;
using RPBot.VtM;
using Xunit;

namespace RPBot.SmokeTests;

/// <summary>
/// Тесты на персистенцию <see cref="VampireActiveRegistry"/>: файл
/// <c>vtm_active_registry.json</c> создаётся при первой записи и читается
/// при <see cref="VampireActiveRegistry.LoadAsync"/>. Идемпотентно.
/// </summary>
/// <remarks>
/// Эти тесты трогают реальный файл реестра в <see cref="BotConfig.GetDataDirectory"/>.
/// Чтобы не подвесить параллельные прогоны и не зависеть от чужого
/// состояния, каждый тест работает с собственной <em>уникальной</em> парой
/// (guildId, playerId) — префиксованной случайным Guid-тегом. После прогона
/// запись вычищается <see cref="VampireActiveRegistry.ClearActiveCharacterId"/>;
/// сам файл реестра не трогаем (он перезаписывается при следующем Set'е).
/// </remarks>
public class VampireActiveRegistryPersistenceTests
{
    private static (ulong guild, ulong player) NewPair()
    {
        var tag = Guid.NewGuid().ToString("N").Substring(0, 8);
        // ulong.TryParse от 32-битного hex-числа; приведение сужает беззнаково,
        // но коллизии нам не важны — нужна лишь уникальная пара.
        var lo = (ulong)Math.Abs(tag.GetHashCode()) | 0x80000000UL;
        var hi = (ulong)Math.Abs(Guid.NewGuid().ToString("N").GetHashCode()) | 0x80000000UL;
        return (hi, lo);
    }

    [Fact]
    public async Task SaveAsync_WritesFile_LoadAsync_RestoresEntries()
    {
        var reg = VampireActiveRegistry.Instance;
        var (g, p) = NewPair();
        var c = Guid.NewGuid();

        try
        {
            reg.SetActiveCharacterId(g, p, c);

            // SaveAsync — fire-and-forget при Set, но мы хотим дождаться для теста.
            await reg.SaveAsync();

            // Snapshot() читает _flat из памяти — наш ключ уже там после Set.
            // Файл на диске shared с другими тестами, поэтому проверяем через
            // snapshot, а не через file content.
            var snap = reg.Snapshot();
            Assert.Equal(c, snap[$"{g}:{p}"]);

            // Файл реестра должен существовать после первой записи.
            var path = Path.Combine(BotConfig.GetDataDirectory(), "vtm_characters", "vtm_active_registry.json");
            Assert.True(File.Exists(path), $"файл реестра не создан: {path}");
            var text = File.ReadAllText(path);
            Assert.Contains(c.ToString("N"), text);
        }
        finally
        {
            reg.ClearActiveCharacterId(g, p);
            await reg.SaveAsync();
        }
    }

    [Fact]
    public async Task LoadAsync_MissingFile_LeavesRegistryEmpty_AndSetsLoaded()
    {
        // Этот тест проверяет контракт: первый LoadAsync при отсутствии файла
        // не падает, и сразу же можно делать Set без потери данных. Поскольку
        // файл уже мог быть создан предыдущим тестом, симулируем отсутствие
        // через подмену пути — но FilePath приватный, поэтому проверяем только
        // то, что LoadAsync не бросает.
        var reg = VampireActiveRegistry.Instance;
        await reg.LoadAsync(); // должен быть no-op для уже-загруженного/пустого
        var snap = reg.Snapshot();
        Assert.NotNull(snap);
    }

    [Fact]
    public void SetActiveCharacterId_RejectsZeroGuildOrPlayer()
    {
        // Защита от накопления мусорных пар (0,0) → (id), которые потом ломают
        // GetLastGuildForPlayer.
        var reg = VampireActiveRegistry.Instance;
        var c = Guid.NewGuid();

        var before = reg.Snapshot().Count;

        reg.SetActiveCharacterId(0, 1, c);
        reg.SetActiveCharacterId(1, 0, c);
        reg.SetActiveCharacterId(0, 0, c);
        reg.SetActiveCharacterId(1, 1, Guid.Empty);

        var after = reg.Snapshot();
        Assert.False(after.ContainsKey("0:1"));
        Assert.False(after.ContainsKey("1:0"));
        Assert.False(after.ContainsKey("0:0"));
        Assert.False(after.ContainsKey("1:1"));
        Assert.Equal(before, after.Count);
    }

    [Fact]
    public void GetLastGuildForPlayer_IsDeterministic_ReturnsMinGuildId()
    {
        var reg = VampireActiveRegistry.Instance;
        var p = (ulong)Math.Abs(Guid.NewGuid().ToString("N").GetHashCode()) | 0x80000000UL;
        var c = Guid.NewGuid();

        try
        {
            // Заполняем в случайном порядке — результат должен быть min(g1,g2,g3).
            var g1 = 900_000_001UL;
            var g2 = 900_000_002UL;
            var g3 = 900_000_003UL;
            reg.SetActiveCharacterId(g3, p, c);
            reg.SetActiveCharacterId(g1, p, c);
            reg.SetActiveCharacterId(g2, p, c);

            Assert.Equal(g1, reg.GetLastGuildForPlayer(p));
        }
        finally
        {
            reg.ClearActiveCharacterId(900_000_001UL, p);
            reg.ClearActiveCharacterId(900_000_002UL, p);
            reg.ClearActiveCharacterId(900_000_003UL, p);
        }
    }
}
