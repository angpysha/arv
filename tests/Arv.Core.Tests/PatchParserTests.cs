using System.Text;
using Arv.Core.Diffs;

namespace Arv.Core.Tests;

[TestClass]
public sealed class PatchParserTests
{
    // Bytes of `git diff-tree -r -M -l0 -p --no-color --no-ext-diff --no-textconv --unified=3 A B`
    // (git 2.49) for the same trees as RawDiffParserTests.Fixture, in the same order.
    private static readonly byte[] Fixture =
    [
        .. "diff --git a/bin.dat b/bin.dat\nindex 8352675..a903574 100644\nBinary files a/bin.dat and b/bin.dat differ\n"u8,
        .. "diff --git a/crlf.txt b/crlf.txt\nindex bd956ea..a3b3f92 100644\n--- a/crlf.txt\n+++ b/crlf.txt\n@@ -1,2 +1,2 @@\n-1\r\n+1\n 2\r\n"u8,
        .. "diff --git a/del.txt b/del.txt\ndeleted file mode 100644\nindex b77b4eb..0000000\n--- a/del.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-x\n-y\n"u8,
        .. "diff --git a/empty.txt b/empty.txt\nnew file mode 100644\nindex 0000000..e69de29\n"u8,
        .. "diff --git a/mod.txt b/mod.txt\nindex de98044..7be73ce 100644\n--- a/mod.txt\n+++ b/mod.txt\n@@ -1,3 +1,3 @@\n a\n-b\n+B\n c\n"u8,
        .. "diff --git a/mode.sh b/mode.sh\nold mode 100644\nnew mode 100755\n"u8,
        .. "diff --git a/nonl.txt b/nonl.txt\nindex 1a9d148..7adf2e5 100644\n--- a/nonl.txt\n+++ b/nonl.txt\n@@ -1 +1 @@\n-nonl\n\\ No newline at end of file\n+nonl2\n\\ No newline at end of file\n"u8,
        .. "diff --git a/ren2.txt b/ren2b.txt\nsimilarity index 94%\nrename from ren2.txt\nrename to ren2b.txt\nindex e8823e1..a86ab4f 100644\n--- a/ren2.txt\n+++ b/ren2b.txt\n@@ -2,7 +2,7 @@\n 2\n 3\n 4\n-5\n+five\n 6\n 7\n 8\n"u8,
        .. "diff --git a/ren.txt b/renamed.txt\nsimilarity index 100%\nrename from ren.txt\nrename to renamed.txt\n"u8,
        .. "diff --git \"a/sp ace \\303\\251 \\320\\272\\320\\270\\321\\200.txt\" \"b/sp ace \\303\\251 \\320\\272\\320\\270\\321\\200.txt\"\nnew file mode 100644\nindex 0000000..bca70f3\n--- /dev/null\n+++ \"b/sp ace \\303\\251 \\320\\272\\320\\270\\321\\200.txt\"\t\n@@ -0,0 +1 @@\n+q\n"u8,
        .. "diff --git \"a/ta\\tb.txt\" \"b/ta\\tb.txt\"\nnew file mode 100644\nindex 0000000..718f4d2\n--- /dev/null\n+++ \"b/ta\\tb.txt\"\n@@ -0,0 +1 @@\n+t\n"u8,
    ];

    private static PatchSection Section(int index) => PatchParser.Parse(Fixture)[index];

    [TestMethod]
    public void Parse_Fixture_SplitsSectionsAndLengthsCoverInput()
    {
        var sections = PatchParser.Parse(Fixture);

        Assert.AreEqual(11, sections.Count);
        Assert.AreEqual(Fixture.Length, sections.Sum(s => s.ByteLength));
        Assert.AreEqual("diff --git a/bin.dat b/bin.dat\nindex 8352675..a903574 100644\nBinary files a/bin.dat and b/bin.dat differ\n"u8.Length, sections[0].ByteLength);
    }

    [TestMethod]
    public void Parse_Binary_HasNoHunks()
    {
        var s = Section(0);

        Assert.IsTrue(s.IsBinary);
        Assert.AreEqual(0, s.Hunks.Count);
    }

    [TestMethod]
    public void Parse_CrLf_KeepsCarriageReturn()
    {
        var lines = Section(1).Hunks.Single().Lines;

        Assert.AreEqual(3, lines.Count);
        AssertLine(lines[0], DiffLineKind.Deleted, 1, null, "1\r");
        AssertLine(lines[1], DiffLineKind.Added, null, 1, "1");
        AssertLine(lines[2], DiffLineKind.Context, 2, 2, "2\r");
    }

