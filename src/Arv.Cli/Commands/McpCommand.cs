using Arv.Cli.Cli;
using Arv.Cli.Mcp;
using Arv.Core;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv mcp</c> (contracts/mcp.md, spec 010): an MCP server on stdio whose tools run the same commands as the
/// CLI. Returns 0 when stdin closes. Never touches <see cref="CommandContext.Repo"/> or
/// <see cref="CommandContext.Store"/> itself: each tool call resolves them like a separate CLI process.
/// </summary>
public sealed class McpCommand : ICommand
{
    private const string Usage =
        "Usage: arv mcp\n"
        + "\n"
        + "Runs an MCP server on stdio for coding agents. Tools: submit, show, wait, reply, gate, reviews.\n"
        + "Each tool returns exactly what the matching arv command prints (TOON; JSON with arv --format json mcp).\n"
        + "The server exits when stdin closes.\n";

    private static readonly string[] Flags = ["--help", "-h"];

    private readonly Func<Stream> openInput;
    private readonly Func<Stream> openOutput;

    public McpCommand()
        : this(Console.OpenStandardInput, Console.OpenStandardOutput)
    {
    }

    /// <summary>For tests: the server's input and output instead of the process's stdin and stdout.</summary>
    internal McpCommand(Func<Stream> openInput, Func<Stream> openOutput)
    {
        this.openInput = openInput;
        this.openOutput = openOutput;
    }

    public string Name => "mcp";

    public string Summary => "Run an MCP server on stdio for coding agents";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var args = ArgReader.Parse(Name, ctx.Args, Flags, []);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Positionals.Count > 0)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[0]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        // Raw streams: the protocol is written as UTF-8 bytes without a BOM, never through ctx.Out.
        using var input = openInput();
        using var output = openOutput();
        var server = new McpServer(input, output, ctx.Format, ctx.WorkingDirectory, Environment.GetEnvironmentVariable);
        return server.Run();
    }
}
