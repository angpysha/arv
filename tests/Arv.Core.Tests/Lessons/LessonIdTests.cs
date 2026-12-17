using System.Security.Cryptography;
using System.Text;
using Arv.Core.Lessons;

namespace Arv.Core.Tests;

[TestClass]
public sealed class LessonIdTests
{
    [TestMethod]
    [DataRow("Café résumé", "cafe-resume")]
    [DataRow("Naïve façade über", "naive-facade-uber")]
    [DataRow("Compare strings ordinally", "compare-strings-ordinally")]
    [DataRow("Compare   strings,  ordinally!!", "compare-strings-ordinally")]
    [DataRow("Use StringComparison.Ordinal", "use-stringcomparison-ordinal")]
    [DataRow("UPPER Case", "upper-case")]
    [DataRow("Retry 3 times on HTTP 503", "retry-3-times-on-http-503")]
    [DataRow("--- Leading and trailing ---", "leading-and-trailing")]
    [DataRow("  (quoted) \"title\"?  ", "quoted-title")]
    [DataRow("snake_case_name", "snake-case-name")]
    [DataRow("Не use Regex у hot path", "use-regex-hot-path")]
    [DataRow("C# 11", "c-11")]
    public void FromTitle_Slugifies(string title, string expected)
    {
        var id = LessonId.FromTitle(title);
        Assert.AreEqual(expected, id);
        Assert.IsTrue(LessonId.IsValid(id));
    }

    [TestMethod]
    [DataRow("Порівнювати рядки ординально")]
    [DataRow("A")]
    [DataRow("ab")]
    [DataRow("!!!")]
    [DataRow("日本語")]
    public void FromTitle_FallsBackToHash(string title)
    {
        var id = LessonId.FromTitle(title);
        Assert.AreEqual("lesson-" + ExpectedHash(title), id);
        Assert.AreEqual(15, id.Length);
        Assert.IsTrue(LessonId.IsValid(id));
    }

    [TestMethod]
    public void FromTitle_HashFallback_IsStableAndUsesTrimmedTitle()
    {
        const string title = "Порівнювати рядки ординально";
        var first = LessonId.FromTitle(title);
        Assert.AreEqual(first, LessonId.FromTitle(title));
        Assert.AreEqual(first, LessonId.FromTitle("  " + title + "\t"));
        Assert.AreNotEqual(first, LessonId.FromTitle("Інший урок"));
    }

    [TestMethod]
    public void FromTitle_ThreeCharSlug_IsKept()
    {
        Assert.AreEqual("abc", LessonId.FromTitle("ABC"));
    }

    [TestMethod]
    public void FromTitle_LongTitle_CutsAtLastDash()
    {
        // 11 words of 5 letters + dashes: "alpha-alpha-..." is 65 chars; the 60-char cut lands inside the 11th word.
        var title = string.Join(' ', Enumerable.Repeat("alpha", 11));
        var id = LessonId.FromTitle(title);
        Assert.AreEqual(string.Join('-', Enumerable.Repeat("alpha", 10)), id);
        Assert.AreEqual(59, id.Length);
        Assert.IsTrue(LessonId.IsValid(id));
    }

    [TestMethod]
    public void FromTitle_LongTitle_KeepsWordEndingExactlyAtLimit()
    {
        // 10 words of 5 letters joined by '-' is 59 chars; "x" makes 60 and the 61st char is '-'.
        var title = string.Join(' ', Enumerable.Repeat("alpha", 10)) + "x tail words";
        var id = LessonId.FromTitle(title);
        Assert.AreEqual(LessonId.MaxSlugLength, id.Length);
        Assert.EndsWith("alphax", id);
    }

    [TestMethod]
    public void FromTitle_LongSingleWord_IsHardCut()
    {
        var id = LessonId.FromTitle(new string('A', 100));
        Assert.AreEqual(new string('a', LessonId.MaxSlugLength), id);
    }

