using System.Diagnostics;

namespace Arv.Cli.Tests.TestSupport;

internal sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

/// <summary>Runs the <c>arv</c> apphost that the project reference copies next to the test binaries.</summary>
internal static class ArvProcess
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    public static string ExecutableName => OperatingSystem.IsWindows() ? "arv.exe" : "arv";

    public static string ApphostPath
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, ExecutableName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"arv apphost not found at '{path}'.", path);
            }

            return path;
        }
    }

    public static ProcessResult Run(string workingDir, params string[] args) =>
        RunExecutable(ApphostPath, workingDir, args, null, DefaultTimeout);

    public static ProcessResult RunExecutable(
        string executable,
        string workingDir,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? environment,
        TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // Keep the child's behaviour independent of the developer's shell.
        psi.Environment.Remove("ARV_DEBUG");
        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                if (value is null)
                {
                    psi.Environment.Remove(key);
                }
                else
                {
                    psi.Environment[key] = value;
                }
            }
        }

        using var process = new Process { StartInfo = psi };
        process.Start();
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw new TimeoutException($"'{executable} {string.Join(' ', args)}' did not exit within {timeout}.");
        }

        process.WaitForExit();
        return new ProcessResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }
}
