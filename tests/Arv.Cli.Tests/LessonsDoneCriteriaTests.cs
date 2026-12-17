using System.Net;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T026: the done criterion of 007 (SC-001) end to end, as in quickstart.md. The agent's steps run through the
/// apphost (<c>arv show</c>, <c>arv lesson propose</c>, <c>arv lesson list</c>, <c>arv submit</c>); the human's
/// steps go through the REST API of a test daemon, as the UI does. Two reviews on two branches end in one lesson
/// file with <c>count: 2</c> and two occurrences, and nothing outside <c>.arv/</c> changes (SC-006).
/// </summary>
[TestClass]
public sealed class LessonsDoneCriteriaTests
{
    private const string LessonId = "compare-strings-ordinally";

    private static ProcessResult Arv(TestDaemon d, params string[] args)
    {
        var result = ArvRepoHelpers.RunArv(d.Repo, args);
        Assert.AreEqual(0, result.ExitCode, $"arv {string.Join(' ', args)}: {result.Stderr}");
        return result;
    }

    /// <summary>The human creates a thread on <c>a.txt</c> in <paramref name="review"/> and marks it as a lesson.</summary>
    private static async Task<string> MarkedThreadAsync(TestDaemon d, string review)
    {
        string id;
        using (var created = await d.PostJsonAsync(
            $"/api/reviews/{review}/threads",
            """{"round":1,"file":"a.txt","side":"new","line_start":1,"line_end":2,"type":"blocking","body":"Use an ordinal comparison."}"""))
        {
            Assert.AreEqual(HttpStatusCode.Created, created.Status, created.Body);
            id = created.Root.GetProperty("id").GetString()!;
        }

        using var marked = await d.PatchJsonAsync($"/api/threads/{id}", """{"is_lesson":true}""");
        Assert.AreEqual(HttpStatusCode.OK, marked.Status, marked.Body);
        return id;
    }

    private static async Task ApproveAsync(TestDaemon d, string thread)
    {
        using var approved = await d.PostJsonAsync($"/api/threads/{thread}/lesson/approve", "{}");
        Assert.AreEqual(HttpStatusCode.OK, approved.Status, approved.Body);
        Assert.AreEqual("approved", approved.Root.GetProperty("lesson").GetProperty("status").GetString());
        Assert.AreEqual(LessonId, approved.Root.GetProperty("lesson").GetProperty("lesson").GetString());
    }

    private static string[] WaitingThreads(TestDaemon d, string review)
    {
        var show = Arv(d, "--format", "json", "show", review);
        using var json = JsonDocument.Parse(show.Stdout);

        // Without waiting threads show has no "lessons" key at all (output unchanged from before 007, SC-004).
        return json.RootElement.TryGetProperty("lessons", out var lessons)
            ? lessons.EnumerateArray().Select(l => l.GetProperty("thread").GetString()!).ToArray()
            : [];
    }

    [TestMethod]
    public async Task MarkProposeApprove_ThenRepeatInAnotherReview_CountsTwo()
    {
        await using var d = await TestDaemon.StartAsync();
        var before = d.Repo.Snapshot(excludeArvRefs: true);

        // Review 1: the human marks a thread; the agent sees it in show and proposes; the human approves.
        var first = await MarkedThreadAsync(d, "r_1");
        CollectionAssert.AreEqual(new[] { first }, WaitingThreads(d, "r_1"));
        Arv(d, "lesson", "propose", first, "--title", "Compare strings ordinally", "-m", "Pass StringComparison.Ordinal.");
        Assert.IsEmpty(WaitingThreads(d, "r_1"));
        await ApproveAsync(d, first);

        var lessons = d.Repo.PathOf(".arv/lessons");
        CollectionAssert.AreEqual(new[] { LessonId + ".md" }, Directory.GetFiles(lessons).Select(f => Path.GetFileName(f)).ToArray());
        var file = Path.Combine(lessons, LessonId + ".md");
        StringAssert.Contains(File.ReadAllText(file), "\ncount: 1\n");

        // Review 2 on another branch: a thread repeats the lesson.
        d.Repo.RunGit("switch", "--quiet", "-c", "feature2", "main");
        d.Repo.WriteFile("a.txt", "x\ny\n");
        var submitted = Arv(d, "submit", "-m", "second");
        StringAssert.Contains(submitted.Stdout, "review: r_2\n");
        var repeat = await MarkedThreadAsync(d, "r_2");
        CollectionAssert.AreEqual(new[] { repeat }, WaitingThreads(d, "r_2"));
        Arv(d, "lesson", "propose", repeat, "--repeats", LessonId);
        await ApproveAsync(d, repeat);

        // One file, count 2, two occurrences (one per review), and lesson list agrees.
        CollectionAssert.AreEqual(new[] { LessonId + ".md" }, Directory.GetFiles(lessons).Select(f => Path.GetFileName(f)).ToArray());
        var text = File.ReadAllText(file);
        StringAssert.Contains(text, "\ncount: 2\n");
        var occurrences = text.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, occurrences);
        StringAssert.Contains(occurrences[0], $"/r_1/{first} feature a.txt:1-2");
        StringAssert.Contains(occurrences[1], $"/r_2/{repeat} feature2 a.txt:1-2");

        var list = Arv(d, "lesson", "list");
        StringAssert.StartsWith(
            ArvRepoHelpers.Lf(list.Stdout),
            $"lessons[1]{{id,count,title,file}}:\n  {LessonId},2,Compare strings ordinally,.arv/lessons/{LessonId}.md\n");

        // SC-006: only .arv/ changed. The second branch and the edit of the (untracked) a.txt are the test's own
        // steps, undone here before comparing.
        d.Repo.WriteFile("a.txt", "a\nb\nc\n");
        d.Repo.RunGit("switch", "--quiet", "feature");
        d.Repo.RunGit("branch", "--quiet", "-D", "feature2");
        Assert.AreEqual(before, d.Repo.Snapshot(excludeArvRefs: true));
    }
}
