using Arv.Core.Lessons;
using Arv.Core.Reviews;

namespace Arv.Core.Tests.Lessons;

[TestClass]
public sealed class LessonFileTests
{
    private const string StoreKey = "3f9a0c1b2d4e";

    private const string ContractExample =
        "---\n"
        + "title: Compare strings ordinally\n"
        + "count: 2\n"
        + "created: 2026-11-25\n"
        + "updated: 2026-11-26\n"
        + "---\n"
        + "\n"
        + "Pass `StringComparison.Ordinal` (or `OrdinalIgnoreCase`) to every string comparison and lookup.\n"
        + "Culture-sensitive comparisons differ between machines.\n"
        + "\n"
        + "## Occurrences\n"
        + "\n"
        + "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 claude/007-lessons src/Arv.Core/Lessons/LessonId.cs:41-48\n"
        + "- 2026-11-26 3f9a0c1b2d4e/r_4/t2 feature/login src/Api/Program.cs:12\n";

    private static LessonOccurrence Occurrence(
        string date = "2026-11-25",
        long review = 1,
        long thread = 3,
        string branch = "claude/007-lessons",
        string file = "src/Arv.Core/Lessons/LessonId.cs",
        int start = 41,
        int end = 48,
        string storeKey = StoreKey) =>
        new(date, storeKey, new ReviewId(review), new ThreadId(thread), branch, file, start, end);

    private static LessonFileModel Parse(string text)
    {
        Assert.IsTrue(LessonFile.TryParse(text, out var model, out var error), error);
        return model;
    }

    private static string ParseError(string text)
    {
        Assert.IsFalse(LessonFile.TryParse(text, out _, out var error));
        return error;
    }

    [TestMethod]
    public void CreateNew_RendersContractLayout()
    {
        var model = LessonFile.CreateNew("  Compare strings ordinally ", "\r\n\r\nUse Ordinal.\r\nAlways.\r\n\r\n", Occurrence());

        var expected =
            "---\n"
            + "title: Compare strings ordinally\n"
            + "count: 1\n"
            + "created: 2026-11-25\n"
            + "updated: 2026-11-25\n"
            + "---\n"
            + "\n"
            + "Use Ordinal.\n"
            + "Always.\n"
            + "\n"
            + "## Occurrences\n"
            + "\n"
            + "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 claude/007-lessons src/Arv.Core/Lessons/LessonId.cs:41-48\n";
        Assert.AreEqual(expected, LessonFile.Render(model));
        Assert.AreEqual(1, model.Count);
        Assert.HasCount(1, model.Occurrences);
    }

    [TestMethod]
    public void ContractExample_ParsesAndRendersIdentically()
    {
        var model = Parse(ContractExample);

        Assert.AreEqual("Compare strings ordinally", model.Title);
        Assert.AreEqual(2, model.Count);
        Assert.AreEqual("2026-11-25", model.Created);
        Assert.AreEqual("2026-11-26", model.Updated);
        Assert.IsEmpty(model.ExtraHeaders);
        Assert.StartsWith("Pass `StringComparison.Ordinal`", model.Body);
        Assert.EndsWith("differ between machines.", model.Body);
        Assert.HasCount(2, model.Occurrences);
        Assert.AreEqual(Occurrence(), model.Occurrences[0]);
        Assert.AreEqual(
            Occurrence("2026-11-26", 4, 2, "feature/login", "src/Api/Program.cs", 12, 12),
            model.Occurrences[1]);
        Assert.AreEqual(ContractExample, LessonFile.Render(model));
    }

