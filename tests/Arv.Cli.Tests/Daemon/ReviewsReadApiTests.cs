using System.Net;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;

namespace Arv.Cli.Tests.Daemon;

/// <summary>GET endpoints of contracts/rest-api.md (task T015).</summary>
[TestClass]
public sealed class ReviewsReadApiTests
{
    private static readonly string[] ReviewKeys = ["id", "branch", "target_branch", "kind", "feature", "status", "created_at"];

    private static readonly string[] RoundKeys =
        ["number", "base_sha", "head_sha", "tree_hash", "summary", "verdict", "verdict_note", "created_at"];

    private static readonly string[] ThreadKeys =
        ["id", "review", "round", "file", "side", "line_start", "line_end", "type", "status", "is_lesson", "lesson", "comments"];

    private static readonly string[] CommentKeys = ["id", "thread", "round", "author", "body", "created_at"];

    private static readonly string[] FileKeys =
        ["path", "old_path", "status", "old_mode", "new_mode", "is_binary", "is_too_large", "added", "deleted", "hunks"];

    // ---- file (markdown preview) -----------------------------------------------------------------

    [TestMethod]
    public async Task File_OfRound_ReturnsTextWithKeys()
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync("/api/reviews/r_1/rounds/1/file?path=a.txt");

        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        AssertKeys(r.Root, ["review", "round", "path", "text"]);
        Assert.AreEqual("r_1", r.Root.GetProperty("review").GetString());
        Assert.AreEqual(1, r.Root.GetProperty("round").GetInt32());
        Assert.AreEqual("a.txt", r.Root.GetProperty("path").GetString());
        Assert.AreEqual("a\nb\nc\n", r.Root.GetProperty("text").GetString());
    }

    [TestMethod]
    [DataRow("/api/reviews/r_1/rounds/1/file", 400, "invalid_request")]
    [DataRow("/api/reviews/r_1/rounds/1/file?path=", 400, "invalid_request")]
    [DataRow("/api/reviews/r_1/rounds/1/file?path=a.txt&path=b.txt", 400, "invalid_request")]
    [DataRow("/api/reviews/r_1/rounds/1/file?path=..%2Fa.txt", 400, "invalid")]
    [DataRow("/api/reviews/r_1/rounds/1/file?path=missing.md", 404, "not_found")]
    [DataRow("/api/reviews/r_1/rounds/2/file?path=a.txt", 404, "not_found")]
    [DataRow("/api/reviews/r_9/rounds/1/file?path=a.txt", 404, "not_found")]
    public async Task File_BadRequests_MapToErrors(string url, int status, string code)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync(url);

        Assert.AreEqual(status, (int)r.Status);
        Assert.AreEqual(code, r.Root.GetProperty("error").GetProperty("code").GetString());
    }

    // ---- list ---------------------------------------------------------------------------------

    [TestMethod]
    public async Task List_EmptyStore_IsEmptyArray()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false);
        using var r = await d.GetAsync("/api/reviews");

        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
        Assert.AreEqual("""{"reviews":[]}""", r.Body);
    }

    [TestMethod]
    public async Task List_SeveralReviews_ByIdDescending_WithLatestRoundAndOpenThreads()
    {
        await using var d = await TestDaemon.StartAsync();
        var r1 = ReviewId(1);
        var t1 = d.Service.CreateThread(Thread(r1, 1, 1, "first"));
        d.Service.CreateThread(Thread(r1, 1, 2, "second"));
        d.Service.SetThreadStatus(t1.Thread.Id, ThreadStatus.Resolved);
        d.Repo.WriteFile("a.txt", "a\nb\nc\nd\n");
        d.Service.Submit("second round", target: null);
        d.Service.Close(r1);

        d.Repo.WriteFile("b.txt", "x\n");
        var second = d.Service.Submit("new review", target: null);
        Assert.IsTrue(second.CreatedReview);
        d.Service.CreateThread(Thread(second.Review, 1, 1, "on r_2"));

        using var r = await d.GetAsync("/api/reviews");
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        var reviews = r.Root.GetProperty("reviews");
        Assert.AreEqual(2, reviews.GetArrayLength());

        var newest = reviews[0];
        AssertKeys(newest, ["review", "latest_round", "open_threads"]);
        AssertKeys(newest.GetProperty("review"), ReviewKeys);
        AssertKeys(newest.GetProperty("latest_round"), ["number", "verdict", "summary", "created_at"]);
        Assert.AreEqual("r_2", newest.GetProperty("review").GetProperty("id").GetString());
        Assert.AreEqual("open", newest.GetProperty("review").GetProperty("status").GetString());
        Assert.AreEqual(JsonValueKind.Null, newest.GetProperty("review").GetProperty("feature").ValueKind);
        Assert.AreEqual(1, newest.GetProperty("latest_round").GetProperty("number").GetInt32());
        Assert.AreEqual("pending", newest.GetProperty("latest_round").GetProperty("verdict").GetString());
        Assert.AreEqual("new review", newest.GetProperty("latest_round").GetProperty("summary").GetString());
        Assert.AreEqual(1, newest.GetProperty("open_threads").GetInt32());

        var oldest = reviews[1];
        Assert.AreEqual("r_1", oldest.GetProperty("review").GetProperty("id").GetString());
        Assert.AreEqual("closed", oldest.GetProperty("review").GetProperty("status").GetString());
        Assert.AreEqual("feature", oldest.GetProperty("review").GetProperty("branch").GetString());
        Assert.AreEqual("main", oldest.GetProperty("review").GetProperty("target_branch").GetString());
        Assert.AreEqual("code", oldest.GetProperty("review").GetProperty("kind").GetString());
        Assert.AreEqual(2, oldest.GetProperty("latest_round").GetProperty("number").GetInt32());
        Assert.AreEqual("second round", oldest.GetProperty("latest_round").GetProperty("summary").GetString());
        Assert.AreEqual(1, oldest.GetProperty("open_threads").GetInt32());
    }

    // ---- state --------------------------------------------------------------------------------

    [TestMethod]
    public async Task State_HasRoundsAndAllThreadsWithCommentsById()
    {
        await using var d = await TestDaemon.StartAsync();
        var r1 = ReviewId(1);
        var open = d.Service.CreateThread(Thread(r1, 1, 1, "first body"));
        var resolved = d.Service.CreateThread(Thread(r1, 1, 2, "second body"));
        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        d.Service.Submit("round two", target: null);
        d.Service.AddComment(open.Thread.Id, Author.Agent, "agent reply");
        d.Service.AddComment(open.Thread.Id, Author.Human, "human again");
        d.Service.SetThreadStatus(resolved.Thread.Id, ThreadStatus.Resolved);

        using var r = await d.GetAsync("/api/reviews/r_1");
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        AssertKeys(r.Root, ["review", "rounds", "threads"]);

        var review = r.Root.GetProperty("review");
        AssertKeys(review, ReviewKeys);
        Assert.AreEqual("r_1", review.GetProperty("id").GetString());
        Assert.AreEqual(JsonValueKind.Null, review.GetProperty("feature").ValueKind);

        var rounds = r.Root.GetProperty("rounds");
        Assert.AreEqual(2, rounds.GetArrayLength());
        for (var i = 0; i < 2; i++)
        {
            AssertKeys(rounds[i], RoundKeys);
            Assert.AreEqual(i + 1, rounds[i].GetProperty("number").GetInt32());
            Assert.AreEqual("pending", rounds[i].GetProperty("verdict").GetString());
            Assert.AreEqual(JsonValueKind.Null, rounds[i].GetProperty("verdict_note").ValueKind);
            Assert.AreEqual(40, rounds[i].GetProperty("tree_hash").GetString()!.Length);
        }

        Assert.AreEqual("first", rounds[0].GetProperty("summary").GetString());
        Assert.AreEqual("round two", rounds[1].GetProperty("summary").GetString());

        var threads = r.Root.GetProperty("threads");
        Assert.AreEqual(2, threads.GetArrayLength());
        var t0 = threads[0];
        AssertKeys(t0, ThreadKeys);
        Assert.AreEqual(open.Thread.Id.Format(), t0.GetProperty("id").GetString());
        Assert.AreEqual("r_1", t0.GetProperty("review").GetString());
        Assert.AreEqual(1, t0.GetProperty("round").GetInt32());
        Assert.AreEqual("a.txt", t0.GetProperty("file").GetString());
        Assert.AreEqual("new", t0.GetProperty("side").GetString());
        Assert.AreEqual(1, t0.GetProperty("line_start").GetInt32());
        Assert.AreEqual(1, t0.GetProperty("line_end").GetInt32());
        Assert.AreEqual("blocking", t0.GetProperty("type").GetString());
        Assert.AreEqual("open", t0.GetProperty("status").GetString());
        Assert.IsFalse(t0.GetProperty("is_lesson").GetBoolean());

        var comments = t0.GetProperty("comments");
        Assert.AreEqual(3, comments.GetArrayLength());
        long previous = 0;
        string[] bodies = ["first body", "agent reply", "human again"];
        string[] authors = ["human", "agent", "human"];
        int[] commentRounds = [1, 2, 2];
        for (var i = 0; i < 3; i++)
        {
            var c = comments[i];
            AssertKeys(c, CommentKeys);
            var id = c.GetProperty("id").GetInt64();
            Assert.IsGreaterThan(previous, id);
            previous = id;
            Assert.AreEqual(open.Thread.Id.Format(), c.GetProperty("thread").GetString());
            Assert.AreEqual(bodies[i], c.GetProperty("body").GetString());
            Assert.AreEqual(authors[i], c.GetProperty("author").GetString());
            Assert.AreEqual(commentRounds[i], c.GetProperty("round").GetInt32());
        }

        var t1 = threads[1];
        Assert.AreEqual(resolved.Thread.Id.Format(), t1.GetProperty("id").GetString());
        Assert.AreEqual("resolved", t1.GetProperty("status").GetString());
        Assert.AreEqual(1, t1.GetProperty("comments").GetArrayLength());
    }

    // ---- round diff ---------------------------------------------------------------------------

    [TestMethod]
    public async Task RoundDiff_AddedFile_LinesAndNumbers()
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync("/api/reviews/r_1/rounds/1/diff");

        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        AssertKeys(r.Root, ["review", "from", "to", "files"]);
        Assert.AreEqual("r_1", r.Root.GetProperty("review").GetString());
        Assert.AreEqual(JsonValueKind.Null, r.Root.GetProperty("from").ValueKind);
        Assert.AreEqual(1, r.Root.GetProperty("to").GetInt32());

        var files = r.Root.GetProperty("files");
        Assert.AreEqual(1, files.GetArrayLength());
        var f = files[0];
        AssertKeys(f, FileKeys);
        Assert.AreEqual("a.txt", f.GetProperty("path").GetString());
        Assert.AreEqual(JsonValueKind.Null, f.GetProperty("old_path").ValueKind);
        Assert.AreEqual("added", f.GetProperty("status").GetString());
        Assert.AreEqual(JsonValueKind.Null, f.GetProperty("old_mode").ValueKind);
        Assert.AreEqual("100644", f.GetProperty("new_mode").GetString());
        Assert.IsFalse(f.GetProperty("is_binary").GetBoolean());
        Assert.IsFalse(f.GetProperty("is_too_large").GetBoolean());
        Assert.AreEqual(3, f.GetProperty("added").GetInt32());
        Assert.AreEqual(0, f.GetProperty("deleted").GetInt32());

        var hunks = f.GetProperty("hunks");
        Assert.AreEqual(1, hunks.GetArrayLength());
        var h = hunks[0];
        AssertKeys(h, ["old_start", "old_count", "new_start", "new_count", "header", "lines"]);
        Assert.AreEqual(1, h.GetProperty("new_start").GetInt32());
        Assert.AreEqual(3, h.GetProperty("new_count").GetInt32());
        Assert.AreEqual(0, h.GetProperty("old_count").GetInt32());
        var lines = h.GetProperty("lines");
        Assert.AreEqual(3, lines.GetArrayLength());
        string[] texts = ["a", "b", "c"];
        for (var i = 0; i < 3; i++)
        {
            var l = lines[i];
            AssertKeys(l, ["kind", "old_line", "new_line", "text", "no_newline_at_end"]);
            Assert.AreEqual("added", l.GetProperty("kind").GetString());
            Assert.AreEqual(JsonValueKind.Null, l.GetProperty("old_line").ValueKind);
            Assert.AreEqual(i + 1, l.GetProperty("new_line").GetInt32());
            Assert.AreEqual(texts[i], l.GetProperty("text").GetString());
            Assert.IsFalse(l.GetProperty("no_newline_at_end").GetBoolean());
        }
    }

    [TestMethod]
    public async Task RoundDiff_ModifiedDeletedRenamedAndBinary()
    {
        const string longText = "line one\nline two\nline three\nline four\nline five\nline six\n";
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false, prepare: repo =>
        {
            // Files on the target branch, so the round diff can modify, delete and rename them.
            repo.WriteFile("keep.txt", "k1\nk2\nk3\n");
            repo.WriteFile("gone.txt", "bye\n");
            repo.WriteFile("old-name.txt", longText);
            repo.Commit("base files");
            repo.RunGit("branch", "-f", "main", "HEAD");
        });

        d.Repo.WriteFile("keep.txt", "k1\nK2\nk3\n");
        File.Delete(d.Repo.PathOf("gone.txt"));
        File.Move(d.Repo.PathOf("old-name.txt"), d.Repo.PathOf("new-name.txt"));
        File.WriteAllBytes(d.Repo.PathOf("blob.bin"), [0x00, 0x01, 0x02, 0xFF, 0x00, 0x10]);
        var submitted = d.Service.Submit("mixed", target: null);
        Assert.AreEqual(1, submitted.Round);

        using var r = await d.GetAsync("/api/reviews/r_1/rounds/1/diff");
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        var files = r.Root.GetProperty("files").EnumerateArray().ToDictionary(
            f => f.GetProperty("path").GetString()!, f => f, StringComparer.Ordinal);
        Assert.HasCount(4, files);

        var modified = files["keep.txt"];
        Assert.AreEqual("modified", modified.GetProperty("status").GetString());
        Assert.AreEqual("100644", modified.GetProperty("old_mode").GetString());
        Assert.AreEqual("100644", modified.GetProperty("new_mode").GetString());
        Assert.AreEqual(1, modified.GetProperty("added").GetInt32());
        Assert.AreEqual(1, modified.GetProperty("deleted").GetInt32());
        var lines = modified.GetProperty("hunks")[0].GetProperty("lines");
        var deletedLine = lines.EnumerateArray().Single(l => l.GetProperty("kind").GetString() == "deleted");
        Assert.AreEqual("k2", deletedLine.GetProperty("text").GetString());
        Assert.AreEqual(2, deletedLine.GetProperty("old_line").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, deletedLine.GetProperty("new_line").ValueKind);
        var addedLine = lines.EnumerateArray().Single(l => l.GetProperty("kind").GetString() == "added");
        Assert.AreEqual("K2", addedLine.GetProperty("text").GetString());
        Assert.AreEqual(2, addedLine.GetProperty("new_line").GetInt32());
        var context = lines.EnumerateArray().First(l => l.GetProperty("kind").GetString() == "context");
        Assert.AreEqual(1, context.GetProperty("old_line").GetInt32());
        Assert.AreEqual(1, context.GetProperty("new_line").GetInt32());

        var deleted = files["gone.txt"];
        Assert.AreEqual("deleted", deleted.GetProperty("status").GetString());
        Assert.AreEqual("100644", deleted.GetProperty("old_mode").GetString());
        Assert.AreEqual(JsonValueKind.Null, deleted.GetProperty("new_mode").ValueKind);
        Assert.AreEqual(1, deleted.GetProperty("deleted").GetInt32());

        var renamed = files["new-name.txt"];
        Assert.AreEqual("renamed", renamed.GetProperty("status").GetString());
        Assert.AreEqual("old-name.txt", renamed.GetProperty("old_path").GetString());
        Assert.AreEqual(0, renamed.GetProperty("hunks").GetArrayLength());

        var binary = files["blob.bin"];
        Assert.AreEqual("added", binary.GetProperty("status").GetString());
        Assert.IsTrue(binary.GetProperty("is_binary").GetBoolean());
        Assert.AreEqual(0, binary.GetProperty("hunks").GetArrayLength());
    }

    // ---- interdiff ----------------------------------------------------------------------------

    [TestMethod]
    public async Task Interdiff_BothOrders_AndEqualRounds()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        d.Service.Submit("second", target: null);

        using (var forward = await d.GetAsync("/api/reviews/r_1/diff?from=1&to=2"))
        {
            Assert.AreEqual(HttpStatusCode.OK, forward.Status);
            Assert.AreEqual(1, forward.Root.GetProperty("from").GetInt32());
            Assert.AreEqual(2, forward.Root.GetProperty("to").GetInt32());
            var f = forward.Root.GetProperty("files")[0];
            Assert.AreEqual("a.txt", f.GetProperty("path").GetString());
            Assert.AreEqual("modified", f.GetProperty("status").GetString());
            CollectionAssert.AreEqual(new[] { "b" }, TextsOf(f, "deleted"));
            CollectionAssert.AreEqual(new[] { "B" }, TextsOf(f, "added"));
        }

        using (var backward = await d.GetAsync("/api/reviews/r_1/diff?from=2&to=1"))
        {
            Assert.AreEqual(HttpStatusCode.OK, backward.Status);
            Assert.AreEqual(2, backward.Root.GetProperty("from").GetInt32());
            Assert.AreEqual(1, backward.Root.GetProperty("to").GetInt32());
            var f = backward.Root.GetProperty("files")[0];
            CollectionAssert.AreEqual(new[] { "B" }, TextsOf(f, "deleted"));
            CollectionAssert.AreEqual(new[] { "b" }, TextsOf(f, "added"));
        }

        using var same = await d.GetAsync("/api/reviews/r_1/diff?to=2&from=2");
        Assert.AreEqual(HttpStatusCode.OK, same.Status);
        Assert.AreEqual("""{"review":"r_1","from":2,"to":2,"files":[]}""", same.Body);
    }

    // ---- errors -------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("/api/reviews/r12")]
    [DataRow("/api/reviews/r_0")]
    [DataRow("/api/reviews/r_01")]
    [DataRow("/api/reviews/r12/rounds/1/diff")]
    [DataRow("/api/reviews/r12/rounds/abc/diff")]
    [DataRow("/api/reviews/r_0/diff?from=1&to=1")]
    [DataRow("/api/reviews/r12/diff")]
    [DataRow("/api/reviews/r_1/rounds/abc/diff")]
    [DataRow("/api/reviews/r_1/rounds/0/diff")]
    [DataRow("/api/reviews/r_1/rounds/01/diff")]
    public async Task BadIdOrRound_IsInvalidId(string path)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync(path);
        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status);
        Assert.AreEqual("invalid_id", r.ErrorCode);
    }

    [TestMethod]
    [DataRow("/api/reviews/r_99")]
    [DataRow("/api/reviews/r_99/rounds/1/diff")]
    [DataRow("/api/reviews/r_99/diff?from=1&to=1")]
    [DataRow("/api/reviews/r_1/rounds/9/diff")]
    [DataRow("/api/reviews/r_1/diff?from=1&to=9")]
    [DataRow("/api/reviews/r_1/diff?from=9&to=9")]
    public async Task UnknownReviewOrRound_IsNotFound(string path)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync(path);
        Assert.AreEqual(HttpStatusCode.NotFound, r.Status);
        Assert.AreEqual("not_found", r.ErrorCode);
        Assert.IsFalse(string.IsNullOrEmpty(r.Root.GetProperty("error").GetProperty("message").GetString()));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("?to=1")]
    [DataRow("?from=1")]
    [DataRow("?from=abc&to=1")]
    [DataRow("?from=0&to=1")]
    [DataRow("?from=-1&to=1")]
    [DataRow("?from=01&to=1")]
    [DataRow("?from=&to=1")]
    [DataRow("?from=1&from=2&to=1")]
    [DataRow("?from=1&to=1&to=1")]
    public async Task Interdiff_BadQuery_IsInvalidRequest(string query)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.GetAsync("/api/reviews/r_1/diff" + query);
        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status);
        Assert.AreEqual("invalid_request", r.ErrorCode);
    }

    [TestMethod]
    public async Task DeletedSnapshot_IsNotFound()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        d.Service.Submit("second", target: null);

        var refs = d.Repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.IsNotEmpty(refs);
        foreach (var name in refs)
        {
            d.Repo.RunGit("update-ref", "-d", name);
        }

        // Without a ref the snapshot objects are unreachable; prune them so they are really gone.
        d.Repo.RunGit("reflog", "expire", "--expire=now", "--all");
        d.Repo.RunGit("gc", "--quiet", "--prune=now");

        foreach (var path in new[] { "/api/reviews/r_1/rounds/1/diff", "/api/reviews/r_1/diff?from=1&to=2" })
        {
            using var r = await d.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.NotFound, r.Status, path);
            Assert.AreEqual("not_found", r.ErrorCode, path);
        }

        // The review itself is still readable from the database.
        using var state = await d.GetAsync("/api/reviews/r_1");
        Assert.AreEqual(HttpStatusCode.OK, state.Status);
    }

    // ---- HEAD and read-only -------------------------------------------------------------------

    [TestMethod]
    [DataRow("/api/reviews")]
    [DataRow("/api/reviews/r_1")]
    [DataRow("/api/reviews/r_1/rounds/1/diff")]
    [DataRow("/api/reviews/r_1/diff?from=1&to=1")]
    public async Task Head_OnGetRoute_IsOkWithoutBody(string path)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        Assert.AreEqual(HttpStatusCode.OK, r.Status);
        Assert.AreEqual(string.Empty, r.Body);
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
    }

    [TestMethod]
    public async Task Reading_ChangesNothing()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Service.CreateThread(Thread(ReviewId(1), 1, 1, "body"));
        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        d.Service.Submit("second", target: null);
        d.Repo.WriteFile("dirty.txt", "uncommitted\n");

        var before = d.Repo.Snapshot();
        using (var listBefore = await d.GetAsync("/api/reviews/r_1"))
        {
            foreach (var path in new[]
            {
                "/api/reviews", "/api/reviews/r_1", "/api/reviews/r_1/rounds/1/diff", "/api/reviews/r_1/rounds/2/diff",
                "/api/reviews/r_1/diff?from=1&to=2", "/api/reviews/r_1/diff?from=2&to=1", "/api/reviews/r_99",
            })
            {
                using var r = await d.GetAsync(path);
            }

            using var listAfter = await d.GetAsync("/api/reviews/r_1");
            Assert.AreEqual(listBefore.Body, listAfter.Body);
        }

        Assert.AreEqual(before, d.Repo.Snapshot());
    }

    // ---- helpers ------------------------------------------------------------------------------

    private static ReviewId ReviewId(int n) =>
        Core.Reviews.ReviewId.TryParse("r_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), out var id)
            ? id
            : throw new InvalidOperationException();

    private static NewThread Thread(ReviewId review, int round, int line, string body) =>
        new(review, round, "a.txt", Side.New, line, line, ThreadType.Blocking, body, Author.Human);

    private static string[] TextsOf(JsonElement file, string kind) =>
        file.GetProperty("hunks").EnumerateArray()
            .SelectMany(h => h.GetProperty("lines").EnumerateArray())
            .Where(l => string.Equals(l.GetProperty("kind").GetString(), kind, StringComparison.Ordinal))
            .Select(l => l.GetProperty("text").GetString()!)
            .ToArray();

    private static void AssertKeys(JsonElement obj, string[] expected)
    {
        var actual = obj.EnumerateObject().Select(p => p.Name).ToArray();
        CollectionAssert.AreEqual(expected, actual, "keys: " + string.Join(",", actual));
    }
}
