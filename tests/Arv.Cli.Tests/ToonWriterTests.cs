using Arv.Cli.Output;

namespace Arv.Cli.Tests;

[TestClass]
public sealed class ToonWriterTests
{
    private static string Value(string value) => new ToonWriter().Field("v", value).ToString();

    [TestMethod]
    [DataRow("hello", "hello")]
    [DataRow("Ada_99", "Ada_99")]
    [DataRow("src/Auth/TokenService.cs", "src/Auth/TokenService.cs")]
    [DataRow("41-48", "41-48")]
    [DataRow("hello world", "hello world")]
    [DataRow("No changes since round 2. Edit files before submitting again.", "No changes since round 2. Edit files before submitting again.")]
    [DataRow("Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.", "\"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"")]
    [DataRow("café", "café")]
    [DataRow("Перевір null", "Перевір null")]
    [DataRow("🚀 ship", "🚀 ship")]
    [DataRow("a-b", "a-b")]
    [DataRow("1.2.3", "1.2.3")]
    [DataRow("e5", "e5")]
    [DataRow("True", "True")]
    public void BareStrings(string input, string expected)
    {
        Assert.AreEqual("v: " + expected + "\n", Value(input));
    }

    [TestMethod]
    [DataRow("", "\"\"")]
    [DataRow(" padded", "\" padded\"")]
    [DataRow("padded ", "\"padded \"")]
    [DataRow("\tx", "\"\\tx\"")]
    [DataRow("true", "\"true\"")]
    [DataRow("false", "\"false\"")]
    [DataRow("null", "\"null\"")]
    [DataRow("12", "\"12\"")]
    [DataRow("-3", "\"-3\"")]
    [DataRow("+3", "\"+3\"")]
    [DataRow("1.5", "\"1.5\"")]
    [DataRow("1e5", "\"1e5\"")]
    [DataRow("1E-5", "\"1E-5\"")]
    [DataRow("05", "\"05\"")]
    [DataRow("a:b", "\"a:b\"")]
    [DataRow("a,b", "\"a,b\"")]
    [DataRow("[x]", "\"[x]\"")]
    [DataRow("{x}", "\"{x}\"")]
    [DataRow("- item", "\"- item\"")]
    [DataRow("-", "\"-\"")]
    [DataRow("#tag", "\"#tag\"")]
    [DataRow("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [DataRow("C:\\path", "\"C:\\\\path\"")]
    [DataRow("back\\slash", "\"back\\\\slash\"")]
    [DataRow("line1\nline2", "\"line1\\nline2\"")]
    [DataRow("a\r\nb", "\"a\\r\\nb\"")]
    [DataRow("bell\u0007", "\"bell\\u0007\"")]
    [DataRow("esc\u001B", "\"esc\\u001b\"")]
    public void QuotedStrings(string input, string expected)
    {
        Assert.AreEqual("v: " + expected + "\n", Value(input));
    }

    [TestMethod]
    public void IntegerAndBoolFields()
    {
        var toon = new ToonWriter()
            .Field("round", 2)
            .Field("neg", -7L)
            .Field("unchanged", true)
            .Field("off", false)
            .ToString();

        Assert.AreEqual("round: 2\nneg: -7\nunchanged: true\noff: false\n", toon);
    }

    [TestMethod]
    public void SubmitShape_MatchesContract()
    {
        var toon = new ToonWriter()
            .Field("review", "r_12")
            .Field("round", 2)
            .Field("files", 3)
            .Field("next", NextHints.Pending("r_12"))
            .ToString();

        Assert.AreEqual(
            "review: r_12\nround: 2\nfiles: 3\nnext: Run arv wait r_12 to block until the human verdict.\n",
            toon);
    }

    [TestMethod]
    public void UnchangedSubmitShape_MatchesContract()
    {
        var toon = new ToonWriter()
            .Field("review", "r_12")
            .Field("round", 2)
            .Field("files", 3)
            .Field("unchanged", true)
            .Field("next", NextHints.Unchanged(2))
            .ToString();

        Assert.AreEqual(
            "review: r_12\nround: 2\nfiles: 3\nunchanged: true\nnext: No changes since round 2. Edit files before submitting again.\n",
            toon);
    }

    [TestMethod]
    public void ShowShape_MatchesContract()
    {
        ToonCell[][] rows =
        [
            ["t3", "blocking", "src/Auth/TokenService.cs", "41-48", "open", "Null check missing, see line 41"],
            ["t5", "nit", "src/Api/Program.cs", 12L, "open", "Rename var"],
        ];

        var toon = new ToonWriter()
            .Field("review", "r_12")
            .Field("round", 2)
            .Field("verdict", "changes_requested")
            .Field("summary", "Handle token refresh")
            .Table("threads", ["id", "type", "file", "lines", "status", "body"], rows)
            .Field("next", NextHints.ChangesRequested)
            .ToString();

        const string expected =
            "review: r_12\n" +
            "round: 2\n" +
            "verdict: changes_requested\n" +
            "summary: Handle token refresh\n" +
            "threads[2]{id,type,file,lines,status,body}:\n" +
            "  t3,blocking,src/Auth/TokenService.cs,41-48,open,\"Null check missing, see line 41\"\n" +
            "  t5,nit,src/Api/Program.cs,12,open,Rename var\n" +
            "next: \"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"\n";
        Assert.AreEqual(expected, toon);
    }

    [TestMethod]
    public void EmptyTable_IsEmptyArray()
    {
        var toon = new ToonWriter()
            .Table("threads", ["id", "body"], Array.Empty<ToonCell[]>())
            .ToString();

        Assert.AreEqual("threads: []\n", toon);
    }

    [TestMethod]
    public void TableCells_UseStringQuotingRules()
    {
        ToonCell[][] rows =
        [
            ["", "12", 12L, "true", "a:b", "multi\nline", "Перевір 🚀"],
        ];

        var toon = new ToonWriter()
            .Table("t", ["a", "b", "c", "d", "e", "f", "g"], rows)
            .ToString();

        Assert.AreEqual("t[1]{a,b,c,d,e,f,g}:\n  \"\",\"12\",12,\"true\",\"a:b\",\"multi\\nline\",Перевір 🚀\n", toon);
    }

    [TestMethod]
    public void Output_UsesLfOnly_AndEndsWithNewline()
    {
        ToonCell[][] rows = [["x\r\ny"]];
        var toon = new ToonWriter().Field("a", "b").Table("t", ["c"], rows).ToString();

        Assert.IsFalse(toon.Contains('\r', StringComparison.Ordinal));
        Assert.IsTrue(toon.EndsWith('\n'));
        Assert.IsFalse(toon.Contains(" \n", StringComparison.Ordinal));
    }

    [TestMethod]
    public void RowWithWrongCellCount_Throws()
    {
        ToonCell[][] rows = [["only-one"]];

        Assert.ThrowsExactly<ArgumentException>(() => new ToonWriter().Table("t", ["a", "b"], rows));
    }

    [TestMethod]
    public void UnsafeKey_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ToonWriter().Field("a b", "x"));
    }

