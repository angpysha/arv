using System.Diagnostics;
using System.Text;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>Result of <see cref="ArvStdinProcess.Run"/>: stdout as raw bytes (to check for a BOM) and decoded.</summary>
internal sealed record StdinProcessResult(int ExitCode, byte[] StdoutBytes, string Stdout, string Stderr);

/// <summary>
/// Runs the <c>arv</c> apphost like <see cref="ArvProcess.RunExecutable"/>, but writes the given bytes
/// to stdin and keeps stdout undecoded, so tests can see exactly what an agent would read.
/// </summary>
internal static class ArvStdinProcess
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <param name="environment">Overrides for the child's environment; a <c>null</c> value removes the variable.</param>
    public static StdinProcessResult Run(
        string workingDir,
        IReadOnlyList<string> args,
        byte[] stdin,
        IReadOnlyDictionary<string, string?>? environment,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdin);
        var limit = timeout ?? ArvProcess.DefaultTimeout;

        var psi = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = Utf8NoBom,
            StandardErrorEncoding = Encoding.UTF8,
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

        // Readers first, then stdin: a child that writes before reading all input must not block.
        var stdoutBuffer = new MemoryStream();
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(stdoutBuffer);
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            process.StandardInput.BaseStream.Write(stdin);
            process.StandardInput.BaseStream.Flush();
        }
        catch (IOException)
        {
            // The child may exit before reading everything (e.g. oversized input); its exit code tells.
        }

        process.StandardInput.Close();

        if (!process.WaitForExit(limit))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw new TimeoutException($"'arv {string.Join(' ', args)}' did not exit within {limit}.");
        }

        process.WaitForExit();
        stdout.GetAwaiter().GetResult();
        var bytes = stdoutBuffer.ToArray();
        return new StdinProcessResult(process.ExitCode, bytes, Utf8NoBom.GetString(bytes), stderr.GetAwaiter().GetResult());
    }
}
