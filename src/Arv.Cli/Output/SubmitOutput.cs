using System.Globalization;
using Arv.Core.Reviews;

namespace Arv.Cli.Output;

/// <summary>stdout of <c>arv submit</c> in its three forms (contracts/cli.md "arv submit", FR-034, FR-035a).</summary>
public static class SubmitOutput
{
    /// <summary>The <c>next</c> hint: unchanged → "No changes since round n…", otherwise wait for the verdict.</summary>
    public static string Next(SubmitResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Unchanged ? NextHints.Unchanged(result.Round) : NextHints.Pending(result.Review.Format());
    }

    /// <summary>TOON; <c>unchanged</c> appears only when true.</summary>
    public static string Toon(SubmitResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var writer = new ToonWriter()
            .Field("review", result.Review.Format())
            .Field("round", result.Round)
            .Field("files", result.FilesChanged);
        if (result.Unchanged)
        {
            writer.Field("unchanged", true);
        }

        return writer.Field("next", Next(result)).ToString();
    }

    /// <summary>JSON; <c>unchanged</c> is always present.</summary>
    public static string Json(SubmitResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonOutput.Render(w =>
        {
            w.WriteString("review", result.Review.Format());
            w.WriteNumber("round", result.Round);
            w.WriteNumber("files", result.FilesChanged);
            w.WriteBoolean("unchanged", result.Unchanged);
            w.WriteString("next", Next(result));
        });
    }

    /// <summary>Short human text for a terminal; <paramref name="targetBranch"/> is the review's target name.</summary>
    public static string Human(SubmitResult result, string targetBranch)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(targetBranch);

        var review = result.Review.Format();
        var round = result.Round.ToString(CultureInfo.InvariantCulture);
        var first = result.Unchanged
            ? $"No changes since round {round} of {review}."
            : $"Submitted {review} round {round}: {Files(result.FilesChanged)} changed against {targetBranch}.";
        return first + "\nNext: " + Next(result) + "\n";
    }

    private static string Files(int count) =>
        count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " file" : " files");
}
