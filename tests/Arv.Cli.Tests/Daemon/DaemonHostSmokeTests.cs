using System.Net;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Cli.Tests.Daemon;

[TestClass]
public sealed class DaemonHostSmokeTests
{
    [TestMethod]
    public async Task UnknownApiPath_IsNoRouteJson()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false);
        using var r = await d.GetAsync("/api/nope");
        Assert.AreEqual(HttpStatusCode.NotFound, r.Status);
        Assert.AreEqual("no_route", r.ErrorCode);
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
    }

    [TestMethod]
    public async Task ForeignHost_IsRejected()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/nope");
        req.Headers.Host = "evil.example:" + d.Port;
        using var r = await d.SendAsync(req);
        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status);
        Assert.AreEqual("bad_host", r.ErrorCode);
    }

    [TestMethod]
    public async Task Listens_OnLoopbackOnly()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false);
        StringAssert.StartsWith(d.Daemon.Url, "http://127.0.0.1:");
        Assert.AreNotEqual(0, d.Port);
    }
}
