using Arv.Core.Gate;

namespace Arv.Core.Tests;

[TestClass]
public sealed class ShellLexerTests
{
    /// <summary>Each command as its words joined by <c>|</c>, then its separator in brackets; commands joined by spaces.</summary>
    private static string Render(LexResult result) =>
        string.Join(' ', result.Commands.Select(c =>
            string.Join('|', c.Words.Select(w => w.Length == 0 ? "''" : w)) + "[" + c.Separator.Replace("\n", "\\n", StringComparison.Ordinal) + "]"));

    [TestMethod]
    [DataRow("git commit -m x", "git|commit|-m|x[]")]
    [DataRow("a;b", "a[;] b[]")]
    [DataRow("\"a; b\"", "a; b[]")]
    [DataRow("git commit -m \"a; b\" --no-verify", "git|commit|-m|a; b|--no-verify[]")]
    [DataRow("a && b || c | d & e", "a[&&] b[||] c[|] d[&] e[]")]
    [DataRow("a\nb", "a[\\n] b[]")]
    [DataRow("a\r\nb\r\n", "a[\\n] b[\\n]")]
    [DataRow("git add -A\r\ngit commit -m x", "git|add|-A[\\n] git|commit|-m|x[]")]
    [DataRow("make 2>&1 | tee log", "make[|] tee|log[]")]
    [DataRow("make >&2", "make[]")]
    [DataRow("cat < in.txt", "cat[]")]
    [DataRow("build &> all.log", "build[]")]
    [DataRow("echo a>>b", "echo|a[]")]
    [DataRow("echo '2'>x", "echo|2[]")]
    [DataRow("a |& b", "a[|] b[]")]
    [DataRow("echo 'it'\\''s'", "echo|it's[]")]
    [DataRow("echo \"a \\\"b\\\" \\$c \\d\"", "echo|a \"b\" $c \\d[]")]
    [DataRow("echo a\\ b", "echo|a b[]")]
    [DataRow("echo $HOME ${X}", "echo|$HOME|${X}[]")]
    [DataRow("echo '$(date)' '`x`'", "echo|$(date)|`x`[]")]
    [DataRow("echo $'a\\'b'", "echo|a'b[]")]
    [DataRow("echo \"\"", "echo|''[]")]
    [DataRow("git commit -m x # a note; git push", "git|commit|-m|x[]")]
    [DataRow("echo a#b", "echo|a#b[]")]
    [DataRow("git commit \\\n  -m x", "git|commit|-m|x[]")]
    [DataRow("git commit \\\r\n  -m x", "git|commit|-m|x[]")]
    [DataRow("(cd sub && git add .) && git commit", "cd|sub[&&] git|add|.[&&] git|commit[]")]
    [DataRow("{ git add -A; git commit; }", "{|git|add|-A[;] git|commit[;] }[]")]
    [DataRow("X=1 git commit", "X=1|git|commit[]")]
    [DataRow("a ;; b", "a[;] b[]")]
    [DataRow("echo a\\", "echo|a\\[]")]
    [DataRow("   ", "")]
    [DataRow("\"C:\\Program Files\\Git\\cmd\\git.exe\" commit", "C:\\Program Files\\Git\\cmd\\git.exe|commit[]")]
    public void Posix(string input, string expected)
    {
        var result = ShellLexer.Lex(input);
        Assert.IsNull(result.Unresolvable);
        Assert.AreEqual(expected, Render(result));
    }

    [TestMethod]
    [DataRow("cd sub; git commit -m x", "cd|sub[;] git|commit|-m|x[]")]
    [DataRow("git add -A && git commit -m x || echo failed", "git|add|-A[&&] git|commit|-m|x[||] echo|failed[]")]
    [DataRow("git commit -m \"a`\"b\"", "git|commit|-m|a\"b[]")]
    [DataRow("git commit -m 'it''s'", "git|commit|-m|it's[]")]
    [DataRow("git commit -m \"say \"\"hi\"\"\"", "git|commit|-m|say \"hi\"[]")]
    [DataRow("& \"C:\\Program Files\\Git\\cmd\\git.exe\" commit", "&|C:\\Program Files\\Git\\cmd\\git.exe|commit[]")]
    [DataRow("C:\\Git\\git.exe status", "C:\\Git\\git.exe|status[]")]
    [DataRow("if ($?) { git push }", "if[;] $?[;] git|push[]")]
    [DataRow("git commit `\r\n -m x", "git|commit|-m|x[]")]
    [DataRow("git push *> $null", "git|push[]")]
    [DataRow("echo a # comment", "echo|a[]")]
    public void PowerShell(string input, string expected)
    {
        var result = ShellLexer.Lex(input, LexMode.PowerShell);
        Assert.IsNull(result.Unresolvable);
        Assert.AreEqual(expected, Render(result));
    }

    [TestMethod]
    [DataRow("git push & echo done", "git|push[&] echo|done[]")]
    [DataRow("git add -A && git commit -m x", "git|add|-A[&&] git|commit|-m|x[]")]
    [DataRow("echo a;b 'c'", "echo|a;b|'c'[]")]
    [DataRow("echo ^& x", "echo|&|x[]")]
    [DataRow("\"C:\\Program Files\\Git\\cmd\\git.exe\" push", "C:\\Program Files\\Git\\cmd\\git.exe|push[]")]
    [DataRow("@git push 2>NUL", "git|push[]")]
    [DataRow("echo #x", "echo|#x[]")]
    public void Cmd(string input, string expected)
    {
        var result = ShellLexer.Lex(input, LexMode.Cmd);
        Assert.IsNull(result.Unresolvable);
        Assert.AreEqual(expected, Render(result));
    }

