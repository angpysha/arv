using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api;

/// <summary>Strict parsing of route values, query parameters and JSON bodies into API errors (R-JSON-1).</summary>
internal static class ApiRequests
{
    public static ReviewId ReviewIdFrom(string value) =>
        ReviewId.TryParse(value, out var id)
            ? id
            : throw ApiErrors.InvalidId($"invalid review id '{value}'; expected r_<n>.");

    public static ThreadId ThreadIdFrom(string value) =>
        ThreadId.TryParse(value, out var id)
            ? id
            : throw ApiErrors.InvalidId($"invalid thread id '{value}'; expected t<n>.");

    public static int RoundFrom(string value) =>
        TryParsePositive(value, out var n)
            ? n
            : throw ApiErrors.InvalidId($"invalid round number '{value}'; expected an integer of at least 1.");

    /// <summary>A required query parameter that is a single integer ≥ 1.</summary>
    /// <summary>A query parameter given exactly once, non-empty; otherwise 400 <c>invalid_request</c>.</summary>
    public static string RequiredQuery(HttpContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var values = ctx.Request.Query[name];
        if (values.Count == 0 || string.IsNullOrEmpty(values[0]))
        {
            throw ApiErrors.InvalidRequest($"query parameter '{name}' is required.");
        }

        if (values.Count > 1)
        {
            throw ApiErrors.InvalidRequest($"query parameter '{name}' is given more than once.");
        }

        return values[0]!;
    }

    public static int RequiredRoundQuery(HttpContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var values = ctx.Request.Query[name];
        if (values.Count == 0)
        {
            throw ApiErrors.InvalidRequest($"query parameter '{name}' is required.");
        }

        if (values.Count > 1)
        {
            throw ApiErrors.InvalidRequest($"query parameter '{name}' is given more than once.");
        }

        return TryParsePositive(values[0], out var n)
            ? n
            : throw ApiErrors.InvalidRequest($"query parameter '{name}' must be an integer of at least 1.");
    }

    /// <summary>Reads the whole body as <typeparamref name="T"/>; any JSON problem becomes 400 <c>invalid_request</c>.</summary>
    public static async Task<T> ReadJsonAsync<T>(HttpContext ctx, JsonTypeInfo<T> type)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(ctx);
        T? value;
        try
        {
            value = await JsonSerializer.DeserializeAsync(ctx.Request.Body, type, ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw ApiErrors.InvalidRequest("invalid request body: " + ex.Message);
        }

        return value ?? throw ApiErrors.InvalidRequest("request body must be a JSON object.");
    }

    /// <summary>Reads the body as a JSON object (for PATCH, where an absent key and an explicit null differ).</summary>
    public static async Task<JsonDocument> ReadObjectAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(ctx.Request.Body, default, ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw ApiErrors.InvalidRequest("invalid request body: " + ex.Message);
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            doc.Dispose();
            throw ApiErrors.InvalidRequest("request body must be a JSON object.");
        }

        return doc;
    }

    public static Side ParseSide(string value) =>
        ReviewEnums.TryParseSide(value, out var v) ? v : throw ApiErrors.InvalidRequest("side must be 'old' or 'new'.");

    public static ThreadType ParseThreadType(string value) =>
        ReviewEnums.TryParseThreadType(value, out var v)
            ? v
            : throw ApiErrors.InvalidRequest("type must be one of 'blocking', 'suggestion', 'question', 'nit'.");

    public static ThreadStatus ParseThreadStatus(string? value) =>
        ReviewEnums.TryParseThreadStatus(value, out var v)
            ? v
            : throw ApiErrors.InvalidRequest("status must be 'open' or 'resolved'.");

    /// <summary>Any schema verdict string; <c>pending</c> passes here and is rejected by the core as <c>invalid</c>.</summary>
    public static Verdict ParseVerdict(string value) =>
        ReviewEnums.TryParseVerdict(value, out var v)
            ? v
            : throw ApiErrors.InvalidRequest("verdict must be 'approved' or 'changes_requested'.");

    private static bool TryParsePositive(string? s, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(s) || s.Length > 10 || s[0] is < '1' or > '9')
        {
            return false;
        }

        return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 1;
    }
}