    [TestMethod]
    public void EmptyWriter_IsEmptyString()
    {
        Assert.AreEqual(string.Empty, new ToonWriter().ToString());
    }
}

[TestClass]
public sealed class ToonWriterFacadeTests
{
    [TestMethod]
    public void FieldWithToonValue_UsesTheFullEncoder()
    {
        var hook = new Arv.Cli.Output.Toon.ToonObject()
            .Add("tool", Arv.Cli.Output.Toon.ToonValue.From("Bash"))
            .Add("args", new Arv.Cli.Output.Toon.ToonArray().Add(Arv.Cli.Output.Toon.ToonValue.From("git")).Add(Arv.Cli.Output.Toon.ToonValue.From("commit")));

        var toon = new ToonWriter().Field("allowed", false).Field("hook", hook).Field("next", "Run arv submit.").ToString();

        Assert.AreEqual("allowed: false\nhook:\n  tool: Bash\n  args[2]: git,commit\nnext: Run arv submit.\n", toon);
    }

    [TestMethod]
    [DataRow("1st")]
    [DataRow(".hidden")]
    [DataRow("a-b")]
    public void KeyThatNeedsQuotes_Throws(string key)
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ToonWriter().Field(key, "x"));
        Assert.ThrowsExactly<ArgumentException>(() => new ToonWriter().Table("t", [key], [["x"]]));
    }

    [TestMethod]
    public void UnpairedSurrogate_Throws()
    {
        var bad = "a" + '\uD800';
        Assert.ThrowsExactly<ArgumentException>(() => new ToonWriter().Field("v", bad).ToString());
    }
}

[TestClass]
public sealed class NextHintsTests
{
    [TestMethod]
    public void Texts_MatchContract()
    {
        Assert.AreEqual("Review is closed. Run arv submit to start a new review.", NextHints.Closed);
        Assert.AreEqual("Approved. Commit without changing files.", NextHints.Approved);
        Assert.AreEqual(
            "Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.",
            NextHints.ChangesRequested);
        Assert.AreEqual("Address the verdict note, then run arv submit -m <summary>.", NextHints.ChangesRequestedNote);
        Assert.AreEqual("Make the requested changes, then run arv submit -m <summary>.", NextHints.ChangesRequestedBare);
        Assert.AreEqual("Run arv wait r_7 to block until the human verdict.", NextHints.Pending("r_7"));
        Assert.AreEqual("Run arv wait r_7 to block until the human verdict.", NextHints.Pending(7L));
        Assert.AreEqual("No verdict yet. Run arv wait r_7 again.", NextHints.WaitTimeout("r_7"));
        Assert.AreEqual("Reply to the remaining open threads, then run arv submit -m <summary>.", NextHints.ReplyRemaining);
        Assert.AreEqual("Run arv submit -m <summary> to submit the fixes.", NextHints.ReplyDone);
        Assert.AreEqual("No changes since round 3. Edit files before submitting again.", NextHints.Unchanged(3));
    }
}