    [TestMethod]
    [DataRow("echo $(date)", LexMode.Posix, "command substitution")]
    [DataRow("echo `date`", LexMode.Posix, "command substitution")]
    [DataRow("echo \"$(date)\"", LexMode.Posix, "command substitution")]
    [DataRow("echo \"`date`\"", LexMode.Posix, "command substitution")]
    [DataRow("diff <(ls a) <(ls b)", LexMode.Posix, "command substitution")]
    [DataRow("cat <<EOF\ngit commit\nEOF", LexMode.Posix, "heredoc")]
    [DataRow("bash <<< \"git commit\"", LexMode.Posix, "heredoc")]
    [DataRow("echo 'abc", LexMode.Posix, "unterminated quote")]
    [DataRow("echo \"abc", LexMode.Posix, "unterminated quote")]
    [DataRow("echo \"$(cat <<EOF\n$HOME\nEOF\n)\"", LexMode.Posix, "command substitution")]
    [DataRow("echo \"$(cat <<'EOF'\nno end\n)\"", LexMode.Posix, "command substitution")]
    [DataRow("echo \"$(cat <<'EOF' extra\nx\nEOF\n)\"", LexMode.Posix, "command substitution")]
    [DataRow("echo $(git commit)", LexMode.PowerShell, "command substitution")]
    [DataRow("echo \"$(git commit)\"", LexMode.PowerShell, "command substitution")]
    [DataRow("echo @(1)", LexMode.PowerShell, "command substitution")]
    [DataRow("echo 'abc", LexMode.PowerShell, "unterminated quote")]
    [DataRow("echo \"abc", LexMode.Cmd, "unterminated quote")]
    public void Unresolvable(string input, LexMode mode, string reason)
    {
        Assert.AreEqual(reason, ShellLexer.Lex(input, mode).Unresolvable);
    }

    [TestMethod]
    [DataRow("git commit -m \"$(cat <<'EOF'\nline 1\n\nline $2 `x`\nEOF\n)\"", "line 1\n\nline $2 `x`")]
    [DataRow("git commit -m \"Title: $(cat <<\"END\"\nbody\nEND\n) done\"", "Title: body done")]
    [DataRow("git commit -m $(cat <<-EOF\n\t\tindented\n\tEOF\n  )", "indented")]
    [DataRow("git commit -m \"$(cat <<'EOF'\r\nwin\r\nEOF\r\n)\"", "win")]
    public void CatHeredocIsALiteralWord(string input, string message)
    {
        var result = ShellLexer.Lex(input);
        Assert.IsNull(result.Unresolvable);
        var words = result.Commands.Single().Words;
        CollectionAssert.AreEqual(new[] { "git", "commit", "-m", message }, words.ToArray());
    }

    [TestMethod]
    public void CommandsBeforeAFailureAreKept()
    {
        var result = ShellLexer.Lex("git status; echo $(date)");
        Assert.AreEqual(ShellLexer.CommandSubstitution, result.Unresolvable);
        Assert.AreEqual("git|status[;]", Render(result));
    }

    [TestMethod]
    public void RawIsTheTrimmedSegment()
    {
        var result = ShellLexer.Lex("  git add -A  &&  git commit -m \"a b\" ");
        CollectionAssert.AreEqual(new[] { "git add -A", "git commit -m \"a b\"" }, result.Commands.Select(c => c.Raw).ToArray());
    }

    [TestMethod]
    public void OutputRedirectTargetsAreRecorded()
    {
        var result = ShellLexer.Lex("echo '{\"x\":1}' > .claude/settings.local.json 2>&1; cat a 2>/dev/null >> \"out file\"; cat < in");
        Assert.HasCount(3, result.Commands);
        CollectionAssert.AreEqual(new[] { ".claude/settings.local.json" }, result.Commands[0].OutputRedirects.ToArray());
        CollectionAssert.AreEqual(new[] { "/dev/null", "out file" }, result.Commands[1].OutputRedirects.ToArray());
        Assert.IsEmpty(result.Commands[2].OutputRedirects);
        CollectionAssert.AreEqual(new[] { "echo", "{\"x\":1}" }, result.Commands[0].Words.ToArray());
    }

    [TestMethod]
    public void SubshellsAreNumbered()
    {
        var result = ShellLexer.Lex("(cd a && (cd b; x)); y; (z)");
        var scopes = result.Commands.Select(c => string.Join('/', c.Subshells)).ToArray();
        CollectionAssert.AreEqual(new[] { "1", "1/2", "1/2", "", "3" }, scopes);
    }

    [TestMethod]
    public void ParenthesesDoNotOpenSubshellsOutsidePosix()
    {
        var result = ShellLexer.Lex("(cd a); git push", LexMode.PowerShell);
        Assert.IsTrue(result.Commands.All(c => c.Subshells.Count == 0));
        Assert.AreEqual("cd|a[;] git|push[]", Render(result));
    }
}
