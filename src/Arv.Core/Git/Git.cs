using System.Diagnostics;
using System.Text;

namespace Arv.Core;

/// <summary>
/// The single place that starts the <c>git</c> CLI (contracts/extension-points.md §3). No shell is
/// involved: arguments go through <see cref="ProcessStartInfo.ArgumentList"/>, output is decoded as
/// UTF-8 with <c>LC_ALL=C</c>, and <c>\r\n</c> is normalized to <c>\n</c> (FR-002b).
/// <see cref="RunRaw"/> keeps stdout as raw bytes for content where line endings matter (R-GIT-1).
/// </summary>
public sealed class Git
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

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
        var (exitCode, stdout, stderr) = Execute(workingDirectory, options: null, args);
        return new GitResult(exitCode, Normalize(Decode(stdout)), Normalize(stderr));
    }

    /// <summary>
    /// Runs git with per-call <paramref name="options"/> (environment overrides, stdin). Output is
    /// decoded as UTF-8 and <c>\r\n</c> is normalized to <c>\n</c>, like <see cref="Run(string, string[])"/>.
    /// </summary>
    public GitResult Run(string workingDirectory, GitRunOptions options, params string[] args)
    {
        ArgumentNullException.ThrowIfNull(options);
        var (exitCode, stdout, stderr) = Execute(workingDirectory, options, args);
        return new GitResult(exitCode, Normalize(Decode(stdout)), Normalize(stderr));
    }

    /// <summary>
    /// Runs git and returns stdout as raw bytes, without decoding or <c>\r\n</c> normalization
    /// (blob contents, patches). Stderr is decoded and normalized.
    /// </summary>
    public GitRawResult RunRaw(string workingDirectory, GitRunOptions? options, params string[] args)
    {
        var (exitCode, stdout, stderr) = Execute(workingDirectory, options, args);
        return new GitRawResult(exitCode, stdout, Normalize(stderr));
    }

    private (int ExitCode, byte[] Stdout, string Stderr) Execute(string workingDirectory, GitRunOptions? options, string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var startInfo = new ProcessStartInfo(ExecutablePath)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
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

        if (options?.Environment is { } overrides)
        {
            foreach (var (key, value) in overrides)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(key);
                }
                else
                {
                    startInfo.Environment[key] = value;
                }
            }
        }

        using var process = Process.Start(startInfo)
            ?? throw new ArvException("failed to start git.");

        // Both output streams are drained concurrently with writing stdin, so a git that produces
        // output while still reading input (cat-file --batch, update-ref --stdin) cannot deadlock.
        var stdoutBuffer = new MemoryStream();
        var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(stdoutBuffer);
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdinTask = WriteInputAsync(process.StandardInput, options?.StandardInput);

        Task.WaitAll(stdoutTask, stderrTask, stdinTask);
        process.WaitForExit();

        return (process.ExitCode, stdoutBuffer.ToArray(), stderrTask.Result);
    }

    private static async Task WriteInputAsync(StreamWriter stdin, byte[]? input)
    {
        try
        {
            if (input is { Length: > 0 })
            {
                await stdin.BaseStream.WriteAsync(input).ConfigureAwait(false);
                await stdin.BaseStream.FlushAsync().ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // git exited before reading all input (broken pipe); its exit code and stderr tell why.
        }
        finally
        {
            try
            {
                stdin.Close();
            }
            catch (IOException)
            {
                // Same as above: the pipe is already gone.
            }
        }
    }

    // Like the StreamReader the text path used before RunRaw existed: a leading UTF-8 BOM is dropped.
    private static string Decode(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Utf8Bom) ? Utf8.GetString(bytes, 3, bytes.Length - 3) : Utf8.GetString(bytes);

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
