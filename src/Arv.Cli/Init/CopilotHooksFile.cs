namespace Arv.Cli.Init;

/// <summary>
/// Writes <c>.github/hooks/arv.json</c> (FR-028, R-HOOK-2). The file belongs to arv wholly and is
/// rewritten with the canonical content; an existing file's newline style and BOM are kept.
/// </summary>
public static class CopilotHooksFile
{
    public const string RelativePath = ".github/hooks/arv.json";

    public static InstallResult Install(string workTreeRoot)
    {
        ArgumentNullException.ThrowIfNull(workTreeRoot);
        var fullPath = InstallFiles.FullPath(workTreeRoot, RelativePath);
        var display = InstallFiles.DisplayPath(workTreeRoot, fullPath);
        var existing = InstallFiles.Read(fullPath, display);
        var text = HookTemplates.CopilotHooksJson(existing?.Newline ?? "\n");
        return InstallFiles.WriteIfChanged(fullPath, display, existing, InstallFiles.Encode(text, existing?.HasBom ?? false));
    }
}
