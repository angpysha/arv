using System.Text;
using System.Text.Json;
using Arv.Cli.Daemon.Api;

namespace Arv.Cli.Daemon;

/// <summary>
/// The exclusive <c>.arv/daemon.lock</c> held for the daemon's lifetime (research R-LOCK-1).
/// <see cref="FileShare.None"/> maps to <c>flock(LOCK_EX|LOCK_NB)</c> on Unix and to the sharing
/// mode on Windows; the OS releases it when the process dies, so a stale <c>daemon.json</c> after
/// <c>kill -9</c> never blocks a new start.
/// </summary>
internal sealed class DaemonLock : IDisposable
{
    public const string FileName = "daemon.lock";

    private readonly FileStream _stream;

    private DaemonLock(FileStream stream) => _stream = stream;

    /// <summary>Tries to take the lock; false when another daemon (or handle) already holds it.</summary>
    public static bool TryAcquire(string arvDirectory, out DaemonLock? lockHandle)
    {
        var path = Path.Combine(arvDirectory, FileName);
        try
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            lockHandle = new DaemonLock(stream);
            return true;
        }
        catch (IOException)
        {
            lockHandle = null;
            return false;
        }
    }

    /// <summary>
    /// Releases the lock. The file itself is left in place: deleting it on Unix while another process
    /// may be opening it would let two processes lock different inodes. It is git-ignored.
    /// </summary>
    public void Dispose() => _stream.Dispose();
}

/// <summary>Reads and writes <c>.arv/daemon.json</c> (contract serve-cli.md).</summary>
internal static class DaemonFile
{
    public const string FileName = "daemon.json";

    private const string TempFileName = "daemon.json.tmp";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string PathIn(string arvDirectory) => Path.Combine(arvDirectory, FileName);

    /// <summary>Writes atomically: <c>daemon.json.tmp</c>, then a rename that replaces the old file.</summary>
    public static void Write(string arvDirectory, DaemonInfoDto info)
    {
        var json = JsonSerializer.Serialize(info, ApiJsonContext.Default.DaemonInfoDto) + "\n";
        var tmp = Path.Combine(arvDirectory, TempFileName);
        File.WriteAllText(tmp, json, Utf8NoBom);
        File.Move(tmp, PathIn(arvDirectory), overwrite: true);
    }

    /// <summary>The recorded daemon, or null when the file is missing, unreadable or not valid JSON.</summary>
    public static DaemonInfoDto? TryRead(string arvDirectory)
    {
        try
        {
            var bytes = File.ReadAllBytes(PathIn(arvDirectory));
            return JsonSerializer.Deserialize(bytes, ApiJsonContext.Default.DaemonInfoDto);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Deletes the file only while it still records <paramref name="pid"/>; IO errors are ignored.</summary>
    public static void DeleteIfOwned(string arvDirectory, int pid)
    {
        var info = TryRead(arvDirectory);
        if (info is null || info.Pid != pid)
        {
            return;
        }

        try
        {
            File.Delete(PathIn(arvDirectory));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover file is treated as stale by the next start.
        }
    }
}
