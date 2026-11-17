using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Arv.TestSupport;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>
/// A long-running <c>arv serve</c> child process (apphost, redirected stdio, the repo's isolated git
/// config). <see cref="StartAsync"/> returns once the start record has been read from stdout; the rest
/// of stdout is collected so tests can check that nothing else is printed. Dispose kills leftovers.
/// </summary>
internal sealed class ServeProcess : IDisposable
{
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    private readonly StringBuilder stderr;
    private readonly Task<string> restOfStdout;

    private ServeProcess(Process process, StringBuilder stderr, IReadOnlyList<string> startLines, Task<string> restOfStdout, int port, string url, int pid)
    {
        Process = process;
        this.stderr = stderr;
        StartLines = startLines;
        this.restOfStdout = restOfStdout;
        Port = port;
        Url = url;
        Pid = pid;
    }

    public Process Process { get; }

    /// <summary>The raw start record lines (TOON: url/port/pid; JSON: one line).</summary>
    public IReadOnlyList<string> StartLines { get; }

    public int Port { get; }

    public string Url { get; }

    public int Pid { get; }

    public string Stderr
    {
        get
        {
            lock (stderr)
            {
                return stderr.ToString();
            }
        }
    }

    /// <summary>
    /// Starts <c>arv &lt;args&gt;</c> in <paramref name="repo"/>'s root and reads the start record
    /// (<paramref name="json"/>: one JSON line, otherwise three TOON lines).
    /// </summary>
    public static async Task<ServeProcess> StartAsync(
        TempGitRepo repo,
        bool json,
        IReadOnlyDictionary<string, string?>? extraEnvironment,
        params string[] args)
    {
        var process = CreateProcess(repo, extraEnvironment, args);
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (errors)
                {
                    errors.Append(e.Data).Append('\n');
                }
            }
        };

        process.Start();
        process.StandardInput.Close();
        process.BeginErrorReadLine();

        var lines = new List<string>();
        var expected = json ? 1 : 3;
        using var cts = new CancellationTokenSource(StartTimeout);
        try
        {
            while (lines.Count < expected)
            {
                var line = await process.StandardOutput.ReadLineAsync(cts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    throw new InvalidOperationException(
                        $"arv {string.Join(' ', args)} exited with {process.ExitCode} before the start record; "
                        + $"stdout so far: [{string.Join("|", lines)}]; stderr: {Snapshot(errors)}");
                }

                lines.Add(line);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
        {
            Kill(process);
            process.Dispose();
            if (e is OperationCanceledException)
            {
                throw new TimeoutException(
                    $"arv {string.Join(' ', args)} printed no complete start record within {StartTimeout}; "
                    + $"stdout so far: [{string.Join("|", lines)}]; stderr: {Snapshot(errors)}", e);
            }

            throw;
        }

        var (port, url, pid) = json ? ParseJson(lines[0]) : ParseToon(lines);
        var rest = process.StandardOutput.ReadToEndAsync();
        var serve = new ServeProcess(process, errors, lines, rest, port, url, pid);

        return serve;
    }

    /// <summary>Sends SIGINT (Unix only) through <c>kill -INT</c>.</summary>
    public void Interrupt()
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("SIGINT is not available on Windows.");
        }

        using var kill = Process.Start(new ProcessStartInfo("kill")
        {
            ArgumentList = { "-INT", Pid.ToString(CultureInfo.InvariantCulture) },
            UseShellExecute = false,
        })!;
        kill.WaitForExit();
        if (kill.ExitCode != 0)
        {
            throw new InvalidOperationException($"kill -INT {Pid} failed with {kill.ExitCode}.");
        }
    }

    /// <summary>Hard kill (SIGKILL on Unix, TerminateProcess on Windows); waits for the exit.</summary>
    public void HardKill()
    {
        Kill(Process);
        Process.WaitForExit();
    }

    /// <summary>Waits for the exit; false on timeout.</summary>
    public bool WaitForExit(TimeSpan timeout)
    {
        if (!Process.WaitForExit(timeout))
        {
            return false;
        }

        Process.WaitForExit(); // flushes the async stderr reader
        return true;
    }

    /// <summary>Everything printed on stdout after the start record; call only after the process exited.</summary>
    public string RestOfStdout() =>
        restOfStdout.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();

    public void Dispose()
    {
        Kill(Process);
        try
        {
            Process.WaitForExit(5000);
        }
        catch (InvalidOperationException)
        {
            // Never started or already disposed.
        }

        Process.Dispose();
    }

    /// <summary>A port that was free on 127.0.0.1 a moment ago (bound to 0, read, released).</summary>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>True when a TCP connection to <paramref name="address"/>:<paramref name="port"/> succeeds within 2 s.</summary>
    public static async Task<bool> CanConnectAsync(IPAddress address, int port)
    {
        using var client = new TcpClient(address.AddressFamily);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await client.ConnectAsync(address, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    private static Process CreateProcess(TempGitRepo repo, IReadOnlyDictionary<string, string?>? extraEnvironment, string[] args)
    {
        var psi = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment.Remove("ARV_DEBUG");
        foreach (var (key, value) in repo.GitEnvironment)
        {
            psi.Environment[key] = value;
        }

        if (extraEnvironment is not null)
        {
            foreach (var (key, value) in extraEnvironment)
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

        return new Process { StartInfo = psi };
    }

    private static (int Port, string Url, int Pid) ParseToon(IReadOnlyList<string> lines)
    {
        const string UrlPrefix = "url: \"";
        const string PortPrefix = "port: ";
        const string PidPrefix = "pid: ";
        if (!lines[0].StartsWith(UrlPrefix, StringComparison.Ordinal) || !lines[0].EndsWith('"')
            || !lines[1].StartsWith(PortPrefix, StringComparison.Ordinal)
            || !lines[2].StartsWith(PidPrefix, StringComparison.Ordinal))
        {
            throw new FormatException($"unexpected TOON start record: [{string.Join("|", lines)}]");
        }

        var url = lines[0][UrlPrefix.Length..^1];
        var port = int.Parse(lines[1][PortPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture);
        var pid = int.Parse(lines[2][PidPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture);
        return (port, url, pid);
    }

    private static (int Port, string Url, int Pid) ParseJson(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        return (root.GetProperty("port").GetInt32(), root.GetProperty("url").GetString()!, root.GetProperty("pid").GetInt32());
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Already exited or never started.
        }
    }

    private static string Snapshot(StringBuilder sb)
    {
        lock (sb)
        {
            return sb.ToString();
        }
    }
}
