using System.Diagnostics;
using System.Text;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>
/// The <c>arv mcp</c> apphost with stdin and stdout connected to an <see cref="McpClient"/> (raw bytes, UTF-8
/// without BOM) and stderr collected separately.
/// </summary>
internal sealed class McpProcess : IMcpHost
{
    private readonly Process process;
    private readonly Task<string> stderr;

    private McpProcess(Process process, IMcpClient client, Task<string> stderr)
    {
        this.process = process;
        Client = client;
        this.stderr = stderr;
    }

    public IMcpClient Client { get; }

    public int Id => process.Id;

    /// <param name="globalArgs">Arguments before <c>mcp</c>, e.g. <c>--format json</c>.</param>
    /// <param name="environment">Overrides for the child's environment; a <c>null</c> value removes the variable.</param>
    public static McpProcess Start(
        string workingDir,
        IReadOnlyList<string>? globalArgs = null,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var psi = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in globalArgs ?? [])
        {
            psi.ArgumentList.Add(arg);
        }

        psi.ArgumentList.Add("mcp");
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

        var process = new Process { StartInfo = psi };
        process.Start();
        var stderr = process.StandardError.ReadToEndAsync();
        var client = new McpClient(process.StandardInput.BaseStream, process.StandardOutput.BaseStream);
        return new McpProcess(process, client, stderr);
    }

    /// <summary>Closes the child's stdin.</summary>
    public void CloseStdin() => Client.CloseInput();

    /// <summary>Waits for the child to exit and returns its exit code, or throws (after killing it) on timeout.</summary>
    public int WaitForExit(TimeSpan timeout)
    {
        if (!process.WaitForExit(timeout))
        {
            Kill();
            throw new TimeoutException($"'arv mcp' did not exit within {timeout}.");
        }

        process.WaitForExit();
        Client.Completion.Wait(timeout);
        return process.ExitCode;
    }

    /// <inheritdoc/>
    public int Stop(TimeSpan timeout)
    {
        CloseStdin();
        return WaitForExit(timeout);
    }

    /// <summary>Everything the child wrote to stderr; call after <see cref="WaitForExit"/>.</summary>
    public string Stderr => stderr.GetAwaiter().GetResult();

    public void Dispose()
    {
        Kill();
        Client.Dispose();
        process.Dispose();
    }

    private void Kill()
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }
}
