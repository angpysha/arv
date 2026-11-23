using System.Text;
using Arv.Core;

namespace Arv.Cli.Init;

/// <summary>What <c>arv init</c> did to one file (data-model.md, contracts/cli.md "arv init").</summary>
public enum InstallAction
{
    Created,
    Updated,
    Unchanged,
}

/// <summary>
/// One installed file. <paramref name="File"/> is relative to the work tree root with <c>/</c>
/// separators, or an absolute native path when the file lies outside the work tree (for example a
/// <c>core.hooksPath</c> pointing elsewhere).
/// </summary>
public sealed record InstallResult(string File, InstallAction Action);

/// <summary>File helpers shared by the installers: display paths, UTF-8 (BOM kept), newline style, write-if-changed.</summary>
internal static class InstallFiles
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>An existing file's text (without BOM) and whether it had a BOM.</summary>
    internal sealed record ExistingFile(byte[] Bytes, string Text, bool HasBom)
    {
        /// <summary><c>\r\n</c> if the file uses it anywhere, else <c>\n</c> (R-INIT-1).</summary>
        public string Newline => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    /// <summary>Native absolute path of <paramref name="relativePath"/> (<c>/</c>-separated) under <paramref name="root"/>.</summary>
    internal static string FullPath(string root, string relativePath) =>
        Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Relative to <paramref name="root"/> with <c>/</c>, or the absolute native path when outside it.</summary>
    internal static string DisplayPath(string root, string fullPath)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(fullPath));
        if (Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith("../", StringComparison.Ordinal))
        {
            return Path.GetFullPath(fullPath);
        }

        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>Reads the file, or returns <see langword="null"/> when it does not exist.</summary>
    internal static ExistingFile? Read(string fullPath, string display)
    {
        if (!File.Exists(fullPath))
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(fullPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArvException($"cannot read '{display}': {TrimPeriod(e.Message)}.", e);
        }

        var hasBom = bytes.AsSpan().StartsWith(Bom);
        var text = Utf8.GetString(hasBom ? bytes.AsSpan(Bom.Length) : bytes);
        return new ExistingFile(bytes, text, hasBom);
    }

    /// <summary>UTF-8 bytes of <paramref name="text"/>, with a BOM when <paramref name="bom"/>.</summary>
    internal static byte[] Encode(string text, bool bom)
    {
        var body = Utf8.GetBytes(text);
        return bom ? [.. Bom, .. body] : body;
    }

    /// <summary>Writes <paramref name="bytes"/> unless they equal the existing content; creates parent directories.</summary>
    internal static InstallResult WriteIfChanged(string fullPath, string display, ExistingFile? existing, byte[] bytes)
    {
        if (existing is not null && existing.Bytes.AsSpan().SequenceEqual(bytes))
        {
            return new InstallResult(display, InstallAction.Unchanged);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllBytes(fullPath, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArvException($"cannot write '{display}': {TrimPeriod(e.Message)}.", e);
        }

        return new InstallResult(display, existing is null ? InstallAction.Created : InstallAction.Updated);
    }

    /// <summary>Converts <c>\n</c> line ends (and stray <c>\r\n</c>) of <paramref name="text"/> to <paramref name="newline"/>.</summary>
    internal static string WithNewline(string text, string newline)
    {
        var lf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return newline == "\n" ? lf : lf.Replace("\n", newline, StringComparison.Ordinal);
    }

    internal static string TrimPeriod(string message) => message.Trim().TrimEnd('.');
}
