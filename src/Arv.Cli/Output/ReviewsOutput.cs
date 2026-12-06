using Arv.Core.Reviews;

namespace Arv.Cli.Output;

/// <summary>
/// Output of the MCP tool <c>reviews</c> (specs/010-mcp/contracts/mcp.md "<c>reviews</c>"): every review in
/// <see cref="ReviewService.List"/> order with branch, target, status, latest round, its verdict and the number
/// of open threads.
/// </summary>
internal static class ReviewsOutput
{
    /// <summary><c>next</c> when there is at least one review.</summary>
    public const string NextShow = "Run arv show <review> to see a review's verdict and open threads.";

    /// <summary><c>next</c> when there are no reviews.</summary>
    public const string NextEmpty = "No reviews yet. Run arv submit -m <summary> to start one.";

    private static readonly string[] Fields = ["id", "branch", "target", "status", "round", "verdict", "open"];

    public static string Next(IReadOnlyList<ReviewSummary> reviews)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        return reviews.Count == 0 ? NextEmpty : NextShow;
    }

    /// <summary>TOON: a <c>reviews</c> table (<c>reviews: []</c> when empty) and <c>next</c>.</summary>
    public static string Toon(IReadOnlyList<ReviewSummary> reviews)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        var rows = new List<IReadOnlyList<ToonCell>>(reviews.Count);
        foreach (var s in reviews)
        {
            rows.Add(
            [
                s.Review.Id.Format(),
                s.Review.Branch,
                s.Review.TargetBranch,
                s.Review.Status.ToDbString(),
                s.LatestRound.Number,
                s.LatestRound.Verdict.ToDbString(),
                s.OpenThreads,
            ]);
        }

        return new ToonWriter()
            .Table("reviews", Fields, rows)
            .Field("next", Next(reviews))
            .ToString();
    }

    /// <summary>JSON: <c>reviews</c> is an array of objects (possibly empty), then <c>next</c>.</summary>
    public static string Json(IReadOnlyList<ReviewSummary> reviews)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        return JsonOutput.Render(w =>
        {
            w.WriteStartArray("reviews");
            foreach (var s in reviews)
            {
                w.WriteStartObject();
                w.WriteString("id", s.Review.Id.Format());
                w.WriteString("branch", s.Review.Branch);
                w.WriteString("target", s.Review.TargetBranch);
                w.WriteString("status", s.Review.Status.ToDbString());
                w.WriteNumber("round", s.LatestRound.Number);
                w.WriteString("verdict", s.LatestRound.Verdict.ToDbString());
                w.WriteNumber("open", s.OpenThreads);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteString("next", Next(reviews));
        });
    }
}
