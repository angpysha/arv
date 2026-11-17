namespace Arv.Cli.Output.Toon;

/// <summary>
/// Encoder options (TOON spec v4.4 §13): spaces per indentation level (≥ 1) and the document
/// delimiter (<c>','</c>, <c>'\t'</c> or <c>'|'</c>). Invalid values are rejected by
/// <see cref="ToonEncoder.Encode"/> with <see cref="ArgumentException"/>.
/// </summary>
public sealed record ToonOptions(int IndentSize = 2, char Delimiter = ',')
{
    /// <summary>The defaults: two spaces, comma.</summary>
    public static ToonOptions Default { get; } = new();
}
