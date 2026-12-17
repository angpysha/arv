using Arv.Cli.Web;
using Arv.Core;
using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Daemon;

/// <summary>Everything <see cref="DaemonHost"/> needs; tests override ports, files and intervals.</summary>
internal sealed class DaemonOptions
{
    public const int DefaultPort = 7878;

    public required RepoInfo Repo { get; init; }

    public required ArvStore Store { get; init; }

    public required Git Git { get; init; }

    /// <summary>Port to listen on; 0 lets the system choose. Null: <see cref="DefaultPort"/>, or a system port when that is busy (FR-003).</summary>
    public int? Port { get; init; }

    /// <summary>The web UI files (default: the embedded build, 001 <c>EmbeddedWeb</c>).</summary>
    public IFileProvider WebFiles { get; init; } = EmbeddedWeb.Files;

    /// <summary>How often the event hub polls the store for changes (OQ-1, ≤ 250 ms).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Silence after which an event stream gets a <c>: ping</c> comment (contracts/events.md).</summary>
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Clock for review timestamps; null is the system clock.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>A fresh service per request: <see cref="ReviewService"/> is not shared between threads (FR-014).</summary>
    public ReviewService CreateService() => new(Repo, Store, Git, Time);

    /// <summary>A fresh lesson service per request (007).</summary>
    public LessonService CreateLessons() => new(Repo, Store, Time);
}
