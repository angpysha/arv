namespace Arv.Core.Reviews;

/// <summary>Category of a rejected review operation; 003 maps it to 404 / 400 / 409.</summary>
public enum ReviewErrorKind { NotFound, Invalid, Conflict }

/// <summary>A rejected review operation (FR-031). Nothing has been written when it is thrown.</summary>
public sealed class ReviewException : ArvException
{
    public ReviewException(ReviewErrorKind kind, string message) : base(message) => Kind = kind;

    public ReviewException(ReviewErrorKind kind, string message, Exception inner) : base(message, inner) => Kind = kind;

    public ReviewErrorKind Kind { get; }
}
