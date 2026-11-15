using Arv.Cli.Cli;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>A test command whose behaviour is supplied as a delegate.</summary>
internal sealed class StubCommand : ICommand
{
    private readonly Func<CommandContext, int> _run;

    public StubCommand(string name, string summary, Func<CommandContext, int>? run = null)
    {
        Name = name;
        Summary = summary;
        _run = run ?? (_ => 0);
    }

    public string Name { get; }

    public string Summary { get; }

    public CommandContext? LastContext { get; private set; }

    public int Run(CommandContext ctx)
    {
        LastContext = ctx;
        return _run(ctx);
    }
}
