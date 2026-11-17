using Arv.Cli.Daemon.Api;
using Arv.Core;
using Arv.Core.Reviews;
using Microsoft.Data.Sqlite;

namespace Arv.Cli.Tests.Daemon;

/// <summary>Exception → (status, code, message) mapping of <see cref="ApiErrors.Map"/> (T020, FR-013).</summary>
[TestClass]
public sealed class ApiErrorsTests
{
    [TestMethod]
    [DataRow(5, DisplayName = "SQLITE_BUSY")]
    [DataRow(6, DisplayName = "SQLITE_LOCKED")]
    [DataRow(5 | (2 << 8), DisplayName = "SQLITE_BUSY_SNAPSHOT (extended)")]
    [DataRow(6 | (1 << 8), DisplayName = "SQLITE_LOCKED_SHAREDCACHE (extended)")]
    public void Sqlite_BusyOrLocked_Is503Busy(int code)
    {
        var (status, errorCode, message) = ApiErrors.Map(new SqliteException("busy", code));

        Assert.AreEqual(503, status);
        Assert.AreEqual("busy", errorCode);
        Assert.IsFalse(string.IsNullOrWhiteSpace(message));
    }

    [TestMethod]
    [DataRow(1, DisplayName = "SQLITE_ERROR")]
    [DataRow(11, DisplayName = "SQLITE_CORRUPT")]
    [DataRow(19, DisplayName = "SQLITE_CONSTRAINT")]
    public void Sqlite_Other_Is500Internal(int code)
    {
        var (status, errorCode, message) = ApiErrors.Map(new SqliteException("disk trouble", code));

        Assert.AreEqual(500, status);
        Assert.AreEqual("internal", errorCode);
        StringAssert.Contains(message, "disk trouble");
    }

    [TestMethod]
    public void ArvException_Is500Internal_WithItsMessage()
    {
        var (status, errorCode, message) = ApiErrors.Map(new ArvException("x"));

        Assert.AreEqual(500, status);
        Assert.AreEqual("internal", errorCode);
        Assert.AreEqual("x", message);
    }

    [TestMethod]
    [DataRow(ReviewErrorKind.NotFound, 404, "not_found")]
    [DataRow(ReviewErrorKind.Invalid, 400, "invalid")]
    [DataRow(ReviewErrorKind.Conflict, 409, "conflict")]
    public void ReviewException_KindsMapToStatus(ReviewErrorKind kind, int expectedStatus, string expectedCode)
    {
        var (status, errorCode, message) = ApiErrors.Map(new ReviewException(kind, "review says no"));

        Assert.AreEqual(expectedStatus, status);
        Assert.AreEqual(expectedCode, errorCode);
        Assert.AreEqual("review says no", message);
    }

    [TestMethod]
    public void ApiException_PassesThrough()
    {
        var (status, errorCode, message) = ApiErrors.Map(new ApiException(418, "teapot", "short and stout"));

        Assert.AreEqual(418, status);
        Assert.AreEqual("teapot", errorCode);
        Assert.AreEqual("short and stout", message);
    }

    [TestMethod]
    public void Factories_AreBadRequest()
    {
        var id = ApiErrors.InvalidId("bad id");
        Assert.AreEqual((400, "invalid_id", "bad id"), ApiErrors.Map(id));

        var request = ApiErrors.InvalidRequest("bad body");
        Assert.AreEqual((400, "invalid_request", "bad body"), ApiErrors.Map(request));
    }

    [TestMethod]
    public void GenericException_Is500Internal()
    {
        var (status, errorCode, message) = ApiErrors.Map(new InvalidOperationException("boom"));

        Assert.AreEqual(500, status);
        Assert.AreEqual("internal", errorCode);
        Assert.AreEqual("boom", message);
    }
}
