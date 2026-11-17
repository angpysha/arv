using System.Net;
using System.Text;
using System.Text.Json;
using Arv.Cli.Daemon;
using Arv.Core.Reviews;
using Arv.TestSupport;
using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>An HTTP response read fully: status, headers, body text and (when JSON) the parsed body.</summary>
internal sealed class ApiResponse : IDisposable
{
    public ApiResponse(HttpResponseMessage message, string body)
    {
        Message = message;
        Body = body;
        if (body.Length > 0 && (message.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.Ordinal) ?? false))
        {
            Json = JsonDocument.Parse(body);
        }
    }

    public HttpResponseMessage Message { get; }

    public HttpStatusCode Status => Message.StatusCode;

    public string Body { get; }

    public JsonDocument? Json { get; }

    public JsonElement Root => Json?.RootElement ?? throw new InvalidOperationException("response is not JSON: " + Body);

    /// <summary><c>error.code</c> of an error body.</summary>
    public string? ErrorCode => Root.GetProperty("error").GetProperty("code").GetString();

    public void Dispose()
    {
        Json?.Dispose();
        Message.Dispose();
    }
}

/// <summary>
/// An in-process daemon on 127.0.0.1 with a system-chosen port over a <see cref="TempGitRepo"/> (research
/// R-TEST-1). By default the repository has a commit on <c>main</c>, a <c>feature</c> branch and one
/// submitted review <c>r_1</c> (round 1 adds <c>a.txt</c> with lines a, b, c).
/// </summary>
internal sealed class TestDaemon : IAsyncDisposable
{
    private TestDaemon(TempGitRepo repo, OpenedService opened, RunningDaemon daemon)
    {
        Repo = repo;
        Opened = opened;
        Daemon = daemon;
        Client = new HttpClient { BaseAddress = new Uri(daemon.Url), Timeout = TimeSpan.FromSeconds(30) };
    }

    public TempGitRepo Repo { get; }

    public OpenedService Opened { get; }

    public ReviewService Service => Opened.Service;

    public RunningDaemon Daemon { get; }

    public HttpClient Client { get; }

    public int Port => Daemon.Port;

    /// <param name="submitFirstRound">Create the default review <c>r_1</c>.</param>
    /// <param name="webFiles">Static files to serve instead of the embedded UI.</param>
    /// <param name="pingInterval">Event stream ping interval (default 15 s).</param>
    /// <param name="prepare">Extra repository setup before the daemon starts (after the default setup).</param>
    public static async Task<TestDaemon> StartAsync(
        bool submitFirstRound = true,
        IFileProvider? webFiles = null,
        TimeSpan? pingInterval = null,
        Action<TempGitRepo>? prepare = null)
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        OpenedService? opened = null;
        try
        {
            repo.SwitchNewBranch("feature");
            if (submitFirstRound)
            {
                repo.WriteFile("a.txt", "a\nb\nc\n");
            }

            prepare?.Invoke(repo);
            opened = new OpenedService(repo);
            if (submitFirstRound)
            {
                opened.Service.Submit("first", target: null);
            }

            var options = new DaemonOptions
            {
                Repo = opened.Info,
                Store = opened.Store,
                Git = opened.Git,
                Port = 0,
                WebFiles = webFiles ?? new NullFileProvider(),
                PingInterval = pingInterval ?? TimeSpan.FromSeconds(15),
            };
            var daemon = await DaemonHost.StartAsync(options).ConfigureAwait(false);
            return new TestDaemon(repo, opened, daemon);
        }
        catch
        {
            opened?.Dispose();
            repo.Dispose();
            throw;
        }
    }

    public Task<ApiResponse> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public Task<ApiResponse> PostJsonAsync(string path, string json) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent(json) });

    public Task<ApiResponse> PatchJsonAsync(string path, string json) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Patch, path) { Content = JsonContent(json) });

    public async Task<ApiResponse> SendAsync(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using (request)
        {
            var response = await Client.SendAsync(request).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return new ApiResponse(response, body);
        }
    }

    /// <summary>Opens <c>/api/events</c> and waits for the <c>ready</c> event.</summary>
    public Task<SseReader> OpenEventsAsync() => SseReader.OpenAsync(Client, "/api/events", TimeSpan.FromSeconds(10));

    public static StringContent JsonContent(string json) => new(json, Encoding.UTF8, "application/json");

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Daemon.DisposeAsync().ConfigureAwait(false);
        Opened.Dispose();
        Repo.Dispose();
    }
}

/// <summary>One server-sent event frame: an event (name + data) or a comment line.</summary>
internal sealed record SseFrame(string? Event, string? Data, string? Comment, string? Retry);

/// <summary>Reads <c>text/event-stream</c> frame by frame with timeouts.</summary>
internal sealed class SseReader : IAsyncDisposable
{
    private readonly HttpResponseMessage response;
    private readonly StreamReader reader;

    private SseReader(HttpResponseMessage response, StreamReader reader)
    {
        this.response = response;
        this.reader = reader;
    }

    public HttpResponseMessage Response => response;

    /// <summary>Frames read before <c>ready</c> (the <c>retry</c> frame).</summary>
    public List<SseFrame> Preamble { get; } = [];

    public static async Task<SseReader> OpenAsync(HttpClient client, string path, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var cts = new CancellationTokenSource(timeout);
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        var sse = new SseReader(response, new StreamReader(stream, Encoding.UTF8));
        while (true)
        {
            var frame = await sse.NextFrameAsync(timeout).ConfigureAwait(false)
                ?? throw new InvalidOperationException("event stream ended before 'ready'.");
            if (string.Equals(frame.Event, "ready", StringComparison.Ordinal))
            {
                return sse;
            }

            sse.Preamble.Add(frame);
        }
    }

    /// <summary>The next event (comments skipped); throws <see cref="TimeoutException"/> after <paramref name="timeout"/>.</summary>
    public async Task<SseFrame> NextEventAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException("no event within " + timeout);
            }

            var frame = await NextFrameAsync(left).ConfigureAwait(false)
                ?? throw new InvalidOperationException("event stream ended.");
            if (frame.Event is not null)
            {
                return frame;
            }
        }
    }

    /// <summary>The next frame including comments; null at end of stream; <see cref="TimeoutException"/> on timeout.</summary>
    public async Task<SseFrame?> NextFrameAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        string? evt = null, comment = null, retry = null;
        StringBuilder? data = null;
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    return null;
                }

                if (line.Length == 0)
                {
                    if (evt is null && data is null && comment is null && retry is null)
                    {
                        continue;
                    }

                    return new SseFrame(evt, data?.ToString(), comment, retry);
                }

                if (line[0] == ':')
                {
                    comment = line[1..].TrimStart();
                }
                else if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    evt = line["event:".Length..].TrimStart();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    data ??= new StringBuilder();
                    if (data.Length > 0)
                    {
                        data.Append('\n');
                    }

                    data.Append(line["data:".Length..].TrimStart());
                }
                else if (line.StartsWith("retry:", StringComparison.Ordinal))
                {
                    retry = line["retry:".Length..].TrimStart();
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            throw new TimeoutException("no frame within " + timeout);
        }
    }

    public ValueTask DisposeAsync()
    {
        reader.Dispose();
        response.Dispose();
        return ValueTask.CompletedTask;
    }
}
