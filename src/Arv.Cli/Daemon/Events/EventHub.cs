using Microsoft.Extensions.DependencyInjection;

namespace Arv.Cli.Daemon.Events;

/// <summary>Polls the store for changes and fans frames out to subscribers (task T018).</summary>
internal sealed class EventHub
{
    public static void Register(IServiceCollection services, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
    }
}
