using System.Globalization;
using System.Text;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>US4: <see cref="ReviewService.CreateThread"/> and <see cref="ReviewService.AddComment"/> (FR-024, FR-026…FR-028, FR-031).</summary>
[TestClass]
public sealed class ReviewServiceThreadTests
{
    /// <summary>
    /// A repo with an initial commit on <c>main</c> (plus whatever <paramref name="onMain"/> commits),
    /// switched to <c>feature</c>, plus an opened store.
    /// </summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture(Action<TempGitRepo>? onMain = null)
        {
            Repo = new TempGitRepo(withInitialCommit: true);
            if (onMain is not null)
            {
                onMain(Repo);
                Repo.Commit("main setup");
            }

            Repo.SwitchNewBranch("feature");
            Git = new Git(environment: Repo.GitEnvironment);
            Info = RepoLocator.Locate(Repo.Root, Git);
            Store = ArvStore.Open(Info);
            Service = new ReviewService(Info, Store, Git);
        }

        public TempGitRepo Repo { get; }

        public Git Git { get; }

        public RepoInfo Info { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        public ReviewId Submit(string summary)
        {
            var result = Service.Submit(summary, null);
            Assert.IsFalse(result.Unchanged, "the test expected a new round");
            return result.Review;
        }

        public void Exec(string sql)
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            Sql.Exec(db, sql);
        }

