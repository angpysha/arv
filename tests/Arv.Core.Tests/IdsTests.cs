using Arv.Core.Reviews;

namespace Arv.Core.Tests;

[TestClass]
public sealed class IdsTests
{
    [TestMethod]
    [DataRow("r_1", 1L)]
    [DataRow("r_12", 12L)]
    [DataRow("r_9223372036854775807", long.MaxValue)]
    public void ReviewId_TryParse_Accepts(string input, long expected)
    {
        Assert.IsTrue(ReviewId.TryParse(input, out var id));
        Assert.AreEqual(expected, id.Value);
        Assert.AreEqual(input, id.Format());
        Assert.AreEqual(input, id.ToString());
    }

    [TestMethod]
    [DataRow("r12")]
    [DataRow("r_0")]
    [DataRow("r_01")]
    [DataRow("t_3")]
    [DataRow("")]
    [DataRow("r_")]
    [DataRow("r_99999999999999999999")]
    [DataRow("r_9999999999999999999")]
    [DataRow("r_9223372036854775808")]
    [DataRow("R_1")]
    [DataRow(" r_1")]
    [DataRow("r_1 ")]
    [DataRow("r_+1")]
    [DataRow("r_-1")]
    [DataRow("r_1a")]
    [DataRow("r_١")]
    [DataRow("t1")]
    public void ReviewId_TryParse_Rejects(string input)
    {
        Assert.IsFalse(ReviewId.TryParse(input, out _));
    }

    [TestMethod]
    public void ReviewId_TryParse_RejectsNull()
    {
        Assert.IsFalse(ReviewId.TryParse(null, out _));
    }

    [TestMethod]
    [DataRow("t1", 1L)]
    [DataRow("t3", 3L)]
    [DataRow("t120", 120L)]
    [DataRow("t9223372036854775807", long.MaxValue)]
    public void ThreadId_TryParse_Accepts(string input, long expected)
    {
        Assert.IsTrue(ThreadId.TryParse(input, out var id));
        Assert.AreEqual(expected, id.Value);
        Assert.AreEqual(input, id.Format());
    }

    [TestMethod]
    [DataRow("t_3")]
    [DataRow("t0")]
    [DataRow("t03")]
    [DataRow("T3")]
    [DataRow("t")]
    [DataRow("")]
    [DataRow(" t3")]
    [DataRow("t9223372036854775808")]
    [DataRow("t99999999999999999999")]
    [DataRow("r_3")]
    public void ThreadId_TryParse_Rejects(string input)
    {
        Assert.IsFalse(ThreadId.TryParse(input, out _));
    }

    [TestMethod]
    public void ReviewStatus_RoundTrips()
    {
        foreach (var value in Enum.GetValues<ReviewStatus>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseReviewStatus(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "open", "approved", "closed" }, Enum.GetValues<ReviewStatus>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void ReviewKind_RoundTrips()
    {
        foreach (var value in Enum.GetValues<ReviewKind>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseReviewKind(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "code", "spec", "plan", "tasks" }, Enum.GetValues<ReviewKind>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void Verdict_RoundTrips()
    {
        foreach (var value in Enum.GetValues<Verdict>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseVerdict(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "pending", "approved", "changes_requested" }, Enum.GetValues<Verdict>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void ThreadType_RoundTrips()
    {
        foreach (var value in Enum.GetValues<ThreadType>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseThreadType(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "blocking", "suggestion", "question", "nit" }, Enum.GetValues<ThreadType>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void ThreadStatus_RoundTrips()
    {
        foreach (var value in Enum.GetValues<ThreadStatus>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseThreadStatus(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "open", "resolved" }, Enum.GetValues<ThreadStatus>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void Side_RoundTrips()
    {
        foreach (var value in Enum.GetValues<Side>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseSide(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "old", "new" }, Enum.GetValues<Side>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void Author_RoundTrips()
    {
        foreach (var value in Enum.GetValues<Author>())
        {
            Assert.AreEqual(value, ReviewEnums.ParseAuthor(value.ToDbString()));
        }

        CollectionAssert.AreEqual(new[] { "human", "agent" }, Enum.GetValues<Author>().Select(v => v.ToDbString()).ToArray());
    }

    [TestMethod]
    public void Parse_UnknownDbString_ThrowsArvException()
    {
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseReviewStatus("Open"));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseReviewKind("review"));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseVerdict("changes-requested"));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseThreadType(""));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseThreadStatus(null));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseSide("left"));
        Assert.ThrowsExactly<ArvException>(() => ReviewEnums.ParseAuthor("bot"));
    }

    [TestMethod]
    public void TryParse_UnknownString_ReturnsFalse()
    {
        Assert.IsFalse(ReviewEnums.TryParseThreadType("BLOCKING", out _));
        Assert.IsTrue(ReviewEnums.TryParseThreadType("nit", out var type));
        Assert.AreEqual(ThreadType.Nit, type);
    }

    [TestMethod]
    public void ReviewException_IsArvExceptionWithKind()
    {
        ArvException ex = new ReviewException(ReviewErrorKind.Conflict, "review r_1 is closed");

        Assert.AreEqual(ReviewErrorKind.Conflict, ((ReviewException)ex).Kind);
        Assert.AreEqual("review r_1 is closed", ex.Message);
    }
}
