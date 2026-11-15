namespace Arv.Core;

/// <summary>
/// A located work tree. <paramref name="Root"/> is the work tree root (<c>git rev-parse --show-toplevel</c>),
/// <paramref name="GitDir"/> its git directory; both absolute and native to the OS.
/// </summary>
public sealed record RepoInfo(string Root, string GitDir);
