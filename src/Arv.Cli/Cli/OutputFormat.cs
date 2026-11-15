namespace Arv.Cli.Cli;

/// <summary>Output format of a command: explicit <c>--format</c>, otherwise derived from whether stdout is a terminal.</summary>
public enum OutputFormat
{
    /// <summary>Human-readable text (stdout is a terminal and no <c>--format</c>).</summary>
    Human,

    /// <summary>TOON (default when stdout is redirected).</summary>
    Toon,

    /// <summary>JSON.</summary>
    Json,
}
