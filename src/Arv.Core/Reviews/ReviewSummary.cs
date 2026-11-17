namespace Arv.Core.Reviews;

/// <summary>
/// A review for the review list (contracts/core-api-additions.md §1): the review, its round with
/// the highest number and the count of its threads with status <c>open</c>.
/// </summary>
public sealed record ReviewSummary(Review Review, Round LatestRound, int OpenThreads);
