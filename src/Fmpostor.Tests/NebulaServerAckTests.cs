using Fmpostor.Server.Net.Custom;
using Xunit;

namespace Fmpostor.Tests;

public class NebulaServerAckTests
{
    [Fact]
    public void ComputeServerAckFlags_WhenServerDisabled_ReturnsZero()
    {
        var flags = NebulaResumeRpc.ComputeServerAckFlags(
            serverReconnectEnabled: false,
            roomUsesResume: true,
            hostDisabledReconnect: false,
            hostReconnectEnabled: true);

        Assert.Equal(0, flags);
    }

    [Fact]
    public void ComputeServerAckFlags_WhenRoomDoesNotUseResume_ReturnsZero()
    {
        var flags = NebulaResumeRpc.ComputeServerAckFlags(
            serverReconnectEnabled: true,
            roomUsesResume: false,
            hostDisabledReconnect: false,
            hostReconnectEnabled: true);

        Assert.Equal(0, flags);
    }

    [Fact]
    public void ComputeServerAckFlags_WhenHostDisabledReconnect_ReturnsZero()
    {
        var flags = NebulaResumeRpc.ComputeServerAckFlags(
            serverReconnectEnabled: true,
            roomUsesResume: true,
            hostDisabledReconnect: true,
            hostReconnectEnabled: true);

        Assert.Equal(0, flags);
    }

    [Fact]
    public void ComputeServerAckFlags_WhenReconnectEnabledWithoutHostReconnect_SetsOnlyReconnectBit()
    {
        var flags = NebulaResumeRpc.ComputeServerAckFlags(
            serverReconnectEnabled: true,
            roomUsesResume: true,
            hostDisabledReconnect: false,
            hostReconnectEnabled: false);

        Assert.Equal(NebulaResumeRpc.ServerAckFlagReconnect, flags);
        Assert.Equal(0, flags & NebulaResumeRpc.ServerAckFlagHostReconnect);
    }

    [Fact]
    public void ComputeServerAckFlags_WhenReconnectAndHostReconnectEnabled_SetsBothBits()
    {
        var flags = NebulaResumeRpc.ComputeServerAckFlags(
            serverReconnectEnabled: true,
            roomUsesResume: true,
            hostDisabledReconnect: false,
            hostReconnectEnabled: true);

        Assert.Equal(
            NebulaResumeRpc.ServerAckFlagReconnect | NebulaResumeRpc.ServerAckFlagHostReconnect,
            flags);
    }
}
