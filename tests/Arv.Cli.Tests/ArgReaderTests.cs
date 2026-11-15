using Arv.Cli.Cli;
using Arv.Core;

namespace Arv.Cli.Tests;

[TestClass]
public sealed class ArgReaderTests
{
    private static ParsedArgs Parse(params string[] args) =>
        ArgReader.Parse("submit", args, flags: ["--force", "--help"], options: ["--title", "--base"]);

    [TestMethod]
    public void ParsesFlagsOptionsAndPositionals()
    {
        var parsed = Parse("a", "--force", "--title", "Hello world", "--base=main", "b");

        Assert.IsTrue(parsed.Has("--force"));
        Assert.IsFalse(parsed.Has("--help"));
        Assert.AreEqual("Hello world", parsed.Get("--title"));
        Assert.AreEqual("main", parsed.Get("--base"));
        CollectionAssert.AreEqual(new[] { "a", "b" }, parsed.Positionals.ToArray());
    }

    [TestMethod]
    public void MissingOption_ReturnsNull()
    {
        Assert.IsNull(Parse().Get("--title"));
    }

    [TestMethod]
    public void DoubleDash_EndsOptions()
    {
        var parsed = Parse("--", "--force", "-x");

        Assert.IsFalse(parsed.Has("--force"));
        CollectionAssert.AreEqual(new[] { "--force", "-x" }, parsed.Positionals.ToArray());
    }

    [TestMethod]
    public void UnknownOption_Throws()
    {
        var ex = Assert.Throws<ArvException>(() => Parse("--nope"));
        Assert.AreEqual("unknown option '--nope' for 'submit'. Run 'arv submit --help'.", ex.Message);
    }

    [TestMethod]
    public void OptionWithoutValue_Throws()
    {
        var ex = Assert.Throws<ArvException>(() => Parse("--title"));
        Assert.AreEqual("option '--title' requires a value.", ex.Message);
    }

    [TestMethod]
    public void RepeatedOption_Throws()
    {
        var ex = Assert.Throws<ArvException>(() => Parse("--title", "a", "--title", "b"));
        Assert.AreEqual("option '--title' specified more than once.", ex.Message);
    }

    [TestMethod]
    public void FlagWithValue_Throws()
    {
        var ex = Assert.Throws<ArvException>(() => Parse("--force=yes"));
        Assert.AreEqual("option '--force' does not take a value.", ex.Message);
    }

    [TestMethod]
    public void SingleDash_IsPositional()
    {
        CollectionAssert.AreEqual(new[] { "-" }, Parse("-").Positionals.ToArray());
    }
}
