using System.Net;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;

namespace Arv.Cli.Tests.Daemon;

/// <summary>POST /api/reviews/{id}/threads, POST /api/threads/{id}/comments, PATCH /api/threads/{id} (T017).</summary>
[TestClass]
public sealed class ThreadsApiTests
{
    private const string ValidThread =
        """{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"Fix this."}""";

    private static readonly string[] ThreadKeys =
        ["id", "review", "round", "file", "side", "line_start", "line_end", "type", "status", "is_lesson", "lesson", "comments"];

    private static readonly string[] CommentKeys = ["id", "thread", "round", "author", "body", "created_at"];

    // ---- POST /api/reviews/{id}/threads --------------------------------------------------------

    [TestMethod]
    public async Task CreateThread_Returns201WithThreadAndLocation()
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.PostJsonAsync("/api/reviews/r_1/threads", ValidThread);

        Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
        var t = r.Root;
        AssertKeys(t, ThreadKeys);
        Assert.AreEqual("t1", t.GetProperty("id").GetString());
        Assert.AreEqual("/api/threads/t1", r.Message.Headers.Location?.OriginalString);
        Assert.AreEqual("r_1", t.GetProperty("review").GetString());
        Assert.AreEqual(1, t.GetProperty("round").GetInt32());
        Assert.AreEqual("a.txt", t.GetProperty("file").GetString());
        Assert.AreEqual("new", t.GetProperty("side").GetString());
        Assert.AreEqual(1, t.GetProperty("line_start").GetInt32());
        Assert.AreEqual(2, t.GetProperty("line_end").GetInt32());
        Assert.AreEqual("blocking", t.GetProperty("type").GetString());
        Assert.AreEqual("open", t.GetProperty("status").GetString());
        Assert.IsFalse(t.GetProperty("is_lesson").GetBoolean());

        var comments = t.GetProperty("comments");
        Assert.AreEqual(1, comments.GetArrayLength());
        var c = comments[0];
        AssertKeys(c, CommentKeys);
        Assert.AreEqual(JsonValueKind.Number, c.GetProperty("id").ValueKind);
        Assert.AreEqual("t1", c.GetProperty("thread").GetString());
        Assert.AreEqual(1, c.GetProperty("round").GetInt32());
        Assert.AreEqual("human", c.GetProperty("author").GetString());
        Assert.AreEqual("Fix this.", c.GetProperty("body").GetString());
        StringAssert.EndsWith(c.GetProperty("created_at").GetString(), "Z");

