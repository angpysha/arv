using System.Diagnostics;
using System.Text.Json;
using Arv.Cli.Init;

namespace Arv.Cli.Tests;

/// <summary>
/// Runs the <c>bash</c> command of <c>.github/hooks/arv.json</c> (contracts/hook-files.md) the way Copilot
/// CLI does (<c>bash --norc --noprofile -c</c>), with fake <c>arv</c> executables, to check the
/// missing-arv branch and the exit-code mapping (arv's deny 2 → 0, other codes unchanged).
/// </summary>
[TestClass]
public sealed class CopilotHookScriptTests
{
    private const string Payload = "{\"tool_name\":\"bash\",\"tool_input\":{\"command\":\"git commit -m x\"},\"cwd\":\"/r\"}";

    [TestMethod]
    public void MissingArv_PrintsOneDenyJsonLine_AndExitsZero()
    {
        SkipOnWindows();
        using var dir = new TempDirectory();

        var (code, stdout, stderr) = RunBash(dir.Path);

        Assert.AreEqual(0, code, stderr);
        Assert.AreEqual(HookTemplates.MissingArvDenyJson + "\n", stdout);
        using var doc = JsonDocument.Parse(stdout);
        Assert.AreEqual("deny", doc.RootElement.GetProperty("permissionDecision").GetString());
        Assert.AreEqual("deny", doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        StringAssert.StartsWith(stderr, "arv gate: arv is not on PATH.");
    }

    [TestMethod]
    public void ArvDeny_ExitTwo_IsMappedToZero_AndStdoutPassesThrough()
    {
        SkipOnWindows();
        using var dir = new TempDirectory();
        WriteFakeArv(dir.Path, "printf '%s\\n' '{\"permissionDecision\":\"deny\"}'; exit 2");

        var (code, stdout, _) = RunBash(dir.Path);

        Assert.AreEqual(0, code);
        Assert.AreEqual("{\"permissionDecision\":\"deny\"}\n", stdout);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(3)]
    public void OtherExitCodes_PassThrough(int arvExit)
    {
        SkipOnWindows();
        using var dir = new TempDirectory();
        WriteFakeArv(dir.Path, "cat >/dev/null; exit " + arvExit.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var (code, stdout, _) = RunBash(dir.Path);

        Assert.AreEqual(arvExit, code);
        Assert.AreEqual(string.Empty, stdout);
    }

    [TestMethod]
    public void FakeArv_ReceivesHookArguments_AndStdin()
    {
        SkipOnWindows();
        using var dir = new TempDirectory();
        var captured = Path.Combine(dir.Path, "captured.txt");
        WriteFakeArv(dir.Path, "{ printf '%s\\n' \"$*\"; cat; } > '" + captured + "'; exit 0");

        var (code, _, _) = RunBash(dir.Path);

        Assert.AreEqual(0, code);
        Assert.AreEqual("gate --hook\n" + Payload, File.ReadAllText(captured));
    }

    private static void SkipOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The bash variant of the Copilot hook needs a POSIX shell; the powershell variant is not exercised here.");
        }
    }

    /// <summary>A fake <c>arv</c> shell script in <paramref name="dir"/>.</summary>
    private static void WriteFakeArv(string dir, string body)
    {
        var path = Path.Combine(dir, "arv");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Runs the hook's bash command with PATH = <paramref name="binDir"/> plus the system dirs (no real arv there).</summary>
    private static (int Code, string Stdout, string Stderr) RunBash(string binDir)
    {
        var psi = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("--norc");
        psi.ArgumentList.Add("--noprofile");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(HookTemplates.CopilotBashCommand);
        psi.Environment["PATH"] = binDir + Path.PathSeparator + "/usr/bin" + Path.PathSeparator + "/bin";

        using var process = Process.Start(psi)!;
        process.StandardInput.Write(Payload);
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("hook command did not exit");
        }

        return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "arv hook " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
