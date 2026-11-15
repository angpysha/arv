using System.Diagnostics;
using System.Text;

namespace Arv.Core;

/// <summary>
/// The single place that starts the <c>git</c> CLI (contracts/extension-points.md §3). No shell is
/// involved: arguments go through <see cref="ProcessStartInfo.ArgumentList"/>, output is decoded as
/// UTF-8 with <c>LC_ALL=C</c>, and <c>\r\n</c> is normalized to <c>\n</c> (FR-002b).
/// </summary>
public sealed class Git
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string searchPath;
    private readonly IReadOnlyDictionary<string, string>? environment;
    private string? executablePath;

    /// <param name="searchPath">
    /// Directories to look for <c>git</c> in, separated by <see cref="Path.PathSeparator"/>;
    /// <see langword="null"/> means the process's <c>PATH</c>.
    /// </param>
    /// <param name="environment">Extra environment variables for every invocation.</param>
    public Git(string? searchPath = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        this.searchPath = searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        this.environment = environment;
    }

    /// <summary>Absolute path of the git executable; throws <see cref="ArvException"/> if there is none.</summary>
    public string ExecutablePath => executablePath ??= FindExecutable(searchPath);

    public GitResult Run(string workingDirectory, params string[] args)
    {
        var startInfo = new ProcessStartInfo(ExecutablePath)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.Environment["LC_ALL"] = "C";
        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        using var process = Process.Start(startInfo)
            ?? throw new ArvException("failed to start git.");
        process.StandardInput.Close();

        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = stderrTask.GetAwaiter().GetResult();
        process.WaitForExit();

        return new GitResult(process.ExitCode, Normalize(stdout), Normalize(stderr));
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindExecutable(string searchPath)
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (var entry in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var directory = entry.Trim('"');
            if (directory.Length == 0)
            {
                continue;
            }

            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new ArvException("git executable not found in PATH.");
    }
}
