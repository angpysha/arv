using System.Text;
using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Core.Tests.Lessons;

/// <summary>T006: <see cref="LessonDirectory"/> — listing, reading, atomic writes (contracts/lesson-file.md, R-ATOMIC-1).</summary>
[TestClass]
public sealed class LessonDirectoryTests
{
    private TempGitRepo repo = null!;
    private LessonDirectory dir = null!;

    [TestInitialize]
    public void Init()
    {
        repo = new TempGitRepo();
        dir = new LessonDirectory(repo.Root);
    }

    [TestCleanup]
    public void Cleanup() => repo.Dispose();

    private static LessonOccurrence Occ(long thread) =>
        new("2026-11-25", "3f9a0c1b2d4e", new ReviewId(1), new ThreadId(thread), "feature", "src/a.cs", 3, 5);

    private static string NewFile(string title, int extraOccurrences = 0)
    {
        var model = LessonFile.CreateNew(title, "Body of " + title, Occ(1));
        for (var i = 0; i < extraOccurrences; i++)
        {
            model = LessonFile.AddOccurrence(model, Occ(i + 2));
        }

        return LessonFile.Render(model);
    }

    [TestMethod]
    public void Path_IsUnderArvLessons_AndRelativePathUsesSlash()
    {
        Assert.AreEqual(Path.Combine(repo.Root, ".arv", "lessons"), dir.Path);
        Assert.AreEqual(".arv/lessons/a-b.md", LessonDirectory.RelativePath("a-b"));
    }

    [TestMethod]
    public void List_WithoutDirectory_IsEmpty_AndDoesNotCreateIt()
    {
        var catalog = dir.List();

        Assert.AreEqual(0, catalog.Lessons.Count);
        Assert.AreEqual(0, catalog.Skipped.Count);
        Assert.IsFalse(Directory.Exists(dir.Path));
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void WriteAtomic_CreatesDirectory_WritesLfWithoutBom_LeavesNoTemporaryFiles()
    {
        var text = NewFile("Compare strings");
        dir.WriteAtomic("compare-strings", text);

        var path = Path.Combine(dir.Path, "compare-strings.md");
        var bytes = File.ReadAllBytes(path);
        Assert.AreEqual(text, Encoding.UTF8.GetString(bytes));
        Assert.IsFalse(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "no BOM");
        CollectionAssert.AreEqual(new[] { "compare-strings.md" }, Directory.GetFiles(dir.Path).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void WriteAtomic_ReplacesExisting_KeepingItsSpelling()
    {
        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(Path.Combine(dir.Path, "Mixed-Case.md"), NewFile("Old"));

        dir.WriteAtomic("mixed-case", NewFile("New"));

        var files = Directory.GetFiles(dir.Path).Select(Path.GetFileName).ToArray();
        Assert.AreEqual(1, files.Length);
        if (!OperatingSystem.IsLinux())
        {
            // Case-insensitive file systems (macOS, Windows): the existing name is kept.
            Assert.AreEqual("Mixed-Case.md", files[0]);
        }

        StringAssert.Contains(File.ReadAllText(Path.Combine(dir.Path, files[0]!)), "title: New");
    }

    [TestMethod]
    public void WriteAtomic_RejectsInvalidId()
    {
        Assert.ThrowsExactly<ArgumentException>(() => dir.WriteAtomic("../evil", "x"));
        Assert.ThrowsExactly<ArgumentException>(() => dir.WriteAtomic("Upper", "x"));
    }

    [TestMethod]
    public void WriteAtomic_FailureLeavesNoTemporaryFile()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("read-only directories are a POSIX permission test");
            return;
        }

        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(Path.Combine(dir.Path, "kept.md"), NewFile("Kept"));
        File.SetUnixFileMode(dir.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => dir.WriteAtomic("new-one", NewFile("New one")));
        }
        finally
        {
            File.SetUnixFileMode(dir.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        CollectionAssert.AreEqual(new[] { "kept.md" }, Directory.GetFiles(dir.Path).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void List_SortsByCountThenId_AndSkipsBrokenAndInvalidNames()
    {
        dir.WriteAtomic("b-lesson", NewFile("B", extraOccurrences: 1));
        dir.WriteAtomic("a-lesson", NewFile("A"));
        dir.WriteAtomic("c-lesson", NewFile("C", extraOccurrences: 1));
        File.WriteAllText(Path.Combine(dir.Path, "broken.md"), "no front matter\n");
        File.WriteAllText(Path.Combine(dir.Path, "Bad_Name.md"), NewFile("Bad"));
        File.WriteAllText(Path.Combine(dir.Path, "notes.txt"), "ignored");
        Directory.CreateDirectory(Path.Combine(dir.Path, "nested"));
        File.WriteAllText(Path.Combine(dir.Path, "nested", "deep.md"), NewFile("Deep"));

        var catalog = dir.List();

        CollectionAssert.AreEqual(new[] { "b-lesson", "c-lesson", "a-lesson" }, catalog.Lessons.Select(l => l.Id).ToArray());
        CollectionAssert.AreEqual(new[] { 2, 2, 1 }, catalog.Lessons.Select(l => l.Count).ToArray());
        CollectionAssert.AreEqual(new[] { ".arv/lessons/Bad_Name.md", ".arv/lessons/broken.md" }, catalog.Skipped.ToArray());
        Assert.AreEqual(".arv/lessons/b-lesson.md", catalog.Lessons[0].RelativePath);
        Assert.AreEqual("B", catalog.Lessons[0].Title);
        Assert.AreEqual(2, catalog.Lessons[0].Occurrences.Count);
    }

    [TestMethod]
    public void TryRead_MissingAndBroken_GiveReasons()
    {
        Assert.IsFalse(dir.TryRead("nope", out _, out var missing));
        Assert.AreEqual("not found", missing);

        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(Path.Combine(dir.Path, "broken.md"), "---\ncount: 1\n---\n\nBody\n");
        Assert.IsFalse(dir.TryRead("broken", out _, out var broken));
        Assert.IsFalse(string.IsNullOrEmpty(broken));
    }

    [TestMethod]
    public void TryRead_AcceptsCrlfAndBom_AndIsCaseInsensitive()
    {
        Directory.CreateDirectory(dir.Path);
        var text = "﻿" + NewFile("Windows file").Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(dir.Path, "windows-file.md"), text, new UTF8Encoding(false));

        Assert.IsTrue(dir.TryRead("windows-file", out var lesson, out var error), error);
        Assert.AreEqual("Windows file", lesson.Title);
        Assert.IsTrue(dir.Exists("WINDOWS-FILE"));
    }

    [TestMethod]
    public void ExistingNames_IncludesUnparseableFiles()
    {
        Directory.CreateDirectory(dir.Path);
        File.WriteAllText(Path.Combine(dir.Path, "broken.md"), "x");
        dir.WriteAtomic("ok", NewFile("Ok lesson"));

        CollectionAssert.AreEqual(new[] { "broken", "ok" }, dir.ExistingNames().ToArray());
    }
}
