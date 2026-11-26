using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Arv.Core.Lessons;

/// <summary>
/// The <c>.arv/lessons/</c> directory of a work tree (specs/007-lessons/contracts/lesson-file.md): lists and
/// reads lesson files, and replaces one atomically (research R-ATOMIC-1). Reading never creates the directory.
/// </summary>
public sealed class LessonDirectory
{
    private const string Extension = ".md";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <param name="repoRoot">Absolute native path of the work tree root (<see cref="RepoInfo.Root"/>).</param>
    public LessonDirectory(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        Path = System.IO.Path.Combine(repoRoot, ".arv", "lessons");
    }

    /// <summary>Absolute native path of <c>.arv/lessons</c>.</summary>
    public string Path { get; }

    /// <summary>Path of a lesson relative to the work tree root, with <c>/</c> on every OS.</summary>
    public static string RelativePath(string id) => ".arv/lessons/" + id + Extension;

    /// <summary>Ids of every <c>*.md</c> file at the top level, whether or not it parses (for uniqueness checks).</summary>
    public IReadOnlyList<string> ExistingNames()
    {
        if (!Directory.Exists(Path))
        {
            return [];
        }

        var names = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path, "*" + Extension, SearchOption.TopDirectoryOnly))
        {
            var name = System.IO.Path.GetFileName(file);
            if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(name[..^Extension.Length]);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>
    /// Every readable lesson by count descending, then id ordinally; files that do not parse, or whose name is
    /// not a valid lesson id, are listed in <see cref="LessonCatalog.Skipped"/> by relative path.
    /// </summary>
    public LessonCatalog List()
    {
        var lessons = new List<Lesson>();
        var skipped = new List<string>();
        foreach (var name in ExistingNames())
        {
            if (!LessonId.IsValid(name))
            {
                skipped.Add(".arv/lessons/" + name + Extension);
                continue;
            }

            if (TryRead(name, out var lesson, out _))
            {
                lessons.Add(lesson);
            }
            else
            {
                skipped.Add(RelativePath(name));
            }
        }

        lessons.Sort(static (a, b) =>
        {
            var byCount = b.Count.CompareTo(a.Count);
            return byCount != 0 ? byCount : string.CompareOrdinal(a.Id, b.Id);
        });
        return new LessonCatalog(lessons, skipped);
    }

    /// <summary>Whether a file for <paramref name="id"/> exists (case-insensitively, as on macOS and Windows).</summary>
    public bool Exists(string id) =>
        ExistingNames().Any(n => string.Equals(n, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads and parses lesson <paramref name="id"/>; false with a reason when it is missing or does not parse.</summary>
    public bool TryRead(string id, [NotNullWhen(true)] out Lesson? lesson, [NotNullWhen(false)] out string? error)
    {
        lesson = null;
        if (!TryReadModel(id, out var model, out error))
        {
            return false;
        }

        lesson = new Lesson(
            id, model.Title, model.Count, model.Created, model.Updated, model.Body, model.Occurrences, RelativePath(id));
        return true;
    }

    /// <summary>Reads the file model of lesson <paramref name="id"/>; <paramref name="error"/> is <c>not found</c> or the parse reason.</summary>
    public bool TryReadModel(string id, [NotNullWhen(true)] out LessonFileModel? model, [NotNullWhen(false)] out string? error)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        model = null;
        var file = FindFile(id);
        if (file is null)
        {
            error = "not found";
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(file, Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            error = ex is DecoderFallbackException ? "not valid UTF-8" : ex.Message;
            return false;
        }

        return LessonFile.TryParse(text, out model, out error);
    }

    /// <summary>
    /// Replaces (or creates) the file of lesson <paramref name="id"/> with <paramref name="text"/> atomically:
    /// a temporary file in the same directory, then a move over the target. Creates the directory if needed.
    /// The temporary file is removed when anything fails.
    /// </summary>
    public void WriteAtomic(string id, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(text);
        if (!LessonId.IsValid(id))
        {
            throw new ArgumentException($"invalid lesson id '{id}'.", nameof(id));
        }

        Directory.CreateDirectory(Path);

        // Keep the spelling of an existing file (the file systems of macOS and Windows ignore case).
        var target = FindFile(id) ?? System.IO.Path.Combine(Path, id + Extension);
        var temp = System.IO.Path.Combine(
            Path, "." + id + Extension + "." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..12] + ".tmp");
        try
        {
            File.WriteAllText(temp, text, Utf8NoBom);
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private string? FindFile(string id)
    {
        if (!Directory.Exists(Path))
        {
            return null;
        }

        foreach (var file in Directory.EnumerateFiles(Path, "*" + Extension, SearchOption.TopDirectoryOnly))
        {
            var name = System.IO.Path.GetFileName(file);
            if (name.Length == id.Length + Extension.Length
                && name.StartsWith(id, StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        return null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a stray temporary file is ignored by List (it starts with '.' and ends with .tmp).
        }
    }
}
