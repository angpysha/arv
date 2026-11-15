using Arv.Cli.Tests.TestSupport;
using Arv.Cli.Web;

namespace Arv.Cli.Tests;

/// <summary>US4: the web build is embedded in the arv assembly (FR-026..FR-028).</summary>
[TestClass]
public sealed class EmbeddedWebTests
{
    private static string DistDirectory()
    {
        if (!EmbeddedWeb.IsAvailable)
        {
            Assert.Inconclusive("The web UI was not embedded (built with -p:ArvSkipWeb=true and no web/dist).");
        }

        return Path.Combine(RepoRootFinder.Find(), "web", "dist");
    }

    [TestMethod]
    public void IndexHtml_MatchesBuiltFileByteForByte()
    {
        var dist = DistDirectory();

        Assert.IsTrue(EmbeddedWeb.TryRead("index.html", out var content));
        CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(dist, "index.html")), content);
    }

    [TestMethod]
    public void List_ContainsEveryDistFile_WithForwardSlashes()
    {
        var dist = DistDirectory();
        var expected = Directory.EnumerateFiles(dist, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dist, f).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        var actual = EmbeddedWeb.List();

        CollectionAssert.AreEqual(expected, actual.ToArray(), "embedded: " + string.Join(", ", actual) + " | dist: " + string.Join(", ", expected));
        Assert.IsTrue(actual.Any(p => p.StartsWith("assets/", StringComparison.Ordinal)), "expected files under assets/");
        foreach (var path in actual)
        {
            Assert.IsTrue(EmbeddedWeb.TryRead(path, out var bytes), path);
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(dist, path)), bytes, path);
        }
    }

    [TestMethod]
    public void MissingPath_ReturnsFalse_WithoutThrowing()
    {
        Assert.IsFalse(EmbeddedWeb.TryRead("nope.txt", out var content));
        Assert.IsEmpty(content);
        Assert.IsFalse(EmbeddedWeb.TryRead("assets", out _));
    }
}
