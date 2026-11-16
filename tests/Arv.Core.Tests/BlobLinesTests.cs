using Arv.Core;
using Arv.Core.Diffs;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class BlobLinesTests
{
    private static (TempGitRepo Repo, RepoInfo Info, Git Git) Setup()
    {
        var repo = new TempGitRepo();
        repo.WriteFile("crlf.txt", "first\r\nsecond\r\n");
        repo.WriteFile("nonl.txt", "only line");
        repo.WriteFile("empty.txt", string.Empty);
        repo.WriteFile("two.txt", "a\nb\n");
        repo.WriteFile("dir/with space й.txt", "x\ny\nz");
        repo.Commit("files");
        return (repo, new RepoInfo(repo.Root, Path.Combine(repo.Root, ".git")), new Git(environment: repo.GitEnvironment));
    }

    [TestMethod]
    public void Count_CountsLinesPerR_LINES_1()
    {
        var (repo, info, git) = Setup();
        using (repo)
        {
            Assert.AreEqual(2, BlobLines.Count(info, git, "HEAD", "crlf.txt"));
            Assert.AreEqual(1, BlobLines.Count(info, git, "HEAD", "nonl.txt"));
            Assert.AreEqual(0, BlobLines.Count(info, git, "HEAD", "empty.txt"));
            Assert.AreEqual(2, BlobLines.Count(info, git, "HEAD", "two.txt"));
        }
    }

    [TestMethod]
    public void Count_PathWithSpaceAndCyrillic_IsFound()
    {
        var (repo, info, git) = Setup();
        using (repo)
        {
            Assert.AreEqual(3, BlobLines.Count(info, git, "HEAD", "dir/with space й.txt"));
        }
    }

    [TestMethod]
    public void Count_ByTreeHash_Works()
    {
        var (repo, info, git) = Setup();
        using (repo)
        {
            var tree = repo.RunGit("rev-parse", "HEAD^{tree}").Trim();

            Assert.AreEqual(2, BlobLines.Count(info, git, tree, "crlf.txt"));
        }
    }

    [TestMethod]
    public void Count_MissingPathOrDirectory_ReturnsNull()
    {
        var (repo, info, git) = Setup();
        using (repo)
        {
            Assert.IsNull(BlobLines.Count(info, git, "HEAD", "missing.txt"));
            Assert.IsNull(BlobLines.Count(info, git, "HEAD", "dir"));
        }
    }
}
