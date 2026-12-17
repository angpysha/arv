using System.Net;
using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Lessons;
using Arv.Core.Reviews;

namespace Arv.Cli.Tests.Daemon;

/// <summary>
/// T019: <c>POST /api/threads/{t}/lesson/approve|reject</c>, <c>Thread.lesson</c> and the <c>lesson.updated</c> event
/// (specs/007-lessons/contracts/rest-api.md). No timing asserts: the event only has to arrive (hang cap).
/// </summary>
[TestClass]
public sealed class LessonsApiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static readonly string[] LessonKeys =
        ["kind", "status", "author", "round", "title", "body", "repeats", "lesson", "note", "created_at", "decided_at"];

    /// <summary>A marked thread t1 on <c>a.txt</c> of r_1, optionally with a pending proposal by the agent.</summary>
    private static ThreadId MarkedThread(TestDaemon d, string? title = "Compare strings ordinally", string body = "Pass Ordinal.")
    {
        var thread = d.Service.CreateThread(
            new NewThread(new ReviewId(1), 1, "a.txt", Side.New, 1, 2, ThreadType.Blocking, "fix", Author.Human)).Thread.Id;
        d.Service.SetLesson(thread, true);
        if (title is not null)
        {
            new LessonService(d.Opened.Info, d.Opened.Store).Propose(thread, Author.Agent, title, body);
        }

        return thread;
    }

    private static string LessonFile(TestDaemon d, string id) => d.Repo.PathOf(".arv/lessons/" + id + ".md");

    private static void AssertKeys(JsonElement obj, string[] expected) =>
        CollectionAssert.AreEqual(expected, obj.EnumerateObject().Select(p => p.Name).ToArray());

    private static void AssertError(ApiResponse r, HttpStatusCode status, string code)
    {
        Assert.AreEqual(status, r.Status, r.Body);
        Assert.AreEqual(code, r.ErrorCode, r.Body);
    }

    // ---- approve ----------------------------------------------------------------------------

    [TestMethod]
    public async Task Approve_AsProposed_WritesFile_AndReturnsThreadWithLesson()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        Assert.AreEqual("t1", r.Root.GetProperty("id").GetString());
        var lesson = r.Root.GetProperty("lesson");
        AssertKeys(lesson, LessonKeys);
        Assert.AreEqual("new", lesson.GetProperty("kind").GetString());
        Assert.AreEqual("approved", lesson.GetProperty("status").GetString());
        Assert.AreEqual("agent", lesson.GetProperty("author").GetString());
        Assert.AreEqual(1, lesson.GetProperty("round").GetInt32());
        Assert.AreEqual("Compare strings ordinally", lesson.GetProperty("title").GetString());
        Assert.AreEqual("Pass Ordinal.", lesson.GetProperty("body").GetString());
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("repeats").ValueKind);
        Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("lesson").GetString());
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("note").ValueKind);
        StringAssert.EndsWith(lesson.GetProperty("decided_at").GetString(), "Z");
        StringAssert.Contains(File.ReadAllText(LessonFile(d, "compare-strings-ordinally")), "title: Compare strings ordinally\n");
    }

    [TestMethod]
    public async Task Approve_WithEdit_ShowsAndWritesTheEdit()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, "Strings", "Agent text");

        using var r = await d.PostJsonAsync(
            $"/api/threads/{thread.Format()}/lesson/approve", """{"title":"Compare strings ordinally","body":"Human text"}""");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        var lesson = r.Root.GetProperty("lesson");
        Assert.AreEqual("Compare strings ordinally", lesson.GetProperty("title").GetString());
        Assert.AreEqual("Human text", lesson.GetProperty("body").GetString());
        StringAssert.Contains(File.ReadAllText(LessonFile(d, "compare-strings-ordinally")), "\n\nHuman text\n\n");
    }

    [TestMethod]
    [DataRow("""{"title":"Only title"}""", DisplayName = "title without body")]
    [DataRow("""{"body":"Only body"}""", DisplayName = "body without title")]
    [DataRow("""{"title":"T","body":"B","extra":1}""", DisplayName = "unknown key")]
    [DataRow("""{"title":1,"body":"B"}""", DisplayName = "title not a string")]
    [DataRow("[]", DisplayName = "JSON array")]
    public async Task Approve_BadBody_IsInvalidRequest_AndStaysPending(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", body);

        AssertError(r, HttpStatusCode.BadRequest, "invalid_request");
        using var state = await d.GetAsync("/api/reviews/r_1");
        Assert.AreEqual("pending", state.Root.GetProperty("threads")[0].GetProperty("lesson").GetProperty("status").GetString());
        Assert.IsFalse(Directory.Exists(d.Repo.PathOf(".arv/lessons")) && Directory.EnumerateFiles(d.Repo.PathOf(".arv/lessons")).Any());
    }

    [TestMethod]
    public async Task Approve_WithoutPending_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, title: null);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}");

        AssertError(r, HttpStatusCode.BadRequest, "invalid");
    }

    [TestMethod]
    public async Task Approve_OnClosedReview_IsConflict()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);
        d.Service.Close(new ReviewId(1));

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}");

        AssertError(r, HttpStatusCode.Conflict, "conflict");
    }

    [TestMethod]
    public async Task Approve_UnknownOrInvalidThread_Is404Or400()
    {
        await using var d = await TestDaemon.StartAsync();

        using (var r = await d.PostJsonAsync("/api/threads/t99/lesson/approve", "{}"))
        {
            AssertError(r, HttpStatusCode.NotFound, "not_found");
        }

        using (var r = await d.PostJsonAsync("/api/threads/x1/lesson/approve", "{}"))
        {
            AssertError(r, HttpStatusCode.BadRequest, "invalid_id");
        }
    }

    [TestMethod]
    public async Task Approve_Repeat_HasNoTitleOrBody_AndNamesTheLesson()
    {
        await using var d = await TestDaemon.StartAsync();
        var first = MarkedThread(d);
        using (var r = await d.PostJsonAsync($"/api/threads/{first.Format()}/lesson/approve", "{}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        var repeat = MarkedThread(d, title: null);
        new LessonService(d.Opened.Info, d.Opened.Store).ProposeRepeat(repeat, Author.Agent, "compare-strings-ordinally");

        using var approved = await d.PostJsonAsync($"/api/threads/{repeat.Format()}/lesson/approve", "{}");

        Assert.AreEqual(HttpStatusCode.OK, approved.Status, approved.Body);
        var lesson = approved.Root.GetProperty("lesson");
        Assert.AreEqual("repeat", lesson.GetProperty("kind").GetString());
        Assert.AreEqual("approved", lesson.GetProperty("status").GetString());
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("title").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("body").ValueKind);
        Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("repeats").GetString());
        Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("lesson").GetString());
        StringAssert.Contains(File.ReadAllText(LessonFile(d, "compare-strings-ordinally")), "count: 2\n");
    }

    [TestMethod]
    public async Task Approve_Repeat_WithEdit_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync();
        var first = MarkedThread(d);
        using (var r = await d.PostJsonAsync($"/api/threads/{first.Format()}/lesson/approve", "{}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        var repeat = MarkedThread(d, title: null);
        new LessonService(d.Opened.Info, d.Opened.Store).ProposeRepeat(repeat, Author.Agent, "compare-strings-ordinally");

        using var edited = await d.PostJsonAsync($"/api/threads/{repeat.Format()}/lesson/approve", """{"title":"T","body":"B"}""");

        AssertError(edited, HttpStatusCode.BadRequest, "invalid");
    }

    // ---- reject -----------------------------------------------------------------------------

    [TestMethod]
    public async Task Reject_WithNote_ReturnsRejectedLesson_AndWritesNoFile()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/reject", """{"note":"Too generic"}""");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        var lesson = r.Root.GetProperty("lesson");
        Assert.AreEqual("rejected", lesson.GetProperty("status").GetString());
        Assert.AreEqual("Too generic", lesson.GetProperty("note").GetString());
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("lesson").ValueKind);
        Assert.IsFalse(Directory.Exists(d.Repo.PathOf(".arv/lessons")));
    }

    [TestMethod]
    [DataRow("{}", "invalid_request", DisplayName = "no note")]
    [DataRow("""{"note":null}""", "invalid_request", DisplayName = "null note")]
    [DataRow("""{"note":"x","extra":1}""", "invalid_request", DisplayName = "unknown key")]
    [DataRow("""{"note":"   "}""", "invalid", DisplayName = "blank note")]
    public async Task Reject_BadNote_IsRejected(string body, string code)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/reject", body);

        AssertError(r, HttpStatusCode.BadRequest, code);
    }

    [TestMethod]
    public async Task Decisions_FromForeignOrigin_Are403()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        foreach (var (path, body) in new[] { ("/approve", "{}"), ("/reject", """{"note":"n"}"""), ("", """{"title":"T","body":"B"}""") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/threads/{thread.Format()}/lesson{path}")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("Origin", "http://evil.example");
            using var r = await d.SendAsync(request);
            AssertError(r, HttpStatusCode.Forbidden, "forbidden_origin");
        }

        using var state = await d.GetAsync("/api/reviews/r_1");
        Assert.AreEqual("pending", state.Root.GetProperty("threads")[0].GetProperty("lesson").GetProperty("status").GetString());
    }

    // ---- GET /api/lessons -------------------------------------------------------------------

    [TestMethod]
    public async Task ListLessons_WithoutDirectory_IsEmpty()
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.GetAsync("/api/lessons");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        Assert.AreEqual($$"""{"lessons":[],"skipped":[],"store_key":"{{d.Opened.Store.StoreKey}}"}""", r.Body);
    }

    [TestMethod]
    public async Task ListLessons_HasOccurrencesAndSkipped_AndShowsHandEdits()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);
        using (var approved = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, approved.Status, approved.Body);
        }

        File.WriteAllText(d.Repo.PathOf(".arv/lessons/broken.md"), "no front matter\n");

        using (var r = await d.GetAsync("/api/lessons"))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            var lesson = r.Root.GetProperty("lessons")[0];
            AssertKeys(lesson, ["id", "title", "count", "created", "updated", "body", "file", "occurrences"]);
            Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("id").GetString());
            Assert.AreEqual("Compare strings ordinally", lesson.GetProperty("title").GetString());
            Assert.AreEqual(1, lesson.GetProperty("count").GetInt32());
            Assert.AreEqual("Pass Ordinal.", lesson.GetProperty("body").GetString());
            Assert.AreEqual(".arv/lessons/compare-strings-ordinally.md", lesson.GetProperty("file").GetString());
            var occurrence = lesson.GetProperty("occurrences")[0];
            AssertKeys(occurrence, ["date", "store_key", "review", "thread", "branch", "file", "line_start", "line_end"]);
            Assert.AreEqual(d.Opened.Store.StoreKey, occurrence.GetProperty("store_key").GetString());
            Assert.AreEqual("r_1", occurrence.GetProperty("review").GetString());
            Assert.AreEqual("t1", occurrence.GetProperty("thread").GetString());
            Assert.AreEqual("feature", occurrence.GetProperty("branch").GetString());
            Assert.AreEqual("a.txt", occurrence.GetProperty("file").GetString());
            Assert.AreEqual(1, occurrence.GetProperty("line_start").GetInt32());
            Assert.AreEqual(2, occurrence.GetProperty("line_end").GetInt32());
            Assert.AreEqual(".arv/lessons/broken.md", r.Root.GetProperty("skipped")[0].GetString());
        }

        // US4-4: a hand edit of the text shows on the next read.
        var path = LessonFile(d, "compare-strings-ordinally");
        File.WriteAllText(path, File.ReadAllText(path).Replace("Pass Ordinal.", "Edited by hand.", StringComparison.Ordinal));
        using var edited = await d.GetAsync("/api/lessons");
        Assert.AreEqual("Edited by hand.", edited.Root.GetProperty("lessons")[0].GetProperty("body").GetString());
    }

    // ---- Thread.lesson ----------------------------------------------------------------------

    [TestMethod]
    public async Task ReviewState_CarriesLesson_OnlyForThreadsWithProposals()
    {
        await using var d = await TestDaemon.StartAsync();
        MarkedThread(d);
        d.Service.CreateThread(new NewThread(new ReviewId(1), 1, "a.txt", Side.New, 3, 3, ThreadType.Nit, "nit", Author.Human));

        using var r = await d.GetAsync("/api/reviews/r_1");

        var threads = r.Root.GetProperty("threads");
        var lesson = threads[0].GetProperty("lesson");
        AssertKeys(lesson, LessonKeys);
        Assert.AreEqual("pending", lesson.GetProperty("status").GetString());
        Assert.AreEqual("Compare strings ordinally", lesson.GetProperty("title").GetString());
        Assert.AreEqual(JsonValueKind.Null, lesson.GetProperty("decided_at").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, threads[1].GetProperty("lesson").ValueKind);
    }

    // ---- the human writes the lesson (US5) ----------------------------------------------------

    [TestMethod]
    public async Task Author_New_OverAgentProposal_ApprovesTheHumansLesson()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, "Strings", "Agent text");

        using var r = await d.PostJsonAsync(
            $"/api/threads/{thread.Format()}/lesson", """{"title":"Compare strings ordinally","body":"Human text"}""");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        var lesson = r.Root.GetProperty("lesson");
        AssertKeys(lesson, LessonKeys);
        Assert.AreEqual("new", lesson.GetProperty("kind").GetString());
        Assert.AreEqual("approved", lesson.GetProperty("status").GetString());
        Assert.AreEqual("human", lesson.GetProperty("author").GetString());
        Assert.AreEqual("Compare strings ordinally", lesson.GetProperty("title").GetString());
        Assert.AreEqual("Human text", lesson.GetProperty("body").GetString());
        Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("lesson").GetString());
        StringAssert.Contains(File.ReadAllText(LessonFile(d, "compare-strings-ordinally")), "\n\nHuman text\n\n");
    }

    [TestMethod]
    public async Task Author_Repeat_RaisesTheCount()
    {
        await using var d = await TestDaemon.StartAsync();
        var first = MarkedThread(d, title: null);
        using (var r = await d.PostJsonAsync($"/api/threads/{first.Format()}/lesson", """{"title":"Compare strings ordinally","body":"Pass Ordinal."}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        var repeat = MarkedThread(d, title: null);

        using var repeated = await d.PostJsonAsync(
            $"/api/threads/{repeat.Format()}/lesson", """{"repeats":"compare-strings-ordinally"}""");

        Assert.AreEqual(HttpStatusCode.OK, repeated.Status, repeated.Body);
        var lesson = repeated.Root.GetProperty("lesson");
        Assert.AreEqual("repeat", lesson.GetProperty("kind").GetString());
        Assert.AreEqual("human", lesson.GetProperty("author").GetString());
        Assert.AreEqual("compare-strings-ordinally", lesson.GetProperty("repeats").GetString());
        StringAssert.Contains(File.ReadAllText(LessonFile(d, "compare-strings-ordinally")), "count: 2\n");
    }

    [TestMethod]
    [DataRow("{}", DisplayName = "empty")]
    [DataRow("""{"title":"Only title"}""", DisplayName = "title without body")]
    [DataRow("""{"title":"T","body":"B","repeats":"x"}""", DisplayName = "new and repeat together")]
    [DataRow("""{"repeats":"x","body":"B"}""", DisplayName = "repeat with body")]
    [DataRow("""{"title":"T","body":"B","extra":1}""", DisplayName = "unknown key")]
    [DataRow("""{"repeats":1}""", DisplayName = "repeats not a string")]
    public async Task Author_BadBody_IsInvalidRequest_AndKeepsTheAgentProposal(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson", body);

        AssertError(r, HttpStatusCode.BadRequest, "invalid_request");
        using var state = await d.GetAsync("/api/reviews/r_1");
        var lesson = state.Root.GetProperty("threads")[0].GetProperty("lesson");
        Assert.AreEqual("pending", lesson.GetProperty("status").GetString());
        Assert.AreEqual("agent", lesson.GetProperty("author").GetString());
    }

    [TestMethod]
    [DataRow("""{"repeats":"no-such-lesson"}""", DisplayName = "missing lesson")]
    [DataRow("""{"repeats":"Not An Id"}""", DisplayName = "malformed id")]
    [DataRow("""{"title":"  ","body":"B"}""", DisplayName = "blank title")]
    public async Task Author_InvalidLesson_IsInvalid(string body)
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, title: null);

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson", body);

        AssertError(r, HttpStatusCode.BadRequest, "invalid");
    }

    [TestMethod]
    public async Task Author_WhenAlreadyApproved_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);
        using (var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        }

        using var again = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson", """{"title":"T","body":"B"}""");

        AssertError(again, HttpStatusCode.BadRequest, "invalid");
    }

    [TestMethod]
    public async Task Author_OnClosedReview_IsConflict()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, title: null);
        d.Service.Close(new ReviewId(1));

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson", """{"title":"T","body":"B"}""");

        AssertError(r, HttpStatusCode.Conflict, "conflict");
    }

    // ---- lesson.updated ---------------------------------------------------------------------

    /// <summary>The next <c>lesson.updated</c>; earlier events of the test's own setup (the new thread) are skipped.</summary>
    private static async Task<SseFrame> NextLessonEventAsync(SseReader sse)
    {
        for (var i = 0; i < 10; i++)
        {
            var frame = await sse.NextEventAsync(Wait);
            if (frame.Event == "lesson.updated")
            {
                return frame;
            }
        }

        throw new AssertFailedException("no lesson.updated among the next 10 events.");
    }

    [TestMethod]
    public async Task ProposeFromAnotherProcess_ArrivesAsLessonUpdated()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d, title: null);
        await using var sse = await d.OpenEventsAsync();

        var result = ArvRepoHelpers.RunArv(
            d.Repo, "lesson", "propose", thread.Format(), "--title", "Compare strings ordinally", "-m", "Pass Ordinal.");
        Assert.AreEqual(0, result.ExitCode, result.Stderr);

        var frame = await NextLessonEventAsync(sse);
        Assert.AreEqual("""{"review":"r_1","thread":"t1","status":"pending"}""", frame.Data);
    }

    [TestMethod]
    public async Task Approve_ArrivesAsLessonUpdated()
    {
        await using var d = await TestDaemon.StartAsync();
        var thread = MarkedThread(d);
        await using var sse = await d.OpenEventsAsync();

        using var r = await d.PostJsonAsync($"/api/threads/{thread.Format()}/lesson/approve", "{}");
        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);

        var frame = await NextLessonEventAsync(sse);
        Assert.AreEqual("""{"review":"r_1","thread":"t1","status":"approved"}""", frame.Data);
    }
}
