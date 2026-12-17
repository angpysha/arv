using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Arv.Cli.Daemon;
using Arv.Cli.Daemon.Api;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests.Daemon;

/// <summary>
/// SC-002 (task T021): real responses match the examples of contracts/rest-api.md, events.md and
/// serve-cli.md key-for-key (same keys, same order, recursively) and kind-for-kind. The examples are
/// copied from the contracts; <c>/* … */</c> placeholders are replaced by a representative element.
/// </summary>
[TestClass]
public sealed class ContractExamplesTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Keys whose value may be <c>null</c> (rest-api.md: "необов'язкове значення — null") with the kind of a
    /// non-null value. A null example value accepts null or that kind; a non-null example value also accepts null.
    /// </summary>
    private static readonly Dictionary<string, JsonValueKind> Nullable = new(StringComparer.Ordinal)
    {
        ["feature"] = JsonValueKind.String,
        ["verdict_note"] = JsonValueKind.String,
        ["from"] = JsonValueKind.Number,
        ["old_path"] = JsonValueKind.String,
        ["old_mode"] = JsonValueKind.String,
        ["new_mode"] = JsonValueKind.String,
        ["old_line"] = JsonValueKind.Number,
        ["new_line"] = JsonValueKind.Number,
        ["lesson"] = JsonValueKind.Object, // 007: Thread.lesson
    };

    // ---- rest-api.md ------------------------------------------------------------------------

    private const string ReviewExample = """
        {
          "id": "r_12",
          "branch": "feature/login",
          "target_branch": "main",
          "kind": "code",
          "feature": null,
          "status": "open",
          "created_at": "2026-11-17T10:21:03.123Z"
        }
        """;

    private const string RoundExample = """
        {
          "number": 2,
          "base_sha": "4b825dc642cb6eb9a060e54bf8d69288fbee4904",
          "head_sha": "9fceb02d0ae598e95dc970b74767f19372d61af8",
          "tree_hash": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
          "summary": "Fix token refresh",
          "verdict": "pending",
          "verdict_note": null,
          "created_at": "2026-11-17T10:25:40.001Z"
        }
        """;

    private const string CommentExample = """
        {
          "id": 17,
          "thread": "t3",
          "round": 2,
          "author": "human",
          "body": "Token is never refreshed after 401.",
          "created_at": "2026-11-17T10:30:00.000Z"
        }
        """;

    private static readonly string ThreadExample = """
        {
          "id": "t3",
          "review": "r_12",
          "round": 1,
          "file": "src/Auth/TokenService.cs",
          "side": "new",
          "line_start": 41,
          "line_end": 48,
          "type": "blocking",
          "status": "open",
          "is_lesson": false,
          "lesson": null,
          "comments": [ COMMENT ]
        }
        """.Replace("COMMENT", CommentExample, StringComparison.Ordinal);

    private static readonly string ReviewStateExample = """
        {
          "review": REVIEW,
          "rounds": [ ROUND ],
          "threads": [ THREAD ]
        }
        """
        .Replace("REVIEW", ReviewExample, StringComparison.Ordinal)
        .Replace("ROUND", RoundExample, StringComparison.Ordinal)
        .Replace("THREAD", ThreadExample, StringComparison.Ordinal);

    private const string DiffExample = """
        {
          "review": "r_12",
          "from": null,
          "to": 2,
          "files": [
            {
              "path": "src/Auth/TokenService.cs",
              "old_path": null,
              "status": "modified",
              "old_mode": "100644",
              "new_mode": "100644",
              "is_binary": false,
              "is_too_large": false,
              "added": 3,
              "deleted": 1,
              "hunks": [
                {
                  "old_start": 40,
                  "old_count": 4,
                  "new_start": 40,
                  "new_count": 6,
                  "header": "public sealed class TokenService",
                  "lines": [
                    {"kind": "context", "old_line": 40, "new_line": 40, "text": "    {", "no_newline_at_end": false},
                    {"kind": "deleted", "old_line": 41, "new_line": null, "text": "        return token;", "no_newline_at_end": false},
                    {"kind": "added", "old_line": null, "new_line": 41, "text": "        return Refresh(token);", "no_newline_at_end": false}
                  ]
                }
              ]
            }
          ]
        }
        """;

    private static readonly string ReviewListExample = """
        {"reviews": [ SUMMARY ]}
        """.Replace(
            "SUMMARY",
            """
            {
              "review": REVIEW,
              "latest_round": {
                "number": 2,
                "verdict": "pending",
                "summary": "Fix token refresh",
                "created_at": "2026-11-17T10:25:40.001Z"
              },
              "open_threads": 3
            }
            """.Replace("REVIEW", ReviewExample, StringComparison.Ordinal),
            StringComparison.Ordinal);

    private const string ErrorExample = """
        {"error": {"code": "not_found", "message": "review r_7 not found."}}
        """;

    // ---- events.md ----------------------------------------------------------------------------

    private const string RoundCreatedExample = """{"review": "r_12", "round": 2}""";
    private const string CommentCreatedExample = """{"review": "r_12", "thread": "t3", "comment": 17}""";
    private const string VerdictChangedExample = """{"review": "r_12", "round": 2, "verdict": "approved"}""";
    private const string ThreadUpdatedExample = """{"review": "r_12", "thread": "t3", "status": "resolved", "is_lesson": false}""";
    private const string ReviewUpdatedExample = """{"review": "r_12", "status": "approved"}""";

    // ---- serve-cli.md -------------------------------------------------------------------------

    private const string DaemonJsonExample = """
        {
          "pid": 4242,
          "port": 7878,
          "url": "http://127.0.0.1:7878/",
          "root": "/path/to/repo",
          "started_at": "2026-11-17T10:21:03.123Z",
          "version": "0.1.0"
        }
        """;

    private const string StartRecordExample = """{"url":"http://127.0.0.1:7878/","port":7878,"pid":4242}""";

    // ---- tests --------------------------------------------------------------------------------

    [TestMethod]
    public async Task ReviewState_Thread_Comment_Review_Round_MatchExamples()
    {
        await using var d = await StartWithTwoRoundsAsync();

        using var thread = await d.PostJsonAsync(
            "/api/reviews/r_1/threads",
            """{"round": 1, "file": "a.txt", "side": "new", "line_start": 1, "line_end": 2, "type": "blocking", "body": "first"}""");
        Assert.AreEqual(HttpStatusCode.Created, thread.Status, thread.Body);
        AssertMatches(ThreadExample, thread.Root);

        using var comment = await d.PostJsonAsync("/api/threads/t1/comments", """{"body": "second"}""");
        Assert.AreEqual(HttpStatusCode.Created, comment.Status, comment.Body);
        AssertMatches(CommentExample, comment.Root);

        using var state = await d.GetAsync("/api/reviews/r_1");
        Assert.AreEqual(HttpStatusCode.OK, state.Status, state.Body);
        AssertMatches(ReviewStateExample, state.Root);
        AssertMatches(ReviewExample, state.Root.GetProperty("review"));

        // Verdict response is a ReviewState too, now with a non-null verdict_note.
        using var verdict = await d.PostJsonAsync("/api/reviews/r_1/rounds/2/verdict", """{"verdict": "approved", "note": "ok"}""");
        Assert.AreEqual(HttpStatusCode.OK, verdict.Status, verdict.Body);
        AssertMatches(ReviewStateExample, verdict.Root);
        Assert.AreEqual(JsonValueKind.String, verdict.Root.GetProperty("rounds")[1].GetProperty("verdict_note").ValueKind);

        // PATCH returns a Thread.
        using var patched = await d.PatchJsonAsync("/api/threads/t1", """{"status": "resolved", "is_lesson": true}""");
        Assert.AreEqual(HttpStatusCode.OK, patched.Status, patched.Body);
        AssertMatches(ThreadExample, patched.Root);
    }

    [TestMethod]
    public async Task ReviewList_MatchesExample()
    {
        await using var d = await StartWithTwoRoundsAsync();

        using var r = await d.GetAsync("/api/reviews");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        AssertMatches(ReviewListExample, r.Root);
    }

    [TestMethod]
    public async Task RoundDiff_And_Interdiff_MatchExample()
    {
        await using var d = await StartWithTwoRoundsAsync();

        using var round = await d.GetAsync("/api/reviews/r_1/rounds/2/diff");
        Assert.AreEqual(HttpStatusCode.OK, round.Status, round.Body);
        AssertMatches(DiffExample, round.Root);
        Assert.AreEqual(JsonValueKind.Null, round.Root.GetProperty("from").ValueKind);

        // The interdiff modifies a.txt: context, deleted and added lines, both modes present.
        using var inter = await d.GetAsync("/api/reviews/r_1/diff?from=1&to=2");
        Assert.AreEqual(HttpStatusCode.OK, inter.Status, inter.Body);
        AssertMatches(DiffExample, inter.Root);
        Assert.AreEqual(JsonValueKind.Number, inter.Root.GetProperty("from").ValueKind);
        var kinds = inter.Root.GetProperty("files")[0].GetProperty("hunks")[0].GetProperty("lines")
            .EnumerateArray().Select(l => l.GetProperty("kind").GetString()).ToHashSet(StringComparer.Ordinal);
        CollectionAssert.IsSubsetOf(new[] { "context", "deleted", "added" }, kinds.ToArray());
    }

    [TestMethod]
    public async Task ErrorBody_MatchesExample()
    {
        await using var d = await TestDaemon.StartAsync();

        using var notFound = await d.GetAsync("/api/reviews/r_7");
        Assert.AreEqual(HttpStatusCode.NotFound, notFound.Status, notFound.Body);
        AssertMatches(ErrorExample, notFound.Root);

        using var invalidId = await d.GetAsync("/api/reviews/r12");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidId.Status, invalidId.Body);
        AssertMatches(ErrorExample, invalidId.Root);

        using var noRoute = await d.GetAsync("/api/nothing");
        Assert.AreEqual(HttpStatusCode.NotFound, noRoute.Status, noRoute.Body);
        AssertMatches(ErrorExample, noRoute.Root);
    }

    [TestMethod]
    public async Task EventStream_RetryAndReadyPreamble_MatchesExample()
    {
        await using var d = await TestDaemon.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await d.Client.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "/api/events"), HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token), Encoding.UTF8);

        var lines = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            lines.Add(await reader.ReadLineAsync(cts.Token) ?? throw new InvalidOperationException("stream ended"));
        }

        CollectionAssert.AreEqual(new[] { "retry: 2000", "", "event: ready", "data: {}", "" }, lines.ToArray());
    }

    [TestMethod]
    public async Task EventData_MatchesExamples()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        d.Service.Submit("second", target: null);
        await ExpectAsync(sse, "round.created", RoundCreatedExample);

        using (var r = await d.PostJsonAsync(
            "/api/reviews/r_1/threads",
            """{"round": 2, "file": "a.txt", "side": "new", "line_start": 1, "line_end": 1, "type": "nit", "body": "x"}"""))
        {
            Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
        }

        await ExpectAsync(sse, "comment.created", CommentCreatedExample);

        using (var r = await d.PatchJsonAsync("/api/threads/t1", """{"status": "resolved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        await ExpectAsync(sse, "thread.updated", ThreadUpdatedExample);

        using (var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/2/verdict", """{"verdict": "approved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        // events.md: review.updated precedes verdict.changed within one detection.
        await ExpectAsync(sse, "review.updated", ReviewUpdatedExample);
        await ExpectAsync(sse, "verdict.changed", VerdictChangedExample);
    }

    [TestMethod]
    public void DaemonJson_WrittenByDaemonFile_MatchesExample()
    {
        using var dir = new TempDir();
        DaemonFile.Write(
            dir.Path,
            new DaemonInfoDto(4242, 7878, "http://127.0.0.1:7878/", Path.Combine(Path.GetTempPath(), "repo"), "2026-11-17T10:21:03.123Z", "0.1.0"));

        using var doc = JsonDocument.Parse(File.ReadAllText(DaemonFile.PathIn(dir.Path)));

        AssertMatches(DaemonJsonExample, doc.RootElement);
    }

    /// <summary>A real <c>arv --format json serve</c>: the start record and its <c>.arv/daemon.json</c>.</summary>
    [TestMethod]
    public async Task Serve_StartRecordJson_And_DaemonJson_MatchExamples()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var port = FreePort();
        var psi = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "--format", "json", "serve", "--port", port.ToString(CultureInfo.InvariantCulture) })
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment.Remove("ARV_DEBUG");
        foreach (var (key, value) in repo.GitEnvironment)
        {
            psi.Environment[key] = value;
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("arv did not start");
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
            Assert.IsNotNull(line, "no start record; stderr: " + (process.HasExited ? await stderr : ""));

            using var record = JsonDocument.Parse(line);
            AssertMatches(StartRecordExample, record.RootElement);
            Assert.AreEqual(port, record.RootElement.GetProperty("port").GetInt32());

            // daemon.json is written before the start record is printed (serve-cli.md, life cycle 4-5).
            var daemonJson = DaemonFile.PathIn(Path.Combine(repo.Root, ArvStore.DirectoryName));
            using var info = JsonDocument.Parse(File.ReadAllText(daemonJson));
            AssertMatches(DaemonJsonExample, info.RootElement);
        }
        finally
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    // ---- helpers ------------------------------------------------------------------------------

    /// <summary><c>r_1</c> with round 1 (a.txt = a,b,c) and round 2 (a.txt = a,B,c).</summary>
    private static async Task<TestDaemon> StartWithTwoRoundsAsync()
    {
        var d = await TestDaemon.StartAsync();
        try
        {
            d.Repo.WriteFile("a.txt", "a\nB\nc\n");
            d.Service.Submit("second", target: null);
            return d;
        }
        catch
        {
            await d.DisposeAsync();
            throw;
        }
    }

    private static async Task ExpectAsync(SseReader sse, string type, string example)
    {
        var frame = await sse.NextEventAsync(Wait);
        Assert.AreEqual(type, frame.Event, frame.Data);
        Assert.IsNotNull(frame.Data);
        Assert.IsFalse(frame.Data.Contains('\n', StringComparison.Ordinal), "data is one line");
        using var doc = JsonDocument.Parse(frame.Data);
        AssertMatches(example, doc.RootElement);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static void AssertMatches(string example, JsonElement actual)
    {
        using var doc = JsonDocument.Parse(example);
        AssertShape(doc.RootElement, actual, "$", key: null);
    }

    /// <summary>
    /// Same keys in the same order, recursively; same value kinds (true/false are one kind). Every element of
    /// an actual array is compared with the first element of the example array, and an actual array must not be
    /// empty (otherwise the element shape would go unchecked).
    /// </summary>
    private static void AssertShape(JsonElement expected, JsonElement actual, string path, string? key)
    {
        var expectedKind = Kind(expected);
        var actualKind = Kind(actual);
        if (key is not null && Nullable.TryGetValue(key, out var nonNullKind))
        {
            if (actualKind == JsonValueKind.Null)
            {
                return;
            }

            Assert.AreEqual(nonNullKind, actualKind, $"{path}: kind");
            if (expectedKind == JsonValueKind.Null)
            {
                return;
            }
        }

        Assert.AreEqual(expectedKind, actualKind, $"{path}: kind (actual {actual.GetRawText()})");
        switch (expectedKind)
        {
            case JsonValueKind.Object:
                var expectedKeys = expected.EnumerateObject().Select(p => p.Name).ToArray();
                var actualKeys = actual.EnumerateObject().Select(p => p.Name).ToArray();
                CollectionAssert.AreEqual(
                    expectedKeys,
                    actualKeys,
                    $"{path}: keys/order: expected [{string.Join(", ", expectedKeys)}], actual [{string.Join(", ", actualKeys)}]");
                foreach (var property in expected.EnumerateObject())
                {
                    AssertShape(property.Value, actual.GetProperty(property.Name), path + "." + property.Name, property.Name);
                }

                break;
            case JsonValueKind.Array:
                Assert.IsGreaterThan(0, expected.GetArrayLength(), $"{path}: example array is empty");
                Assert.IsGreaterThan(0, actual.GetArrayLength(), $"{path}: actual array is empty, element shape unchecked");
                var template = expected[0];
                var i = 0;
                foreach (var item in actual.EnumerateArray())
                {
                    AssertShape(template, item, path + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", key: null);
                    i++;
                }

                break;
        }
    }

    private static JsonValueKind Kind(JsonElement e) => e.ValueKind == JsonValueKind.False ? JsonValueKind.True : e.ValueKind;
}
