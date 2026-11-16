using Arv.Core.Diffs;

namespace Arv.Core.Tests;

[TestClass]
public sealed class RawDiffParserTests
{
    // Bytes of `git -c core.quotepath=off diff-tree -r -z -M -l0 --raw --numstat A B` (git 2.49)
    // for: binary change, CRLF edit, deletion, empty added file, modification, mode-only change,
    // no-final-newline edit, R094, R100, added path with space/é/Cyrillic, added path with a tab.
    private static readonly byte[] Fixture =
    [
        .. ":100644 100644 8352675d67aed6625ece79af41c27fdb4ee2e867 a903574af00b573ad9bdb2bccf8d93ed00c675de M\0bin.dat\0"u8,
        .. ":100644 100644 bd956ea759f311f6ba5b6f0cc2f33b9b3b1c1b17 a3b3f92f309c4f1438fbdf47315b9bcb21cd048a M\0crlf.txt\0"u8,
        .. ":100644 000000 b77b4eb1d946f923f61785536da9ca5af6909f06 0000000000000000000000000000000000000000 D\0del.txt\0"u8,
        .. ":000000 100644 0000000000000000000000000000000000000000 e69de29bb2d1d6434b8b29ae775ad8c2e48c5391 A\0empty.txt\0"u8,
        .. ":100644 100644 de980441c3ab03a8c07dda1ad27b8a11f39deb1e 7be73ce3c1b1cdaea86e8168dfee8575175953bf M\0mod.txt\0"u8,
        .. ":100644 100755 28ce6a8b26aa170e1de65536fe8abe1832bd3242 28ce6a8b26aa170e1de65536fe8abe1832bd3242 M\0mode.sh\0"u8,
        .. ":100644 100644 1a9d148bf98de813bde551440c93d0af108af1b3 7adf2e50d93981ee83810afbd3ab196550ea123c M\0nonl.txt\0"u8,
        .. ":100644 100644 e8823e1766638e70fd9e260913a383f8fe68a237 a86ab4f32d64b7df4b046c93b407da0a136874e7 R094\0ren2.txt\0ren2b.txt\0"u8,
        .. ":100644 100644 0ff3bbb9c8bba2291654cd64067fa417ff54c508 0ff3bbb9c8bba2291654cd64067fa417ff54c508 R100\0ren.txt\0renamed.txt\0"u8,
        .. ":000000 100644 0000000000000000000000000000000000000000 bca70f35318f31dd1d1d1d2d2e64c19b880899ff A\0sp ace é кир.txt\0"u8,
        .. ":000000 100644 0000000000000000000000000000000000000000 718f4d2ff533cf8ead8d3556cf43912bd245fbc4 A\0ta\tb.txt\0"u8,
        .. "-\t-\tbin.dat\0"u8,
        .. "1\t1\tcrlf.txt\0"u8,
        .. "0\t2\tdel.txt\0"u8,
        .. "0\t0\tempty.txt\0"u8,
        .. "1\t1\tmod.txt\0"u8,
        .. "0\t0\tmode.sh\0"u8,
        .. "1\t1\tnonl.txt\0"u8,
        .. "1\t1\t\0ren2.txt\0ren2b.txt\0"u8,
        .. "0\t0\t\0ren.txt\0renamed.txt\0"u8,
        .. "1\t0\tsp ace é кир.txt\0"u8,
        .. "1\t0\tta\tb.txt\0"u8,
    ];

    private static IReadOnlyList<RawDiffEntry> ParseFixture() => RawDiffParser.Parse(Fixture);

    private static RawDiffEntry Entry(string path) => ParseFixture().Single(e => e.Path == path);

    [TestMethod]
    public void Parse_Fixture_ReturnsAllFilesInGitOrder()
    {
        var paths = ParseFixture().Select(e => e.Path).ToArray();

        CollectionAssert.AreEqual(
            new[] { "bin.dat", "crlf.txt", "del.txt", "empty.txt", "mod.txt", "mode.sh", "nonl.txt", "ren2b.txt", "renamed.txt", "sp ace é кир.txt", "ta\tb.txt" },
            paths);
    }

    [TestMethod]
    public void Parse_Modified()
    {
        var e = Entry("mod.txt");

        Assert.AreEqual(FileChangeStatus.Modified, e.Status);
        Assert.IsNull(e.OldPath);
        Assert.AreEqual("100644", e.OldMode);
        Assert.AreEqual("100644", e.NewMode);
        Assert.IsFalse(e.IsBinary);
        Assert.IsFalse(e.IsTypeChange);
        Assert.AreEqual(1, e.Added);
        Assert.AreEqual(1, e.Deleted);
    }

    [TestMethod]
    public void Parse_AddedEmpty()
    {
        var e = Entry("empty.txt");

        Assert.AreEqual(FileChangeStatus.Added, e.Status);
        Assert.IsNull(e.OldMode);
        Assert.AreEqual("100644", e.NewMode);
        Assert.AreEqual(0, e.Added);
        Assert.AreEqual(0, e.Deleted);
    }

    [TestMethod]
    public void Parse_Deleted()
    {
        var e = Entry("del.txt");

        Assert.AreEqual(FileChangeStatus.Deleted, e.Status);
        Assert.AreEqual("100644", e.OldMode);
        Assert.IsNull(e.NewMode);
        Assert.AreEqual(0, e.Added);
        Assert.AreEqual(2, e.Deleted);
    }

