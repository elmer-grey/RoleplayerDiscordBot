using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты <see cref="VampireImmediateSyncQueue"/> — слота сериализации
/// «немедленных» пересинхронизаций (без сети: сам sync остаётся в
/// <see cref="VampireSyncHelper"/>).
/// </summary>
public class VampireImmediateSyncQueueTests
{
    [Fact]
    public void Request_FirstOccupiesSlot_OthersCoalesce()
    {
        var q = new VampireImmediateSyncQueue();
        var ch = Guid.NewGuid();

        Assert.True(q.Request(ch, 42));          // первый занял слот
        Assert.False(q.Request(ch, 42));         // второй слился
        Assert.False(q.Request(ch, 777));        // третий тоже

        // Заявки копятся в хвосте: 2 после первого.
        Assert.Equal(2, q.TakePending(ch));
        Assert.Equal(0, q.TakePending(ch));      // забор обнуляет счётчик
    }

    [Fact]
    public void Request_AfterRelease_SlotIsFree()
    {
        var q = new VampireImmediateSyncQueue();
        var ch = Guid.NewGuid();

        Assert.True(q.Request(ch, 1));
        q.Release(ch);
        Assert.True(q.Request(ch, 1));
        q.Release(ch);
        Assert.True(q.Request(ch, 1));
    }

    [Fact]
    public void Request_DifferentCharacters_IndependentSlots()
    {
        var q = new VampireImmediateSyncQueue();
        Assert.True(q.Request(Guid.NewGuid(), 1));
        Assert.True(q.Request(Guid.NewGuid(), 2));
        Assert.Equal(2, q.TrackedCount);
    }

    [Fact]
    public async Task Request_ConcurrentHammer_ExactlyOneClaimant()
    {
        var q = new VampireImmediateSyncQueue();
        var ch = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(_ => Task.Run(() => q.Request(ch, 42)))
            .ToArray());

        // Слот один: ровно один победитель (первый из залетевших),
        // остальные 99 слились.
        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(99, q.TakePending(ch));
        Assert.Equal(0, q.TakePending(ch));
    }

    [Fact]
    public void TakePending_UnknownCharacter_Zero()
    {
        var q = new VampireImmediateSyncQueue();
        Assert.Equal(0, q.TakePending(Guid.NewGuid()));
    }
}
