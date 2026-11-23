using System.Text;
using Arv.Cli.Init;

namespace Arv.Cli.Output;

/// <summary>stdout of <c>arv init</c> in its three forms (contracts/cli.md "arv init").</summary>
public static class InitOutput
{
    public const string NotOnPathWarning =
        "arv is not on PATH; agent hooks call arv from PATH and will not block without it.";

    public const string Next =
        "Restart agent sessions and trust this folder in Copilot (it loads repository hooks only in trusted folders), then run arv submit -m <summary>.";

    private const int ActionWidth = 9;

    private static readonly string[] FileFields = ["file", "action"];
    private static readonly string[] WarningFields = ["message"];

    /// <summary>Lowercase action name: <c>created</c>, <c>updated</c> or <c>unchanged</c>.</summary>
    public static string ActionName(InstallAction action) => action switch
    {
        InstallAction.Created => "created",
        InstallAction.Updated => "updated",
        InstallAction.Unchanged => "unchanged",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    public static string Toon(IReadOnlyList<InstallResult> files, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(warnings);
        var fileRows = new List<IReadOnlyList<ToonCell>>(files.Count);
        foreach (var file in files)
        {
            fileRows.Add([file.File, ActionName(file.Action)]);
        }

        var warningRows = new List<IReadOnlyList<ToonCell>>(warnings.Count);
        foreach (var warning in warnings)
        {
            warningRows.Add([warning]);
        }

        return new ToonWriter()
            .Field("init", "ok")
            .Table("files", FileFields, fileRows)
            .Table("warnings", WarningFields, warningRows)
            .Field("next", Next)
            .ToString();
    }

    public static string Json(IReadOnlyList<InstallResult> files, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(warnings);
        return JsonOutput.Render(w =>
        {
            w.WriteString("init", "ok");
            w.WriteStartArray("files");
            foreach (var file in files)
            {
                w.WriteStartObject();
                w.WriteString("file", file.File);
                w.WriteString("action", ActionName(file.Action));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("warnings");
            foreach (var warning in warnings)
            {
                w.WriteStringValue(warning);
            }

            w.WriteEndArray();
            w.WriteString("next", Next);
        });
    }

    /// <summary>One line per file (<c>&lt;action padded&gt; &lt;file&gt;</c>), then <c>Warning:</c> and <c>Next:</c> lines.</summary>
    public static string Human(IReadOnlyList<InstallResult> files, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(warnings);
        var sb = new StringBuilder();
        foreach (var file in files)
        {
            sb.Append(ActionName(file.Action).PadRight(ActionWidth)).Append(' ').Append(file.File).Append('\n');
        }

        foreach (var warning in warnings)
        {
            sb.Append("Warning: ").Append(warning).Append('\n');
        }

        sb.Append("Next: ").Append(Next).Append('\n');
        return sb.ToString();
    }
}
