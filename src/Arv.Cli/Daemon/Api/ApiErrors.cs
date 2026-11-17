using System.Text.Json.Serialization.Metadata;
using Arv.Core;
using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;

namespace Arv.Cli.Daemon.Api;

/// <summary>An API-level rejection carrying its HTTP status and machine code (contracts/rest-api.md "Помилки").</summary>
internal sealed class ApiException : Exception
{
    public ApiException(int status, string code, string message) : base(message)
    {
        Status = status;
        Code = code;
    }

    public int Status { get; }

    public string Code { get; }
}

/// <summary>Error bodies and the exception → HTTP mapping (FR-013).</summary>
internal static class ApiErrors
{
    public const string JsonContentType = "application/json; charset=utf-8";

    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    public static ApiException InvalidId(string message) => new(StatusCodes.Status400BadRequest, "invalid_id", message);

    public static ApiException InvalidRequest(string message) => new(StatusCodes.Status400BadRequest, "invalid_request", message);

    /// <summary>Maps any exception to (status, code, message). Stack traces never reach the client.</summary>
    public static (int Status, string Code, string Message) Map(Exception ex) => ex switch
    {
        ApiException api => (api.Status, api.Code, api.Message),
        ReviewException { Kind: ReviewErrorKind.NotFound } r => (StatusCodes.Status404NotFound, "not_found", r.Message),
        ReviewException { Kind: ReviewErrorKind.Invalid } r => (StatusCodes.Status400BadRequest, "invalid", r.Message),
        ReviewException { Kind: ReviewErrorKind.Conflict } r => (StatusCodes.Status409Conflict, "conflict", r.Message),
        SqliteException s when (s.SqliteErrorCode & 0xFF) is SqliteBusy or SqliteLocked =>
            (StatusCodes.Status503ServiceUnavailable, "busy", "the review database is busy; try again."),
        SqliteException s => (StatusCodes.Status500InternalServerError, "internal", "database error: " + s.Message),
        ArvException a => (StatusCodes.Status500InternalServerError, "internal", a.Message),
        _ => (StatusCodes.Status500InternalServerError, "internal", ex.Message),
    };

    public static Task WriteAsync(HttpContext ctx, Exception ex)
    {
        var (status, code, message) = Map(ex);
        return WriteAsync(ctx, status, code, message);
    }

    public static Task WriteAsync(HttpContext ctx, int status, string code, string message)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return WriteJsonAsync(ctx, status, new ErrorDto(new ErrorBodyDto(code, message)), ApiJsonContext.Default.ErrorDto);
    }

    public static async Task WriteJsonAsync<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = JsonContentType;
        await System.Text.Json.JsonSerializer.SerializeAsync(ctx.Response.Body, value, type, ctx.RequestAborted).ConfigureAwait(false);
    }
}
