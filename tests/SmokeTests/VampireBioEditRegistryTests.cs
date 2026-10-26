using System;
using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Тесты блока H: расширенный <see cref="VampireBioEditRegistry"/> —
/// <see cref="BioEditTarget"/>, дефолт Target=Bio, перегрузка Begin.
/// </summary>
public class VampireBioEditRegistryTests
{
    private const ulong UserId = 5001UL;
    private const ulong GuildId = 777UL;
    private static readonly Guid CharId = Guid.NewGuid();

    [Fact]
    public void Begin_LegacyOverload_DefaultTargetBio()
    {
        var reg = VampireBioEditRegistry.Instance;
        reg.Begin(UserId, GuildId, CharId, "старый bio");
        try
        {
            var state = reg.Get(UserId);
            Assert.NotNull(state);
            Assert.Equal(BioEditTarget.Bio, state!.Target);
            Assert.Equal(BioEditStage.AwaitingText, state.Stage);
        }
        finally { reg.Cancel(UserId); }
    }

    [Fact]
    public void Begin_WithTarget_Inventory()
    {
        var reg = VampireBioEditRegistry.Instance;
        reg.Begin(UserId, GuildId, CharId, "кинжал", BioEditTarget.Inventory);
        try
        {
            var state = reg.Get(UserId);
            Assert.NotNull(state);
            Assert.Equal(BioEditTarget.Inventory, state!.Target);
        }
        finally { reg.Cancel(UserId); }
    }

    [Fact]
    public void Begin_WithTarget_KnownFacts()
    {
        var reg = VampireBioEditRegistry.Instance;
        reg.Begin(UserId, GuildId, CharId, "факт", BioEditTarget.KnownFacts);
        try
        {
            Assert.Equal(BioEditTarget.KnownFacts, reg.Get(UserId)!.Target);
        }
        finally { reg.Cancel(UserId); }
    }

    [Fact]
    public void NewBegin_OverwritesPreviousTarget()
    {
        var reg = VampireBioEditRegistry.Instance;
        reg.Begin(UserId, GuildId, CharId, "a", BioEditTarget.Inventory);
        reg.Begin(UserId, GuildId, CharId, "b", BioEditTarget.Bio);
        try
        {
            var state = reg.Get(UserId);
            Assert.NotNull(state);
            Assert.Equal(BioEditTarget.Bio, state!.Target);
            Assert.Equal("b", state.CurrentBio);
        }
        finally { reg.Cancel(UserId); }
    }

    [Fact]
    public void TryConsume_PreservesTarget()
    {
        var reg = VampireBioEditRegistry.Instance;
        reg.Begin(UserId, GuildId, CharId, "ф", BioEditTarget.KnownFacts);
        Assert.True(reg.TryConsume(UserId, out var state));
        Assert.NotNull(state);
        Assert.Equal(BioEditTarget.KnownFacts, state!.Target);
        Assert.Null(reg.Get(UserId));
    }
}