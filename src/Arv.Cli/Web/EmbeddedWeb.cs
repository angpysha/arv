using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Web;

/// <summary>
/// The web UI build (<c>web/dist</c>) embedded into the binary at publish time
/// (FR-026..FR-028, contracts/extension-points.md §5). Spec 003 serves <see cref="Files"/>.
/// </summary>
public static class EmbeddedWeb
{
    private const string Root = "webroot";
    private const string ManifestResource = "Microsoft.Extensions.FileProviders.Embedded.Manifest.xml";

    /// <summary>True when the build embedded a web UI (it is absent with <c>-p:ArvSkipWeb=true</c> and no prior build).</summary>
    public static bool IsAvailable { get; } =
        typeof(EmbeddedWeb).Assembly.GetManifestResourceInfo(ManifestResource) is not null;

    public static IFileProvider Files { get; } =
        IsAvailable ? new ManifestEmbeddedFileProvider(typeof(EmbeddedWeb).Assembly, Root) : new NullFileProvider();

    /// <summary>Reads an embedded file by its path relative to <c>web/dist</c>, using <c>/</c> separators.</summary>
    public static bool TryRead(string relativePath, out byte[] content)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var file = Files.GetFileInfo(relativePath);
        if (!file.Exists || file.IsDirectory)
        {
            content = [];
            return false;
        }

        using var stream = file.CreateReadStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        content = buffer.ToArray();
        return true;
    }

    /// <summary>All embedded file paths relative to <c>web/dist</c>, with <c>/</c> separators, sorted ordinally.</summary>
    public static IReadOnlyList<string> List()
    {
        var result = new List<string>();
        Collect("/", result);
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static void Collect(string directory, List<string> result)
    {
        foreach (var entry in Files.GetDirectoryContents(directory))
        {
            var path = directory == "/" ? entry.Name : directory + "/" + entry.Name;
            if (entry.IsDirectory)
            {
                Collect(path, result);
            }
            else
            {
                result.Add(path);
            }
        }
    }
}
