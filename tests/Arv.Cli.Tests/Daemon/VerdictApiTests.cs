using System.Net;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests.Daemon;

/// <summary>POST /api/reviews/{id}/rounds/{n}/verdict and the full review cycle over REST (T017, SC-005, SC-007).</summary>
[TestClass]
public sealed class VerdictApiTests
{
    private static readonly ReviewId R1 = new(1);

    [TestMethod]
    public async Task Approved_Returns200WithReviewState_AndApprovesReview()
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"approved","note":"Looks good."}""");

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        Assert.AreEqual("application/json; charset=utf-8", r.Message.Content.Headers.ContentType?.ToString());
        ThreadsApiTests.AssertKeys(r.Root, ["review", "rounds", "threads"]);
        var review = r.Root.GetProperty("review");
        ThreadsApiTests.AssertKeys(review, ["id", "branch", "target_branch", "kind", "feature", "status", "created_at"]);
        Assert.AreEqual("r_1", review.GetProperty("id").GetString());
        Assert.AreEqual("approved", review.GetProperty("status").GetString());
        var rounds = r.Root.GetProperty("rounds");
        Assert.AreEqual(1, rounds.GetArrayLength());
        ThreadsApiTests.AssertKeys(
            rounds[0],
            ["number", "base_sha", "head_sha", "tree_hash", "summary", "verdict", "verdict_note", "created_at"]);
        Assert.AreEqual("approved", rounds[0].GetProperty("verdict").GetString());
        Assert.AreEqual("Looks good.", rounds[0].GetProperty("verdict_note").GetString());
        Assert.AreEqual(0, r.Root.GetProperty("threads").GetArrayLength());

        var state = d.Service.Get(R1);
        Assert.AreEqual(ReviewStatus.Approved, state.Review.Status);
        Assert.AreEqual(Verdict.Approved, state.Rounds[0].Verdict);
    }

    [TestMethod]
    public async Task ChangesRequested_AfterApproved_ReopensReview()
    {
        await using var d = await TestDaemon.StartAsync();

        using (var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"approved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("approved", r.Root.GetProperty("review").GetProperty("status").GetString());
        }

        using (var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"changes_requested","note":null}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("open", r.Root.GetProperty("review").GetProperty("status").GetString());
            Assert.AreEqual("changes_requested", r.Root.GetProperty("rounds")[0].GetProperty("verdict").GetString());
        }

        Assert.AreEqual(ReviewStatus.Open, d.Service.Get(R1).Review.Status);
    }

    [TestMethod]
    [DataRow("""{"verdict":"approved","note":"   \n"}""", DisplayName = "whitespace note")]
    [DataRow("""{"verdict":"approved","note":""}""", DisplayName = "empty note")]
    [DataRow("""{"verdict":"approved","note":null}""", DisplayName = "null note")]
    [DataRow("""{"verdict":"approved"}""", DisplayName = "no note")]
    public async Task BlankNote_IsStoredAsNull(string body)
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", body);

        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
        Assert.AreEqual(JsonValueKind.Null, r.Root.GetProperty("rounds")[0].GetProperty("verdict_note").ValueKind);
        Assert.IsNull(d.Service.Get(R1).Rounds[0].VerdictNote);
    }

    [TestMethod]
    [DataRow("""{"verdict":"approved","author":"human"}""", DisplayName = "author key")]
    [DataRow("""{"verdict":"approved","round":1}""", DisplayName = "unknown key")]
    [DataRow("""{"note":"x"}""", DisplayName = "missing verdict")]
    [DataRow("""{"verdict":null}""", DisplayName = "null verdict")]
    [DataRow("""{"verdict":true}""", DisplayName = "bool verdict")]
    [DataRow("""{"verdict":"approved","note":5}""", DisplayName = "number note")]
    [DataRow("""{"verdict":"lgtm"}""", DisplayName = "unknown verdict")]
    [DataRow("""{"verdict":"Approved"}""", DisplayName = "verdict wrong case")]
    [DataRow("""{"verdict":""", DisplayName = "malformed JSON")]
    [DataRow("", DisplayName = "empty body")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("""["approved"]""", DisplayName = "JSON array")]
    public async Task BadBody_IsInvalidRequest(string body)
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", body);

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_request", r.ErrorCode);
        Assert.AreEqual(Verdict.Pending, d.Service.Get(R1).Rounds[0].Verdict);
    }

    [TestMethod]
    public async Task Pending_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"pending"}""");

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid", r.ErrorCode);
    }

    [TestMethod]
    public async Task NonLatestRound_IsInvalid()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Repo.WriteFile("a.txt", "a\nb\nc\nd\n");
        Assert.AreEqual(2, d.Service.Submit("second", target: null).Round);

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"approved"}""");

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid", r.ErrorCode);
        Assert.AreEqual(ReviewStatus.Open, d.Service.Get(R1).Review.Status);
    }

    [TestMethod]
    [DataRow("/api/reviews/r_7/rounds/1/verdict", DisplayName = "no review")]
    [DataRow("/api/reviews/r_1/rounds/2/verdict", DisplayName = "no round")]
    public async Task Missing_IsNotFound(string path)
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync(path, """{"verdict":"approved"}""");

        Assert.AreEqual(HttpStatusCode.NotFound, r.Status, r.Body);
        Assert.AreEqual("not_found", r.ErrorCode);
    }

    [TestMethod]
    [DataRow("/api/reviews/r_01/rounds/1/verdict", DisplayName = "bad review id")]
    [DataRow("/api/reviews/r_1/rounds/0/verdict", DisplayName = "round zero")]
    [DataRow("/api/reviews/r_1/rounds/x/verdict", DisplayName = "round not a number")]
    public async Task InvalidPathIds_AreInvalidIdBeforeBody(string path)
    {
        await using var d = await TestDaemon.StartAsync();

        using var r = await d.PostJsonAsync(path, "not json");

        Assert.AreEqual(HttpStatusCode.BadRequest, r.Status, r.Body);
        Assert.AreEqual("invalid_id", r.ErrorCode);
    }

    [TestMethod]
    public async Task ClosedReview_IsConflict()
    {
        await using var d = await TestDaemon.StartAsync();
        d.Service.Close(R1);

        using var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"approved"}""");

        Assert.AreEqual(HttpStatusCode.Conflict, r.Status, r.Body);
        Assert.AreEqual("conflict", r.ErrorCode);
    }

    /// <summary>SC-005: the whole review cycle over REST with the agent's second round from the CLI; SC-007: no git changes.</summary>
    [TestMethod]
    public async Task FullCycle_OverRest_WithCliSubmit_LeavesWorkTreeUntouched()
    {
        await using var d = await TestDaemon.StartAsync();
        var before = d.Repo.Snapshot(excludeArvRefs: true);

        using (var r = await d.PostJsonAsync(
            "/api/reviews/r_1/threads",
            """{"round":1,"file":"a.txt","side":"new","line_start":2,"line_end":2,"type":"blocking","body":"Rename b."}"""))
        {
            Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
            Assert.AreEqual("/api/threads/t1", r.Message.Headers.Location?.OriginalString);
        }

        using (var r = await d.PostJsonAsync("/api/threads/t1/comments", """{"body":"Please."}"""))
        {
            Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);
        }

        using (var r = await d.PatchJsonAsync("/api/threads/t1", """{"status":"resolved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("resolved", r.Root.GetProperty("status").GetString());
        }

        using (var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/1/verdict", """{"verdict":"changes_requested","note":"Fix b."}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("open", r.Root.GetProperty("review").GetProperty("status").GetString());
        }

        Assert.AreEqual(before, d.Repo.Snapshot(excludeArvRefs: true), "REST writes changed the work tree, index or refs.");

        // The agent's second round, from another process.
        d.Repo.WriteFile("a.txt", "a\nB\nc\n");
        var submit = RunArv(d.Repo, "submit", "-m", "second");
        Assert.AreEqual(0, submit.ExitCode, submit.Stderr);
        StringAssert.Contains(Lf(submit.Stdout), "round: 2\n");
        var afterSubmit = d.Repo.Snapshot(excludeArvRefs: true);

        using (var r = await d.PostJsonAsync("/api/reviews/r_1/rounds/2/verdict", """{"verdict":"approved"}"""))
        {
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            Assert.AreEqual("approved", r.Root.GetProperty("review").GetProperty("status").GetString());
            var rounds = r.Root.GetProperty("rounds");
            Assert.AreEqual(2, rounds.GetArrayLength());
            Assert.AreEqual("changes_requested", rounds[0].GetProperty("verdict").GetString());
            Assert.AreEqual("approved", rounds[1].GetProperty("verdict").GetString());
            var thread = r.Root.GetProperty("threads")[0];
            Assert.AreEqual("resolved", thread.GetProperty("status").GetString());
            Assert.AreEqual(2, thread.GetProperty("comments").GetArrayLength());
        }

        Assert.AreEqual(afterSubmit, d.Repo.Snapshot(excludeArvRefs: true), "REST verdict changed the work tree, index or refs.");

        var show = RunArv(d.Repo, "--format", "json", "show");
        Assert.AreEqual(0, show.ExitCode, show.Stderr);
        using var doc = JsonDocument.Parse(show.Stdout);
        Assert.AreEqual("approved", doc.RootElement.GetProperty("verdict").GetString());
    }
}
