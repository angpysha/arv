using System.Globalization;
using System.Text;
using Arv.Core.Reviews;
using Arv.Core.Snapshots;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// US4: <see cref="ReviewService.SetThreadStatus"/>, <see cref="ReviewService.SetLesson"/>,
/// <see cref="ReviewService.SetVerdict"/> and <see cref="ReviewService.Close"/>
/// (FR-017, FR-018, FR-029…FR-031, SC-008).
/// </summary>
[TestClass]
public sealed class ReviewServiceVerdictTests
{
    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, plus an opened store.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Repo = new TempGitRepo(withInitialCommit: true);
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

        private int counter;

        /// <summary>Changes a file and submits, so every call records a new round.</summary>
        public SubmitResult Submit(string summary = "round")
        {
            counter++;
            Repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, counter + 4).Select(i => $"line {i}\n")));
            var result = Service.Submit(summary, null);
            Assert.IsFalse(result.Unchanged, "the test expected a new round");
            return result;
        }

        public ThreadId Thread(ReviewId review) =>
            Service.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 1, 2, ThreadType.Blocking, "fix", Author.Human)).Thread.Id;

        public ReviewStatus Status(ReviewId id) => Service.Get(id).Review.Status;

        public Round Round(ReviewId id, int number) => Service.Get(id).Rounds.Single(r => r.Number == number);

        public void Exec(string sql)
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            Sql.Exec(db, sql);
        }

        public string[] Refs() =>
            Repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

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

    /// <summary>Asserts a <see cref="ReviewException"/> of <paramref name="kind"/> and that the database did not change.</summary>
    private static ReviewException Rejected(Fixture f, ReviewErrorKind kind, Action action)
    {
        var before = f.Dump();
        var ex = Assert.ThrowsExactly<ReviewException>(action);
        Assert.AreEqual(kind, ex.Kind, ex.Message);
        Assert.AreEqual(before, f.Dump(), "a rejected operation must not change the database");
        return ex;
    }

    // ---- thread status and lesson (FR-029) -------------------------------------------------

    [TestMethod]
    public void SetThreadStatus_BothDirections()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        var thread = f.Thread(id);

        f.Service.SetThreadStatus(thread, ThreadStatus.Resolved);
        Assert.AreEqual(ThreadStatus.Resolved, f.Service.Get(id).Threads.Single().Thread.Status);
        f.Service.SetThreadStatus(thread, ThreadStatus.Resolved);
        Assert.AreEqual(ThreadStatus.Resolved, f.Service.Get(id).Threads.Single().Thread.Status);
        f.Service.SetThreadStatus(thread, ThreadStatus.Open);
        Assert.AreEqual(ThreadStatus.Open, f.Service.Get(id).Threads.Single().Thread.Status);
    }

    [TestMethod]
    public void SetThreadStatus_OnApprovedReview_IsAllowed_AndKeepsReviewStatus()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        var thread = f.Thread(id);
        f.Service.SetVerdict(id, 1, Verdict.Approved, null);

        f.Service.SetThreadStatus(thread, ThreadStatus.Resolved);
        f.Service.SetLesson(thread, true);

        Assert.AreEqual(ReviewStatus.Approved, f.Status(id));
    }

    [TestMethod]
    public void SetLesson_OnAndOff()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        var thread = f.Thread(id);

        f.Service.SetLesson(thread, true);
        Assert.IsTrue(f.Service.Get(id).Threads.Single().Thread.IsLesson);
        f.Service.SetLesson(thread, false);
        Assert.IsFalse(f.Service.Get(id).Threads.Single().Thread.IsLesson);
    }

    [TestMethod]
    public void SetThreadStatus_UnknownThread_NotFound()
    {
        using var f = new Fixture();
        f.Submit();

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.SetThreadStatus(new ThreadId(3), ThreadStatus.Resolved));
    }

    [TestMethod]
    public void SetThreadStatus_UndefinedStatus_Invalid()
    {
        using var f = new Fixture();
        var thread = f.Thread(f.Submit().Review);

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.SetThreadStatus(thread, (ThreadStatus)5));
    }

    [TestMethod]
    public void SetThreadStatus_UndefinedStatus_OnClosedReview_Conflict()
    {
        var (f, _, thread) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.SetThreadStatus(thread, (ThreadStatus)5));
        }
    }

    [TestMethod]
    public void SetLesson_UnknownThread_NotFound()
    {
        using var f = new Fixture();
        f.Submit();

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.SetLesson(new ThreadId(3), true));
    }

    // ---- verdict (FR-030, FR-017) ----------------------------------------------------------

    [TestMethod]
    public void SetVerdict_Approved_OpenBecomesApproved()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;

        f.Service.SetVerdict(id, 1, Verdict.Approved, "  looks good  ");

        Assert.AreEqual(ReviewStatus.Approved, f.Status(id));
        Assert.AreEqual(Verdict.Approved, f.Round(id, 1).Verdict);
        Assert.AreEqual("looks good", f.Round(id, 1).VerdictNote);
    }

    [TestMethod]
    public void SetVerdict_ChangesRequested_OnOpen_KeepsOpen()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;

        f.Service.SetVerdict(id, 1, Verdict.ChangesRequested, "see threads");

        Assert.AreEqual(ReviewStatus.Open, f.Status(id));
        Assert.AreEqual(Verdict.ChangesRequested, f.Round(id, 1).Verdict);
        Assert.AreEqual("see threads", f.Round(id, 1).VerdictNote);
    }

    [TestMethod]
    public void SetVerdict_ReplaceApprovedWithChangesRequested_ApprovedBecomesOpen_OQ6()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.Approved, "ok");

        f.Service.SetVerdict(id, 1, Verdict.ChangesRequested, null);

        Assert.AreEqual(ReviewStatus.Open, f.Status(id));
        Assert.AreEqual(Verdict.ChangesRequested, f.Round(id, 1).Verdict);
        Assert.IsNull(f.Round(id, 1).VerdictNote, "a replaced verdict replaces its note too");
    }

    [TestMethod]
    public void SetVerdict_ReplaceChangesRequestedWithApproved_OpenBecomesApproved()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.ChangesRequested, "no");

        f.Service.SetVerdict(id, 1, Verdict.Approved, "now yes");

        Assert.AreEqual(ReviewStatus.Approved, f.Status(id));
        Assert.AreEqual("now yes", f.Round(id, 1).VerdictNote);
    }

    [TestMethod]
    public void SetVerdict_ApprovedAgain_StaysApproved_AndReplacesNote()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.Approved, "first");

        f.Service.SetVerdict(id, 1, Verdict.Approved, "second");

        Assert.AreEqual(ReviewStatus.Approved, f.Status(id));
        Assert.AreEqual("second", f.Round(id, 1).VerdictNote);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t\r\n")]
    public void SetVerdict_EmptyNote_IsStoredAsNull(string? note)
    {
        using var f = new Fixture();
        var id = f.Submit().Review;

        f.Service.SetVerdict(id, 1, Verdict.ChangesRequested, note);

        Assert.IsNull(f.Round(id, 1).VerdictNote);
    }

    [TestMethod]
    public void SetVerdict_NewRoundAfterApproval_ReopensAndKeepsOldVerdict()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.Approved, null);

        var second = f.Submit();

        Assert.AreEqual(id, second.Review);
        Assert.AreEqual(ReviewStatus.Open, f.Status(id));
        Assert.AreEqual(Verdict.Approved, f.Round(id, 1).Verdict);
        Assert.AreEqual(Verdict.Pending, f.Round(id, 2).Verdict);
    }

    [TestMethod]
    public void SetVerdict_NotLatestRound_Invalid()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Submit();

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.SetVerdict(id, 1, Verdict.Approved, null));
        StringAssert.Contains(ex.Message, "latest round (2)");
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(-1)]
    public void SetVerdict_MissingRound_NotFound(int round)
    {
        using var f = new Fixture();
        var id = f.Submit().Review;

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.SetVerdict(id, round, Verdict.Approved, null));
    }

    [TestMethod]
    public void SetVerdict_UnknownReview_NotFound()
    {
        using var f = new Fixture();
        f.Submit();

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.SetVerdict(new ReviewId(42), 1, Verdict.Approved, null));
    }

    [TestMethod]
    public void SetVerdict_Pending_Invalid()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.Approved, "ok");

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.SetVerdict(id, 1, Verdict.Pending, null));
    }

    [TestMethod]
    public void SetVerdict_UndefinedVerdict_Invalid()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;

        Rejected(f, ReviewErrorKind.Invalid, () => f.Service.SetVerdict(id, 1, (Verdict)9, null));
    }

    // ---- close (FR-017, FR-018) ------------------------------------------------------------

    [TestMethod]
    public void Close_Open_BecomesClosed_DeletesItsRefsOnly_AndKeepsRows()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Submit();
        f.Thread(id);
        var key = f.Store.StoreKey;
        var neighbour = $"refs/arv/{key}/r_{id.Value}0/1";
        f.Repo.RunGit("update-ref", neighbour, "HEAD");
        Assert.AreEqual(2, f.Refs().Count(r => r.StartsWith(ArvRefs.ReviewPrefix(key, id), StringComparison.Ordinal)));
        var rowsBefore = f.Dump();

        f.Service.Close(id);

        Assert.AreEqual(ReviewStatus.Closed, f.Status(id));
        CollectionAssert.AreEqual(new[] { neighbour }, f.Refs());
        Assert.AreEqual(
            rowsBefore.Replace("|feature|main|code||open|", "|feature|main|code||closed|", StringComparison.Ordinal),
            f.Dump(),
            "only the review status changes; rounds, threads and comments stay");
        var state = f.Service.Get(id);
        Assert.AreEqual(2, state.Rounds.Count);
        Assert.AreEqual(1, state.Threads.Count);
    }

    [TestMethod]
    public void Close_Approved_BecomesClosed()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.SetVerdict(id, 1, Verdict.Approved, null);

        f.Service.Close(id);

        Assert.AreEqual(ReviewStatus.Closed, f.Status(id));
        Assert.AreEqual(Verdict.Approved, f.Round(id, 1).Verdict);
        Assert.AreEqual(0, f.Refs().Length);
    }

    [TestMethod]
    public void Close_ThenSubmit_StartsNewReview()
    {
        using var f = new Fixture();
        var id = f.Submit().Review;
        f.Service.Close(id);

        var next = f.Submit();

        Assert.IsTrue(next.CreatedReview);
        Assert.AreNotEqual(id, next.Review);
        Assert.AreEqual(1, next.Round);
        Assert.AreEqual(ReviewStatus.Closed, f.Status(id));
    }

    [TestMethod]
    public void Close_UnknownReview_NotFound()
    {
        using var f = new Fixture();
        f.Submit();

        Rejected(f, ReviewErrorKind.NotFound, () => f.Service.Close(new ReviewId(77)));
    }

    // ---- closed review is immutable (FR-017, FR-031) ---------------------------------------

    private static (Fixture F, ReviewId Id, ThreadId Thread) ClosedReview()
    {
        var f = new Fixture();
        var id = f.Submit().Review;
        var thread = f.Thread(id);
        f.Service.Close(id);
        return (f, id, thread);
    }

    [TestMethod]
    public void Closed_Close_Conflict()
    {
        var (f, id, _) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.Close(id));
        }
    }

    [TestMethod]
    [DataRow(Verdict.Approved)]
    [DataRow(Verdict.ChangesRequested)]
    public void Closed_SetVerdict_Conflict(Verdict verdict)
    {
        var (f, id, _) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.SetVerdict(id, 1, verdict, null));
        }
    }

    [TestMethod]
    public void Closed_SetThreadStatus_Conflict()
    {
        var (f, _, thread) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.SetThreadStatus(thread, ThreadStatus.Resolved));
        }
    }

    [TestMethod]
    public void Closed_SetLesson_Conflict()
    {
        var (f, _, thread) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.SetLesson(thread, true));
        }
    }

    [TestMethod]
    public void Closed_AddComment_Conflict()
    {
        var (f, _, thread) = ClosedReview();
        using (f)
        {
            Rejected(f, ReviewErrorKind.Conflict, () => f.Service.AddComment(thread, Author.Agent, "late"));
        }
    }

    [TestMethod]
    public void Closed_CreateThread_Conflict()
    {
        var (f, id, _) = ClosedReview();
        using (f)
        {
            Rejected(
                f,
                ReviewErrorKind.Conflict,
                () => f.Service.CreateThread(new NewThread(id, 1, "a.txt", Side.New, 1, 1, ThreadType.Nit, "x", Author.Human)));
        }
    }

    // ---- SC-008: the US4 Independent Test cycle --------------------------------------------

    [TestMethod]
    public void SC008_FullCycle()
    {
        using var f = new Fixture();

        // submit
        var r1 = f.Submit("round 1");
        var id = r1.Review;
        Assert.IsTrue(r1.CreatedReview);
        Assert.AreEqual(ReviewStatus.Open, f.Status(id));

        // thread on a new line
        var view = f.Service.CreateThread(new NewThread(id, 1, "a.txt", Side.New, 3, 5, ThreadType.Blocking, "rename this", Author.Human));
        var thread = view.Thread.Id;
        Assert.AreEqual(ThreadStatus.Open, view.Thread.Status);

        // human comment
        var human = f.Service.AddComment(thread, Author.Human, "and add a test");
        Assert.AreEqual(1, human.RoundNumber);

        // verdict changes_requested
        f.Service.SetVerdict(id, 1, Verdict.ChangesRequested, "two things");
        Assert.AreEqual(ReviewStatus.Open, f.Status(id));
        Assert.AreEqual(Verdict.ChangesRequested, f.Round(id, 1).Verdict);

        // submit round 2
        var r2 = f.Submit("round 2");
        Assert.AreEqual(id, r2.Review);
        Assert.AreEqual(2, r2.Round);
        Assert.AreEqual(Verdict.Pending, f.Round(id, 2).Verdict);
        Assert.AreEqual(ReviewStatus.Open, f.Status(id));

        // agent comment binds to round 2
        var agent = f.Service.AddComment(thread, Author.Agent, "done");
        Assert.AreEqual(2, agent.RoundNumber);

        // resolve the thread
        f.Service.SetThreadStatus(thread, ThreadStatus.Resolved);

        // verdict approved
        f.Service.SetVerdict(id, 2, Verdict.Approved, null);

        var state = f.Service.Get(id);
        Assert.AreEqual(ReviewStatus.Approved, state.Review.Status);
        CollectionAssert.AreEqual(
            new[] { Verdict.ChangesRequested, Verdict.Approved },
            state.Rounds.Select(r => r.Verdict).ToArray());
        var t = state.Threads.Single();
        Assert.AreEqual(ThreadStatus.Resolved, t.Thread.Status);
        Assert.AreEqual(1, t.Thread.RoundNumber);
        Assert.AreEqual(3, t.Thread.LineStart);
        Assert.AreEqual(5, t.Thread.LineEnd);
        CollectionAssert.AreEqual(new[] { Author.Human, Author.Human, Author.Agent }, t.Comments.Select(c => c.Author).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 1, 2 }, t.Comments.Select(c => c.RoundNumber).ToArray());

        // close: refs gone, rows stay
        f.Service.Close(id);
        Assert.AreEqual(ReviewStatus.Closed, f.Status(id));
        Assert.AreEqual(0, f.Refs().Length);
        Assert.AreEqual(3, f.Service.Get(id).Threads.Single().Comments.Count);
    }
}
