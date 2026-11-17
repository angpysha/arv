using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests;

/// <summary>
/// T013 (US1): <c>arv serve</c> as a real process (contracts/serve-cli.md of 003): start record,
/// <c>.arv/daemon.json</c>, port selection, single daemon per work tree, stop by signal and argument errors.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ServeCommandTests
{
    private const int DefaultPort = 7878;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private static TempGitRepo NewRepo() => new(withInitialCommit: true);

    private static string DaemonJsonPath(TempGitRepo repo) => repo.PathOf(".arv/daemon.json");

    private static string Url(int port) => "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/";

    /// <summary>Stops gracefully where signals exist (SIGINT), hard-kills on Windows.</summary>
    private static void Stop(ServeProcess serve)
    {
        if (OperatingSystem.IsWindows())
        {
            serve.HardKill();
            return;
        }

        serve.Interrupt();
        Assert.IsTrue(serve.WaitForExit(StopTimeout), "arv serve did not stop within 5 s after SIGINT. stderr: " + serve.Stderr);
    }

    [TestMethod]
    public async Task StartRecord_Toon_IsUrlPortPid_AndNothingElseOnStdout()
    {
        using var repo = NewRepo();
        var port = ServeProcess.FreePort();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));

        CollectionAssert.AreEqual(
            new[]
            {
                $"url: \"{Url(port)}\"",
                $"port: {port.ToString(CultureInfo.InvariantCulture)}",
                $"pid: {serve.Process.Id.ToString(CultureInfo.InvariantCulture)}",
            },
            serve.StartLines.ToArray());
        Assert.AreEqual(serve.Process.Id, serve.Pid);

        // A request in between must not produce any stdout (no per-request log).
        using (var http = new HttpClient { BaseAddress = new Uri(serve.Url) })
        {
            using var response = await http.GetAsync(new Uri("/api/reviews", UriKind.Relative));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }

        Stop(serve);
        Assert.AreEqual(string.Empty, serve.RestOfStdout());
    }

    [TestMethod]
    public async Task StartRecord_Json_IsOneLine()
    {
        using var repo = NewRepo();
        var port = ServeProcess.FreePort();
        var p = port.ToString(CultureInfo.InvariantCulture);
        using var serve = await ServeProcess.StartAsync(repo, json: true, null, "--format", "json", "serve", "--port", p);

        Assert.AreEqual(
            $"{{\"url\":\"http://127.0.0.1:{p}/\",\"port\":{p},\"pid\":{serve.Process.Id.ToString(CultureInfo.InvariantCulture)}}}",
            serve.StartLines[0]);

        Stop(serve);
        Assert.AreEqual(string.Empty, serve.RestOfStdout());
    }

    [TestMethod]
    public async Task WhileRunning_DaemonJsonIsWritten_AndHttpAnswers()
    {
        using var repo = NewRepo();
        var port = ServeProcess.FreePort();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));

        Assert.IsTrue(File.Exists(DaemonJsonPath(repo)));
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(DaemonJsonPath(repo))))
        {
            var root = doc.RootElement;
            Assert.AreEqual(serve.Pid, root.GetProperty("pid").GetInt32());
            Assert.AreEqual(port, root.GetProperty("port").GetInt32());
            Assert.AreEqual(Url(port), root.GetProperty("url").GetString());
            Assert.AreEqual(Path.GetFullPath(repo.Root), Path.GetFullPath(root.GetProperty("root").GetString()!));
            var startedAt = root.GetProperty("started_at").GetString()!;
            Assert.IsTrue(
                DateTimeOffset.TryParse(startedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _),
                startedAt);
            StringAssert.EndsWith(startedAt, "Z", StringComparison.Ordinal);
            Assert.IsFalse(string.IsNullOrEmpty(root.GetProperty("version").GetString()));
        }

        using var http = new HttpClient { BaseAddress = new Uri(serve.Url) };
        using (var reviews = await http.GetAsync(new Uri("/api/reviews", UriKind.Relative)))
        {
            Assert.AreEqual(HttpStatusCode.OK, reviews.StatusCode);
            using var body = JsonDocument.Parse(await reviews.Content.ReadAsStringAsync());
            Assert.AreEqual(0, body.RootElement.GetProperty("reviews").GetArrayLength());
        }

        using (var index = await http.GetAsync(new Uri("/", UriKind.Relative)))
        {
            if (index.StatusCode == HttpStatusCode.NotFound)
            {
                using var body = JsonDocument.Parse(await index.Content.ReadAsStringAsync());
                Assert.AreEqual("web_ui_missing", body.RootElement.GetProperty("error").GetProperty("code").GetString());
            }
            else
            {
                Assert.AreEqual(HttpStatusCode.OK, index.StatusCode);
            }
        }

        Stop(serve);
    }

    [TestMethod]
    public void BusyExplicitPort_Exits1_WithContractText_AndNoDaemonJson()
    {
        using var repo = NewRepo();
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            var port = ((IPEndPoint)holder.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
            var result = RunArv(repo, "serve", "--port", port);

            Assert.AreEqual(1, result.ExitCode, result.Stderr);
            Assert.AreEqual($"arv: port {port} is already in use; choose another with --port or omit it.\n", Lf(result.Stderr));
            Assert.AreEqual(string.Empty, result.Stdout);
            Assert.IsFalse(File.Exists(DaemonJsonPath(repo)));
        }
        finally
        {
            holder.Stop();
        }
    }

    [TestMethod]
    public async Task NoPort_WhenDefaultPortIsBusy_FallsBackToAnotherPort()
    {
        using var repo = NewRepo();
        TcpListener? holder = new(IPAddress.Loopback, DefaultPort);
        try
        {
            holder.Start();
        }
        catch (SocketException)
        {
            // Something else already holds 7878 — just as good for this test.
            holder.Dispose();
            holder = null;
        }

        try
        {
            using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve");
            Assert.AreNotEqual(DefaultPort, serve.Port);
            Assert.AreEqual(Url(serve.Port), serve.Url);
            Assert.IsTrue(await ServeProcess.CanConnectAsync(IPAddress.Loopback, serve.Port));
            Stop(serve);
        }
        finally
        {
            holder?.Stop();
            holder?.Dispose();
        }
    }

    [TestMethod]
    public async Task SecondServe_InSameWorkTree_Exits1_WithAddressOfRunningDaemon()
    {
        using var repo = NewRepo();
        using var first = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture));

        var second = RunArv(repo, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(1, second.ExitCode, second.Stderr);
        Assert.AreEqual(
            $"arv: a daemon is already running for this work tree at {first.Url} (pid {first.Pid.ToString(CultureInfo.InvariantCulture)}).\n",
            Lf(second.Stderr));
        Assert.AreEqual(string.Empty, second.Stdout);

        // The failed attempt must not have touched the running daemon's file.
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(DaemonJsonPath(repo))))
        {
            Assert.AreEqual(first.Pid, doc.RootElement.GetProperty("pid").GetInt32());
        }

        Stop(first);
    }

    [TestMethod]
    public async Task AfterHardKill_StaleDaemonJsonRemains_AndNewServeReplacesIt()
    {
        using var repo = NewRepo();
        int firstPid;
        using (var first = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture)))
        {
            firstPid = first.Pid;
            first.HardKill();
        }

        Assert.IsTrue(File.Exists(DaemonJsonPath(repo)), "daemon.json is expected to survive a hard kill.");

        var port = ServeProcess.FreePort();
        using var second = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));
        Assert.AreNotEqual(firstPid, second.Pid);
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(DaemonJsonPath(repo))))
        {
            Assert.AreEqual(second.Pid, doc.RootElement.GetProperty("pid").GetInt32());
            Assert.AreEqual(port, doc.RootElement.GetProperty("port").GetInt32());
        }

        Stop(second);
    }

    [TestMethod]
    public async Task Sigint_StopsWithExit0_AndDeletesDaemonJson()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("POSIX signals are not available on Windows.");
        }

        using var repo = NewRepo();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture));
        Assert.IsTrue(File.Exists(DaemonJsonPath(repo)));

        serve.Interrupt();

        Assert.IsTrue(serve.WaitForExit(StopTimeout), "arv serve did not stop within 5 s after SIGINT. stderr: " + serve.Stderr);
        Assert.AreEqual(0, serve.Process.ExitCode, serve.Stderr);
        Assert.IsFalse(File.Exists(DaemonJsonPath(repo)), "daemon.json must be removed on a normal stop.");
        Assert.IsFalse(await ServeProcess.CanConnectAsync(IPAddress.Loopback, serve.Port));
    }

    [TestMethod]
    public async Task GitStatus_WhileRunning_ShowsNoDaemonFiles()
    {
        using var repo = NewRepo();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture));
        Assert.IsTrue(File.Exists(repo.PathOf(".arv/daemon.lock")));

        var status = Lines(repo.RunGit("status", "--porcelain", "--untracked-files=all"));
        foreach (var line in status)
        {
            Assert.AreEqual("?? .arv/.gitignore", line, "unexpected git status line: " + string.Join(" | ", status));
        }

        Stop(serve);
    }

    [TestMethod]
    public void Help_ListsServe_AndServeHelpPrintsUsage()
    {
        using var dir = new TempDir();
        var help = ArvProcess.Run(dir.Path, "--help");
        Assert.AreEqual(0, help.ExitCode, help.Stderr);
        Assert.MatchesRegex(@"(?m)^\s+serve\s", help.Stdout);

        var serveHelp = ArvProcess.Run(dir.Path, "serve", "--help");
        Assert.AreEqual(0, serveHelp.ExitCode, serveHelp.Stderr);
        StringAssert.StartsWith(Lf(serveHelp.Stdout), "Usage: arv serve [--port <N>] [--open]\n", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, serveHelp.Stderr);
        Assert.IsEmpty(Directory.GetFileSystemEntries(dir.Path), "--help must not create files.");
    }

    [TestMethod]
    public void OutsideRepository_Exits1()
    {
        using var dir = new TempDir();
        var result = ArvProcess.Run(dir.Path, "serve", "--port", ServeProcess.FreePort().ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stderr, "arv: ", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.Stdout);
    }

    [TestMethod]
    [DataRow("0")]
    [DataRow("70000")]
    [DataRow("abc")]
    [DataRow("-1")]
    [DataRow("")]
    public void InvalidPort_Exits1_WithContractText(string port)
    {
        using var repo = NewRepo();
        var result = RunArv(repo, "serve", "--port", port);

        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        Assert.AreEqual("arv: option '--port' expects an integer between 1 and 65535.\n", Lf(result.Stderr));
        Assert.AreEqual(string.Empty, result.Stdout);
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")), "argument errors must be reported before .arv/ is created.");
    }

    [TestMethod]
    public void InvalidPort_EqualsForm_Exits1_WithContractText()
    {
        using var repo = NewRepo();
        var result = RunArv(repo, "serve", "--port=70000");

        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        Assert.AreEqual("arv: option '--port' expects an integer between 1 and 65535.\n", Lf(result.Stderr));
    }

    [TestMethod]
    public void UnexpectedPositional_Exits1()
    {
        using var repo = NewRepo();
        var result = RunArv(repo, "serve", "extra");

        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stderr, "arv: ", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.Stdout);
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")));
    }

    [TestMethod]
    public void UnknownOption_Exits1()
    {
        using var repo = NewRepo();
        var result = RunArv(repo, "serve", "--host", "0.0.0.0");

        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stderr, "arv: ", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RepositoryConfiguration_AndAspNetCoreUrls_DoNotMoveTheListener()
    {
        using var repo = NewRepo();
        var foreignPort = ServeProcess.FreePort();
        var q = foreignPort.ToString(CultureInfo.InvariantCulture);
        repo.WriteFile("appsettings.json", $"{{\"Kestrel\":{{\"Endpoints\":{{\"Http\":{{\"Url\":\"http://0.0.0.0:{q}\"}}}}}}}}");
        repo.WriteFile("appsettings.Development.json", $"{{\"urls\":\"http://0.0.0.0:{q}\"}}");
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_URLS"] = $"http://0.0.0.0:{q}",
            ["DOTNET_URLS"] = $"http://0.0.0.0:{q}",
            ["ASPNETCORE_HTTP_PORTS"] = q,
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
        };

        var port = ServeProcess.FreePort();
        using var serve = await ServeProcess.StartAsync(repo, json: false, environment, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(Url(port), serve.Url);
        Assert.IsTrue(await ServeProcess.CanConnectAsync(IPAddress.Loopback, port));
        Assert.IsFalse(await ServeProcess.CanConnectAsync(IPAddress.Loopback, foreignPort), "something listens on the configured foreign port.");

        // Not reachable through a non-loopback address of this machine, if it has one.
        if (NonLoopbackIPv4() is { } external)
        {
            Assert.IsFalse(await ServeProcess.CanConnectAsync(external, port), $"daemon reachable via {external}.");
            Assert.IsFalse(await ServeProcess.CanConnectAsync(external, foreignPort), $"something listens on {external}:{q}.");
        }

        Stop(serve);
    }

    private static IPAddress? NonLoopbackIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
}
