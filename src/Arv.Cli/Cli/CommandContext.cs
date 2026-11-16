using Arv.Core;
using Arv.Core.Storage;

namespace Arv.Cli.Cli;

/// <summary>Everything a command needs from the dispatcher (contracts/extension-points.md §2).</summary>
public sealed class CommandContext : IDisposable
{
    private readonly Git git;
    private RepoInfo? repo;
    private ArvStore? store;

    public CommandContext(
        IReadOnlyList<string> args,
        OutputFormat format,
        bool stdoutIsTerminal,
        TextWriter @out,
        TextWriter err,
        string workingDirectory,
        Git? git = null)
    {
        this.git = git ?? new Git();
        Args = args;
        Format = format;
        StdoutIsTerminal = stdoutIsTerminal;
        Out = @out;
        Err = err;
        WorkingDirectory = workingDirectory;
    }

    /// <summary>Arguments after the command name.</summary>
    public IReadOnlyList<string> Args { get; }

    public OutputFormat Format { get; }

    public bool StdoutIsTerminal { get; }

    /// <summary>stdout.</summary>
    public TextWriter Out { get; }

    /// <summary>stderr.</summary>
    public TextWriter Err { get; }

    public string WorkingDirectory { get; }

    /// <summary>The git runner shared with <see cref="Repo"/> and <see cref="Store"/>; commands never create their own.</summary>
    public Git Git => git;

    /// <summary>
    /// The git work tree containing <see cref="WorkingDirectory"/>. Resolved on first access;
    /// throws <see cref="ArvException"/> outside a work tree, in a bare repository or without git.
    /// Commands that never touch it never run git.
    /// </summary>
    public RepoInfo Repo => repo ??= RepoLocator.Locate(WorkingDirectory, git);

    /// <summary>
    /// The repository's <c>.arv/arv.db</c>, created and migrated on first access. Disposed by the
    /// dispatcher after the command returns.
    /// </summary>
    public ArvStore Store => store ??= ArvStore.Open(Repo);

    public void Dispose() => store?.Dispose();
}
