using System.Net;
using System.Text;
using Arv.Cli.Tests.TestSupport;
using Arv.Cli.Web;
using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Tests.Daemon;

[TestClass]
public sealed class StaticWebTests
{
    private const string IndexHtml = "<!doctype html><title>arv test</title><div id=\"app\"></div>";
    private const string AppJs = "console.log('arv');";

    private string root = "";
    private PhysicalFileProvider? provider;

    [TestInitialize]
    public void Init()
    {
        root = Path.Combine(Path.GetTempPath(), "arv-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        File.WriteAllText(Path.Combine(root, "index.html"), IndexHtml, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, "assets", "app.js"), AppJs, new UTF8Encoding(false));
        provider = new PhysicalFileProvider(Path.GetFullPath(root) + Path.DirectorySeparatorChar);
    }

    [TestCleanup]
    public void Cleanup()
    {
        provider?.Dispose();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private Task<TestDaemon> StartAsync() => TestDaemon.StartAsync(submitFirstRound: false, webFiles: provider);

    private static void AssertIndex(ApiResponse r, string expectedBody)
    {
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        Assert.AreEqual(expectedBody, r.Body);
        Assert.AreEqual("text/html; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
        Assert.IsTrue(r.Message.Headers.CacheControl?.NoCache ?? false, "index.html must be no-cache");
    }

    [TestMethod]
    public async Task Root_ServesIndexHtml_NoCache()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/");
        AssertIndex(r, IndexHtml);
    }

    [TestMethod]
    public async Task IndexHtml_ServedDirectly_IsNoCache()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/index.html");
        AssertIndex(r, IndexHtml);
    }

    [TestMethod]
    public async Task ExistingFile_HasContentTypeByExtension()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/assets/app.js");
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        Assert.AreEqual(AppJs, r.Body);
        Assert.AreEqual("text/javascript", r.Message.Content.Headers.ContentType?.MediaType);
        Assert.IsFalse(r.Message.Headers.CacheControl?.NoCache ?? false);
    }

    [TestMethod]
    public async Task UiRoute_FallsBackToIndexHtml()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/reviews/r_12");
        AssertIndex(r, IndexHtml);
    }

    [TestMethod]
    public async Task Directory_IsNotBrowsed_FallsBackToIndexHtml()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/assets/");
        AssertIndex(r, IndexHtml);
    }

    [TestMethod]
    public async Task Head_OnUiRoute_IsOkWithoutBody()
    {
        await using var d = await StartAsync();
        using var r = await d.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/reviews/r_12"));
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        Assert.AreEqual("", r.Body);
        Assert.AreEqual("text/html; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
    }

    [TestMethod]
    public async Task UnknownApiPath_IsNoRouteJson_NotIndexHtml()
    {
        await using var d = await StartAsync();
        using var r = await d.GetAsync("/api/unknown");
        Assert.AreEqual(HttpStatusCode.NotFound, r.Status);
        Assert.AreEqual("no_route", r.ErrorCode);
        Assert.IsFalse(r.Body.Contains("arv test", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Post_OutsideApi_IsMethodNotAllowed()
    {
        await using var d = await StartAsync();
        using var r = await d.PostJsonAsync("/", "{}");
        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, r.Status);
        Assert.AreEqual("method_not_allowed", r.ErrorCode);
        CollectionAssert.AreEquivalent(new[] { "GET", "HEAD" }, r.Message.Content.Headers.Allow.ToArray());
    }

    [TestMethod]
    public async Task Post_ToExistingFile_IsMethodNotAllowed()
    {
        await using var d = await StartAsync();
        using var r = await d.PostJsonAsync("/assets/app.js", "{}");
        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, r.Status);
        Assert.AreEqual("method_not_allowed", r.ErrorCode);
    }

    [TestMethod]
    public async Task NoWebUi_IsWebUiMissing()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false, webFiles: new NullFileProvider());
        using var r = await d.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.NotFound, r.Status);
        Assert.AreEqual("web_ui_missing", r.ErrorCode);

        using var post = await d.PostJsonAsync("/reviews/r_1", "{}");
        Assert.AreEqual(HttpStatusCode.NotFound, post.Status);
        Assert.AreEqual("web_ui_missing", post.ErrorCode);
    }

    [TestMethod]
    public async Task EmbeddedWeb_RootServesEmbeddedIndex()
    {
        if (!EmbeddedWeb.IsAvailable || !EmbeddedWeb.TryRead("index.html", out var expected))
        {
            Assert.Inconclusive("the web UI is not embedded in this build (-p:ArvSkipWeb=true without a prior web build).");
            return;
        }

        await using var d = await TestDaemon.StartAsync(submitFirstRound: false, webFiles: EmbeddedWeb.Files);
        using var r = await d.GetAsync("/");
        using var reader = new StreamReader(new MemoryStream(expected), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        AssertIndex(r, await reader.ReadToEndAsync());
    }
}
