using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Tests.Daemon;

/// <summary>
/// Local-first guards and routing errors (T020; FR-035…FR-037, contracts/rest-api.md "Загальні правила"
/// and "Помилки"): Host check, Origin check on writes, JSON-only bodies, no CORS, 404/405 shapes.
/// </summary>
[TestClass]
public sealed class GuardsTests
{
    private const string ValidThread =
        """{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":"x"}""";

    private string root = "";
    private PhysicalFileProvider? provider;

    [TestInitialize]
    public void Init()
    {
        root = Path.Combine(Path.GetTempPath(), "arv-guards-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><title>arv</title>", new UTF8Encoding(false));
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

    // ---- Host ----------------------------------------------------------------------------------

    public static IEnumerable<object[]> BadHosts =>
    [
        ["evil.example:{port}"],
        ["127.0.0.1:{other}"],
        ["127.0.0.1"],
        ["localhost"],
        ["[::1]:{port}"],
        ["0.0.0.0:{port}"],
    ];

    [TestMethod]
    [DynamicData(nameof(BadHosts))]
    public async Task BadHost_IsRejected_ForApiStaticAndEvents(string hostTemplate)
    {
        await using var d = await TestDaemon.StartAsync(webFiles: provider);
        var host = ExpandHost(hostTemplate, d.Port);

        foreach (var path in new[] { "/api/reviews", "/api/reviews/r_1", "/", "/index.html", "/some/spa/route" })
        {
            using var r = await d.SendAsync(WithHost(HttpMethod.Get, path, host));
            Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, $"{path} with Host {host}: {r.Body}");
            AssertErrorBody(r, "bad_host");
        }
    }

    [TestMethod]
    [DynamicData(nameof(BadHosts))]
    public async Task BadHost_IsRejected_ForEventStream_BeforeStreamStarts(string hostTemplate)
    {
        await using var d = await TestDaemon.StartAsync();
        var host = ExpandHost(hostTemplate, d.Port);

        using var request = WithHost(HttpMethod.Get, "/api/events", host);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await d.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);

        Assert.IsFalse(response.IsSuccessStatusCode, "status " + response.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreNotEqual("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(cts.Token);
        using var json = JsonDocument.Parse(body);
        Assert.AreEqual("bad_host", json.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [TestMethod]
    [DataRow("localhost:{port}")]
    [DataRow("LOCALHOST:{port}")]
    [DataRow("LocalHost:{port}")]
    [DataRow("127.0.0.1:{port}")]
    public async Task AllowedHost_Passes(string hostTemplate)
    {
        await using var d = await TestDaemon.StartAsync(webFiles: provider);
        var host = ExpandHost(hostTemplate, d.Port);

        using (var api = await d.SendAsync(WithHost(HttpMethod.Get, "/api/reviews", host)))
        {
            Assert.AreEqual(HttpStatusCode.OK, api.Status, api.Body);
        }

        using (var web = await d.SendAsync(WithHost(HttpMethod.Get, "/", host)))
        {
            Assert.AreEqual(HttpStatusCode.OK, web.Status, web.Body);
        }
    }

    // ---- Origin --------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("http://evil.example")]
    [DataRow("http://evil.example:{port}")]
    [DataRow("null")]
    [DataRow("http://127.0.0.1:{other}")]
    [DataRow("https://127.0.0.1:{port}")]
    [DataRow("http://127.0.0.1")]
    [DataRow("http://[::1]:{port}")]
    public async Task ForeignOrigin_OnWrites_Is403_AndNothingWritten(string originTemplate)
    {
        await using var d = await TestDaemon.StartAsync();
        var origin = ExpandHost(originTemplate, d.Port);
        var thread = CreateThread(d);

        using (var post = await d.SendAsync(Json(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", origin)))
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, post.Status, post.Body);
            AssertErrorBody(post, "forbidden_origin");
        }

        using (var patch = await d.SendAsync(Json(HttpMethod.Patch, $"/api/threads/{thread.Format()}", """{"status":"resolved"}""", origin)))
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, patch.Status, patch.Body);
            AssertErrorBody(patch, "forbidden_origin");
        }

        using (var create = await d.SendAsync(Json(HttpMethod.Post, "/api/reviews/r_1/threads", ValidThread, origin)))
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, create.Status, create.Body);
            AssertErrorBody(create, "forbidden_origin");
        }

        var state = d.Service.Get(new ReviewId(1));
        Assert.HasCount(1, state.Threads);
        var stored = state.Threads[0];
        Assert.HasCount(1, stored.Comments);
        Assert.AreEqual(ThreadStatus.Open, stored.Thread.Status);
    }