    [TestMethod]
    public void RoundTrip_RenderParseRender_IsStable()
    {
        var model = LessonFile.CreateNew("Title", "Line one\n\nLine three", Occurrence());
        model = LessonFile.AddOccurrence(model, Occurrence("2026-11-26", 2, 5, file: "a b/c d.cs", start: 7, end: 7));
        var rendered = LessonFile.Render(model);

        var parsed = Parse(rendered);

        Assert.AreEqual(rendered, LessonFile.Render(parsed));
        Assert.AreEqual(model.Title, parsed.Title);
        Assert.AreEqual(model.Count, parsed.Count);
        Assert.AreEqual(model.Created, parsed.Created);
        Assert.AreEqual(model.Updated, parsed.Updated);
        Assert.AreEqual(model.Body, parsed.Body);
        CollectionAssert.AreEqual(model.Occurrences.ToList(), parsed.Occurrences.ToList());
        CollectionAssert.AreEqual(model.OccurrenceLines.ToList(), parsed.OccurrenceLines.ToList());
    }

    [TestMethod]
    public void CrlfAndBom_Parse()
    {
        var text = "﻿" + ContractExample.Replace("\n", "\r\n", StringComparison.Ordinal);

        var model = Parse(text);

        Assert.AreEqual("Compare strings ordinally", model.Title);
        Assert.DoesNotContain("\r", model.Body);
        Assert.HasCount(2, model.Occurrences);
        Assert.AreEqual(ContractExample, LessonFile.Render(model));
    }

    [TestMethod]
    public void LoneCr_IsNormalized()
    {
        var model = Parse(ContractExample.Replace("\n", "\r", StringComparison.Ordinal));

        Assert.AreEqual(ContractExample, LessonFile.Render(model));
    }

    [TestMethod]
    public void UnknownHeaders_PreservedInOrderAfterKnownKeys()
    {
        var text = "---\nzeta: last one\ntitle: T\nalpha_key:   spaced value  \ncount: 3\n---\n\nBody\n";

        var model = Parse(text);

        Assert.HasCount(2, model.ExtraHeaders);
        Assert.AreEqual(new KeyValuePair<string, string>("zeta", "last one"), model.ExtraHeaders[0]);
        Assert.AreEqual(new KeyValuePair<string, string>("alpha_key", "spaced value"), model.ExtraHeaders[1]);
        Assert.AreEqual(
            "---\ntitle: T\ncount: 3\ncreated:\nupdated:\nzeta: last one\nalpha_key: spaced value\n---\n\nBody\n\n## Occurrences\n",
            LessonFile.Render(model));
    }

    [TestMethod]
    public void HeaderValue_KeepsTextAfterFirstColonSpace()
    {
        var model = Parse("---\ntitle: Use: colons: freely\ncount: 1\n---\nBody\n");

        Assert.AreEqual("Use: colons: freely", model.Title);
    }

    [TestMethod]
    public void MissingDates_ReadAsEmpty()
    {
        var model = Parse("---\ntitle: T\ncount: 1\n---\nBody\n");

        Assert.AreEqual(string.Empty, model.Created);
        Assert.AreEqual(string.Empty, model.Updated);
        Assert.IsEmpty(model.Occurrences);
        Assert.IsEmpty(model.OccurrenceLines);
        Assert.AreEqual("Body", model.Body);
    }

    [TestMethod]
    public void BodyWithOwnOccurrencesHeading_OnlyLastSplits()
    {
        var text =
            "---\ntitle: T\ncount: 1\ncreated: 2026-11-25\nupdated: 2026-11-25\n---\n\nIntro\n\n## Occurrences\n\n- not a real list item\n\nMore body\n\n"
            + "## Occurrences\n\n- 2026-11-25 3f9a0c1b2d4e/r_1/t3 claude/007-lessons src/Arv.Core/Lessons/LessonId.cs:41-48\n";

        var model = Parse(text);

        Assert.AreEqual("Intro\n\n## Occurrences\n\n- not a real list item\n\nMore body", model.Body);
        Assert.HasCount(1, model.OccurrenceLines);
        Assert.HasCount(1, model.Occurrences);
        Assert.AreEqual(text, LessonFile.Render(model));
    }

