using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests;

/// <summary>
/// T025 (004, FR-037, SC-001): the full review cycle through a real <c>arv serve</c>, driven by exactly
/// the REST requests the UI sends (specs/004-review-ui/contracts/ui-routes.md "Запити за діями"),
/// with the agent side through the real <c>arv</c> apphost.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ReviewUiCycleTests
{
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(5);

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    public async Task FullCycle_TwoRounds_ThroughUiRequests_ReachesApproval()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("a.txt", "one\ntwo\nthree\nfour\n");
        repo.WriteFile("gone.txt", "x\ny\n");
        repo.Commit("base");
        repo.SwitchNewBranch("feature/x");
        repo.WriteFile("a.txt", "one\nTWO\nthree\nfour\nfive\n");
        File.Delete(repo.PathOf("gone.txt"));
        repo.WriteFile("b.txt", "b1\nb2\nb3\n");
        repo.Commit("feature work");

        var submit1 = RunArv(repo, "submit", "-m", "first");
        Assert.AreEqual(0, submit1.ExitCode, submit1.Stderr);
        StringAssert.StartsWith(Lf(submit1.Stdout), "review: r_1\nround: 1\n");

        var port = ServeProcess.FreePort();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));
        using var http = NewClient(serve);
        var origin = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);

        // Open the list.
        using (var list = await GetJsonAsync(http, "/api/reviews"))
        {
            var reviews = list.RootElement.GetProperty("reviews");
            Assert.AreEqual(1, reviews.GetArrayLength());
            var summary = reviews[0];
            Assert.AreEqual("r_1", summary.GetProperty("review").GetProperty("id").GetString());
            Assert.AreEqual("feature/x", summary.GetProperty("review").GetProperty("branch").GetString());
            Assert.AreEqual("main", summary.GetProperty("review").GetProperty("target_branch").GetString());
            Assert.AreEqual(1, summary.GetProperty("latest_round").GetProperty("number").GetInt32());
            Assert.AreEqual("pending", summary.GetProperty("latest_round").GetProperty("verdict").GetString());
        }

        // Open the review: state, then the latest round's diff.
        using (var state = await GetJsonAsync(http, "/api/reviews/r_1"))
        {
            Assert.AreEqual(1, state.RootElement.GetProperty("rounds").GetArrayLength());
            Assert.AreEqual(0, state.RootElement.GetProperty("threads").GetArrayLength());
        }

        using (var diff = await GetJsonAsync(http, "/api/reviews/r_1/rounds/1/diff"))
        {
            var root = diff.RootElement;
            Assert.AreEqual(JsonValueKind.Null, root.GetProperty("from").ValueKind);
            Assert.AreEqual(1, root.GetProperty("to").GetInt32());
            var files = Files(root);
            CollectionAssert.AreEquivalent(new[] { "a.txt", "b.txt", "gone.txt" }, files.Keys.ToArray());
            Assert.AreEqual("modified", files["a.txt"].GetProperty("status").GetString());
            Assert.AreEqual("added", files["b.txt"].GetProperty("status").GetString());
            Assert.AreEqual("deleted", files["gone.txt"].GetProperty("status").GetString());

            var lines = files["a.txt"].GetProperty("hunks").EnumerateArray()
                .SelectMany(h => h.GetProperty("lines").EnumerateArray())
                .ToList();
            Assert.IsTrue(
                lines.Any(l => l.GetProperty("kind").GetString() == "deleted"
                    && l.GetProperty("old_line").GetInt32() == 2
                    && l.GetProperty("text").GetString() == "two"),
                "a.txt must show old line 2 'two' as deleted");
            Assert.IsTrue(
                lines.Any(l => l.GetProperty("kind").GetString() == "added"
                    && l.GetProperty("new_line").GetInt32() == 2
                    && l.GetProperty("text").GetString() == "TWO"),
                "a.txt must show new line 2 'TWO' as added");
        }

        // Three new threads on round 1: blocking (new side), question on a range (new side), nit on a deleted line (old side).
        var t1 = await CreateThreadAsync(http, origin, 1, "a.txt", "new", 2, 2, "blocking", "Why upper case?");
        var t2 = await CreateThreadAsync(http, origin, 1, "b.txt", "new", 1, 3, "question", "Is b.txt needed?");
        var t3 = await CreateThreadAsync(http, origin, 1, "a.txt", "old", 2, 2, "nit", "Old wording was fine");
        CollectionAssert.AreEqual(new[] { "t1", "t2", "t3" }, new[] { t1, t2, t3 });

        // Verdict with a note → the agent sees it through arv wait / show (exit 2).
        const string Note = "Please split the change";
        using (var verdict = await SendJsonAsync(http, HttpMethod.Post, origin, "/api/reviews/r_1/rounds/1/verdict", "{\"verdict\":\"changes_requested\",\"note\":\"" + Note + "\"}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, verdict.Status, verdict.Body);
            using var doc = JsonDocument.Parse(verdict.Body);
            var round = doc.RootElement.GetProperty("rounds")[0];
            Assert.AreEqual("changes_requested", round.GetProperty("verdict").GetString());
            Assert.AreEqual(Note, round.GetProperty("verdict_note").GetString());
        }

        var wait1 = RunArv(repo, "wait", "--timeout", "0");
        Assert.AreEqual(2, wait1.ExitCode, wait1.Stderr);
        var wait1Out = Lf(wait1.Stdout);
        StringAssert.Contains(wait1Out, "verdict: changes_requested\n");
        StringAssert.Contains(wait1Out, Note);
        StringAssert.Contains(wait1Out, "\n  t1,blocking,a.txt,2,open,");
        StringAssert.Contains(wait1Out, "\n  t2,question,b.txt,");
        StringAssert.Contains(wait1Out, "\n  t3,nit,a.txt,2,open,");
        var show1 = RunArv(repo, "show");
        Assert.AreEqual(2, show1.ExitCode, show1.Stderr);
        Assert.AreEqual(wait1Out, Lf(show1.Stdout));

        // Live updates: an SSE subscriber sees the comment written by the CLI process.
        using (var sseClient = NewClient(serve, Timeout.InfiniteTimeSpan))
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/events");
            using var response = await sseClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var events = new SseReader(reader);

            await events.WaitForAsync(e => e.Type == "ready", TimeSpan.FromSeconds(5), cts.Token);

            var reply = RunArv(repo, "reply", "t1", "-m", "Reverted, it was a typo", "--fixed");
            Assert.AreEqual(0, reply.ExitCode, reply.Stderr);
            StringAssert.Contains(Lf(reply.Stdout), "status: resolved\n");

            var created = await events.WaitForAsync(
                e => e.Type == "comment.created" && e.Data.Contains("\"thread\":\"t1\"", StringComparison.Ordinal),
                EventTimeout,
                cts.Token);
            using var data = JsonDocument.Parse(created.Data);
            Assert.AreEqual("r_1", data.RootElement.GetProperty("review").GetString());
            Assert.AreEqual("t1", data.RootElement.GetProperty("thread").GetString());
        }

        using (var state = await GetJsonAsync(http, "/api/reviews/r_1"))
        {
            var thread1 = state.RootElement.GetProperty("threads").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "t1");
            Assert.AreEqual("resolved", thread1.GetProperty("status").GetString());
            var comments = thread1.GetProperty("comments");
            Assert.AreEqual(2, comments.GetArrayLength());
            Assert.AreEqual("agent", comments[1].GetProperty("author").GetString());
        }

        // Round 2: only b.txt changes.
        repo.WriteFile("b.txt", "b1\nB2\nb3\n");
        repo.Commit("address review");
        var submit2 = RunArv(repo, "submit", "-m", "second");
        Assert.AreEqual(0, submit2.ExitCode, submit2.Stderr);
        StringAssert.StartsWith(Lf(submit2.Stdout), "review: r_1\nround: 2\n");

        using (var state = await GetJsonAsync(http, "/api/reviews/r_1"))
        {
            Assert.AreEqual(2, state.RootElement.GetProperty("rounds").GetArrayLength());
        }

        using (var interdiff = await GetJsonAsync(http, "/api/reviews/r_1/diff?from=1&to=2"))
        {
            var root = interdiff.RootElement;
            Assert.AreEqual(1, root.GetProperty("from").GetInt32());
            Assert.AreEqual(2, root.GetProperty("to").GetInt32());
            var files = Files(root);
            CollectionAssert.AreEqual(new[] { "b.txt" }, files.Keys.ToArray());
            Assert.AreEqual("modified", files["b.txt"].GetProperty("status").GetString());
        }

        // A thread on the new side of the interdiff: round = "to" of the interdiff.
        var t4 = await CreateThreadAsync(http, origin, 2, "b.txt", "new", 2, 2, "suggestion", "Lower case B2?");
        Assert.AreEqual("t4", t4);

        // Lesson and resolve.
        await PatchThreadAsync(http, origin, "t1", "{\"is_lesson\":true}", "resolved", isLesson: true);
        await PatchThreadAsync(http, origin, "t2", "{\"status\":\"resolved\"}", "resolved", isLesson: false);
        await PatchThreadAsync(http, origin, "t3", "{\"status\":\"resolved\"}", "resolved", isLesson: false);
        await PatchThreadAsync(http, origin, "t4", "{\"status\":\"resolved\",\"is_lesson\":true}", "resolved", isLesson: true);

        // Approve the latest round (empty note → null, as the UI sends it).
        using (var verdict = await SendJsonAsync(http, HttpMethod.Post, origin, "/api/reviews/r_1/rounds/2/verdict", "{\"verdict\":\"approved\",\"note\":null}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, verdict.Status, verdict.Body);
            using var doc = JsonDocument.Parse(verdict.Body);
            Assert.AreEqual("approved", doc.RootElement.GetProperty("review").GetProperty("status").GetString());
            Assert.AreEqual("approved", doc.RootElement.GetProperty("rounds")[1].GetProperty("verdict").GetString());
        }

        var show2 = RunArv(repo, "show");
        Assert.AreEqual(0, show2.ExitCode, show2.Stderr);
        StringAssert.Contains(Lf(show2.Stdout), "verdict: approved\n");

        var wait2 = RunArv(repo, "wait", "--timeout", "0");
        Assert.AreEqual(0, wait2.ExitCode, wait2.Stderr);
        // t1 and t4 are marked as lessons without proposals, so 007 lists them (specs/007-lessons contracts/cli.md).
        Assert.AreEqual(
            "review: r_1\nround: 2\nverdict: approved\nsummary: second\nthreads: []\n"
            + "lessons[2]{thread,file,lines,note,body}:\n  t1,a.txt,2,\"\",Why upper case?\n  t4,b.txt,2,\"\",Lower case B2?\n"
            + "next: \"Approved. Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then commit without changing files.\"\n",
            Lf(wait2.Stdout));
        Assert.AreEqual(Lf(show2.Stdout), Lf(wait2.Stdout));
    }

    private static HttpClient NewClient(ServeProcess serve, TimeSpan? timeout = null) =>
        new() { BaseAddress = new Uri(serve.Url), Timeout = timeout ?? TimeSpan.FromSeconds(30) };

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string path)
    {
        using var response = await http.GetAsync(new Uri(path, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, path + ": " + body);
        Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType, path);
        return JsonDocument.Parse(body);
    }

    /// <summary>A write as the UI sends it: same-origin <c>Origin</c> and <c>Content-Type: application/json</c>.</summary>
    private static async Task<Sent> SendJsonAsync(HttpClient http, HttpMethod method, string origin, string path, string json)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(json, new UTF8Encoding(false), "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Origin", origin);
        var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return new Sent(response.StatusCode, body, response);
    }

    private static async Task<string> CreateThreadAsync(
        HttpClient http, string origin, int round, string file, string side, int lineStart, int lineEnd, string type, string body)
    {
        var json = JsonSerializeObject(w =>
        {
            w.WriteNumber("round", round);
            w.WriteString("file", file);
            w.WriteString("side", side);
            w.WriteNumber("line_start", lineStart);
            w.WriteNumber("line_end", lineEnd);
            w.WriteString("type", type);
            w.WriteString("body", body);
        });
        using var sent = await SendJsonAsync(http, HttpMethod.Post, origin, "/api/reviews/r_1/threads", json);
        Assert.AreEqual(HttpStatusCode.Created, sent.Status, json + " → " + sent.Body);
        using var doc = JsonDocument.Parse(sent.Body);
        var t = doc.RootElement;
        Assert.AreEqual(round, t.GetProperty("round").GetInt32());
        Assert.AreEqual(side, t.GetProperty("side").GetString());
        Assert.AreEqual(lineStart, t.GetProperty("line_start").GetInt32());
        Assert.AreEqual(lineEnd, t.GetProperty("line_end").GetInt32());
        Assert.AreEqual(type, t.GetProperty("type").GetString());
        Assert.AreEqual("open", t.GetProperty("status").GetString());
        var comments = t.GetProperty("comments");
        Assert.AreEqual(1, comments.GetArrayLength());
        Assert.AreEqual("human", comments[0].GetProperty("author").GetString());
        Assert.AreEqual(body, comments[0].GetProperty("body").GetString());
        return t.GetProperty("id").GetString()!;
    }

    private static async Task PatchThreadAsync(HttpClient http, string origin, string thread, string json, string expectedStatus, bool isLesson)
    {
        using var sent = await SendJsonAsync(http, HttpMethod.Patch, origin, "/api/threads/" + thread, json);
        Assert.AreEqual(HttpStatusCode.OK, sent.Status, thread + " " + json + " → " + sent.Body);
        using var doc = JsonDocument.Parse(sent.Body);
        Assert.AreEqual(thread, doc.RootElement.GetProperty("id").GetString());
        Assert.AreEqual(expectedStatus, doc.RootElement.GetProperty("status").GetString());
        Assert.AreEqual(isLesson, doc.RootElement.GetProperty("is_lesson").GetBoolean());
    }

    private static Dictionary<string, JsonElement> Files(JsonElement diff) =>
        diff.GetProperty("files").EnumerateArray()
            .ToDictionary(f => f.GetProperty("path").GetString()!, f => f, StringComparer.Ordinal);

    private static string JsonSerializeObject(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            write(w);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private sealed class Sent(HttpStatusCode status, string body, IDisposable owner) : IDisposable
    {
        public HttpStatusCode Status { get; } = status;

        public string Body { get; } = body;

        public void Dispose() => owner.Dispose();
    }

    private sealed record SseEvent(string Type, string Data);

    /// <summary>Minimal text/event-stream frame reader (event + data lines, blank line ends a frame).</summary>
    private sealed class SseReader(StreamReader reader)
    {
        private readonly List<SseEvent> seen = [];

        public async Task<SseEvent> WaitForAsync(Func<SseEvent, bool> match, TimeSpan timeout, CancellationToken cancellationToken)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            try
            {
                while (true)
                {
                    var e = await NextAsync(cts.Token);
                    if (e is null)
                    {
                        Assert.Fail("event stream closed; seen: " + Seen());
                    }

                    if (match(e))
                    {
                        return e;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Assert.Fail($"no matching event within {timeout}; seen: {Seen()}");
                throw;
            }
        }

        private string Seen() => string.Join(" | ", seen.Select(e => e.Type + " " + e.Data));

        private async Task<SseEvent?> NextAsync(CancellationToken cancellationToken)
        {
            string? type = null;
            var data = new StringBuilder();
            while (true)
            {
                var line = await reader.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    return null;
                }

                if (line.Length == 0)
                {
                    if (type is not null || data.Length > 0)
                    {
                        var e = new SseEvent(type ?? "message", data.ToString());
                        seen.Add(e);
                        return e;
                    }

                    continue;
                }

                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    type = line["event:".Length..].Trim();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (data.Length > 0)
                    {
                        data.Append('\n');
                    }

                    data.Append(line["data:".Length..].TrimStart());
                }

                // retry:, comments (": ping") and unknown fields are ignored.
            }
        }
    }
}
