using Arv.Cli.Output.Toon;

namespace Arv.Cli.Tests.Toon;

/// <summary>Encoder cases not covered by the official fixtures.</summary>
[TestClass]
public sealed class ToonEncoderTests
{
    private static string Field(ToonValue value) => ToonEncoder.Encode(new ToonObject().Add("v", value));

    // Built in code: lone surrogates do not survive attribute metadata (DataRow), which stores UTF-8.
    private static readonly string[] UnpairedSurrogates =
    [
        "a" + (char)0xD800 + "b",
        ((char)0xDC00).ToString(),
        "end" + (char)0xD83D,
        string.Concat((char)0xDE80, (char)0xD83D),
    ];

    [TestMethod]
    public void UnpairedSurrogateInValue_Throws()
    {
        foreach (var value in UnpairedSurrogates)
        {
            Assert.ThrowsExactly<ArgumentException>(() => Field(ToonValue.From(value)));
            Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(ToonValue.From(value)));
            Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(new ToonArray().Add(ToonValue.From(value))));
        }
    }

    [TestMethod]
    public void UnpairedSurrogateInKey_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(new ToonObject().Add(UnpairedSurrogates[0], ToonValue.From(1))));

        // Field name in a tabular header and entry key of a keyed table.
        var rows = new ToonArray()
            .Add(new ToonObject().Add("\uDC00", ToonValue.From(1)))
            .Add(new ToonObject().Add("\uDC00", ToonValue.From(2)));
        Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(new ToonObject().Add("t", rows)));
        var keyed = new ToonObject()
            .Add("a\uD800", new ToonObject().Add("x", ToonValue.From(1)))
            .Add("b", new ToonObject().Add("x", ToonValue.From(2)));
        Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(new ToonObject().Add("m", keyed)));
    }

    [TestMethod]
    public void PairedSurrogate_IsLiteral()
    {
        Assert.AreEqual("v: 🚀 ship", Field(ToonValue.From("🚀 ship")));
    }

    [TestMethod]
    public void DuplicateKey_Throws()
    {
        var obj = new ToonObject().Add("a", ToonValue.From(1));
        Assert.ThrowsExactly<ArgumentException>(() => obj.Add("a", ToonValue.From(2)));
        Assert.AreEqual(1, obj.Fields.Count);
    }

    [TestMethod]
    public void NullArguments_Throw()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => ToonValue.From((string)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new ToonObject().Add(null!, ToonValue.Null));
        Assert.ThrowsExactly<ArgumentNullException>(() => new ToonObject().Add("a", null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new ToonArray().Add(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => ToonEncoder.Encode(null!));
    }

    [TestMethod]
    [DataRow(';')]
    [DataRow(' ')]
    [DataRow(':')]
    [DataRow('\n')]
    public void InvalidDelimiter_Throws(char delimiter)
    {
        Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(ToonValue.From(1), new ToonOptions(Delimiter: delimiter)));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void InvalidIndentSize_Throws(int indent)
    {
        Assert.ThrowsExactly<ArgumentException>(() => ToonEncoder.Encode(ToonValue.From(1), new ToonOptions(IndentSize: indent)));
    }

    [TestMethod]
    [DataRow(1e-7, "1e-7")]
    [DataRow(-1e-7, "-1e-7")]
    [DataRow(1.5e-10, "1.5e-10")]
    [DataRow(1e21, "1e+21")]
    [DataRow(-1e21, "-1e+21")]
    [DataRow(1.5e300, "1.5e+300")]
    [DataRow(double.MaxValue, "1.7976931348623157e+308")]
    [DataRow(double.Epsilon, "5e-324")]
    [DataRow(1e-6, "0.000001")]
    [DataRow(1.5e-6, "0.0000015")]
    [DataRow(1e20, "100000000000000000000")]
    [DataRow(1.2345678901234568e20, "123456789012345680000")]
    [DataRow(999999999999999900000d, "999999999999999900000")]
    [DataRow(1.0, "1")]
    [DataRow(1.5, "1.5")]
    [DataRow(-2.25, "-2.25")]
    [DataRow(0.1, "0.1")]
    [DataRow(123.456, "123.456")]
    [DataRow(0.1 + 0.2, "0.30000000000000004")]
    public void Doubles_Canonical(double value, string expected)
    {
        Assert.AreEqual(expected, ToonEncoder.Encode(ToonValue.From(value)));
    }

    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void NonFiniteDoubles_AreNull(double value)
    {
        Assert.AreEqual("null", ToonEncoder.Encode(ToonValue.From(value)));
        Assert.AreEqual("v: null", Field(ToonValue.From(value)));
    }

    [TestMethod]
    public void NegativeZero_IsZero()
    {
        Assert.AreEqual("0", ToonEncoder.Encode(ToonValue.From(-0.0)));
        Assert.AreEqual("v[2]: 0,0", Field(new ToonArray().Add(ToonValue.From(-0.0)).Add(ToonValue.From(0.0))));
    }

    [TestMethod]
    public void Integers_Invariant()
    {
        Assert.AreEqual("-9223372036854775808", ToonEncoder.Encode(ToonValue.From(long.MinValue)));
        Assert.AreEqual("9223372036854775807", ToonEncoder.Encode(ToonValue.From(long.MaxValue)));
        Assert.AreEqual("v: -5", Field(ToonValue.From(-5L)));
    }

    [TestMethod]
    public void RootPrimitives()
    {
        Assert.AreEqual("hello", ToonEncoder.Encode(ToonValue.From("hello")));
        Assert.AreEqual("\"\"", ToonEncoder.Encode(ToonValue.From(string.Empty)));
        Assert.AreEqual("true", ToonEncoder.Encode(ToonValue.From(true)));
        Assert.AreEqual("null", ToonEncoder.Encode(ToonValue.Null));
        Assert.AreEqual("\"\uFEFFx\"", ToonEncoder.Encode(ToonValue.From("\uFEFFx")));
    }

    [TestMethod]
    public void BomCharacter_QuotedOnlyAtRoot()
    {
        Assert.AreEqual("v: \uFEFFx", Field(ToonValue.From("\uFEFFx")));
    }

    [TestMethod]
    public void EmptyRoots()
    {
        Assert.AreEqual(string.Empty, ToonEncoder.Encode(new ToonObject()));
        Assert.AreEqual("[]", ToonEncoder.Encode(new ToonArray()));
        Assert.AreEqual("[]", ToonEncoder.Encode(new ToonArray(), new ToonOptions(Delimiter: '|')));
    }

    [TestMethod]
    public void EmptyContainers_InFieldsAndLists()
    {
        var root = new ToonObject()
            .Add("a", new ToonArray())
            .Add("o", new ToonObject())
            .Add("l", new ToonArray().Add(new ToonArray()).Add(new ToonObject()).Add(ToonValue.From(1)));
        Assert.AreEqual("a: []\no:\nl[3]:\n  - [0]:\n  -\n  - 1", ToonEncoder.Encode(root));
        Assert.AreEqual(
            "l[1|]:\n  - [0|]:",
            ToonEncoder.Encode(new ToonObject().Add("l", new ToonArray().Add(new ToonArray())), new ToonOptions(Delimiter: '|')));
    }

    [TestMethod]
    [DataRow("1abc", "\"1abc\"")]
    [DataRow("9", "\"9\"")]
    [DataRow(".hidden", "\".hidden\"")]
    [DataRow("my-key", "\"my-key\"")]
    [DataRow("a b", "\"a b\"")]
    [DataRow("", "\"\"")]
    [DataRow("_x.y9", "_x.y9")]
    [DataRow("Ключ", "\"Ключ\"")]
    public void Keys_QuotedUnlessIdentifier(string key, string encoded)
    {
        Assert.AreEqual(encoded + ": 1", ToonEncoder.Encode(new ToonObject().Add(key, ToonValue.From(1))));
    }

    [TestMethod]
    public void DigitLeadingKey_QuotedInHeaders()
    {
        var rows = new ToonArray()
            .Add(new ToonObject().Add("1st", ToonValue.From(1)))
            .Add(new ToonObject().Add("1st", ToonValue.From(2)));
        Assert.AreEqual("\"2nd\"[2]{\"1st\"}:\n  1\n  2", ToonEncoder.Encode(new ToonObject().Add("2nd", rows)));
    }

    [TestMethod]
    public void DelimiterQuoting_FollowsDocumentDelimiter()
    {
        var obj = new ToonObject().Add("a", ToonValue.From("x,y")).Add("b", ToonValue.From("x|y"));
        Assert.AreEqual("a: \"x,y\"\nb: x|y", ToonEncoder.Encode(obj));
        Assert.AreEqual("a: x,y\nb: \"x|y\"", ToonEncoder.Encode(obj, new ToonOptions(Delimiter: '|')));
    }

    [TestMethod]
    public void IndentSize_AppliesToDepthOnly()
    {
        // The array holds an object with an array field, so it is not tabular: list form.
        var root = new ToonObject().Add(
            "items",
            new ToonArray().Add(new ToonObject()
                .Add("a", new ToonObject().Add("b", ToonValue.From(1)))
                .Add("c", new ToonArray().Add(new ToonArray()))));
        Assert.AreEqual(
            "items[1]:\n    - a:\n            b: 1\n        c[1]:\n            - [0]:",
            ToonEncoder.Encode(root, new ToonOptions(IndentSize: 4)));
    }

    [TestMethod]
    public void Output_HasNoCarriageReturnOrTrailingNewline()
    {
        var root = new ToonObject()
            .Add("s", ToonValue.From("a\r\nb"))
            .Add("t", new ToonArray().Add(new ToonObject().Add("x", ToonValue.From(1))).Add(new ToonObject().Add("x", ToonValue.From(2))));
        var text = ToonEncoder.Encode(root);
        Assert.AreEqual("s: \"a\\r\\nb\"\nt[2]{x}:\n  1\n  2", text);
        Assert.IsFalse(text.Contains('\r', StringComparison.Ordinal));
        Assert.IsFalse(text.EndsWith('\n'));
    }

    /// <summary>The <c>arv show</c> TOON shape of spec 002, built through the new model.</summary>
    [TestMethod]
    public void ShowShape_MatchesSpec002Output()
    {
        var threads = new ToonArray()
            .Add(Thread("t3", "blocking", "src/Auth/TokenService.cs", ToonValue.From("41-48"), "Null check missing, see line 41"))
            .Add(Thread("t5", "nit", "src/Api/Program.cs", ToonValue.From(12), "Rename var"));
        var root = new ToonObject()
            .Add("review", ToonValue.From("r_12"))
            .Add("round", ToonValue.From(2))
            .Add("verdict", ToonValue.From("changes_requested"))
            .Add("summary", ToonValue.From("Handle token refresh"))
            .Add("threads", threads)
            .Add("next", ToonValue.From("Fix the open threads, then run arv submit -m <summary>."));

        Assert.AreEqual(
            "review: r_12\n"
            + "round: 2\n"
            + "verdict: changes_requested\n"
            + "summary: Handle token refresh\n"
            + "threads[2]{id,type,file,lines,status,body}:\n"
            + "  t3,blocking,src/Auth/TokenService.cs,41-48,open,\"Null check missing, see line 41\"\n"
            + "  t5,nit,src/Api/Program.cs,12,open,Rename var\n"
            + "next: \"Fix the open threads, then run arv submit -m <summary>.\"",
            ToonEncoder.Encode(root));
    }

    [TestMethod]
    public void ShowShape_NoThreads_MatchesSpec002Output()
    {
        var root = new ToonObject()
            .Add("review", ToonValue.From("r_1"))
            .Add("round", ToonValue.From(1))
            .Add("verdict", ToonValue.From("pending"))
            .Add("summary", ToonValue.From("first round"))
            .Add("threads", new ToonArray());

        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: first round\nthreads: []",
            ToonEncoder.Encode(root));
    }

    private static ToonObject Thread(string id, string type, string file, ToonValue lines, string body) =>
        new ToonObject()
            .Add("id", ToonValue.From(id))
            .Add("type", ToonValue.From(type))
            .Add("file", ToonValue.From(file))
            .Add("lines", lines)
            .Add("status", ToonValue.From("open"))
            .Add("body", ToonValue.From(body));
}