    [TestMethod]
    public void NoOccurrencesHeading_AllIsBody()
    {
        var model = Parse("---\ntitle: T\ncount: 1\n---\n\nJust body\n- 2026-11-25 3f9a0c1b2d4e/r_1/t3 b f:1\n\n");

        Assert.AreEqual("Just body\n- 2026-11-25 3f9a0c1b2d4e/r_1/t3 b f:1", model.Body);
        Assert.IsEmpty(model.Occurrences);
        Assert.IsEmpty(model.OccurrenceLines);
    }

    [TestMethod]
    public void Occurrence_WithSpacesInPath()
    {
        Assert.IsTrue(LessonFile.TryParseOccurrence(
            "- 2026-11-25 3f9a0c1b2d4e/r_2/t9 main My Docs/a file: weird.cs:10-12", out var o));

        Assert.AreEqual("My Docs/a file: weird.cs", o.File);
        Assert.AreEqual("main", o.Branch);
        Assert.AreEqual(10, o.LineStart);
        Assert.AreEqual(12, o.LineEnd);
        Assert.AreEqual(new ReviewId(2), o.Review);
        Assert.AreEqual(new ThreadId(9), o.Thread);
        Assert.AreEqual("- 2026-11-25 3f9a0c1b2d4e/r_2/t9 main My Docs/a file: weird.cs:10-12", LessonFile.FormatOccurrence(o));
    }

    [TestMethod]
    public void FormatOccurrence_SingleLineVsRange()
    {
        Assert.AreEqual(
            "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 claude/007-lessons src/x.cs:5",
            LessonFile.FormatOccurrence(Occurrence(file: "src/x.cs", start: 5, end: 5)));
        Assert.AreEqual(
            "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 claude/007-lessons src/x.cs:5-9",
            LessonFile.FormatOccurrence(Occurrence(file: "src/x.cs", start: 5, end: 9)));
    }

    [TestMethod]
    public void TryParseOccurrence_SingleLine()
    {
        Assert.IsTrue(LessonFile.TryParseOccurrence("- 2026-11-26 3f9a0c1b2d4e/r_4/t2 feature/login src/Api/Program.cs:12", out var o));

        Assert.AreEqual(12, o.LineStart);
        Assert.AreEqual(12, o.LineEnd);
        Assert.AreEqual("2026-11-26", o.Date);
        Assert.AreEqual(StoreKey, o.StoreKey);
    }

