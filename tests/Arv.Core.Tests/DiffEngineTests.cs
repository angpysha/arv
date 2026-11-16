using System.Text;
using Arv.Core;
using Arv.Core.Diffs;
using Arv.Core.Snapshots;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class DiffEngineTests
{
    private static readonly byte[] PngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    private static Git GitFor(TempGitRepo repo) => new(environment: repo.GitEnvironment);

    private static RepoInfo Locate(TempGitRepo repo) => RepoLocator.Locate(repo.Root, GitFor(repo));

    private static TreeDiff Diff(TempGitRepo repo, string fromSha, string toSha) =>
        DiffEngine.Compute(Locate(repo), GitFor(repo), fromSha + "^{tree}", toSha + "^{tree}");

    private static string Lines(int count, string prefix = "line")
    {
        var sb = new StringBuilder();
        for (var i = 1; i <= count; i++)
        {
            sb.Append(prefix).Append(' ').Append(i).Append('\n');
        }

        return sb.ToString();
    }

    private static DiffLine[] AllLines(FileDiff file) => file.Hunks.SelectMany(h => h.Lines).ToArray();

    [TestMethod]
    public void Compute_ModifiedFile_HasLineNumbersOnBothSides()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("a.txt", "one\ntwo\nthree\nfour\n");
        var from = repo.Commit("a");
        repo.WriteFile("a.txt", "one\nTWO\nthree\nfour\nfive\n");
        var to = repo.Commit("b");

        var diff = Diff(repo, from, to);

        var file = diff.Files.Single();
        Assert.AreEqual("a.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Modified, file.Status);
        Assert.IsNull(file.OldPath);
        Assert.AreEqual("100644", file.OldMode);
        Assert.AreEqual("100644", file.NewMode);
        Assert.AreEqual(2, file.Added);
        Assert.AreEqual(1, file.Deleted);
        Assert.IsFalse(file.IsBinary);
        Assert.IsFalse(file.IsTooLarge);

        var hunk = file.Hunks.Single();
        Assert.AreEqual(1, hunk.OldStart);
        Assert.AreEqual(4, hunk.OldCount);
        Assert.AreEqual(1, hunk.NewStart);
        Assert.AreEqual(5, hunk.NewCount);

        var lines = hunk.Lines;
        Assert.HasCount(6, lines);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Context, OldLine = 1, NewLine = 1, Text = "one" }, lines[0]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = 2, Text = "two" }, lines[1]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 2, Text = "TWO" }, lines[2]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Context, OldLine = 3, NewLine = 3, Text = "three" }, lines[3]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Context, OldLine = 4, NewLine = 4, Text = "four" }, lines[4]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 5, Text = "five" }, lines[5]);
    }

    [TestMethod]
    public void Compute_AddedFileInNewNestedDirectory()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.WriteFile("a/b/c/new.txt", "x\ny\n");
        var to = repo.Commit("add");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual("a/b/c/new.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Added, file.Status);
        Assert.IsNull(file.OldMode);
        Assert.AreEqual("100644", file.NewMode);
        Assert.AreEqual(2, file.Added);
        Assert.AreEqual(0, file.Deleted);
        var lines = AllLines(file);
        Assert.HasCount(2, lines);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 1, Text = "x" }, lines[0]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 2, Text = "y" }, lines[1]);
    }

    [TestMethod]
    public void Compute_DeletedFile()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("gone.txt", "bye\n");
        var from = repo.Commit("add");
        File.Delete(repo.PathOf("gone.txt"));
        var to = repo.Commit("delete");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual("gone.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Deleted, file.Status);
        Assert.AreEqual("100644", file.OldMode);
        Assert.IsNull(file.NewMode);
        Assert.AreEqual(0, file.Added);
        Assert.AreEqual(1, file.Deleted);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = 1, Text = "bye" }, AllLines(file).Single());
    }

    [TestMethod]
    public void Compute_PureRename_HasNoHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("old.txt", Lines(5));
        var from = repo.Commit("add");
        repo.CreateDirectory("dir");
        File.Move(repo.PathOf("old.txt"), repo.PathOf("dir/new.txt"));
        var to = repo.Commit("rename");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual(FileChangeStatus.Renamed, file.Status);
        Assert.AreEqual("dir/new.txt", file.Path);
        Assert.AreEqual("old.txt", file.OldPath);
        Assert.AreEqual(0, file.Added);
        Assert.AreEqual(0, file.Deleted);
        Assert.IsEmpty(file.Hunks);
    }

    [TestMethod]
    public void Compute_RenameWithEdit_HasHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("old.txt", Lines(10));
        var from = repo.Commit("add");
        File.Delete(repo.PathOf("old.txt"));
        repo.WriteFile("new.txt", Lines(10).Replace("line 5\n", "line five\n", StringComparison.Ordinal));
        var to = repo.Commit("rename+edit");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual(FileChangeStatus.Renamed, file.Status);
        Assert.AreEqual("new.txt", file.Path);
        Assert.AreEqual("old.txt", file.OldPath);
        Assert.AreEqual(1, file.Added);
        Assert.AreEqual(1, file.Deleted);
        var changed = AllLines(file).Where(l => l.Kind != DiffLineKind.Context).ToArray();
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = 5, Text = "line 5" }, changed[0]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 5, Text = "line five" }, changed[1]);
    }

    [TestMethod]
    public void Compute_BinaryFile_IsBinaryWithoutHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        File.WriteAllBytes(repo.PathOf("img.png"), PngBytes);
        repo.WriteFile("after.txt", "text\n");
        var to = repo.Commit("binary");

        var files = Diff(repo, from, to).Files;

        Assert.HasCount(2, files);
        Assert.AreEqual("after.txt", files[0].Path);
        Assert.AreEqual(1, files[0].Added);
        Assert.HasCount(1, files[0].Hunks);

        var png = files[1];
        Assert.AreEqual("img.png", png.Path);
        Assert.AreEqual(FileChangeStatus.Added, png.Status);
        Assert.IsTrue(png.IsBinary);
        Assert.IsFalse(png.IsTooLarge);
        Assert.AreEqual(0, png.Added);
        Assert.AreEqual(0, png.Deleted);
        Assert.IsEmpty(png.Hunks);
    }

    [TestMethod]
    public void Compute_FileOverChangedLineLimit_IsTooLargeWithoutHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.WriteFile("big.txt", Lines(DiffLimits.MaxChangedLines + 1));
        repo.WriteFile("small.txt", "s\n");
        var to = repo.Commit("big");

        var files = Diff(repo, from, to).Files;

        Assert.HasCount(2, files);
        var big = files[0];
        Assert.AreEqual("big.txt", big.Path);
        Assert.IsTrue(big.IsTooLarge);
        Assert.IsFalse(big.IsBinary);
        Assert.AreEqual(DiffLimits.MaxChangedLines + 1, big.Added);
        Assert.IsEmpty(big.Hunks);

        Assert.AreEqual("small.txt", files[1].Path);
        Assert.IsFalse(files[1].IsTooLarge);
        Assert.AreEqual("s", AllLines(files[1]).Single().Text);
    }

    [TestMethod]
    public void Compute_PatchSectionOverByteLimit_IsTooLarge_AndKeepsPairing()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        var longLine = new string('x', 400 * 1024);
        repo.WriteFile("long.txt", longLine + "\n" + longLine + "\n" + longLine + "\n");
        repo.WriteFile("short.txt", "s\n");
        var to = repo.Commit("long lines");

        var files = Diff(repo, from, to).Files;

        Assert.HasCount(2, files);
        var big = files[0];
        Assert.AreEqual("long.txt", big.Path);
        Assert.IsTrue(big.IsTooLarge);
        Assert.AreEqual(3, big.Added);
        Assert.IsEmpty(big.Hunks);

        Assert.AreEqual("short.txt", files[1].Path);
        Assert.IsFalse(files[1].IsTooLarge);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 1, Text = "s" }, AllLines(files[1]).Single());
    }

    [TestMethod]
    public void Compute_FileAtChangedLineLimit_KeepsHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.WriteFile("edge.txt", Lines(DiffLimits.MaxChangedLines));
        var to = repo.Commit("edge");

        var file = Diff(repo, from, to).Files.Single();

        Assert.IsFalse(file.IsTooLarge);
        Assert.HasCount(DiffLimits.MaxChangedLines, AllLines(file));
    }

    [TestMethod]
    public void Compute_EmptyAddedFile_HasNoHunks()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.WriteFile("empty.txt", string.Empty);
        var to = repo.Commit("empty");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual("empty.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Added, file.Status);
        Assert.AreEqual(0, file.Added);
        Assert.IsFalse(file.IsBinary);
        Assert.IsEmpty(file.Hunks);
    }

    [TestMethod]
    public void Compute_LfToCrlf_IsAChange_AndKeepsCarriageReturn()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("crlf.txt", "a\nb\n");
        var from = repo.Commit("lf");
        repo.WriteFile("crlf.txt", "a\r\nb\r\n");
        var to = repo.Commit("crlf");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual(2, file.Added);
        Assert.AreEqual(2, file.Deleted);
        var lines = AllLines(file);
        CollectionAssert.AreEqual(new[] { "a", "b" }, lines.Where(l => l.Kind == DiffLineKind.Deleted).Select(l => l.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "a\r", "b\r" }, lines.Where(l => l.Kind == DiffLineKind.Added).Select(l => l.Text).ToArray());
    }

    [TestMethod]
    public void Compute_CrlfToLf_OldSideKeepsCarriageReturn()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("crlf.txt", "a\r\nb\r\n");
        var from = repo.Commit("crlf");
        repo.WriteFile("crlf.txt", "a\nb\n");
        var to = repo.Commit("lf");

        var lines = AllLines(Diff(repo, from, to).Files.Single());

        CollectionAssert.AreEqual(new[] { "a\r", "b\r" }, lines.Where(l => l.Kind == DiffLineKind.Deleted).Select(l => l.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b" }, lines.Where(l => l.Kind == DiffLineKind.Added).Select(l => l.Text).ToArray());
    }

    [TestMethod]
    public void Compute_NoNewlineAtEnd_MarksLastLine()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("n.txt", "a\nb");
        var from = repo.Commit("no eol");
        repo.WriteFile("n.txt", "a\nb\nc");
        var to = repo.Commit("still no eol");

        var lines = AllLines(Diff(repo, from, to).Files.Single());

        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Context, OldLine = 1, NewLine = 1, Text = "a" }, lines[0]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = 2, Text = "b", NoNewlineAtEnd = true }, lines[1]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 2, Text = "b" }, lines[2]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 3, Text = "c", NoNewlineAtEnd = true }, lines[3]);
        Assert.HasCount(4, lines);
    }

    [TestMethod]
    public void Compute_ArvEntries_AreFiltered_WithoutShiftingOtherFiles()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".arv/x", "arv data\n");
        repo.WriteFile(".arv/moved.txt", Lines(5, "moved"));
        repo.WriteFile("a.txt", "a\n");
        repo.WriteFile("z.txt", "z\n");
        var from = repo.Commit("with .arv");
        File.Delete(repo.PathOf(".arv/x"));
        File.Move(repo.PathOf(".arv/moved.txt"), repo.PathOf("moved.txt"));
        repo.WriteFile(".arv/new", "new arv data\n");
        repo.WriteFile("a.txt", "a2\n");
        repo.WriteFile("z.txt", "z2\n");
        var to = repo.Commit("without .arv");

        var files = Diff(repo, from, to).Files;

        CollectionAssert.AreEqual(new[] { "a.txt", "z.txt" }, files.Select(f => f.Path).ToArray());
        Assert.AreEqual("a2", AllLines(files[0]).Single(l => l.Kind == DiffLineKind.Added).Text);
        Assert.AreEqual("z2", AllLines(files[1]).Single(l => l.Kind == DiffLineKind.Added).Text);
    }

    [TestMethod]
    public void Compute_PathWithSpaceAccentAndCyrillic_IsUnquoted()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var from = repo.RunGit("rev-parse", "HEAD").Trim();
        const string path = "dir with space/кирилиця é.txt";
        repo.WriteFile(path, "текст\n");
        var to = repo.Commit("unicode");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual(path, file.Path);
        Assert.AreEqual("текст", AllLines(file).Single().Text);
    }

    [TestMethod]
    public void Compute_PathWithTab_IsUnquoted()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows file systems do not allow tabs in file names.");
        }

        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("a\tb.txt", "1\n");
        var from = repo.Commit("tab");
        repo.WriteFile("a\tb.txt", "2\n");
        var to = repo.Commit("tab edit");

        var file = Diff(repo, from, to).Files.Single();

        Assert.AreEqual("a\tb.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Modified, file.Status);
        Assert.HasCount(2, AllLines(file));
    }

    [TestMethod]
    public void Compute_TypeChangeFileToSymlink_IsOneModifiedFile()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Symlinks need special privileges on Windows.");
        }

        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("target.txt", "target\n");
        repo.WriteFile("link", "plain\n");
        repo.WriteFile("zz.txt", "z\n");
        var from = repo.Commit("file");
        File.Delete(repo.PathOf("link"));
        try
        {
            File.CreateSymbolicLink(repo.PathOf("link"), "target.txt");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive("Cannot create a symlink: " + e.Message);
        }

        repo.WriteFile("zz.txt", "z2\n");
        var to = repo.Commit("symlink");

        var files = Diff(repo, from, to).Files;

        CollectionAssert.AreEqual(new[] { "link", "zz.txt" }, files.Select(f => f.Path).ToArray());
        var link = files[0];
        Assert.AreEqual(FileChangeStatus.Modified, link.Status);
        Assert.AreEqual("100644", link.OldMode);
        Assert.AreEqual("120000", link.NewMode);
        var lines = AllLines(link);
        Assert.HasCount(2, lines);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = 1, Text = "plain" }, lines[0]);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 1, Text = "target.txt", NoNewlineAtEnd = true }, lines[1]);

        Assert.AreEqual("z2", AllLines(files[1]).Single(l => l.Kind == DiffLineKind.Added).Text);
    }

    [TestMethod]
    public void Compute_IdenticalTrees_IsEmpty()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var sha = repo.RunGit("rev-parse", "HEAD").Trim();

        Assert.IsEmpty(Diff(repo, sha, sha).Files);
    }

    [TestMethod]
    public void Compute_BadTreeish_ThrowsArvException()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var sha = repo.RunGit("rev-parse", "HEAD").Trim();

        var e = Assert.Throws<ArvException>(() =>
            DiffEngine.Compute(Locate(repo), GitFor(repo), sha + "^{tree}", "0123456789abcdef0123456789abcdef01234567"));

        Assert.Contains("cannot compute the diff", e.Message);
        Assert.Contains("0123456789abcdef0123456789abcdef01234567", e.Message);
    }

    [TestMethod]
    public void Compute_SnapshotTrees_InterdiffShowsOnlyNewChanges()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var info = Locate(repo);
        var git = GitFor(repo);
        repo.WriteFile("work.txt", "first\n");
        var tree1 = Snapshotter.ComputeTree(info, git);
        repo.WriteFile("work.txt", "first\nsecond\n");
        repo.WriteFile("extra/new.txt", "new\n");
        var tree2 = Snapshotter.ComputeTree(info, git);

        var files = DiffEngine.Compute(info, git, tree1, tree2).Files;

        Assert.HasCount(2, files);
        Assert.AreEqual("extra/new.txt", files[0].Path);
        Assert.AreEqual(FileChangeStatus.Added, files[0].Status);
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 1, Text = "new" }, AllLines(files[0]).Single());

        Assert.AreEqual("work.txt", files[1].Path);
        Assert.AreEqual(FileChangeStatus.Modified, files[1].Status);
        Assert.AreEqual(1, files[1].Added);
        Assert.AreEqual(0, files[1].Deleted);
        var changed = AllLines(files[1]).Where(l => l.Kind != DiffLineKind.Context).ToArray();
        Assert.AreEqual(new DiffLine { Kind = DiffLineKind.Added, NewLine = 2, Text = "second" }, changed.Single());
    }
}
