namespace Arv.Concurrency.Tests;

/// <summary>
/// Concurrency tests are not unit tests: they race threads and processes, so their outcome does not repeat.
/// They run only with <c>ARV_CONCURRENCY_TEST=1</c> (<c>ARV_CONCURRENCY_TEST=1 dotnet test tests/Arv.Concurrency.Tests</c>);
/// otherwise every test is Inconclusive, so a plain <c>dotnet test</c> and CI stay unit-only.
/// </summary>
internal static class ConcurrencyGate
{
    public const string Variable = "ARV_CONCURRENCY_TEST";

    public static void Require()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal))
        {
            Assert.Inconclusive($"Set {Variable}=1 to run the concurrency tests (tests/Arv.Concurrency.Tests).");
        }
    }
}