    [TestMethod]
    [DataRow("2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1")]
    [DataRow("-  2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-1-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-11-2x 3f9a0c1b2d4e/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-11-25 3F9A0C1B2D4E/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4g/r_1/t3 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_0/t3 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t03 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1 main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3/x main f.cs:1")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:0")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:5-4")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:-4")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:x")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main :4")]
    [DataRow("- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main")]
    [DataRow("- 2026-11-25")]
    [DataRow("- ")]
    public void TryParseOccurrence_Rejects(string line)
    {
        Assert.IsFalse(LessonFile.TryParseOccurrence(line, out _));
    }

    [TestMethod]
    public void UnparseableListLine_PreservedButNotCounted()
    {
        var text =
            "---\ntitle: T\ncount: 5\ncreated: 2026-11-25\nupdated: 2026-11-25\n---\n\nBody\n\n## Occurrences\n\n"
            + "- handwritten note by a human\n"
            + "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1\n";

        var model = Parse(text);

        Assert.AreEqual(5, model.Count);
        Assert.HasCount(2, model.OccurrenceLines);
        Assert.AreEqual("- handwritten note by a human", model.OccurrenceLines[0]);
        Assert.HasCount(1, model.Occurrences);
        Assert.AreEqual(text, LessonFile.Render(model));
    }

    [TestMethod]
    public void NonListTextInSection_DroppedOnRender()
    {
        var text =
            "---\ntitle: T\ncount: 1\n---\n\nBody\n\n## Occurrences\n\nSome comment\n"
            + "- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1\n\n\n  indented text\n";

        var model = Parse(text);

        Assert.HasCount(1, model.OccurrenceLines);
        Assert.AreEqual(
            "---\ntitle: T\ncount: 1\ncreated:\nupdated:\n---\n\nBody\n\n## Occurrences\n\n- 2026-11-25 3f9a0c1b2d4e/r_1/t3 main f.cs:1\n",
            LessonFile.Render(model));
    }

    [TestMethod]
    public void EmptyOccurrencesSection_RendersHeadingOnly()
    {
        var model = Parse("---\ntitle: T\ncount: 1\ncreated: 2026-11-25\nupdated: 2026-11-25\n---\n\nBody\n\n## Occurrences\n\n");

        Assert.AreEqual(
            "---\ntitle: T\ncount: 1\ncreated: 2026-11-25\nupdated: 2026-11-25\n---\n\nBody\n\n## Occurrences\n",
            LessonFile.Render(model));
    }

    [TestMethod]
    public void Error_NoFrontMatter()
    {
        Assert.AreEqual("missing front matter", ParseError("title: T\ncount: 1\n"));
        Assert.AreEqual("missing front matter", ParseError(string.Empty));
        Assert.AreEqual("missing front matter", ParseError(" ---\ntitle: T\ncount: 1\n---\n"));
    }

    [TestMethod]
    public void Error_Unterminated()
    {
        Assert.AreEqual("unterminated front matter", ParseError("---\ntitle: T\ncount: 1\n\nBody\n"));
    }

    [TestMethod]
    public void Error_MissingTitle()
    {
        Assert.AreEqual("missing title", ParseError("---\ncount: 1\n---\nBody\n"));
        Assert.AreEqual("missing title", ParseError("---\ntitle:   \ncount: 1\n---\nBody\n"));
    }

    [TestMethod]
    public void Error_MissingCount()
    {
        Assert.AreEqual("missing count", ParseError("---\ntitle: T\n---\nBody\n"));
    }

    [TestMethod]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("+1")]
    [DataRow("x")]
    [DataRow("1.5")]
    [DataRow("99999999999")]
    [DataRow("")]
    public void Error_InvalidCount(string count)
    {
        Assert.AreEqual("invalid count '" + count + "'", ParseError("---\ntitle: T\ncount: " + count + "\n---\nBody\n"));
    }

    [TestMethod]
    public void Error_DuplicateKey()
    {
        Assert.AreEqual("duplicate key 'title'", ParseError("---\ntitle: A\ncount: 1\ntitle: B\n---\nBody\n"));
        Assert.AreEqual("duplicate key 'extra'", ParseError("---\ntitle: A\nextra: 1\ncount: 1\nextra: 2\n---\nBody\n"));
    }

    [TestMethod]
    [DataRow("no colon here")]
    [DataRow("Title: T")]
    [DataRow("my-key: v")]
    [DataRow("key:value")]
    [DataRow(": value")]
    [DataRow("")]
    [DataRow(" title: T")]
    public void Error_MalformedHeaderLine(string line)
    {
        var error = ParseError("---\ntitle: T\ncount: 1\n" + line + "\n---\nBody\n");

        Assert.StartsWith("malformed front matter line", error);
    }

    [TestMethod]
    public void Render_LfOnlyNoBomSingleTrailingNewline()
    {
        var model = LessonFile.CreateNew("T", "Body\r\nmore\r\n\r\n", Occurrence());
        var rendered = LessonFile.Render(model);

        Assert.DoesNotContain("\r", rendered);
        Assert.AreNotEqual('﻿', rendered[0]);
        Assert.EndsWith("\n", rendered);
        Assert.DoesNotEndWith("\n\n", rendered);
    }

    [TestMethod]
    public void AddOccurrence_ChangesOnlyCountUpdatedAndAppendsLine()
    {
        var text =
            "---\ntitle: Keep  me   exactly\ncount: 7\ncreated: 2026-01-01\nupdated: 2026-02-02\nsource: hand\n---\n\n"
            + "  indented body line  \n\n```\ncode\n```\n\n## Occurrences\n\n"
            + "- free form\n"
            + "- 2026-02-02 3f9a0c1b2d4e/r_1/t3 main f.cs:1\n";
        var before = Parse(text);
        var addition = Occurrence("2026-11-26", 9, 4, "feature/x", "src/y.cs", 3, 8);

        var after = LessonFile.AddOccurrence(before, addition);
        var rendered = LessonFile.Render(after);

        var expected = text
            .Replace("count: 7\n", "count: 8\n", StringComparison.Ordinal)
            .Replace("updated: 2026-02-02\n", "updated: 2026-11-26\n", StringComparison.Ordinal)
            + "- 2026-11-26 3f9a0c1b2d4e/r_9/t4 feature/x src/y.cs:3-8\n";
        Assert.AreEqual(expected, rendered);
        Assert.AreEqual(text, LessonFile.Render(before));
        Assert.AreEqual(8, after.Count);
        Assert.HasCount(2, after.Occurrences);
        Assert.HasCount(3, after.OccurrenceLines);
    }

    [TestMethod]
    public void AddOccurrence_FillsMissingCreated()
    {
        var model = Parse("---\ntitle: T\ncount: 1\n---\nBody\n");

        var after = LessonFile.AddOccurrence(model, Occurrence("2026-11-26"));

        Assert.AreEqual("2026-11-26", after.Created);
        Assert.AreEqual("2026-11-26", after.Updated);
        Assert.AreEqual(2, after.Count);
    }

    [TestMethod]
    public void HasOccurrence_MatchesStoreReviewThread()
    {
        var model = Parse(ContractExample);

        Assert.IsTrue(LessonFile.HasOccurrence(model, StoreKey, new ReviewId(1), new ThreadId(3)));
        Assert.IsTrue(LessonFile.HasOccurrence(model, StoreKey, new ReviewId(4), new ThreadId(2)));
        Assert.IsFalse(LessonFile.HasOccurrence(model, StoreKey, new ReviewId(1), new ThreadId(2)));
        Assert.IsFalse(LessonFile.HasOccurrence(model, StoreKey, new ReviewId(2), new ThreadId(3)));
        Assert.IsFalse(LessonFile.HasOccurrence(model, "000000000000", new ReviewId(1), new ThreadId(3)));
        Assert.IsFalse(LessonFile.HasOccurrence(model, StoreKey.ToUpperInvariant(), new ReviewId(1), new ThreadId(3)));
    }

    [TestMethod]
    public void CyrillicTitleAndBody_RoundTrip()
    {
        var model = LessonFile.CreateNew("Порівнюй рядки ординально", "Завжди передавай `StringComparison.Ordinal`.", Occurrence(file: "src/Тека/файл.cs"));
        var rendered = LessonFile.Render(model);

        var parsed = Parse(rendered);

        Assert.AreEqual("Порівнюй рядки ординально", parsed.Title);
        Assert.AreEqual("Завжди передавай `StringComparison.Ordinal`.", parsed.Body);
        Assert.AreEqual("src/Тека/файл.cs", parsed.Occurrences[0].File);
        Assert.AreEqual(rendered, LessonFile.Render(parsed));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("two\nlines")]
    [DataRow("two\r\nlines")]
    public void CreateNew_RejectsBadTitle(string title)
    {
        Assert.ThrowsExactly<ArgumentException>(() => LessonFile.CreateNew(title, "Body", Occurrence()));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("\r\n \n\t\n")]
    public void CreateNew_RejectsEmptyBody(string body)
    {
        Assert.ThrowsExactly<ArgumentException>(() => LessonFile.CreateNew("T", body, Occurrence()));
    }
}
