namespace Arv.Core.Reviews;

public enum ReviewStatus { Open, Approved, Closed }

public enum ReviewKind { Code, Spec, Plan, Tasks }

public enum Verdict { Pending, Approved, ChangesRequested }

public enum ThreadType { Blocking, Suggestion, Question, Nit }

public enum ThreadStatus { Open, Resolved }

public enum Side { Old, New }

public enum Author { Human, Agent }

/// <summary>
/// Explicit mapping between the domain enums and the schema strings (data-model "Відображення
/// доменних значень"). No reflection: <c>switch</c> expressions in both directions.
/// <c>Parse*</c> is for values read from the database and throws <see cref="ArvException"/>
/// on an unknown string; <c>TryParse*</c> is for user input.
/// </summary>
public static class ReviewEnums
{
    public static string ToDbString(this ReviewStatus value) => value switch
    {
        ReviewStatus.Open => "open",
        ReviewStatus.Approved => "approved",
        ReviewStatus.Closed => "closed",
        _ => throw OutOfRange(nameof(ReviewStatus), value),
    };

    public static bool TryParseReviewStatus(string? s, out ReviewStatus value)
    {
        (var ok, value) = s switch
        {
            "open" => (true, ReviewStatus.Open),
            "approved" => (true, ReviewStatus.Approved),
            "closed" => (true, ReviewStatus.Closed),
            _ => (false, default),
        };
        return ok;
    }

    public static ReviewStatus ParseReviewStatus(string? s) =>
        TryParseReviewStatus(s, out var v) ? v : throw Corrupted("review.status", s);

    public static string ToDbString(this ReviewKind value) => value switch
    {
        ReviewKind.Code => "code",
        ReviewKind.Spec => "spec",
        ReviewKind.Plan => "plan",
        ReviewKind.Tasks => "tasks",
        _ => throw OutOfRange(nameof(ReviewKind), value),
    };

    public static bool TryParseReviewKind(string? s, out ReviewKind value)
    {
        (var ok, value) = s switch
        {
            "code" => (true, ReviewKind.Code),
            "spec" => (true, ReviewKind.Spec),
            "plan" => (true, ReviewKind.Plan),
            "tasks" => (true, ReviewKind.Tasks),
            _ => (false, default),
        };
        return ok;
    }

    public static ReviewKind ParseReviewKind(string? s) =>
        TryParseReviewKind(s, out var v) ? v : throw Corrupted("review.kind", s);

    public static string ToDbString(this Verdict value) => value switch
    {
        Verdict.Pending => "pending",
        Verdict.Approved => "approved",
        Verdict.ChangesRequested => "changes_requested",
        _ => throw OutOfRange(nameof(Verdict), value),
    };

    public static bool TryParseVerdict(string? s, out Verdict value)
    {
        (var ok, value) = s switch
        {
            "pending" => (true, Verdict.Pending),
            "approved" => (true, Verdict.Approved),
            "changes_requested" => (true, Verdict.ChangesRequested),
            _ => (false, default),
        };
        return ok;
    }

    public static Verdict ParseVerdict(string? s) =>
        TryParseVerdict(s, out var v) ? v : throw Corrupted("round.verdict", s);

    public static string ToDbString(this ThreadType value) => value switch
    {
        ThreadType.Blocking => "blocking",
        ThreadType.Suggestion => "suggestion",
        ThreadType.Question => "question",
        ThreadType.Nit => "nit",
        _ => throw OutOfRange(nameof(ThreadType), value),
    };

    public static bool TryParseThreadType(string? s, out ThreadType value)
    {
        (var ok, value) = s switch
        {
            "blocking" => (true, ThreadType.Blocking),
            "suggestion" => (true, ThreadType.Suggestion),
            "question" => (true, ThreadType.Question),
            "nit" => (true, ThreadType.Nit),
            _ => (false, default),
        };
        return ok;
    }

    public static ThreadType ParseThreadType(string? s) =>
        TryParseThreadType(s, out var v) ? v : throw Corrupted("thread.type", s);

    public static string ToDbString(this ThreadStatus value) => value switch
    {
        ThreadStatus.Open => "open",
        ThreadStatus.Resolved => "resolved",
        _ => throw OutOfRange(nameof(ThreadStatus), value),
    };

    public static bool TryParseThreadStatus(string? s, out ThreadStatus value)
    {
        (var ok, value) = s switch
        {
            "open" => (true, ThreadStatus.Open),
            "resolved" => (true, ThreadStatus.Resolved),
            _ => (false, default),
        };
        return ok;
    }

    public static ThreadStatus ParseThreadStatus(string? s) =>
        TryParseThreadStatus(s, out var v) ? v : throw Corrupted("thread.status", s);

    public static string ToDbString(this Side value) => value switch
    {
        Side.Old => "old",
        Side.New => "new",
        _ => throw OutOfRange(nameof(Side), value),
    };

    public static bool TryParseSide(string? s, out Side value)
    {
        (var ok, value) = s switch
        {
            "old" => (true, Side.Old),
            "new" => (true, Side.New),
            _ => (false, default),
        };
        return ok;
    }

    public static Side ParseSide(string? s) =>
        TryParseSide(s, out var v) ? v : throw Corrupted("thread.side", s);

    public static string ToDbString(this Author value) => value switch
    {
        Author.Human => "human",
        Author.Agent => "agent",
        _ => throw OutOfRange(nameof(Author), value),
    };

    public static bool TryParseAuthor(string? s, out Author value)
    {
        (var ok, value) = s switch
        {
            "human" => (true, Author.Human),
            "agent" => (true, Author.Agent),
            _ => (false, default),
        };
        return ok;
    }

    public static Author ParseAuthor(string? s) =>
        TryParseAuthor(s, out var v) ? v : throw Corrupted("comment.author", s);

    private static ArvException Corrupted(string column, string? value) =>
        new($"corrupted data: unknown {column} value '{value}'");

    private static ArgumentOutOfRangeException OutOfRange<T>(string name, T value) =>
        new(name, value, $"Unknown {name} value.");
}