        /// <summary>Every row of the review tables, so a rejection can be shown to change nothing (FR-031).</summary>
        public string Dump()
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            var text = new StringBuilder();
            foreach (var table in new[] { "review", "round", "thread", "comment" })
            {
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT * FROM {table} ORDER BY id";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    text.Append(table).Append(':');
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        text.Append('|').Append(Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture));
                    }

                    text.Append('\n');
                }
            }

            return text.ToString();
        }

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    private static string Lines(string prefix, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"{prefix} line {i}\n"));

    private static NewThread Request(
        ReviewId review,
        string file,
        int start = 1,
        int end = 1,
        Side side = Side.New,
        int round = 1,
        ThreadType type = ThreadType.Blocking,
        string body = "please fix",
        Author author = Author.Human) =>
        new(review, round, file, side, start, end, type, body, author);

    /// <summary>Asserts a <see cref="ReviewException"/> of <paramref name="kind"/> and that the database did not change.</summary>
    private static ReviewException Rejected(Fixture f, ReviewErrorKind kind, Action action)
    {
        var before = f.Dump();
        var ex = Assert.ThrowsExactly<ReviewException>(action);
        Assert.AreEqual(kind, ex.Kind, ex.Message);
        Assert.AreEqual(before, f.Dump(), "a rejected operation must not change the database");
        return ex;
    }

    private static Fixture WithFile(out ReviewId id, string file = "a.txt", int lines = 10)
    {
        var f = new Fixture();
        f.Repo.WriteFile(file, Lines("a", lines));
        id = f.Submit("round 1");
        return f;
    }

    // ---- CreateThread: accepted ------------------------------------------------------------

    [TestMethod]
    public void CreateThread_OnNewSide_CreatesOpenThreadWithFirstComment()
    {
        using var f = WithFile(out var id);

        var view = f.Service.CreateThread(Request(id, "a.txt", 3, 5, type: ThreadType.Question, body: "why?"));

        Assert.AreEqual("t1", view.Thread.Id.Format());
        Assert.AreEqual(id, view.Thread.ReviewId);
        Assert.AreEqual(1, view.Thread.RoundNumber);
        Assert.AreEqual("a.txt", view.Thread.File);
        Assert.AreEqual(Side.New, view.Thread.Side);
        Assert.AreEqual(3, view.Thread.LineStart);
        Assert.AreEqual(5, view.Thread.LineEnd);
        Assert.AreEqual(ThreadType.Question, view.Thread.Type);
        Assert.AreEqual(ThreadStatus.Open, view.Thread.Status);
        Assert.IsFalse(view.Thread.IsLesson);
        var comment = view.Comments.Single();
        Assert.AreEqual("why?", comment.Body);
        Assert.AreEqual(Author.Human, comment.Author);
        Assert.AreEqual(1, comment.RoundNumber);

        // The stored state equals the returned one.
        var stored = f.Service.Get(id).Threads.Single();
        Assert.AreEqual(view.Thread, stored.Thread);
        Assert.AreEqual(comment, stored.Comments.Single());
    }

    [TestMethod]
    public void CreateThread_LastLineOfFile_IsAccepted()
    {
        using var f = WithFile(out var id, lines: 4);

        var view = f.Service.CreateThread(Request(id, "a.txt", 4, 4));

        Assert.AreEqual(4, view.Thread.LineEnd);
    }

    [TestMethod]
    public void CreateThread_OldSideOfModifiedFile_UsesBaseLineCount()
    {
        using var f = new Fixture(r => r.WriteFile("m.txt", Lines("m", 8)));
        f.Repo.WriteFile("m.txt", Lines("m", 3));
        var id = f.Submit("round 1");

        var view = f.Service.CreateThread(Request(id, "m.txt", 6, 8, Side.Old));

        Assert.AreEqual(Side.Old, view.Thread.Side);
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "m.txt", 4, 4, Side.New)));
    }

    [TestMethod]
    public void CreateThread_OldSideOfDeletedFile_IsAccepted()
    {
        using var f = new Fixture(r => r.WriteFile("gone.txt", Lines("g", 5)));
        File.Delete(f.Repo.PathOf("gone.txt"));
        var id = f.Submit("round 1");

        var view = f.Service.CreateThread(Request(id, "gone.txt", 1, 5, Side.Old));

        Assert.AreEqual("gone.txt", view.Thread.File);
    }

    [TestMethod]
    public void CreateThread_OldSideOfRenamedFile_CountsLinesOfOldPath()
    {
        using var f = new Fixture(r => r.WriteFile("old.txt", Lines("r", 10)));
        f.Repo.RunGit("mv", "old.txt", "new.txt");
        f.Repo.WriteFile("new.txt", Lines("r", 8));
        var id = f.Submit("round 1");
        var renamed = f.Service.GetRoundDiff(id, 1).Files.Single(x => x.Path == "new.txt");
        Assert.AreEqual("old.txt", renamed.OldPath, "the test needs git to detect the rename");

        var view = f.Service.CreateThread(Request(id, "new.txt", 9, 10, Side.Old));

        Assert.AreEqual("new.txt", view.Thread.File);
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "new.txt", 9, 9, Side.New)));
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "new.txt", 11, 11, Side.Old)));
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "old.txt", 1, 1, Side.Old)));
    }

    [TestMethod]
    public void CreateThread_TooLargeTextFile_IsAccepted()
    {
        using var f = WithFile(out var id, "big.txt", 10_001);
        Assert.IsTrue(f.Service.GetRoundDiff(id, 1).Files.Single(x => x.Path == "big.txt").IsTooLarge);

        var view = f.Service.CreateThread(Request(id, "big.txt", 10_000, 10_001));

        Assert.AreEqual(10_001, view.Thread.LineEnd);
    }

    [TestMethod]
    public void CreateThread_FileInSubdirectory_UsesSlashPath()
    {
        using var f = WithFile(out var id, "src/deep/a.txt", 3);

        var view = f.Service.CreateThread(Request(id, "src/deep/a.txt", 2, 3));

        Assert.AreEqual("src/deep/a.txt", view.Thread.File);
    }

    [TestMethod]
    public void CreateThread_OnRoundOne_AfterRoundTwo_IsAllowed_AndCommentBindsToRoundTwo()
    {
        using var f = WithFile(out var id, lines: 3);
        f.Repo.WriteFile("b.txt", "b\n");
        f.Submit("round 2");

        var view = f.Service.CreateThread(Request(id, "a.txt", 1, 3, round: 1));

        Assert.AreEqual(1, view.Thread.RoundNumber);
        Assert.AreEqual(2, view.Comments.Single().RoundNumber);
        var stored = f.Service.Get(id).Threads.Single();
        Assert.AreEqual(1, stored.Thread.RoundNumber);
        Assert.AreEqual(2, stored.Comments.Single().RoundNumber);
    }

    [TestMethod]
    public void CreateThread_AnchorIsCheckedAgainstThatRoundsDiff()
    {
        using var f = WithFile(out var id, lines: 3);
        f.Repo.WriteFile("a.txt", Lines("a", 6));
        f.Repo.WriteFile("b.txt", "b\n");
        f.Submit("round 2");

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", 5, 5, round: 1)));
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "b.txt", 1, 1, round: 1)));
        Assert.AreEqual(5, f.Service.CreateThread(Request(id, "a.txt", 5, 5, round: 2)).Thread.LineStart);
    }

    // ---- CreateThread: rejected (FR-026, FR-024, FR-031) -----------------------------------

    [TestMethod]
    public void CreateThread_UnknownReview_NotFound()
    {
        using var f = WithFile(out _);

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.CreateThread(Request(new ReviewId(99), "a.txt")));
    }

    [TestMethod]
    public void CreateThread_ClosedReview_Conflict()
    {
        using var f = WithFile(out var id);
        f.Exec($"UPDATE review SET status = 'closed' WHERE id = {id.Value}");

        var ex = Rejected(f, ReviewErrorKind.Conflict, () => f.Service.CreateThread(Request(id, "a.txt")));
        StringAssert.Contains(ex.Message, "closed");
    }

    [TestMethod]
    public void CreateThread_ClosedReview_ConflictBeatsMissingRound()
    {
        using var f = WithFile(out var id);
        f.Exec($"UPDATE review SET status = 'closed' WHERE id = {id.Value}");

        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.CreateThread(Request(id, "a.txt", round: 7)));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(-1)]
    public void CreateThread_RoundNotInReview_NotFound(int round)
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.CreateThread(Request(id, "a.txt", round: round)));
    }

    [TestMethod]
    public void CreateThread_RoundOfAnotherReview_NotFound()
    {
        using var f = WithFile(out var first);
        f.Service.Close(first);
        f.Repo.WriteFile("c.txt", "c\n");
        var second = f.Submit("second review, round 1");
        f.Repo.WriteFile("c.txt", "c\nd\n");
        f.Submit("second review, round 2");
        Assert.AreNotEqual(first, second);

        // The first review has no round 2 even though the store has a round numbered 2.
        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.CreateThread(Request(first, "a.txt", round: 2)));
        f.Exec($"UPDATE review SET status = 'open', branch = 'other' WHERE id = {first.Value}");
        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.CreateThread(Request(first, "a.txt", round: 2)));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\n\t")]
    public void CreateThread_EmptyBody_Invalid(string body)
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", body: body)));
    }

    [TestMethod]
    public void CreateThread_NullBody_Invalid()
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", body: null!)));
    }

    [TestMethod]
    [DataRow(0, 1)]
    [DataRow(-3, 1)]
    public void CreateThread_LineStartBelowOne_Invalid(int start, int end)
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", start, end)));
    }

    [TestMethod]
    public void CreateThread_LineEndBeforeStart_Invalid()
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", 5, 4)));
    }

    [TestMethod]
    [DataRow(11, 11)]
    [DataRow(9, 11)]
    public void CreateThread_LinesBeyondFile_Invalid(int start, int end)
    {
        using var f = WithFile(out var id, lines: 10);

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", start, end)));
        StringAssert.Contains(ex.Message, "10 lines");
    }

    [TestMethod]
    public void CreateThread_EmptyFile_AnyLineIsInvalid()
    {
        using var f = WithFile(out var id, "empty.txt", 0);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "empty.txt", 1, 1)));
    }

    [TestMethod]
    public void CreateThread_FileNotInRoundDiff_Invalid()
    {
        using var f = WithFile(out var id);

        // README.md exists in the repo but is unchanged, so it is not in the round diff.
        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "README.md")));
        StringAssert.Contains(ex.Message, "not in the diff");
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "nope.txt")));
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "A.TXT")));
        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "")));
    }

    [TestMethod]
    public void CreateThread_BinaryFile_Invalid()
    {
        using var f = new Fixture();
        File.WriteAllBytes(f.Repo.PathOf("bin.dat"), [1, 0, 2, 10, 3, 0, 10]);
        var id = f.Submit("round 1");
        Assert.IsTrue(f.Service.GetRoundDiff(id, 1).Files.Single(x => x.Path == "bin.dat").IsBinary);

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "bin.dat")));
        StringAssert.Contains(ex.Message, "binary");
    }

    [TestMethod]
    public void CreateThread_OldSideOfAddedFile_Invalid()
    {
        using var f = WithFile(out var id);

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", side: Side.Old)));
        StringAssert.Contains(ex.Message, "added");
    }

    [TestMethod]
    public void CreateThread_NewSideOfDeletedFile_Invalid()
    {
        using var f = new Fixture(r => r.WriteFile("gone.txt", Lines("g", 5)));
        File.Delete(f.Repo.PathOf("gone.txt"));
        var id = f.Submit("round 1");

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "gone.txt", side: Side.New)));
        StringAssert.Contains(ex.Message, "deleted");
    }

    [TestMethod]
    public void CreateThread_UndefinedSide_Invalid()
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", side: (Side)7)));
    }

    [TestMethod]
    public void CreateThread_UndefinedType_Invalid()
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", type: (ThreadType)42)));
    }

    [TestMethod]
    public void CreateThread_UndefinedAuthor_Invalid()
    {
        using var f = WithFile(out var id);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.CreateThread(Request(id, "a.txt", author: (Author)9)));
    }

    // ---- AddComment (FR-028) ---------------------------------------------------------------

    [TestMethod]
    public void AddComment_BindsToLatestRound_AndKeepsBodyAsGiven()
    {
        using var f = WithFile(out var id);
        var thread = f.Service.CreateThread(Request(id, "a.txt")).Thread.Id;

        var first = f.Service.AddComment(thread, Author.Agent, "fixed");
        f.Repo.WriteFile("b.txt", "b\n");
        f.Submit("round 2");
        var second = f.Service.AddComment(thread, Author.Human, "  ```\n  code\n  ```\n");

        Assert.AreEqual(1, first.RoundNumber);
        Assert.AreEqual(Author.Agent, first.Author);
        Assert.AreEqual(2, second.RoundNumber);
        Assert.AreEqual("  ```\n  code\n  ```\n", second.Body);
        var comments = f.Service.Get(id).Threads.Single().Comments;
        CollectionAssert.AreEqual(new[] { 1, 1, 2 }, comments.Select(c => c.RoundNumber).ToArray());
        Assert.AreEqual(second, comments[2]);
        Assert.AreEqual(1, f.Service.Get(id).Threads.Single().Thread.RoundNumber, "the anchor never moves (FR-027)");
    }

    [TestMethod]
    public void AddComment_UnknownThread_NotFound()
    {
        using var f = WithFile(out _);

        var ex = Rejected(f, ReviewErrorKind.NotFound, () => f.Service.AddComment(new ThreadId(5), Author.Human, "x"));
        StringAssert.Contains(ex.Message, "t5");
    }

    [TestMethod]
    public void AddComment_ClosedReview_Conflict()
    {
        using var f = WithFile(out var id);
        var thread = f.Service.CreateThread(Request(id, "a.txt")).Thread.Id;
        f.Exec($"UPDATE review SET status = 'closed' WHERE id = {id.Value}");

        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.AddComment(thread, Author.Agent, "late"));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" \r\n ")]
    [DataRow(null)]
    public void AddComment_EmptyBody_Invalid(string? body)
    {
        using var f = WithFile(out var id);
        var thread = f.Service.CreateThread(Request(id, "a.txt")).Thread.Id;

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.AddComment(thread, Author.Human, body!));
    }

    [TestMethod]
    public void AddComment_EmptyBody_OnUnknownThread_NotFound()
    {
        using var f = WithFile(out _);

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.AddComment(new ThreadId(5), Author.Human, ""));
    }

    [TestMethod]
    public void AddComment_EmptyBody_OnClosedReview_Conflict()
    {
        using var f = WithFile(out var id);
        var thread = f.Service.CreateThread(Request(id, "a.txt")).Thread.Id;
        f.Exec($"UPDATE review SET status = 'closed' WHERE id = {id.Value}");

        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.AddComment(thread, Author.Human, " "));
    }

    [TestMethod]
    public void AddComment_UndefinedAuthor_Invalid()
    {
        using var f = WithFile(out var id);
        var thread = f.Service.CreateThread(Request(id, "a.txt")).Thread.Id;

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.AddComment(thread, (Author)3, "x"));
    }
}
