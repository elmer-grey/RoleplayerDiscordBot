using RPBot.VtM;
using Xunit;

namespace SmokeTests;

/// <summary>
/// Политика канала для slash-бросков VtM: команда выполняется только
/// в канале VtMRollChannel; администратору сервера можно из любого канала.
/// </summary>
public class VampireRollChannelPolicyTests
{
    [Theory]
    [InlineData(42, 42, false, true)]  // в канале бросков
    [InlineData(43, 42, false, false)] // чужой канал, не админ
    [InlineData(43, 42, true, true)]   // чужой канал, но админ
    [InlineData(42, 42, true, true)]   // админ в канале бросков
    [InlineData(0, 42, false, false)]
    public void MayRollFromChannel_FollowsPolicy(
        ulong callerChannelId, ulong rollChannelId, bool isAdmin, bool expected)
    {
        Assert.Equal(expected, VampireRollChannelPublisher.MayRollFromChannel(callerChannelId, rollChannelId, isAdmin));
    }
}