    [TestMethod]
    [DataRow("http://127.0.0.1:{port}")]
    [DataRow("http://localhost:{port}")]
    public async Task OwnOrigin_OnWrites_Succeeds(string originTemplate)
    {
        await using var d = await TestDaemon.StartAsync();
        var origin = ExpandHost(originTemplate, d.Port);
        var thread = CreateThread(d);

        using (var post = await d.SendAsync(Json(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", origin)))
        {
            Assert.AreEqual(HttpStatusCode.Created, post.Status, post.Body);
        }

        using (var patch = await d.SendAsync(Json(HttpMethod.Patch, $"/api/threads/{thread.Format()}", """{"status":"resolved"}""", origin)))
        {
            Assert.AreEqual(HttpStatusCode.OK, patch.Status, patch.Body);
        }

        var stored = d.Service.GetThread(thread);
        Assert.HasCount(2, stored.Comments);
        Assert.AreEqual(ThreadStatus.Resolved, stored.Thread.Status);
    }

    [TestMethod]
    public async Task NoOrigin_OnWrites_Succeeds()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var post = await d.SendAsync(Json(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", origin: null));

        Assert.AreEqual(HttpStatusCode.Created, post.Status, post.Body);
        Assert.HasCount(2, d.Service.GetThread(thread).Comments);
    }

    [TestMethod]
    [DataRow("http://evil.example")]
    [DataRow("null")]
    public async Task Origin_OnGet_IsNotChecked(string origin)
    {
        await using var d = await TestDaemon.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/reviews/r_1");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        using var r = await d.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        AssertNoCorsHeaders(r);
    }

    // ---- Content-Type --------------------------------------------------------------------------

    [TestMethod]
    public async Task Post_WithoutContent_Is415_AndNothingWritten()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using (var comment = await d.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments")))
        {
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, comment.Status, comment.Body);
            AssertErrorBody(comment, "unsupported_media_type");
        }

        using (var patch = await d.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"/api/threads/{thread.Format()}")))
        {
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, patch.Status, patch.Body);
            AssertErrorBody(patch, "unsupported_media_type");
        }

        var stored = d.Service.GetThread(thread);
        Assert.HasCount(1, stored.Comments);
        Assert.AreEqual(ThreadStatus.Open, stored.Thread.Status);
    }

    [TestMethod]
    [DataRow("text/plain")]
    [DataRow("application/x-www-form-urlencoded")]
    [DataRow("multipart/form-data; boundary=x")]
    [DataRow("application/jsonx")]
    public async Task Post_WithNonJsonContentType_Is415_AndNothingWritten(string contentType)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using (var comment = await d.SendAsync(Raw(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", contentType)))
        {
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, comment.Status, comment.Body);
            AssertErrorBody(comment, "unsupported_media_type");
        }

        using (var create = await d.SendAsync(Raw(HttpMethod.Post, "/api/reviews/r_1/threads", ValidThread, contentType)))
        {
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, create.Status, create.Body);
            AssertErrorBody(create, "unsupported_media_type");
        }

        using (var patch = await d.SendAsync(Raw(HttpMethod.Patch, $"/api/threads/{thread.Format()}", """{"status":"resolved"}""", contentType)))
        {
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, patch.Status, patch.Body);
            AssertErrorBody(patch, "unsupported_media_type");
        }

