using System.Globalization;
using System.Net;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;

namespace Arv.Cli.Tests.Daemon;

/// <summary><c>GET /api/events</c> (contracts/events.md, task T019).</summary>
[TestClass]
public sealed class EventsApiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Only a hang should fail, not a slow machine.</summary>
    private static readonly TimeSpan HangTimeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task Stream_HasHeaders_RetryPreamble_AndReadyFirst()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        Assert.AreEqual(HttpStatusCode.OK, sse.Response.StatusCode);
        Assert.AreEqual("text/event-stream", sse.Response.Content.Headers.ContentType?.MediaType);
        Assert.IsTrue(sse.Response.Headers.CacheControl?.NoCache ?? false, "Cache-Control: no-cache");
        Assert.HasCount(1, sse.Preamble);
        Assert.AreEqual("2000", sse.Preamble[0].Retry);
        Assert.IsNull(sse.Preamble[0].Event);
    }

    [TestMethod]
    public async Task Submit_GivesRoundCreated()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        d.Repo.WriteFile("a.txt", "a\nb\nc\nd\n");
        d.Service.Submit("second", target: null);

        await ExpectAsync(sse, "round.created", """{"review":"r_1","round":2}""");
    }

    [TestMethod]
    public async Task NewReview_GivesRoundCreatedWithRoundOne()
    {
        await using var d = await TestDaemon.StartAsync(submitFirstRound: false);
        await using var sse = await d.OpenEventsAsync();

        d.Repo.WriteFile("a.txt", "a\n");
        d.Service.Submit("first", target: null);

        await ExpectAsync(sse, "round.created", """{"review":"r_1","round":1}""");
    }

    [TestMethod]
    public async Task CreateThread_GivesCommentCreated()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        d.Service.CreateThread(NewThreadOnA());

        await ExpectAsync(sse, "comment.created", """{"review":"r_1","thread":"t1","comment":1}""");
    }

    [TestMethod]
    public async Task RestComment_GivesCommentCreated()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();
        await CreateThreadAsync(d, sse);

        using var r = await d.PostJsonAsync("/api/threads/t1/comments", """{"body":"and this"}""");
        Assert.AreEqual(HttpStatusCode.Created, r.Status, r.Body);

        await ExpectAsync(sse, "comment.created", """{"review":"r_1","thread":"t1","comment":2}""");
    }

    [TestMethod]
    public async Task Approve_GivesReviewUpdatedThenVerdictChanged()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        d.Service.SetVerdict(new ReviewId(1), 1, Verdict.Approved, note: null);

        await ExpectAsync(sse, "review.updated", """{"review":"r_1","status":"approved"}""");
        await ExpectAsync(sse, "verdict.changed", """{"review":"r_1","round":1,"verdict":"approved"}""");
    }

    [TestMethod]
    public async Task RestPatchThread_GivesThreadUpdated()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();
        await CreateThreadAsync(d, sse);

        using var r = await d.PatchJsonAsync("/api/threads/t1", """{"status":"resolved"}""");
        Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);

        await ExpectAsync(sse, "thread.updated", """{"review":"r_1","thread":"t1","status":"resolved","is_lesson":false}""");
    }

    [TestMethod]
    public async Task ServiceThreadChanges_GiveThreadUpdated()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();
        await CreateThreadAsync(d, sse);

        d.Service.SetThreadStatus(new ThreadId(1), ThreadStatus.Resolved);
        await ExpectAsync(sse, "thread.updated", """{"review":"r_1","thread":"t1","status":"resolved","is_lesson":false}""");

        d.Service.SetLesson(new ThreadId(1), isLesson: true);
        await ExpectAsync(sse, "thread.updated", """{"review":"r_1","thread":"t1","status":"resolved","is_lesson":true}""");
    }

    [TestMethod]
    public async Task Close_GivesReviewUpdatedClosed()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        d.Service.Close(new ReviewId(1));

        await ExpectAsync(sse, "review.updated", """{"review":"r_1","status":"closed"}""");
    }

    /// <summary>
    /// SC-004: every commit by a separate <c>arv submit</c> process reaches the stream as <c>round.created</c>,
    /// 10 times in a row. Latency is measured in <c>Arv.Performance.Tests</c>.
    /// </summary>
    [TestMethod]
    public async Task SubmitFromAnotherProcess_Arrives()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        for (var i = 0; i < 10; i++)
        {
            var round = i + 2;
            d.Repo.WriteFile("a.txt", "a\nb\nc\n" + i.ToString(CultureInfo.InvariantCulture) + "\n");
            var result = ArvRepoHelpers.RunArv(d.Repo, "submit", "-m", "x");
            Assert.AreEqual(0, result.ExitCode, result.Stderr);

            var frame = await sse.NextEventAsync(Wait);
            Assert.AreEqual("round.created", frame.Event);
            Assert.AreEqual(
                "{\"review\":\"r_1\",\"round\":" + round.ToString(CultureInfo.InvariantCulture) + "}", frame.Data);
        }
    }

    [TestMethod]
    public async Task TwoSubscribers_GetTheSameEvent()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var a = await d.OpenEventsAsync();
        await using var b = await d.OpenEventsAsync();

        d.Service.Close(new ReviewId(1));

        await ExpectAsync(a, "review.updated", """{"review":"r_1","status":"closed"}""");
        await ExpectAsync(b, "review.updated", """{"review":"r_1","status":"closed"}""");
    }

    [TestMethod]
    public async Task Ping_ArrivesAfterSilence()
    {
        await using var d = await TestDaemon.StartAsync(pingInterval: TimeSpan.FromMilliseconds(300));
        await using var sse = await d.OpenEventsAsync();

        var frame = await sse.NextFrameAsync(Wait);
        Assert.IsNotNull(frame);
        Assert.IsNull(frame.Event);
        Assert.AreEqual("ping", frame.Comment);

        // Pings keep coming and events still flow after them.
        d.Service.Close(new ReviewId(1));
        await ExpectAsync(sse, "review.updated", """{"review":"r_1","status":"closed"}""");
    }

    [TestMethod]
    public async Task DisconnectingOneSubscriber_DoesNotAffectAnother()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var b = await d.OpenEventsAsync();
        var a = await d.OpenEventsAsync();
        await a.DisposeAsync();

        d.Service.CreateThread(NewThreadOnA());
        await ExpectAsync(b, "comment.created", """{"review":"r_1","thread":"t1","comment":1}""");

        d.Service.Close(new ReviewId(1));
        await ExpectAsync(b, "review.updated", """{"review":"r_1","status":"closed"}""");
    }

    /// <summary>StopAsync ends open event streams instead of waiting for them; only a hang fails (generous timeout).</summary>
    [TestMethod]
    public async Task StoppingDaemon_EndsOpenStream_AndDoesNotHang()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();

        var stop = d.Daemon.StopAsync();
        var frame = await sse.NextFrameAsync(HangTimeout);

        Assert.IsNull(frame, "the stream must end, got " + frame);
        Assert.AreSame(stop, await Task.WhenAny(stop, Task.Delay(HangTimeout)), "StopAsync hung on an open event stream");
        await stop;
    }

    private static NewThread NewThreadOnA() =>
        new(new ReviewId(1), 1, "a.txt", Side.New, 1, 1, ThreadType.Blocking, "please fix", Author.Human);

    /// <summary>Creates t1 and consumes its event, so the next event belongs to the change under test.</summary>
    private static async Task CreateThreadAsync(TestDaemon d, SseReader sse)
    {
        d.Service.CreateThread(NewThreadOnA());
        await ExpectAsync(sse, "comment.created", """{"review":"r_1","thread":"t1","comment":1}""");
    }

    private static async Task ExpectAsync(SseReader sse, string name, string data)
    {
        var frame = await sse.NextEventAsync(Wait);
        Assert.AreEqual(name, frame.Event, "data: " + frame.Data);
        Assert.AreEqual(data, frame.Data);
    }
}
