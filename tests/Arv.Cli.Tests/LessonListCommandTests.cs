using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>T021: <c>arv lesson list</c> (specs/007-lessons/contracts/cli.md "arv lesson list", US4).</summary>
[TestClass]
public sealed class LessonListCommandTests
{
    private const string Next = "When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>.";

    private static (int Code, string Out, string Err) Run(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, false, args);

    private static (int Code, string Out, string Err) RunInTerminal(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, true, args);

    private static string LessonPath(TempGitRepo repo, string id) => repo.PathOf(".arv/lessons/" + id + ".md");

    /// <summary>Sets the <c>count</c> of a lesson file written by <see cref="LessonTestSupport.WriteLesson"/>.</summary>
    private static void SetCount(TempGitRepo repo, string id, int count)
    {
        var path = LessonPath(repo, id);
        File.WriteAllText(path, File.ReadAllText(path).Replace("count: 1\n", $"count: {count}\n", StringComparison.Ordinal));
    }

    /// <summary>Three lessons: two with count 2 (ordered by id), one Cyrillic with count 1, and one broken file.</summary>
    private static TempGitRepo RepoWithLessons()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        LessonTestSupport.WriteLesson(repo, "lesson-3fa1c2d4", "Не змінюй робоче дерево");
        LessonTestSupport.WriteLesson(repo, "use-ordinal", "Use ordinal comparison");
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");
        SetCount(repo, "use-ordinal", 2);
        SetCount(repo, "compare-strings-ordinally", 2);
        File.WriteAllText(repo.PathOf(".arv/lessons/broken.md"), "no front matter\n");
        return repo;
    }

    [TestMethod]
    public void List_WithoutLessonsDirectory_IsEmpty_AndCreatesNothing()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = Run(repo, "lesson", "list");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual("lessons: []\nnext: \"" + Next + "\"\n", LessonTestSupport.Lf(result.Out));
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")), "list must not create .arv/ or open the store");
    }

    [TestMethod]
    public void List_EmptyDirectory_DoesNotOpenTheStore()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        Directory.CreateDirectory(repo.PathOf(".arv/lessons"));

        var result = Run(repo, "lesson", "list");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual("lessons: []\nnext: \"" + Next + "\"\n", LessonTestSupport.Lf(result.Out));
        CollectionAssert.AreEqual(new[] { "lessons" }, Directory.GetFileSystemEntries(repo.PathOf(".arv")).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void List_Toon_OrdersByCountThenId_AndListsSkippedFiles()
    {
        using var repo = RepoWithLessons();

        var result = Run(repo, "lesson", "list");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "lessons[3]{id,count,title,file}:\n"
            + "  compare-strings-ordinally,2,Compare strings ordinally,.arv/lessons/compare-strings-ordinally.md\n"
            + "  use-ordinal,2,Use ordinal comparison,.arv/lessons/use-ordinal.md\n"
            + "  lesson-3fa1c2d4,1,Не змінюй робоче дерево,.arv/lessons/lesson-3fa1c2d4.md\n"
            + "skipped[1]: .arv/lessons/broken.md\n"
            + "next: \"" + Next + "\"\n",
            LessonTestSupport.Lf(result.Out));
    }

    [TestMethod]
    public void List_Json_HasSkippedOnlyWhenPresent()
    {
        using var repo = RepoWithLessons();

        var result = Run(repo, "--format", "json", "lesson", "list");

        Assert.AreEqual(0, result.Code, result.Err);
        using var doc = JsonDocument.Parse(result.Out);
        var root = doc.RootElement;
        CollectionAssert.AreEqual(new[] { "lessons", "skipped", "next" }, root.EnumerateObject().Select(p => p.Name).ToArray());
        var first = root.GetProperty("lessons")[0];
        CollectionAssert.AreEqual(new[] { "id", "count", "title", "file" }, first.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual("compare-strings-ordinally", first.GetProperty("id").GetString());
        Assert.AreEqual(2, first.GetProperty("count").GetInt32());
        Assert.AreEqual("Не змінюй робоче дерево", root.GetProperty("lessons")[2].GetProperty("title").GetString());
        Assert.AreEqual(".arv/lessons/broken.md", root.GetProperty("skipped")[0].GetString());
        Assert.AreEqual(Next, root.GetProperty("next").GetString());

        File.Delete(repo.PathOf(".arv/lessons/broken.md"));
        using var clean = JsonDocument.Parse(Run(repo, "--format", "json", "lesson", "list").Out);
        Assert.IsFalse(clean.RootElement.TryGetProperty("skipped", out _));
    }

    [TestMethod]
    public void List_Human_AlignsColumns()
    {
        using var repo = RepoWithLessons();

        var result = RunInTerminal(repo, "lesson", "list");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "3 lessons:\n"
            + "   2  compare-strings-ordinally  Compare strings ordinally\n"
            + "   2  use-ordinal                Use ordinal comparison\n"
            + "   1  lesson-3fa1c2d4            Не змінюй робоче дерево\n"
            + "Skipped (cannot read): .arv/lessons/broken.md\n"
            + "Next: " + Next + "\n",
            LessonTestSupport.Lf(result.Out));
    }

    [TestMethod]
    public void List_Human_Empty()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = RunInTerminal(repo, "lesson", "list");

        Assert.AreEqual("No lessons yet.\nNext: " + Next + "\n", LessonTestSupport.Lf(result.Out));
    }

    [TestMethod]
    public void List_ShowsHandEditedTitle() // US4-4
    {
        using var repo = RepoWithLessons();
        var path = LessonPath(repo, "use-ordinal");
        File.WriteAllText(path, File.ReadAllText(path).Replace("title: Use ordinal comparison", "title: Edited by hand", StringComparison.Ordinal));

        var result = Run(repo, "lesson", "list");

        StringAssert.Contains(LessonTestSupport.Lf(result.Out), "  use-ordinal,2,Edited by hand,.arv/lessons/use-ordinal.md\n");
    }

    [TestMethod]
    public void List_ExtraArgument_Fails()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = Run(repo, "lesson", "list", "extra");

        Assert.AreEqual(1, result.Code);
        Assert.AreEqual("arv: unexpected argument 'extra' for 'lesson list'. Run 'arv lesson list --help'.\n", LessonTestSupport.Lf(result.Err));
    }

    [TestMethod]
    public void List_Help_PrintsUsage()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = Run(repo, "lesson", "list", "--help");

        Assert.AreEqual(0, result.Code);
        StringAssert.StartsWith(LessonTestSupport.Lf(result.Out), "Usage: arv lesson list\n");
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")));
    }
}
