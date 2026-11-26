using Arv.Core.Reviews;

namespace Arv.Core.Lessons;

/// <summary>What a lesson proposal asks for: a new lesson with a title and text, or a repeat of an existing one.</summary>
public enum LessonProposalKind { New, Repeat }

/// <summary>State of a lesson proposal (specs/007-lessons/data-model.md "Стани пропозиції").</summary>
public enum LessonProposalStatus { Pending, Approved, Rejected, Superseded, Withdrawn }

/// <summary>
/// Explicit mapping between the lesson enums and the schema strings of <c>lesson_proposal</c>. No reflection.
/// <c>Parse*</c> is for values read from the database and throws <see cref="ArvException"/> on an unknown
/// string; <c>TryParse*</c> is for input.
/// </summary>
public static class LessonEnums
{
    public static string ToDbString(this LessonProposalKind value) => value switch
    {
        LessonProposalKind.New => "new",
        LessonProposalKind.Repeat => "repeat",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown LessonProposalKind."),
    };

    public static bool TryParseKind(string? s, out LessonProposalKind value)
    {
        (var ok, value) = s switch
        {
            "new" => (true, LessonProposalKind.New),
            "repeat" => (true, LessonProposalKind.Repeat),
            _ => (false, default),
        };
        return ok;
    }

    public static LessonProposalKind ParseKind(string? s) =>
        TryParseKind(s, out var v) ? v : throw Corrupted("lesson_proposal.kind", s);

    public static string ToDbString(this LessonProposalStatus value) => value switch
    {
        LessonProposalStatus.Pending => "pending",
        LessonProposalStatus.Approved => "approved",
        LessonProposalStatus.Rejected => "rejected",
        LessonProposalStatus.Superseded => "superseded",
        LessonProposalStatus.Withdrawn => "withdrawn",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown LessonProposalStatus."),
    };

    public static bool TryParseStatus(string? s, out LessonProposalStatus value)
    {
        (var ok, value) = s switch
        {
            "pending" => (true, LessonProposalStatus.Pending),
            "approved" => (true, LessonProposalStatus.Approved),
            "rejected" => (true, LessonProposalStatus.Rejected),
            "superseded" => (true, LessonProposalStatus.Superseded),
            "withdrawn" => (true, LessonProposalStatus.Withdrawn),
            _ => (false, default),
        };
        return ok;
    }

    public static LessonProposalStatus ParseStatus(string? s) =>
        TryParseStatus(s, out var v) ? v : throw Corrupted("lesson_proposal.status", s);

    private static ArvException Corrupted(string column, string? value) =>
        new($"corrupted data: unknown {column} value '{value}'");
}