    [TestMethod]
    public void Parse_RenamedR100()
    {
        var e = Entry("renamed.txt");

        Assert.AreEqual(FileChangeStatus.Renamed, e.Status);
        Assert.AreEqual("ren.txt", e.OldPath);
        Assert.AreEqual(100, e.Similarity);
        Assert.AreEqual(0, e.Added);
        Assert.AreEqual(0, e.Deleted);
    }

    [TestMethod]
    public void Parse_RenamedR094()
    {
        var e = Entry("ren2b.txt");

        Assert.AreEqual(FileChangeStatus.Renamed, e.Status);
        Assert.AreEqual("ren2.txt", e.OldPath);
        Assert.AreEqual(94, e.Similarity);
        Assert.AreEqual(1, e.Added);
        Assert.AreEqual(1, e.Deleted);
    }

    [TestMethod]
    public void Parse_Binary()
    {
        var e = Entry("bin.dat");

        Assert.AreEqual(FileChangeStatus.Modified, e.Status);
        Assert.IsTrue(e.IsBinary);
        Assert.AreEqual(0, e.Added);
        Assert.AreEqual(0, e.Deleted);
    }

    [TestMethod]
    public void Parse_ModeOnly()
    {
        var e = Entry("mode.sh");

        Assert.AreEqual(FileChangeStatus.Modified, e.Status);
        Assert.AreEqual("100644", e.OldMode);
        Assert.AreEqual("100755", e.NewMode);
        Assert.AreEqual(0, e.Added);
        Assert.AreEqual(0, e.Deleted);
    }

    [TestMethod]
    public void Parse_PathWithSpaceAccentAndCyrillic()
    {
        var e = Entry("sp ace é кир.txt");

        Assert.AreEqual(FileChangeStatus.Added, e.Status);
        Assert.AreEqual(1, e.Added);
    }

    [TestMethod]
    public void Parse_PathWithTab()
    {
        var e = Entry("ta\tb.txt");

        Assert.AreEqual(FileChangeStatus.Added, e.Status);
        Assert.AreEqual(1, e.Added);
        Assert.AreEqual(0, e.Deleted);
    }

    [TestMethod]
    public void Parse_TypeChange_MapsToModified()
    {
        // Regular file replaced by a symlink: one raw and one numstat record (counters summed).
        byte[] data =
        [
            .. ":100644 120000 3582182a1f64c9f6ec59ce981bfe0a59e85f1301 d5507555ed64e2276ff1d5d91a87c3c45a978c6f T\0tc.txt\0"u8,
            .. "1\t2\ttc.txt\0"u8,
        ];

        var e = RawDiffParser.Parse(data).Single();

        Assert.AreEqual(FileChangeStatus.Modified, e.Status);
        Assert.IsTrue(e.IsTypeChange);
        Assert.AreEqual("100644", e.OldMode);
        Assert.AreEqual("120000", e.NewMode);
        Assert.AreEqual(1, e.Added);
        Assert.AreEqual(2, e.Deleted);
    }

    [TestMethod]
    public void Parse_Empty_ReturnsNoEntries()
    {
        Assert.AreEqual(0, RawDiffParser.Parse([]).Count);
    }

    [TestMethod]
    public void Parse_UnsupportedStatus_Throws()
    {
        byte[] data =
        [
            .. ":100644 100644 0ff3bbb9c8bba2291654cd64067fa417ff54c508 0ff3bbb9c8bba2291654cd64067fa417ff54c508 C100\0a.txt\0b.txt\0"u8,
            .. "0\t0\t\0a.txt\0b.txt\0"u8,
        ];

        Assert.ThrowsExactly<ArvException>(() => RawDiffParser.Parse(data));
    }

    [TestMethod]
    public void Parse_MissingNumstat_Throws()
    {
        var data = ":100644 100644 de980441c3ab03a8c07dda1ad27b8a11f39deb1e 7be73ce3c1b1cdaea86e8168dfee8575175953bf M\0mod.txt\0"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => RawDiffParser.Parse(data));
    }

    [TestMethod]
    public void Parse_NumstatPathMismatch_Throws()
    {
        byte[] data =
        [
            .. ":100644 100644 de980441c3ab03a8c07dda1ad27b8a11f39deb1e 7be73ce3c1b1cdaea86e8168dfee8575175953bf M\0mod.txt\0"u8,
            .. "1\t1\tother.txt\0"u8,
        ];

        Assert.ThrowsExactly<ArvException>(() => RawDiffParser.Parse(data));
    }

    [TestMethod]
    public void Parse_NotNulTerminated_Throws()
    {
        var data = ":100644 100644 de980441c3ab03a8c07dda1ad27b8a11f39deb1e 7be73ce3c1b1cdaea86e8168dfee8575175953bf M\0mod.txt"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => RawDiffParser.Parse(data));
    }

    [TestMethod]
    public void Parse_TrailingRecords_Throws()
    {
        byte[] data =
        [
            .. ":100644 100644 de980441c3ab03a8c07dda1ad27b8a11f39deb1e 7be73ce3c1b1cdaea86e8168dfee8575175953bf M\0mod.txt\0"u8,
            .. "1\t1\tmod.txt\0"u8,
            .. "1\t1\textra.txt\0"u8,
        ];

        Assert.ThrowsExactly<ArvException>(() => RawDiffParser.Parse(data));
    }
}
