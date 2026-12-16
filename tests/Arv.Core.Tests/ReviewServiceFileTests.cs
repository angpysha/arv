using Arv.Core.Diffs;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="ReviewService.GetRoundFile"/>: file text of a round snapshot (markdown preview).</summary>
[TestClass]
public sealed class ReviewServiceFileTests
{
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Repo = new TempGitRepo(withInitialCommit: true);
            Repo.SwitchNewBranch("feature");
            var git = new Git(environment: Repo.GitEnvironment);
            var info = RepoLocator.Locate(Repo.Root, git);
            Store = ArvStore.Open(info);
            Service = new ReviewService(info, Store, git);
        }

        public TempGitRepo Repo { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        public ReviewId Submit(string summary) => Service.Submit(summary, null).Review;

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    [TestMethod]
    public void GetRoundFile_ReturnsTextOfThatRound_NotTheWorkTree()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("docs/spec.md", "# Spec\n\nround one\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("docs/spec.md", "# Spec\n\nround two\n");
        f.Submit("round 2");
        f.Repo.WriteFile("docs/spec.md", "# Spec\n\nunsubmitted\n");

        Assert.AreEqual("# Spec\n\nround one\n", f.Service.GetRoundFile(id, 1, "docs/spec.md"));
        Assert.AreEqual("# Spec\n\nround two\n", f.Service.GetRoundFile(id, 2, "docs/spec.md"));
    }

    [TestMethod]
    public void GetRoundFile_UnchangedFileOfTheSnapshot_IsServed()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "a\n");
        var id = f.Submit("round 1");

        // README.md comes from the initial commit and is not part of the diff, but is in the snapshot.
        Assert.IsFalse(string.IsNullOrEmpty(f.Service.GetRoundFile(id, 1, "README.md")));
    }

    [TestMethod]
    public void GetRoundFile_KeepsCrlf_AndDropsBom()
    {
        using var f = new Fixture();
        File.WriteAllBytes(f.Repo.PathOf("crlf.md"), [0xEF, 0xBB, 0xBF, (byte)'x', (byte)'\r', (byte)'\n', (byte)'y', (byte)'\r', (byte)'\n']);
        var id = f.Submit("round 1");

        Assert.AreEqual("x\r\ny\r\n", f.Service.GetRoundFile(id, 1, "crlf.md"));
    }

    [TestMethod]
    public void GetRoundFile_MissingFileOrDirectory_IsNotFound()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("docs/spec.md", "x\n");
        var id = f.Submit("round 1");

        Assert.AreEqual(ReviewErrorKind.NotFound, Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 1, "nope.md")).Kind);
        Assert.AreEqual(ReviewErrorKind.NotFound, Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 1, "docs")).Kind);
    }

    [TestMethod]
    public void GetRoundFile_MissingReviewOrRound_IsNotFound()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.md", "x\n");
        var id = f.Submit("round 1");

        Assert.AreEqual(ReviewErrorKind.NotFound, Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(new ReviewId(9), 1, "a.md")).Kind);
        Assert.AreEqual(ReviewErrorKind.NotFound, Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 2, "a.md")).Kind);
    }

    [TestMethod]
    public void GetRoundFile_BinaryFile_IsInvalid()
    {
        using var f = new Fixture();
        File.WriteAllBytes(f.Repo.PathOf("bin.md"), [(byte)'a', 0, (byte)'b']);
        var id = f.Submit("round 1");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 1, "bin.md"));
        Assert.AreEqual(ReviewErrorKind.Invalid, ex.Kind);
        StringAssert.Contains(ex.Message, "binary");
    }

    [TestMethod]
    public void GetRoundFile_OverSizeLimit_IsInvalid()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("big.md", new string('x', DiffLimits.MaxPatchBytes + 1));
        var id = f.Submit("round 1");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 1, "big.md"));
        Assert.AreEqual(ReviewErrorKind.Invalid, ex.Kind);
        StringAssert.Contains(ex.Message, "too large");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("../outside.md")]
    [DataRow("docs/../a.md")]
    [DataRow("./a.md")]
    [DataRow("/a.md")]
    [DataRow("docs//a.md")]
    [DataRow("docs\\a.md")]
    [DataRow("HEAD:a.md")]
    [DataRow(".arv/arv.db")]
    public void GetRoundFile_BadPath_IsInvalid(string path)
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.md", "x\n");
        var id = f.Submit("round 1");

        Assert.AreEqual(ReviewErrorKind.Invalid, Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundFile(id, 1, path)).Kind);
    }
}
