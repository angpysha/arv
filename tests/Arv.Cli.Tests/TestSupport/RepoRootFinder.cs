using System.Runtime.CompilerServices;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>Locates the repository root by walking up to <c>Arv.slnx</c> (R-BUILD-6).</summary>
internal static class RepoRootFinder
{
    public static string Find() => FindFrom(AppContext.BaseDirectory) ?? FindFrom(SourceDirectory()) ??
        throw new InvalidOperationException(
            $"Arv.slnx not found above '{AppContext.BaseDirectory}' or '{SourceDirectory()}'.");

    // Test binaries may be built into an artifacts directory outside the repository (--artifacts-path);
    // the compile-time path of this source file is always inside it.
    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path) ?? path;

    private static string? FindFrom(string start)
    {
        if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
        {
            return null;
        }

        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Arv.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}
