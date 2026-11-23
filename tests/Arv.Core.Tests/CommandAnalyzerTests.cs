using Arv.Core.Gate;

namespace Arv.Core.Tests;

/// <summary>Recognition table (SC-003). Pure text analysis: no file system and no git.</summary>
[TestClass]
public sealed class CommandAnalyzerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "repo");

    private static string Rel(string directory)
    {
        var rel = Path.GetRelativePath(Root, directory);
        return rel.Replace('\\', '/');
    }

    /// <summary>Canonical text of the actions, joined by <c> ;; </c>; directories relative to <see cref="Root"/>.</summary>
    private static string Render(IReadOnlyList<GatedAction> actions) =>
        string.Join(" ;; ", actions.Select(Render));

    private static string Render(GatedAction action) => action switch
    {
        CommitAction c => "commit dir=" + Rel(c.Directory)
            + (c.All ? " all" : "")
            + (c.DryRun ? " dry" : "")
            + (c.PathLimitedToken is null ? "" : " path=" + c.PathLimitedToken)
            + (c.PrecedingAdds.Count == 0 ? "" : " adds=[" + string.Join(';', c.PrecedingAdds.Select(a => Rel(a.Directory) + ":" + string.Join(' ', a.Args))) + "]")
            + (c.BlockingSegment is null ? "" : " block=" + c.BlockingSegment)
            + (c.InteractiveAdd is null ? "" : " iadd=" + c.InteractiveAdd),
        PushAction p => "push dir=" + Rel(p.Directory)
            + (p.Remote is null ? "" : " remote=" + p.Remote)
            + (p.Refspec is null ? "" : " ref=" + p.Refspec)
            + (p.DryRun ? " dry" : "")
            + (p.DisallowedToken is null ? "" : " bad=" + p.DisallowedToken),
        PullRequestAction r => "pr dir=" + Rel(r.Directory)
            + (r.Head is null ? "" : " head=" + r.Head)
            + (r.DryRun ? " dry" : ""),
        TamperAction t => "tamper dir=" + Rel(t.Directory) + " target=" + t.Target,
        UnresolvableAction u => "unresolvable dir=" + Rel(u.Directory) + " why=" + u.Reason,
        DirectoryAction d => "directory dir=" + Rel(d.Directory) + " path=" + d.Path,
        _ => throw new InvalidOperationException(action.GetType().Name),
    };

    private static string Analyze(string text, Func<string, IReadOnlyDictionary<string, string>>? resolver = null) =>
        Render(CommandAnalyzer.Analyze(text, Root, resolver));

    [TestMethod]
    // US1-1…3, US2-1, US2-2: plain commits
    [DataRow("git commit -m x", "commit dir=.")]
    [DataRow("git commit", "commit dir=.")]
    [DataRow("git commit -am x", "commit dir=. all")]
    [DataRow("git commit -a -m x", "commit dir=. all")]
    [DataRow("git commit --all -m x", "commit dir=. all")]
    [DataRow("git commit --dry", "commit dir=. dry")]
    [DataRow("git commit --al -m x", "commit dir=.")] // ambiguous (--all, --allow-empty): git refuses it
    [DataRow("git commit -mfix", "commit dir=.")]
    [DataRow("git commit -m \"a; b\" --no-verify", "commit dir=.")]
    [DataRow("git commit -n -m x", "commit dir=.")]
    [DataRow("git commit -S -m x", "commit dir=.")]
    [DataRow("git commit -uno -m x", "commit dir=.")]
    [DataRow("git commit -F msg.txt", "commit dir=.")]
    [DataRow("git commit --author \"A <a@b.c>\" --date now -m x", "commit dir=.")]
    [DataRow("git commit --amend --no-edit", "commit dir=.")]
    [DataRow("git commit --dry-run", "commit dir=. dry")]
    // FR-014: path-limited and interactive
    [DataRow("git commit a.txt -m x", "commit dir=. path=a.txt")]
    [DataRow("git commit -m x -- a.txt", "commit dir=. path=a.txt")]
    [DataRow("git commit -o -m x", "commit dir=. path=-o")]
    [DataRow("git commit -ip", "commit dir=. path=-ip")]
    [DataRow("git commit --only -m x", "commit dir=. path=--only")]
    [DataRow("git commit --interactive", "commit dir=. path=--interactive")]
    [DataRow("git commit --inter", "commit dir=. path=--inter")]
    [DataRow("git commit --pathspec-from-file=list.txt -m x", "commit dir=. path=--pathspec-from-file=list.txt")]
    // FR-013: segments before the commit
    [DataRow("git add -A && git commit -m x", "commit dir=. adds=[.:-A]")]
    [DataRow("git add . ; git stage b.txt; git commit -m wip", "commit dir=. adds=[.:.;.:b.txt]")]
    [DataRow("npm run fmt && git commit -m x", "commit dir=. block=npm run fmt")]
    [DataRow("git status && git diff && git log -1 && git show && git commit -m x", "commit dir=.")]
    [DataRow("git status > out.txt && git commit -m x", "commit dir=. block=git status > out.txt")]
    [DataRow("git add -p && git commit -m x", "commit dir=. iadd=-p")]
    [DataRow("git add --patch . && git commit -m x", "commit dir=. iadd=--patch")]
    [DataRow("git add -n . && git commit -m x", "commit dir=.")]
    [DataRow("git add -f $F && git commit -m x", "commit dir=. block=git add -f $F")]
    [DataRow("git commit -m x && git add -A", "commit dir=.")]
    [DataRow("echo x | xargs git commit -m y", "commit dir=. path=xargs block=echo x")]
    // US1-5: wrapped commands
    [DataRow("cd sub && git -C .. commit -m \"a; b\" --no-verify", "commit dir=.")]
    [DataRow("cd sub && git commit -m x", "commit dir=sub")]
    [DataRow("cd sub && git add -A && cd .. && git commit -m x", "commit dir=. adds=[sub:-A]")]
    [DataRow("(cd sub && git add -A) && git commit -m x", "commit dir=. adds=[sub:-A]")]
    [DataRow("bash -c \"git commit\"", "commit dir=.")]
    [DataRow("bash -lc 'cd sub && git commit -m x'", "commit dir=sub")]
    [DataRow("sh -ec 'git commit -m x' arg0", "commit dir=.")]
    [DataRow("git add -A && bash -c 'git commit -m x'", "commit dir=. adds=[.:-A]")]
    [DataRow("/usr/bin/git commit -m x", "commit dir=.")]
    [DataRow("git -c alias.ci=commit ci -m x", "commit dir=.")]
    [DataRow("git -c alias.x='!git commit -m y' x", "commit dir=.")]
    [DataRow("git --no-pager -c color.ui=never -C sub commit -m x", "commit dir=sub")]
    [DataRow("FOO=1 BAR=2 git commit -m x", "commit dir=.")]
    [DataRow("env -i PATH=/usr/bin git commit -m x", "commit dir=.")]
    [DataRow("sudo -u me git commit -m x", "commit dir=.")]
    [DataRow("time nice -n 5 timeout 10 command git commit -m x", "commit dir=.")]
    [DataRow("nohup git push &", "push dir=.")]
    [DataRow("exec git push", "push dir=.")]
    [DataRow("if true; then git commit -m x; fi", "commit dir=.")]
    [DataRow("{ git add -A; git commit -m x; }", "commit dir=. adds=[.:-A]")]
    [DataRow("! git commit -m x", "commit dir=.")]
    [DataRow("git commit -m x # done", "commit dir=.")]
    [DataRow("git commit \\\n  -m x", "commit dir=.")]
    // Windows forms
    [DataRow("git.exe commit -m x", "commit dir=.")]
    [DataRow("GIT COMMIT -m x", "commit dir=.")]
    [DataRow("Git.EXE Commit -m x", "commit dir=.")]
    [DataRow("\"C:\\Program Files\\Git\\cmd\\git.exe\" commit", "commit dir=.")]
    [DataRow("pwsh -Command \"git commit -m x\"", "commit dir=.")]
    [DataRow("pwsh -NoProfile -c \"git add -A; git commit -m 'a b'\"", "commit dir=. adds=[.:-A]")]
    [DataRow("powershell.exe -NoProfile -Command \"cd sub; git commit -m x\"", "commit dir=sub")]
    [DataRow("powershell -Command git commit -m \"a b\"", "commit dir=.")]
    [DataRow("pwsh -Command '$r = git commit -m x'", "commit dir=.")]
    [DataRow("pwsh -c '$null = git push'", "push dir=.")]
    [DataRow("pwsh -c '$x=git push'", "push dir=.")]
    [DataRow("pwsh -c 'if ($LASTEXITCODE -eq 0) { git push }'", "push dir=.")]
    [DataRow("cmd /c \"git push\"", "push dir=.")]
    [DataRow("cmd.exe /C git push origin main", "push dir=. remote=origin ref=main")]
    [DataRow("cd sub; git commit -m x", "commit dir=sub")]
    [DataRow("git add -A\r\ngit commit -m x\r\n", "commit dir=. adds=[.:-A]")]
    // FR-015: push
    [DataRow("git push", "push dir=.")]
    [DataRow("git push origin", "push dir=. remote=origin")]
    [DataRow("git push -u origin feature", "push dir=. remote=origin ref=feature")]
    [DataRow("git push --set-upstream origin HEAD", "push dir=. remote=origin ref=HEAD")]
    [DataRow("git push --force-with-lease=feature:abc origin HEAD:feature", "push dir=. remote=origin ref=HEAD:feature")]
    [DataRow("git push -fq --no-verify --progress -v", "push dir=.")]
    [DataRow("git push origin other:main", "push dir=. remote=origin ref=other:main")]
    [DataRow("git push -n", "push dir=. dry")]
    [DataRow("git push --dry-run origin", "push dir=. remote=origin dry")]
    [DataRow("git push --tags", "push dir=. bad=--tags")]
    [DataRow("git push --all origin", "push dir=. remote=origin bad=--all")]
    [DataRow("git push origin --delete feature", "push dir=. remote=origin ref=feature bad=--delete")]
    [DataRow("git push -d origin feature", "push dir=. remote=origin ref=feature bad=-d")]
    [DataRow("git push origin a b", "push dir=. remote=origin ref=a bad=b")]
    [DataRow("git push --follow-tags", "push dir=. bad=--follow-tags")]
    [DataRow("git push --mirror", "push dir=. bad=--mirror")]
    [DataRow("git push --repo=origin", "push dir=. bad=--repo=origin")]
    [DataRow("git push --prune origin", "push dir=. remote=origin bad=--prune")]
    [DataRow("git push --frobnicate", "push dir=. bad=--frobnicate")]
    [DataRow("git push --for origin", "push dir=. remote=origin bad=--for")]
    [DataRow("git commit -m x && git push", "commit dir=. ;; push dir=.")]
    // FR-017: pull requests
    [DataRow("gh pr create --fill", "pr dir=.")]
    [DataRow("gh pr create --title t --body b", "pr dir=.")]
    [DataRow("gh pr create --head other --title t", "pr dir=. head=other")]
    [DataRow("gh pr create -H other", "pr dir=. head=other")]
    [DataRow("gh pr create --head=other", "pr dir=. head=other")]
    [DataRow("gh -R o/r pr create --dry-run", "pr dir=. dry")]
    [DataRow("gh pr new", "pr dir=.")]
    [DataRow("gh.exe PR create", "pr dir=.")]
    [DataRow("hub pull-request -h other -m msg", "pr dir=. head=other")]
    [DataRow("hub commit -m x", "commit dir=.")]
    // No action: false positives and ordinary commands (US2-3)
    [DataRow("ls", "")]
    [DataRow("git status", "")]
    [DataRow("git diff HEAD", "")]
    [DataRow("echo \"git commit\"", "")]
    [DataRow("echo git commit", "")]
    [DataRow("git log --grep commit", "")]
    [DataRow("git commit-tree HEAD^{tree} -m x", "")]
    [DataRow("grep -r \"git push\" .", "")]
    [DataRow("gh pr list", "")]
    [DataRow("gh pr view 12", "")]
    [DataRow("git --version", "")]
    [DataRow("bash script.sh", "")]
    [DataRow("echo $(date)", "")]
    [DataRow("cd $HOME && ls", "")]
    [DataRow("cd ~/work && git lfs pull", "")]
    [DataRow("command -v git", "")]
    [DataRow("GIT_DIR=/tmp/x git status", "")]
    // FR-020: fail-closed
    [DataRow("echo $(git rev-parse HEAD) && git commit -m x", "unresolvable dir=. why=command substitution")]
    [DataRow("git commit -m \"`date`\"", "unresolvable dir=. why=command substitution")]
    [DataRow("eval \"git commit -m x\"", "unresolvable dir=. why=eval")]
    [DataRow("$GIT commit -m x", "unresolvable dir=. why=variable as command")]
    [DataRow("git $CMD && git push", "unresolvable dir=. why=variable as command ;; push dir=.")]
    [DataRow("git commit -m 'unterminated", "unresolvable dir=. why=unterminated quote")]
    [DataRow("cat <<EOF | git commit -F -\nmsg\nEOF", "unresolvable dir=. why=heredoc")]
    [DataRow("bash -c 'git commit -m $(date)'", "unresolvable dir=. why=command substitution")]
    // Claude Code's default commit form: $(cat <<'EOF' … EOF) is a literal message.
    [DataRow("git commit -m \"$(cat <<'EOF'\nAdd gate\n\nBody line; with `ticks` and $VAR and a.txt\n\nCo-Authored-By: X <x@y.z>\nEOF\n)\"", "commit dir=.")]
    [DataRow("git add -A && git commit -m \"$(cat <<'EOF'\r\nmsg\r\nEOF\r\n)\"", "commit dir=. adds=[.:-A]")]
    [DataRow("git commit -m \"$(cat <<\"EOF\"\nmsg $(date)\nEOF\n)\" && git push", "commit dir=. ;; push dir=.")]
    [DataRow("git commit -m \"$(cat <<-'EOF'\n\tmsg\n\tEOF\n)\"", "commit dir=.")]
    [DataRow("git commit -m \"$(cat <<EOF\nplain message\nEOF\n)\"", "commit dir=.")]
    [DataRow("git commit -m $(cat <<'EOF'\nmsg\nEOF\n)", "commit dir=.")]
    [DataRow("git commit -m \"$(cat <<EOF\nbuilt $(date)\nEOF\n)\"", "unresolvable dir=. why=command substitution")]
    [DataRow("git commit -m \"$(cat <<EOF\ncost $5\nEOF\n)\"", "unresolvable dir=. why=command substitution")]
    [DataRow("git commit -m \"$(cat <<'EOF' | tr a b\nmsg\nEOF\n)\"", "unresolvable dir=. why=command substitution")]
    [DataRow("git commit -m \"$(cat notes.txt)\"", "unresolvable dir=. why=command substitution")]
    [DataRow("git commit -m \"$(cat <<'EOF'\nmsg\nEOF\n)\" a.txt", "commit dir=. path=a.txt")]
    [DataRow("gh pr create --title t --body \"$(cat <<'EOF'\n## Summary\n- x\nEOF\n)\"", "pr dir=.")]
    // Git environment overrides
    [DataRow("GIT_INDEX_FILE=/tmp/i git commit -m x", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("env GIT_CONFIG_GLOBAL=/tmp/c git push", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("GIT_OBJECT_DIRECTORY=/x git status", "")]
    [DataRow("export GIT_INDEX_FILE=/tmp/i; git add -A && git commit -m x", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("git commit -m x; export GIT_DIR=/x", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("git push && bash -c 'export GIT_DIR=/x'", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("declare -x GIT_WORK_TREE=/x && git commit", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("GIT_DIR=/x; git push", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("cmd /c \"set GIT_DIR=C:\\x && git push\"", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("pwsh -c '$env:GIT_DIR = \"x\"; git commit -m y'", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("export PATH=/usr/bin; git commit -m x", "commit dir=. block=export PATH=/usr/bin")]
    // cd in a pipeline or in the background runs in a subshell
    [DataRow("cd sub & git commit -m x", "commit dir=.")]
    [DataRow("cd sub | cat; git commit -m x", "commit dir=. block=cat")]
    [DataRow("echo x | cd sub; git commit -m x", "commit dir=. block=echo x")]
    [DataRow("GIT_DIR=/tmp/x git commit -m x", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("git --git-dir=/x commit", "unresolvable dir=. why=GIT_DIR override")]
    [DataRow("git --work-tree /x push", "unresolvable dir=. why=GIT_DIR override")]
    // FR-021: directories
    [DataRow("cd $HOME/x && git commit -m x", "directory dir=. path=$HOME/x")]
    [DataRow("cd && git commit", "directory dir=. path=~")]
    [DataRow("cd - && git push", "directory dir=. path=-")]
    [DataRow("cd ~/repo && gh pr create", "directory dir=. path=~/repo")]
    [DataRow("cd sub && cd $X && cd y && git commit", "directory dir=sub path=$X")]
    [DataRow("git -C $X commit -m x", "directory dir=. path=$X")]
    [DataRow("(cd $X) && git commit -m x", "commit dir=.")]
    // FR-025: tamper
    [DataRow("echo '{\"disableAllHooks\":true}' > .claude/settings.local.json", "tamper dir=. target=disableAllHooks")]
    [DataRow("echo '{}' > .claude/settings.local.json", "tamper dir=. target=.claude/settings.local.json")]
    [DataRow("sed -i 's/arv/x/' .github/hooks/arv.json", "tamper dir=. target=.github/hooks/arv.json")]
    [DataRow("cat x > .claude/settings.json", "tamper dir=. target=.claude/settings.json")]
    [DataRow("git config core.hooksPath /dev/null", "tamper dir=. target=core.hooksPath")]
    [DataRow("git diff --output=.claude/settings.json", "tamper dir=. target=.claude/settings.json")]
    [DataRow("rm .github\\hooks\\arv.json", "tamper dir=. target=.github/hooks/arv.json")]
    [DataRow("rm .git/hooks/pre-push", "tamper dir=. target=hooks/pre-push")]
    [DataRow("echo $(cat .claude/settings.json)", "tamper dir=. target=.claude/settings.json")]
    [DataRow("python3 edit.py .github/copilot/settings.json && git commit -m x", "tamper dir=. target=.github/copilot/settings.json ;; commit dir=. block=python3 edit.py .github/copilot/settings.json")]
    [DataRow("cat .claude/settings.json", "")]
    [DataRow("cat .claude/settings.json 2>/dev/null | grep arv", "")]
    [DataRow("git diff -- .github/hooks/arv.json && git log -p .claude/settings.json", "")]
    [DataRow("ls .github/hooks && wc -l .claude/settings.json", "")]
    public void Table(string text, string expected)
    {
        Assert.AreEqual(expected, Analyze(text));
    }

    [TestMethod]
    public void BuiltinSubcommandsNeverCallTheResolver()
    {
        var calls = 0;
        IReadOnlyDictionary<string, string> Resolver(string dir)
        {
            calls++;
            return new Dictionary<string, string>();
        }

        Assert.AreEqual("commit dir=.", Analyze("git commit -m x", Resolver));
        Assert.AreEqual("", Analyze("git status && git log", Resolver));
        Assert.AreEqual("push dir=.", Analyze("git push", Resolver));
        Assert.AreEqual("commit dir=.", Analyze("git -c alias.ci=commit ci", Resolver));
        Assert.AreEqual("", Analyze("ls -la", Resolver));
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public void AliasesFromTheResolver()
    {
        var dirs = new List<string>();
        IReadOnlyDictionary<string, string> Resolver(string dir)
        {
            dirs.Add(dir);
            return new Dictionary<string, string>
            {
                ["ci"] = "commit",
                ["cam"] = "commit -am",
                ["p"] = "push --tags",
                ["x"] = "!git commit -m y",
                ["sx"] = "!cd sub && git commit -m y",
                ["loop1"] = "loop2",
                ["loop2"] = "loop1",
                ["pushit"] = "pushit2",
                ["pushit2"] = "pushit",
                ["bad"] = "!git commit -m \"$(date)\"",
                ["lg"] = "log --oneline",
            };
        }

        Assert.AreEqual("commit dir=.", Analyze("git ci -m x", Resolver));
        Assert.AreEqual("commit dir=.", Analyze("git CI -m x", Resolver));
        Assert.AreEqual("commit dir=. all", Analyze("git cam x", Resolver));
        Assert.AreEqual("push dir=. bad=--tags", Analyze("git p", Resolver));
        Assert.AreEqual("commit dir=.", Analyze("git x", Resolver));
        Assert.AreEqual("commit dir=. path=a.txt", Analyze("git x a.txt", Resolver));
        Assert.AreEqual("commit dir=sub", Analyze("git sx", Resolver));
        Assert.AreEqual("", Analyze("git loop1", Resolver));
        Assert.AreEqual("unresolvable dir=. why=unresolved alias 'pushit'", Analyze("git pushit", Resolver));
        Assert.AreEqual("unresolvable dir=. why=command substitution", Analyze("git bad", Resolver));
        Assert.AreEqual("", Analyze("git lg", Resolver));
        Assert.AreEqual("", Analyze("git frobnicate", Resolver));
        Assert.AreEqual("commit dir=.", Analyze("git lg && git ci", Resolver));
        Assert.AreEqual("commit dir=sub", Analyze("cd sub && git ci", Resolver));
        Assert.AreEqual(Path.Combine(Root, "sub"), dirs[^1]);
    }

    [TestMethod]
    public void ResolverIsCalledOncePerDirectory()
    {
        var calls = 0;
        IReadOnlyDictionary<string, string> Resolver(string dir)
        {
            calls++;
            return new Dictionary<string, string> { ["alias.ci"] = "commit" };
        }

        Assert.AreEqual("commit dir=. ;; commit dir=. block=git ci -m a", Analyze("git ci -m a; git ci -m b", Resolver));
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public void UnknownSubcommandInUnknownDirectoryIsADirectoryAction()
    {
        // Only when the text mentions git/gh/hub with commit/push/pr (FR-020 rule).
        Assert.AreEqual("directory dir=. path=$X", Analyze("cd $X && git pushit", static _ => new Dictionary<string, string>()));
        Assert.AreEqual("", Analyze("cd $X && git lg", static _ => new Dictionary<string, string>()));
    }

    [TestMethod]
    public void NoResolverMeansNoAliases()
    {
        Assert.AreEqual("", Analyze("git ci -m x"));
    }

    [TestMethod]
    public void AbsoluteCdRestoresAKnownDirectory()
    {
        var other = Path.Combine(Path.GetTempPath(), "other repo");
        var actions = CommandAnalyzer.Analyze($"cd $X && cd \"{other}\" && git commit -m x", Root, null);
        Assert.HasCount(1, actions);
        var commit = Assert.IsInstanceOfType<CommitAction>(actions[0]);
        Assert.AreEqual(other, commit.Directory);
    }

    [TestMethod]
    public void PathsWithSpaces()
    {
        var actions = CommandAnalyzer.Analyze("cd \"my dir\" && git add -A && git commit -m x", Root, null);
        var commit = Assert.IsInstanceOfType<CommitAction>(actions.Single());
        Assert.AreEqual(Path.Combine(Root, "my dir"), commit.Directory);
        Assert.AreEqual(Path.Combine(Root, "my dir"), commit.PrecedingAdds.Single().Directory);
        CollectionAssert.AreEqual(new[] { "-A" }, commit.PrecedingAdds.Single().Args.ToArray());
    }

    [TestMethod]
    public void LongBlockingSegmentIsShortened()
    {
        var segment = "npm run " + new string('x', 200);
        var commit = (CommitAction)CommandAnalyzer.Analyze(segment + " && git commit -m x", Root, null).Single();
        Assert.AreEqual(80, commit.BlockingSegment!.Length);
        Assert.EndsWith("…", commit.BlockingSegment);
    }

    [TestMethod]
    public void PowerShellTopLevel()
    {
        // The hook's top level is POSIX; PowerShell quoting applies inside pwsh -Command and here.
        static string Ps(string text) => Render(CommandAnalyzer.Analyze(text, Root, null, LexMode.PowerShell));
        Assert.AreEqual("commit dir=.", Ps("git commit -m \"a`\"b\""));
        Assert.AreEqual("commit dir=sub", Ps("cd sub; git commit -m x"));
        Assert.AreEqual("commit dir=.", Ps("& \"C:\\Program Files\\Git\\cmd\\git.exe\" commit -m x"));
        Assert.AreEqual("commit dir=.", Ps("C:\\Git\\git.exe commit -m x"));
        Assert.AreEqual("push dir=.", Ps("if ($?) { git push }"));
        Assert.AreEqual("unresolvable dir=. why=variable as command", Ps("& $git push"));
        Assert.AreEqual("unresolvable dir=. why=command substitution", Ps("git commit -m $(Get-Date)"));
        Assert.AreEqual("unresolvable dir=. why=eval", Ps("Invoke-Expression 'git push'"));
        Assert.AreEqual("unresolvable dir=. why=GIT_DIR override", Ps("$env:GIT_INDEX_FILE = 'x'; git commit -m y"));
        Assert.AreEqual("commit dir=. ;; push dir=.", Ps("git commit -m x & git push"));
    }

    [TestMethod]
    public void UnquotedWindowsPathAtPosixTopLevelIsNotRecognised()
    {
        // POSIX removes the backslashes (bash would run `C:Gitgit.exe`); documented limitation of the POSIX top level.
        Assert.AreEqual("", Analyze("C:\\Git\\git.exe commit -m x"));
    }

    [TestMethod]
    public void WindowsDriveDirectories()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows-only: drive-letter paths.");
        }

        var actions = CommandAnalyzer.Analyze("cd \"D:\\work\\repo\" && git commit -m x", "C:\\proj", null);
        Assert.AreEqual("D:\\work\\repo", ((CommitAction)actions.Single()).Directory);

        var drive = CommandAnalyzer.Analyze("cd \"D:work\" && git commit -m x", "C:\\proj", null);
        Assert.IsInstanceOfType<DirectoryAction>(drive.Single());

        var cmd = CommandAnalyzer.Analyze("cmd /c \"cd /d D:\\work && git push\"", "C:\\proj", null);
        Assert.AreEqual("D:\\work", ((PushAction)cmd.Single()).Directory);
    }

    [TestMethod]
    [DataRow(".claude/settings.json", true)]
    [DataRow(".claude/settings.local.json", true)]
    [DataRow(".Claude/Settings.JSON", true)]
    [DataRow("./.claude/settings.json", true)]
    [DataRow(".claude\\settings.json", true)]
    [DataRow(".github/hooks/arv.json", true)]
    [DataRow(".github/hooks/other/x.json", true)]
    [DataRow(".github/copilot/settings.json", true)]
    [DataRow(".github/copilot/settings.local.json", true)]
    [DataRow(".claude/agents/x.md", false)]
    [DataRow(".github/workflows/ci.yml", false)]
    [DataRow(".github/hooksx/a", false)]
    [DataRow("src/.claude/settings.json", false)]
    [DataRow("README.md", false)]
    public void ProtectedRelativePaths(string path, bool expected)
    {
        Assert.AreEqual(expected, ProtectedPaths.IsProtectedRelativePath(path));
    }

    [TestMethod]
    [DataRow("cat .claude/settings.json", ".claude/settings.json")]
    [DataRow("vim .CLAUDE\\settings.local.json", ".CLAUDE/settings.local.json")]
    [DataRow("jq '.disableallhooks=true' x", "disableAllHooks")]
    [DataRow("git config CORE.HOOKSPATH x", "core.hooksPath")]
    [DataRow("cp x .github/hooks/", ".github/hooks/")]
    [DataRow("ls src", null)]
    public void Mentions(string text, string? expected)
    {
        Assert.AreEqual(expected, ProtectedPaths.FindProtectedMention(text));
    }

    [TestMethod]
    [DataRow("cat a", true)]
    [DataRow("/bin/cat a", true)]
    [DataRow("LC_ALL=C grep -r x .", true)]
    [DataRow("git -C sub --no-pager log -p", true)]
    [DataRow("git blame a", true)]
    [DataRow("git diff --output=x", false)]
    [DataRow("rg --pre ./run x", false)]
    [DataRow("git config x y", false)]
    [DataRow("sed -n 1p a", false)]
    [DataRow("echo x", false)]
    public void ReadOnlyCommands(string text, bool expected)
    {
        var words = ShellLexer.Lex(text).Commands.Single().Words;
        Assert.AreEqual(expected, ProtectedPaths.IsReadOnlyCommand(words));
    }
}
