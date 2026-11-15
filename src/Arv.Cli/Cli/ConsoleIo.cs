using System.Text;

namespace Arv.Cli.Cli;

/// <summary>Process I/O seen by the dispatcher; replaced by in-memory writers in tests.</summary>
public sealed class ConsoleIo
{
    private readonly Func<string, string?> _getEnvironmentVariable;

    public ConsoleIo(
        TextWriter @out,
        TextWriter err,
        string workingDirectory,
        Func<string, string?> getEnvironmentVariable,
        bool stdoutIsRedirected)
    {
        Out = @out;
        Err = err;
        WorkingDirectory = workingDirectory;
        _getEnvironmentVariable = getEnvironmentVariable;
        StdoutIsRedirected = stdoutIsRedirected;
    }

    public TextWriter Out { get; }

    public TextWriter Err { get; }

    public string WorkingDirectory { get; }

    public bool StdoutIsRedirected { get; }

    public string? GetEnvironmentVariable(string name) => _getEnvironmentVariable(name);

    /// <summary>
    /// The real process console. Output is always UTF-8 without BOM (the Windows console code page is
    /// not used, and <see cref="Console.OutputEncoding"/> is left untouched so the parent console is unaffected).
    /// </summary>
    public static ConsoleIo FromSystemConsole() => new(
        Utf8Writer(Console.OpenStandardOutput()),
        Utf8Writer(Console.OpenStandardError()),
        Environment.CurrentDirectory,
        Environment.GetEnvironmentVariable,
        Console.IsOutputRedirected);

    private static StreamWriter Utf8Writer(Stream stream) =>
        new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
}
