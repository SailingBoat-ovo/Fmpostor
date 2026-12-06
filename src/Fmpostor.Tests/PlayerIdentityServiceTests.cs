using System.Net;
using Fmpostor.Server.WebAdmin;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Fmpostor.Tests;

public class PlayerIdentityServiceTests
{
    private const string PuidA = "0002aaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string PuidB = "0002bbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static PlayerIdentityService Create() => new(NullLogger<PlayerIdentityService>.Instance);

    [Fact]
    public void LateFriendCodeReachesIpPortAndPuidEntries()
    {
        var ids = Create();
        var fallback = PlayerIdentityService.GenerateFriendCode(PuidA);
        ids.Register("1.2.3.4", PuidA, fallback, 22030);
        ids.RegisterByPort(22030, PuidA, fallback);

        ids.UpdateFriendCode(PuidA, "brave#1234");

        Assert.Equal("brave#1234", ids.Lookup(IPAddress.Parse("1.2.3.4"))!.FriendCode);
        Assert.Equal("brave#1234", ids.LookupByPort(22030)!.FriendCode);
        Assert.Equal("brave#1234", ids.LookupByPuid(PuidA)!.FriendCode);
    }

    [Fact]
    public void LateFriendCodeLeavesOtherPlayersAlone()
    {
        var ids = Create();
        ids.Register("1.2.3.4", PuidA, "alpha#1111");
        ids.RegisterByPort(22031, PuidB, "beta#2222");

        ids.UpdateFriendCode(PuidA, "brave#1234");

        Assert.Equal("beta#2222", ids.LookupByPort(22031)!.FriendCode);
        Assert.Equal(PuidB, ids.LookupByPuid(PuidB)!.Puid);
    }

    [Fact]
    public void RefreshOnlyTouchesEntriesOfThatPlayer()
    {
        var ids = Create();
        ids.Register("1.2.3.4", PuidB, "beta#2222");   // another player now owns this IP
        ids.RegisterByPort(22032, PuidA, "alpha#1111");
        var ipBefore = ids.Lookup(IPAddress.Parse("1.2.3.4"))!;
        var portBefore = ids.LookupByPort(22032)!;

        System.Threading.Thread.Sleep(20);
        ids.Refresh(PuidA, IPAddress.Parse("1.2.3.4"), 22032);

        Assert.Equal(ipBefore.Time, ids.Lookup(IPAddress.Parse("1.2.3.4"))!.Time);
        Assert.Equal(PuidB, ids.Lookup(IPAddress.Parse("1.2.3.4"))!.Puid);
        Assert.True(ids.LookupByPort(22032)!.Time > portBefore.Time);
    }

    [Fact]
    public void RefreshHandlesIpv4MappedAddresses()
    {
        var ids = Create();
        ids.Register("5.6.7.8", PuidA, "alpha#1111");
        var before = ids.Lookup(IPAddress.Parse("5.6.7.8"))!.Time;

        System.Threading.Thread.Sleep(20);
        ids.Refresh(PuidA, IPAddress.Parse("5.6.7.8").MapToIPv6(), 0);

        Assert.True(ids.Lookup(IPAddress.Parse("5.6.7.8"))!.Time > before);
    }
}
