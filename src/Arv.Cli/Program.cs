using Arv.Cli.Cli;
using Arv.Cli.Commands;

return Dispatcher.Run(args, CommandRegistry.All, ConsoleIo.FromSystemConsole());
