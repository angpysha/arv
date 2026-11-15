using System.Reflection;

namespace Arv.Cli.Cli;

/// <summary>Product version for <c>arv --version</c> (R-BUILD-4): <c>0.1.0+&lt;7-char SHA&gt;</c>.</summary>
public static class VersionInfo
{
    private const int ShaLength = 7;

    public static string Current { get; } = Format(
        typeof(VersionInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Trims the build metadata after <c>+</c> (the commit SHA) to seven characters.</summary>
    public static string Format(string? informationalVersion)
    {
        if (string.IsNullOrEmpty(informationalVersion))
        {
            return "0.0.0";
        }

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        if (plus < 0)
        {
            return informationalVersion;
        }

        var metadata = informationalVersion[(plus + 1)..];
        if (metadata.Length == 0)
        {
            return informationalVersion[..plus];
        }

        return metadata.Length <= ShaLength
            ? informationalVersion
            : informationalVersion[..(plus + 1 + ShaLength)];
    }
}
