namespace Arv.Core;

/// <summary>
/// An expected, user-facing failure. The dispatcher prints <c>arv: {Message}</c> to stderr
/// and exits with code 1, without a stack trace.
/// </summary>
public sealed class ArvException : Exception
{
    public ArvException(string message) : base(message) { }

    public ArvException(string message, Exception inner) : base(message, inner) { }
}