        var stored = d.Service.GetThread(new ThreadId(1));
        Assert.AreEqual(Author.Human, stored.Comments[0].Author);
    }

    [TestMethod]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x","author":"agent"}""", DisplayName = "author key")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x","extra":1}""", DisplayName = "unknown key")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking"}""", DisplayName = "missing body")]
    [DataRow("""{"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "missing round")]
    [DataRow("""{"round":1,"file":null,"side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "null file")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":null}""", DisplayName = "null body")]
    [DataRow("""{"round":null,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "null round")]
    [DataRow("""{"round":"1","file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "round as string")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1.5,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "fractional line")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocker","body":"x"}""", DisplayName = "unknown type")]
    [DataRow("""{"round":1,"file":"a.txt","side":"left","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "unknown side")]
    [DataRow("""{"round":1,"file":"a.txt","side":"NEW","line_start":1,"line_end":2,"type":"blocking","body":"x"}""", DisplayName = "side wrong case")]
    [DataRow("""{"round":1,""", DisplayName = "malformed JSON")]
    [DataRow("", DisplayName = "empty body")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("[]", DisplayName = "JSON array")]
    [DataRow("\"text\"", DisplayName = "JSON string")]
    public async Task CreateThread_BadBody_IsInvalidRequest(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.PostJsonAsync("/api/reviews/r_1/threads", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_request", r.ErrorCode);
        Assert.IsEmpty(d.Service.Get(new ReviewId(1)).Threads);
    }

    [TestMethod]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":3,"line_end":4,"type":"nit","body":"x"}""", DisplayName = "line_end beyond file")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":2,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "reversed range")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":0,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "line zero")]
    [DataRow("""{"round":1,"file":"nope.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "file not in diff")]
    [DataRow("""{"round":1,"file":"a.txt","side":"old","line_start":1,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "old side of an added file")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":""}""", DisplayName = "empty body")]
    [DataRow("""{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":"  \n\t "}""", DisplayName = "whitespace body")]
    public async Task CreateThread_CoreRule_IsInvalid(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.PostJsonAsync("/api/reviews/r_1/threads", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid", r.ErrorCode);
        Assert.IsEmpty(d.Service.Get(new ReviewId(1)).Threads);
    }

    [TestMethod]
    public async Task CreateThread_BinaryFile_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync(
            prepare: repo => File.WriteAllBytes(repo.PathOf("blob.bin"), [0x00, 0x01, 0x02, 0xFF, 0x00, 0x10, 0x0A]));
        Assert.IsTrue(d.Service.GetRoundDiff(new ReviewId(1), 1).Files.Single(f => f.Path == "blob.bin").IsBinary);

        using var r = await d.PostJsonAsync(
            "/api/reviews/r_1/threads",
            """{"round":1,"file":"blob.bin","side":"new","line_start":1,"line_end":1,"type":"nit","body":"x"}""");

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid", r.ErrorCode);
    }

    [TestMethod]
    [DataRow("/api/reviews/r_9/threads", ValidThread, DisplayName = "no review")]
    [DataRow("/api/reviews/r_1/threads",
        """{"round":2,"file":"a.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "no round")]
    [DataRow("/api/reviews/r_1/threads",
        """{"round":0,"file":"a.txt","side":"new","line_start":1,"line_end":1,"type":"nit","body":"x"}""", DisplayName = "round zero")]
    public async Task CreateThread_Missing_IsNotFound(string path, string body)
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.PostJsonAsync(path, body);

        Assert.AreEqual(HttpStatusCode.NotFound, r.Status, r.Body);
        Assert.AreEqual("not_found", r.ErrorCode);
    }

    [TestMethod]
    public async Task CreateThread_InvalidPathId_IsInvalidIdBeforeBody()
    {
        await using var d = await TestDaemon.StartAsync();
        using var r = await d.PostJsonAsync("/api/reviews/r1/threads", "not json");

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_id", r.ErrorCode);
    }

    [TestMethod]
    public async Task CreateThread_ClosedReview_IsConflict()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Service.Close(new ReviewId(1));

        using var r = await d.PostJsonAsync("/api/reviews/r_1/threads", ValidThread);

        Assert.AreEqual(HttpStatusCode.Conflict, r.Status, r.Body);
        Assert.AreEqual("conflict", r.ErrorCode);
    }

    // ---- POST /api/threads/{id}/comments -------------------------------------------------------

    [TestMethod]
    public async Task AddComment_Returns201WithHumanComment()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/comments", """{"body":"More detail."}""");

        Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
        var c = r.Root;
        AssertKeys(c, CommentKeys);
        Assert.AreEqual(thread.Format(), c.GetProperty("thread").GetString());
        Assert.AreEqual(1, c.GetProperty("round").GetInt32());
        Assert.AreEqual("human", c.GetProperty("author").GetString());
        Assert.AreEqual("More detail.", c.GetProperty("body").GetString());

        var stored = d.Service.GetThread(thread);
        Assert.HasCount(2, stored.Comments);
        Assert.AreEqual(c.GetProperty("id").GetInt64(), stored.Comments[1].Id);
        Assert.AreEqual(Author.Human, stored.Comments[1].Author);
    }

    [TestMethod]
    [DataRow("""{"body":"x","author":"agent"}""", DisplayName = "author key")]
    [DataRow("""{"body":"x","round":1}""", DisplayName = "unknown key")]
    [DataRow("{}", DisplayName = "missing body")]
    [DataRow("""{"body":null}""", DisplayName = "null body")]
    [DataRow("""{"body":5}""", DisplayName = "number body")]
    [DataRow("{", DisplayName = "malformed JSON")]
    [DataRow("", DisplayName = "empty body")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("""["x"]""", DisplayName = "JSON array")]
    public async Task AddComment_BadBody_IsInvalidRequest(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/comments", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_request", r.ErrorCode);
        Assert.HasCount(1, d.Service.GetThread(thread).Comments);
    }

    [TestMethod]
    [DataRow("""{"body":""}""")]
    [DataRow("""{"body":"   \n"}""")]
    public async Task AddComment_EmptyBody_IsInvalid(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/comments", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid", r.ErrorCode);
        Assert.HasCount(1, d.Service.GetThread(thread).Comments);
    }

    [TestMethod]
    public async Task AddComment_MissingThread_IsNotFound_AndBadIdIsInvalidId()
    {
        await using var d = await TestDaemon.StartAsync();

        using var missing = await d.PostJsonAsync("/api/threads/t42/comments", """{"body":"x"}""");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.Status, missing.Body);
        Assert.AreEqual("not_found", missing.ErrorCode);

        using var bad = await d.PostJsonAsync("/api/threads/t_1/comments", """{"body":"x"}""");
        Assert.AreEqual(HttpStatusCode.BadRequest, bad.Status, bad.Body);
        Assert.AreEqual("invalid_id", bad.ErrorCode);
    }

    [TestMethod]
    public async Task AddComment_ClosedReview_IsConflict()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);
        d.Service.Close(new ReviewId(1));

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/comments", """{"body":"x"}""");

        Assert.AreEqual(HttpStatusCode.Conflict, r.Status, r.Body);
        Assert.AreEqual("conflict", r.ErrorCode);
    }

    // ---- PATCH /api/threads/{id} ---------------------------------------------------------------

    [TestMethod]
    public async Task Patch_StatusAndLesson_BothApplied()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PatchJsonAsync($"/api/threads/{thread.Format()}", """{"status":"resolved","is_lesson":true}""");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        AssertKeys(r.Root, ThreadKeys);
        Assert.AreEqual("resolved", r.Root.GetProperty("status").GetString());
        Assert.IsTrue(r.Root.GetProperty("is_lesson").GetBoolean());
        Assert.AreEqual(1, r.Root.GetProperty("comments").GetArrayLength());
        Assert.AreEqual("agent", r.Root.GetProperty("comments")[0].GetProperty("author").GetString(), "thread created by the agent");

        var stored = d.Service.GetThread(thread).Thread;
        Assert.AreEqual(ThreadStatus.Resolved, stored.Status);
        Assert.IsTrue(stored.IsLesson);
    }

    [TestMethod]
    public async Task Patch_SingleKeys_ApplyIndependently()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);
        var path = $"/api/threads/{thread.Format()}";

        using (var r = await d.PatchJsonAsync(path, """{"is_lesson":true}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("open", r.Root.GetProperty("status").GetString());
            Assert.IsTrue(r.Root.GetProperty("is_lesson").GetBoolean());
        }

        using (var r = await d.PatchJsonAsync(path, """{"status":"resolved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("resolved", r.Root.GetProperty("status").GetString());
            Assert.IsTrue(r.Root.GetProperty("is_lesson").GetBoolean());
        }

        using (var r = await d.PatchJsonAsync(path, """{"status":"open","is_lesson":false}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("open", r.Root.GetProperty("status").GetString());
            Assert.IsFalse(r.Root.GetProperty("is_lesson").GetBoolean());
        }
    }

    [TestMethod]
    [DataRow("{}", DisplayName = "empty object")]
    [DataRow("""{"status":null}""", DisplayName = "null status")]
    [DataRow("""{"is_lesson":null}""", DisplayName = "null is_lesson")]
    [DataRow("""{"status":"closed"}""", DisplayName = "unknown status")]
    [DataRow("""{"status":1}""", DisplayName = "number status")]
    [DataRow("""{"is_lesson":"true"}""", DisplayName = "string is_lesson")]
    [DataRow("""{"is_lesson":1}""", DisplayName = "number is_lesson")]
    [DataRow("""{"status":"resolved","author":"human"}""", DisplayName = "author key")]
    [DataRow("""{"is_lesson":true,"type":"nit"}""", DisplayName = "unknown key")]
    [DataRow("""{"status":"resolved","status":"open"}""", DisplayName = "duplicate key")]
    [DataRow("""{"status":"resolved","is_lesson":tru}""", DisplayName = "malformed JSON")]
    [DataRow("", DisplayName = "empty body")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("""[{"status":"resolved"}]""", DisplayName = "JSON array")]
    public async Task Patch_BadBody_IsInvalidRequest_AndWritesNothing(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PatchJsonAsync($"/api/threads/{thread.Format()}", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_request", r.ErrorCode);
        var stored = d.Service.GetThread(thread).Thread;
        Assert.AreEqual(ThreadStatus.Open, stored.Status);
        Assert.IsFalse(stored.IsLesson);
    }

    [TestMethod]
    [DataRow("""{"status":"bogus","is_lesson":true}""")]
    [DataRow("""{"is_lesson":true,"status":"bogus"}""")]
    public async Task Patch_InvalidStatusWithValidLesson_WritesNothing(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PatchJsonAsync($"/api/threads/{thread.Format()}", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_request", r.ErrorCode);
        Assert.IsFalse(d.Service.GetThread(thread).Thread.IsLesson);
    }

    [TestMethod]
    public async Task Patch_EmptyObject_MessageNamesBothKeys()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);

        using var r = await d.PatchJsonAsync($"/api/threads/{thread.Format()}", "{}");

        Assert.AreEqual("invalid_request", r.ErrorCode);
        Assert.AreEqual(
            "at least one of 'status', 'is_lesson' is required.",
            r.Root.GetProperty("error").GetProperty("message").GetString());
    }

    [TestMethod]
    public async Task Patch_MissingThread_IsNotFound_AndBadIdIsInvalidId()
    {
        await using var d = await TestDaemon.StartAsync();

        using var missing = await d.PatchJsonAsync("/api/threads/t5", """{"status":"resolved"}""");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.Status, missing.Body);
        Assert.AreEqual("not_found", missing.ErrorCode);

        using var bad = await d.PatchJsonAsync("/api/threads/t01", "garbage");
        Assert.AreEqual(HttpStatusCode.BadRequest, bad.Status, bad.Body);
        Assert.AreEqual("invalid_id", bad.ErrorCode);
    }

    [TestMethod]
    [DataRow("""{"status":"resolved"}""")]
    [DataRow("""{"is_lesson":true}""")]
    public async Task Patch_ClosedReview_IsConflict(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = CreateThread(d);
        d.Service.Close(new ReviewId(1));

        using var r = await d.PatchJsonAsync($"/api/threads/{thread.Format()}", body);

        Assert.AreEqual(HttpStatusCode.Conflict, r.Status, r.Body);
        Assert.AreEqual("conflict", r.ErrorCode);
        var stored = d.Service.GetThread(thread).Thread;
        Assert.AreEqual(ThreadStatus.Open, stored.Status);
        Assert.IsFalse(stored.IsLesson);
    }

    // ---- helpers -------------------------------------------------------------------------------

    private static ThreadId CreateThread(TestDaemon d) =>
        d.Service.CreateThread(new NewThread(
            new ReviewId(1), 1, "a.txt", Side.New, 1, 1, ThreadType.Question, "Why?", Author.Agent)).Thread.Id;

    internal static void AssertKeys(JsonElement obj, string[] expected)
    {
        var actual = obj.EnumerateObject().Select(p => p.Name).ToArray();
        CollectionAssert.AreEqual(expected, actual, "keys: " + string.Join(", ", actual));
    }
}
