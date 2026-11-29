using System.Net;
using Fmpostor.Server.Http;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Fmpostor.Tests;

public class ClientIpHelperTests
{
    private static HttpRequest Request(string remote, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        foreach (var (name, value) in headers)
        {
            context.Request.Headers[name] = value;
        }

        return context.Request;
    }

    [Fact]
    public void EdgeOneHeaderWinsOverNginxRealIp()
    {
        // CDN → nginx: nginx sets X-Real-IP to the CDN node, EdgeOne carries the player.
        var request = Request(
            "127.0.0.1",
            ("X-Real-IP", "43.146.66.13"),
            ("X-Forwarded-For", "42.92.104.20, 43.146.66.13"),
            ("EO-Connecting-IP", "42.92.104.20"));

        Assert.Equal("42.92.104.20", ClientIpHelper.GetClientIp(request, trustAllProxies: true));
    }

    [Theory]
    [InlineData("CF-Connecting-IP")]
    [InlineData("Ali-CDN-Real-IP")]
    [InlineData("True-Client-IP")]
    public void OtherCdnHeadersAreRecognised(string header)
    {
        var request = Request("127.0.0.1", ("X-Real-IP", "10.0.0.1"), (header, "36.56.229.73"));
        Assert.Equal("36.56.229.73", ClientIpHelper.GetClientIp(request, trustAllProxies: true));
    }

    [Fact]
    public void InvalidCdnHeaderFallsBackToRealIp()
    {
        var request = Request("127.0.0.1", ("EO-Connecting-IP", "not-an-ip"), ("X-Real-IP", "36.56.229.73"));
        Assert.Equal("36.56.229.73", ClientIpHelper.GetClientIp(request, trustAllProxies: true));
    }

    [Fact]
    public void HeadersIgnoredWhenProxyNotTrusted()
    {
        var request = Request("203.0.113.9", ("EO-Connecting-IP", "42.92.104.20"));
        Assert.Equal("203.0.113.9", ClientIpHelper.GetClientIp(request, trustAllProxies: false));
    }

    [Fact]
    public void TrustedProxyListAllowsHeaders()
    {
        var request = Request("127.0.0.1", ("EO-Connecting-IP", "42.92.104.20"));
        Assert.Equal("42.92.104.20", ClientIpHelper.GetClientIp(request, trustAllProxies: false, new[] { "127.0.0.1" }));
    }
}