        var state = d.Service.Get(new ReviewId(1));
        Assert.HasCount(1, state.Threads);
        Assert.HasCount(1, state.Threads[0].Comments);
        Assert.AreEqual(ThreadStatus.Open, state.Threads[0].Thread.Status);
    }

    [TestMethod]
    [DataRow("application/json; charset=utf-8")]
    [DataRow("application/json")]
    [DataRow("Application/JSON")]
    public async Task Post_WithJsonContentType_IsAccepted(string contentType)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.SendAsync(Raw(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", contentType));

        Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
        Assert.HasCount(2, d.Service.GetThread(thread).Comments);
    }

    // ---- CORS ----------------------------------------------------------------------------------

    [TestMethod]
    public async Task NoResponse_CarriesCorsHeaders()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);
        var origin = "http://127.0.0.1:" + d.Port.ToString(CultureInfo.InvariantCulture);

        using (var list = await d.SendAsync(WithOrigin(new HttpRequestMessage(HttpMethod.Get, "/api/reviews"), origin)))
        {
            Assert.AreEqual(HttpStatusCode.OK, list.Status, list.Body);
            AssertNoCorsHeaders(list);
        }

        using (var error = await d.SendAsync(WithOrigin(new HttpRequestMessage(HttpMethod.Get, "/api/reviews/r_42"), origin)))
        {
            Assert.AreEqual(HttpStatusCode.NotFound, error.Status, error.Body);
            AssertNoCorsHeaders(error);
        }

        using (var post = await d.SendAsync(Json(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", origin)))
        {
            Assert.AreEqual(HttpStatusCode.Created, post.Status, post.Body);
            AssertNoCorsHeaders(post);
        }

        using (var forbidden = await d.SendAsync(Json(HttpMethod.Post, $"/api/threads/{thread.Format()}/comments", """{"body":"x"}""", "http://evil.example")))
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, forbidden.Status, forbidden.Body);
            AssertNoCorsHeaders(forbidden);
        }
    }

    [TestMethod]
    public async Task Options_IsNotAPreflightApproval()
    {
        await using var d = await TestDaemon.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/reviews");
        request.Headers.TryAddWithoutValidation("Origin", "http://evil.example");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");

        using var r = await d.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, r.Status, r.Body);
        AssertErrorBody(r, "method_not_allowed");
        Assert.IsTrue(r.Message.Content.Headers.Allow.Count > 0 || r.Message.Headers.Contains("Allow"), "Allow header missing");
        AssertNoCorsHeaders(r);
    }

    // ---- Routing errors ------------------------------------------------------------------------

    [TestMethod]
    [DataRow("/api/x")]
    [DataRow("/api")]
    [DataRow("/api/")]
    [DataRow("/api/reviews/r_1/unknown")]
    public async Task UnknownApiPath_IsNoRoute(string path)
    {
        await using var d = await TestDaemon.StartAsync(webFiles: provider);
        using var r = await d.GetAsync(path);

        Assert.AreEqual(HttpStatusCode.NotFound, r.Status, r.Body);
        AssertErrorBody(r, "no_route");
    }

    [TestMethod]
    public async Task Delete_OnReviews_Is405_WithAllowGet()
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/reviews"));

        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, r.Status, r.Body);
        AssertErrorBody(r, "method_not_allowed");
        CollectionAssert.AreEqual(new[] { "GET" }, AllowOf(r));
    }

    [TestMethod]
    public async Task Put_OnThread_Is405_WithAllowPatch()
    {
        await using var d = await TestDaemon.StartAsync();
        CreateThread(d);
        using var r = await d.SendAsync(Raw(HttpMethod.Put, "/api/threads/t1", """{"status":"resolved"}""", "application/json"));

        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, r.Status, r.Body);
        AssertErrorBody(r, "method_not_allowed");
        CollectionAssert.Contains(AllowOf(r), "PATCH");
        Assert.AreEqual(ThreadStatus.Open, d.Service.GetThread(new ThreadId(1)).Thread.Status);
    }

    // ---- Helpers -------------------------------------------------------------------------------

    private static string ExpandHost(string template, int port)
    {
        var other = port == 65535 ? 65534 : port + 1;
        return template
            .Replace("{port}", port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{other}", other.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static HttpRequestMessage WithHost(HttpMethod method, string path, string host)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host;
        return request;
    }

    private static HttpRequestMessage WithOrigin(HttpRequestMessage request, string? origin)
    {
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return request;
    }

    private static HttpRequestMessage Json(HttpMethod method, string path, string json, string? origin) =>
        WithOrigin(new HttpRequestMessage(method, path) { Content = TestDaemon.JsonContent(json) }, origin);

    private static HttpRequestMessage Raw(HttpMethod method, string path, string body, string contentType)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        return new HttpRequestMessage(method, path) { Content = content };
    }

    private static ThreadId CreateThread(TestDaemon d) =>
        d.Service.CreateThread(new NewThread(
            new ReviewId(1), 1, "a.txt", Side.New, 1, 1, ThreadType.Question, "Why?", Author.Agent)).Thread.Id;

    private static string[] AllowOf(ApiResponse r)
    {
        var values = r.Message.Content.Headers.Allow.Count > 0
            ? r.Message.Content.Headers.Allow
            : r.Message.Headers.TryGetValues("Allow", out var v) ? v : [];
        return values
            .SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToArray();
    }

    /// <summary>Exactly <c>{"error":{"code":…,"message":…}}</c> as <c>application/json; charset=utf-8</c>.</summary>
    internal static void AssertErrorBody(ApiResponse r, string expectedCode)
    {
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString(), r.Body);
        var rootObj = r.Root;
        Assert.AreEqual(JsonValueKind.Object, rootObj.ValueKind);
        CollectionAssert.AreEqual(new[] { "error" }, rootObj.EnumerateObject().Select(p => p.Name).ToArray(), r.Body);
        var error = rootObj.GetProperty("error");
        Assert.AreEqual(JsonValueKind.Object, error.ValueKind);
        CollectionAssert.AreEqual(new[] { "code", "message" }, error.EnumerateObject().Select(p => p.Name).ToArray(), r.Body);
        Assert.AreEqual(JsonValueKind.String, error.GetProperty("code").ValueKind);
        Assert.AreEqual(JsonValueKind.String, error.GetProperty("message").ValueKind);
        Assert.AreEqual(expectedCode, error.GetProperty("code").GetString());
        Assert.IsFalse(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()), r.Body);
    }

    private static void AssertNoCorsHeaders(ApiResponse r)
    {
        var names = r.Message.Headers.Select(h => h.Key)
            .Concat(r.Message.Content.Headers.Select(h => h.Key))
            .Where(n => n.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.IsEmpty(names, "CORS headers: " + string.Join(", ", names));
    }
}