    [TestMethod]
    public void Parse_DeleteWholeFile()
    {
        var s = Section(2);
        var hunk = s.Hunks.Single();

        Assert.IsTrue(s.IsDeletedFile);
        Assert.IsFalse(s.IsNewFile);
        Assert.AreEqual((1, 2, 0, 0), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        AssertLine(hunk.Lines[0], DiffLineKind.Deleted, 1, null, "x");
        AssertLine(hunk.Lines[1], DiffLineKind.Deleted, 2, null, "y");
    }

    [TestMethod]
    public void Parse_HeaderOnlySections_HaveNoHunks()
    {
        var empty = Section(3);
        var modeOnly = Section(5);
        var r100 = Section(8);

        Assert.IsTrue(empty.IsNewFile);
        Assert.AreEqual(0, empty.Hunks.Count);
        Assert.IsFalse(empty.IsBinary);
        Assert.AreEqual(0, modeOnly.Hunks.Count);
        Assert.IsFalse(modeOnly.IsNewFile);
        Assert.AreEqual(0, r100.Hunks.Count);
    }

    [TestMethod]
    public void Parse_Modified_NumbersLines()
    {
        var hunk = Section(4).Hunks.Single();

        Assert.AreEqual(string.Empty, hunk.Header);
        AssertLine(hunk.Lines[0], DiffLineKind.Context, 1, 1, "a");
        AssertLine(hunk.Lines[1], DiffLineKind.Deleted, 2, null, "b");
        AssertLine(hunk.Lines[2], DiffLineKind.Added, null, 2, "B");
        AssertLine(hunk.Lines[3], DiffLineKind.Context, 3, 3, "c");
    }

    [TestMethod]
    public void Parse_NoNewlineAtEnd_MarksPreviousLine()
    {
        var hunk = Section(6).Hunks.Single();

        Assert.AreEqual((1, 1, 1, 1), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        Assert.AreEqual(2, hunk.Lines.Count);
        AssertLine(hunk.Lines[0], DiffLineKind.Deleted, 1, null, "nonl");
        AssertLine(hunk.Lines[1], DiffLineKind.Added, null, 1, "nonl2");
        Assert.IsTrue(hunk.Lines[0].NoNewlineAtEnd);
        Assert.IsTrue(hunk.Lines[1].NoNewlineAtEnd);
    }

    [TestMethod]
    public void Parse_OtherLines_HaveNoNewlineAtEndFalse()
    {
        Assert.IsTrue(Section(4).Hunks.Single().Lines.All(l => !l.NoNewlineAtEnd));
    }

    [TestMethod]
    public void Parse_RenameWithEdit()
    {
        var hunk = Section(7).Hunks.Single();

        Assert.AreEqual((2, 7, 2, 7), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        Assert.AreEqual(8, hunk.Lines.Count);
        AssertLine(hunk.Lines[3], DiffLineKind.Deleted, 5, null, "5");
        AssertLine(hunk.Lines[4], DiffLineKind.Added, null, 5, "five");
        AssertLine(hunk.Lines[7], DiffLineKind.Context, 8, 8, "8");
    }

    [TestMethod]
    public void Parse_AddedFile_ZeroOldRangeAndDefaultCount()
    {
        foreach (var index in new[] { 9, 10 })
        {
            var s = Section(index);
            var hunk = s.Hunks.Single();

            Assert.IsTrue(s.IsNewFile);
            Assert.AreEqual((0, 0, 1, 1), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
            Assert.AreEqual(DiffLineKind.Added, hunk.Lines.Single().Kind);
            Assert.AreEqual(1, hunk.Lines.Single().NewLine);
        }
    }

    [TestMethod]
    public void Parse_MultipleHunks_WithHeaderAndDashContent()
    {
        // m.c: lines 3 and 26 edited, and a last line "-- x" changed to "-- y" (rendered "--- x").
        byte[] patch =
        [
            .. "diff --git a/m.c b/m.c\nindex 820d642..d3e8e33 100644\n--- a/m.c\n+++ b/m.c\n"u8,
            .. "@@ -1,6 +1,6 @@\n int main() {\n   l2;\n-  l3;\n+  L3;\n   l4;\n   l5;\n   l6;\n"u8,
            .. "@@ -23,9 +23,9 @@ int main() {\n   l23;\n   l24;\n   l25;\n-  l26;\n+  L26;\n   l27;\n   l28;\n   l29;\n   l30;\n--- x\n+-- y\n"u8,
        ];

        var hunks = PatchParser.Parse(patch).Single().Hunks;

        Assert.AreEqual(2, hunks.Count);
        Assert.AreEqual(string.Empty, hunks[0].Header);
        Assert.AreEqual(7, hunks[0].Lines.Count);
        AssertLine(hunks[0].Lines[2], DiffLineKind.Deleted, 3, null, "  l3;");
        AssertLine(hunks[0].Lines[3], DiffLineKind.Added, null, 3, "  L3;");
        AssertLine(hunks[0].Lines[6], DiffLineKind.Context, 6, 6, "  l6;");

        Assert.AreEqual("int main() {", hunks[1].Header);
        Assert.AreEqual((23, 9, 23, 9), (hunks[1].OldStart, hunks[1].OldCount, hunks[1].NewStart, hunks[1].NewCount));
        Assert.AreEqual(11, hunks[1].Lines.Count);
        AssertLine(hunks[1].Lines[3], DiffLineKind.Deleted, 26, null, "  l26;");
        AssertLine(hunks[1].Lines[9], DiffLineKind.Deleted, 31, null, "-- x");
        AssertLine(hunks[1].Lines[10], DiffLineKind.Added, null, 31, "-- y");
    }

    [TestMethod]
    public void Parse_TypeChange_TwoSections()
    {
        byte[] patch =
        [
            .. "diff --git a/tc.txt b/tc.txt\ndeleted file mode 100644\nindex 3582182..0000000\n--- a/tc.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-l1\n-l2\n"u8,
            .. "diff --git a/tc.txt b/tc.txt\nnew file mode 120000\nindex 0000000..d550755\n--- /dev/null\n+++ b/tc.txt\n@@ -0,0 +1 @@\n+mod.txt\n\\ No newline at end of file\n"u8,
        ];

        var sections = PatchParser.Parse(patch);

        Assert.AreEqual(2, sections.Count);
        Assert.IsTrue(sections[0].IsDeletedFile);
        Assert.IsTrue(sections[1].IsNewFile);
        Assert.IsTrue(sections[1].Hunks.Single().Lines.Single().NoNewlineAtEnd);
    }

    [TestMethod]
    public void Parse_InvalidUtf8_DecodesWithReplacement()
    {
        byte[] patch =
        [
            .. "diff --git a/x.txt b/x.txt\nindex 1..2 100644\n--- a/x.txt\n+++ b/x.txt\n@@ -1 +1 @@\n-ok\n+"u8,
            0xFF, 0xFE, (byte)'a',
            .. "\n"u8,
        ];

        var line = PatchParser.Parse(patch).Single().Hunks.Single().Lines[1];

        Assert.AreEqual("��a", line.Text);
    }

    [TestMethod]
    public void Parse_Utf8Content_IsDecoded()
    {
        var patch = "diff --git a/x.txt b/x.txt\nindex 1..2 100644\n--- a/x.txt\n+++ b/x.txt\n@@ -1 +1 @@ функція é\n-привіт\n+café\n"u8.ToArray();

        var hunk = PatchParser.Parse(patch).Single().Hunks.Single();

        Assert.AreEqual("функція é", hunk.Header);
        Assert.AreEqual("привіт", hunk.Lines[0].Text);
        Assert.AreEqual("café", hunk.Lines[1].Text);
    }

    [TestMethod]
    public void Parse_TooLargeSection_SkipsHunks()
    {
        var body = new StringBuilder("diff --git a/big.txt b/big.txt\nnew file mode 100644\nindex 0000000..1111111\n--- /dev/null\n+++ b/big.txt\n");
        const int lineCount = 70_000;
        body.Append("@@ -0,0 +1,").Append(lineCount).Append(" @@\n");
        for (var i = 0; i < lineCount; i++)
        {
            body.Append("+0123456789abcdef\n");
        }

        var bytes = Encoding.UTF8.GetBytes(body.ToString());
        byte[] patch = [.. bytes, .. "diff --git a/small.txt b/small.txt\nnew file mode 100644\nindex 0000000..e69de29\n"u8];

        var sections = PatchParser.Parse(patch);

        Assert.IsGreaterThan(DiffLimits.MaxPatchBytes, sections[0].ByteLength);
        Assert.AreEqual(bytes.Length, sections[0].ByteLength);
        Assert.IsTrue(sections[0].IsTooLarge);
        Assert.IsTrue(sections[0].IsNewFile);
        Assert.AreEqual(0, sections[0].Hunks.Count);
        Assert.IsFalse(sections[1].IsTooLarge);
    }

    [TestMethod]
    public void Parse_Empty_ReturnsNoSections()
    {
        Assert.AreEqual(0, PatchParser.Parse([]).Count);
    }

    [TestMethod]
    public void Parse_DataBeforeFirstSection_Throws()
    {
        var patch = "garbage\ndiff --git a/x b/x\nnew file mode 100644\n"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => PatchParser.Parse(patch));
    }

    [TestMethod]
    public void Parse_TruncatedHunk_Throws()
    {
        var patch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1,3 +1,3 @@\n a\n-b\n"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => PatchParser.Parse(patch));
    }

    [TestMethod]
    public void Parse_ExtraLineAfterHunk_Throws()
    {
        var patch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1 +1 @@\n-a\n+b\n+c\n"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => PatchParser.Parse(patch));
    }

    [TestMethod]
    public void Parse_BadHunkHeader_Throws()
    {
        var patch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1,x +1 @@\n-a\n+b\n"u8.ToArray();

        Assert.ThrowsExactly<ArvException>(() => PatchParser.Parse(patch));
    }

    private static void AssertLine(DiffLine line, DiffLineKind kind, int? oldLine, int? newLine, string text)
    {
        Assert.AreEqual(kind, line.Kind);
        Assert.AreEqual(oldLine, line.OldLine);
        Assert.AreEqual(newLine, line.NewLine);
        Assert.AreEqual(text, line.Text);
    }
}