    [TestMethod]
    public void FromTitle_LongWordAfterShortPrefix_IsHardCut()
    {
        // The only '-' is at index 2: cutting there would leave fewer than 3 characters.
        var id = LessonId.FromTitle("ab " + new string('z', 100));
        Assert.AreEqual(LessonId.MaxSlugLength, id.Length);
        Assert.StartsWith("ab-zzz", id);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\t\n")]
    public void FromTitle_RejectsBlank(string title)
    {
        Assert.ThrowsExactly<ArgumentException>(() => LessonId.FromTitle(title));
    }

    [TestMethod]
    public void FromTitle_RejectsNull()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => LessonId.FromTitle(null!));
    }

    [TestMethod]
    [DataRow("a")]
    [DataRow("compare-strings-ordinally")]
    [DataRow("lesson-0a1b2c3d")]
    [DataRow("a1-b2-c3")]
    [DataRow("123")]
    public void IsValid_Accepts(string id)
    {
        Assert.IsTrue(LessonId.IsValid(id));
    }

    [TestMethod]
    public void IsValid_AcceptsMaxLength()
    {
        Assert.IsTrue(LessonId.IsValid(new string('a', LessonId.MaxLength)));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("Compare")]
    [DataRow("foo--bar")]
    [DataRow("-foo")]
    [DataRow("foo-")]
    [DataRow("-")]
    [DataRow("foo_bar")]
    [DataRow("foo.bar")]
    [DataRow("foo bar")]
    [DataRow("foo/bar")]
    [DataRow("café")]
    [DataRow("рядки")]
    public void IsValid_Rejects(string? id)
    {
        Assert.IsFalse(LessonId.IsValid(id));
    }

    [TestMethod]
    public void IsValid_RejectsTooLong()
    {
        Assert.IsFalse(LessonId.IsValid(new string('a', LessonId.MaxLength + 1)));
    }

    [TestMethod]
    [DataRow("con")]
    [DataRow("NUL")]
    [DataRow("Com1")]
    [DataRow("lpt9")]
    [DataRow("aux")]
    [DataRow("prn")]
    public void IsReservedWindowsName_Detects(string id)
    {
        Assert.IsTrue(LessonId.IsReservedWindowsName(id));
    }

    [TestMethod]
    [DataRow("com")]
    [DataRow("com0")]
    [DataRow("com10")]
    [DataRow("console")]
    [DataRow("con-2")]
    public void IsReservedWindowsName_IgnoresOthers(string id)
    {
        Assert.IsFalse(LessonId.IsReservedWindowsName(id));
    }

    [TestMethod]
    [DataRow("con", "con-2")]
    [DataRow("nul", "nul-2")]
    [DataRow("com1", "com1-2")]
    public void MakeUnique_AvoidsReservedNames(string id, string expected)
    {
        Assert.AreEqual(expected, LessonId.MakeUnique(id, []));
    }

    [TestMethod]
    public void MakeUnique_ReservedAndTaken_SkipsToNextFree()
    {
        Assert.AreEqual("con-3", LessonId.MakeUnique("con", ["CON-2"]));
    }

    [TestMethod]
    public void MakeUnique_FreeId_IsUnchanged()
    {
        Assert.AreEqual("foo-bar", LessonId.MakeUnique("foo-bar", ["foo", "bar", "foo-bar-2"]));
    }

    [TestMethod]
    public void MakeUnique_CollisionIgnoresCase()
    {
        Assert.AreEqual("foo-bar-2", LessonId.MakeUnique("foo-bar", ["Foo-Bar"]));
    }

    [TestMethod]
    public void MakeUnique_TakesFirstFreeSuffix()
    {
        Assert.AreEqual("foo-bar-3", LessonId.MakeUnique("foo-bar", ["foo-bar", "foo-bar-2"]));
        Assert.AreEqual("foo-bar-3", LessonId.MakeUnique("foo-bar", ["foo-bar", "foo-bar-2", "foo-bar-4"]));
    }

    [TestMethod]
    public void MakeUnique_MaxSlug_SuffixFits()
    {
        var id = new string('a', LessonId.MaxSlugLength);
        var unique = LessonId.MakeUnique(id, [id]);
        Assert.AreEqual(id + "-2", unique);
        Assert.IsTrue(LessonId.IsValid(unique));
    }

    [TestMethod]
    public void MakeUnique_ManyCollisionsOnMaxSlug_StaysWithinMaxLength()
    {
        var id = new string('a', LessonId.MaxSlugLength);
        var existing = new List<string> { id };
        for (var n = 2; n <= 1000; n++)
        {
            existing.Add(id + "-" + n);
        }

        var unique = LessonId.MakeUnique(id, existing);
        Assert.IsLessThanOrEqualTo(LessonId.MaxLength, unique.Length);
        Assert.IsTrue(LessonId.IsValid(unique));
        // "-1000" no longer fits after 60 chars, so the base is shortened and the shortened name is free.
        Assert.AreEqual(new string('a', LessonId.MaxLength - 5) + "-1000", unique);
    }

    private static string ExpectedHash(string title) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(title.Trim())))[..8];
}
