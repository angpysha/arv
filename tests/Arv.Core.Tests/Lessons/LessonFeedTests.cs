using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Core.Tests.Lessons;

/// <summary>T017: <see cref="StoreChangeKind.LessonUpdated"/> changes of <see cref="StoreChangeFeed"/> (research R-FEED-1).</summary>
[TestClass]
public sealed class LessonFeedTests
{
    private TempGitRepo repo = null!;
    private ArvStore store = null!;
    private ReviewService reviews = null!;
    private LessonService lessons = null!;
    private ReviewId review;
    private ThreadId thread;

    [TestInitialize]
    public void Init()
    {
        repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        store = ArvStore.Open(info);
        reviews = new ReviewService(info, store, git);
        lessons = new LessonService(info, store);

        repo.WriteFile("a.txt", "one\ntwo\n");
        review = reviews.Submit("round 1", null).Review;
        thread = reviews.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 1, 1, ThreadType.Blocking, "fix", Author.Human)).Thread.Id;
        reviews.SetLesson(thread, true);
    }

    [TestCleanup]
    public void Cleanup()
    {
        store.Dispose();
        repo.Dispose();
    }

    private StoreChange Lesson(LessonProposalStatus status) =>
        new(StoreChangeKind.LessonUpdated, review, null, thread, null, null, null, null, null, status);

    [TestMethod]
    public void NewProposal_IsOneLessonUpdate_Pending()
    {
        using var feed = new StoreChangeFeed(store);

        lessons.Propose(thread, Author.Agent, "Title", "Body");

        CollectionAssert.AreEqual(new[] { Lesson(LessonProposalStatus.Pending) }, feed.Poll().ToArray());
    }

    [TestMethod]
    public void ReplacingProposal_IsSupersededThenPending_ForTheSameThread()
    {
        lessons.Propose(thread, Author.Agent, "First", "Body");
        using var feed = new StoreChangeFeed(store);

        lessons.Propose(thread, Author.Agent, "Second", "Body");

        CollectionAssert.AreEqual(
            new[] { Lesson(LessonProposalStatus.Superseded), Lesson(LessonProposalStatus.Pending) },
            feed.Poll().ToArray());
    }

    [TestMethod]
    public void Approve_IsALessonUpdate()
    {
        lessons.Propose(thread, Author.Agent, "Title", "Body");
        using var feed = new StoreChangeFeed(store);

        lessons.Approve(thread);

        CollectionAssert.AreEqual(new[] { Lesson(LessonProposalStatus.Approved) }, feed.Poll().ToArray());
    }

    [TestMethod]
    public void HumanWritesOverAgentProposal_IsSupersededThenApproved()
    {
        lessons.Propose(thread, Author.Agent, "Title", "Body");
        using var feed = new StoreChangeFeed(store);

        lessons.AuthorAndApprove(thread, "Human title", "Human body");

        CollectionAssert.AreEqual(
            new[] { Lesson(LessonProposalStatus.Superseded), Lesson(LessonProposalStatus.Approved) },
            feed.Poll().ToArray());
    }

    [TestMethod]
    public void Reject_IsALessonUpdate()
    {
        lessons.Propose(thread, Author.Agent, "Title", "Body");
        using var feed = new StoreChangeFeed(store);

        lessons.Reject(thread, "too generic");

        CollectionAssert.AreEqual(new[] { Lesson(LessonProposalStatus.Rejected) }, feed.Poll().ToArray());
    }

    [TestMethod]
    public void Unmarking_IsThreadUpdatedThenWithdrawn()
    {
        lessons.Propose(thread, Author.Agent, "Title", "Body");
        using var feed = new StoreChangeFeed(store);

        reviews.SetLesson(thread, false);

        CollectionAssert.AreEqual(
            new[]
            {
                new StoreChange(StoreChangeKind.ThreadUpdated, review, null, thread, null, null, null, ThreadStatus.Open, false),
                Lesson(LessonProposalStatus.Withdrawn),
            },
            feed.Poll().ToArray());
    }

    [TestMethod]
    public void LessonUpdate_ComesAfterCommentCreated()
    {
        using var feed = new StoreChangeFeed(store);

        lessons.Propose(thread, Author.Agent, "Title", "Body");
        var comment = reviews.AddComment(thread, Author.Agent, "agent reply");

        var changes = feed.Poll();

        CollectionAssert.AreEqual(
            new[] { StoreChangeKind.CommentCreated, StoreChangeKind.LessonUpdated },
            changes.Select(c => c.Kind).ToArray());
        Assert.AreEqual(comment.Id, changes[0].Comment);
    }
}
