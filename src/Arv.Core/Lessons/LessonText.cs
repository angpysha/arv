using Arv.Core.Reviews;

namespace Arv.Core.Lessons;

/// <summary>
/// Input limits of lesson texts (FR-004, specs/007-lessons/data-model.md "Обмеження вводу"). Each check needs
/// neither the database nor the file system, so the CLI runs them before it opens the store. Violations are
/// <see cref="ReviewException"/>s of kind <see cref="ReviewErrorKind.Invalid"/> with the texts of contracts/cli.md.
/// </summary>
public static class LessonText
{
    public const int MaxTitleLength = 120;
    public const int MaxBodyLength = 4000;
    public const int MaxNoteLength = 2000;

    public const string TitleError = "lesson title must be one line of 1 to 120 characters.";
    public const string BodyError = "lesson text must have 1 to 4000 characters.";
    public const string NoteError = "rejection note must have 1 to 2000 characters.";

    /// <summary>The title with outer white space trimmed; one line of 1…120 characters.</summary>
    public static string NormalizeTitle(string? title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxTitleLength || trimmed.Contains('\n', StringComparison.Ordinal)
            || trimmed.Contains('\r', StringComparison.Ordinal))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, TitleError);
        }

        return trimmed;
    }

    /// <summary>The body as given with CRLF (and lone CR) turned into LF; not blank, at most 4 000 characters.</summary>
    public static string NormalizeBody(string? body)
    {
        var text = NormalizeNewlines(body);
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxBodyLength)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, BodyError);
        }

        return text;
    }

    /// <summary>A rejection note: not blank, at most 2 000 characters, newlines as LF.</summary>
    public static string NormalizeNote(string? note)
    {
        var text = NormalizeNewlines(note);
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxNoteLength)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, NoteError);
        }

        return text;
    }

    /// <summary>A lesson id given for a repeat must have the form of <see cref="LessonId.IsValid"/>.</summary>
    public static string ValidateLessonId(string? id)
    {
        if (id is null || !LessonId.IsValid(id))
        {
            throw new ReviewException(
                ReviewErrorKind.Invalid, $"invalid lesson id '{id}' (expected lowercase letters, digits and '-').");
        }

        return id;
    }

    private static string NormalizeNewlines(string? text) =>
        text is null ? string.Empty : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
