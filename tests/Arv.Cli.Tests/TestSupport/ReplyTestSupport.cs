using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>Shared setup for the <c>arv reply</c> tests (005 contracts/cli.md "arv reply").</summary>
internal static class ReplyTestSupport
{
    private const string Ts = "2026-01-02T03:04:05.678Z";

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, with one changed file.</summary>
    public static TempGitRepo FeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        return repo;
    }

    /// <summary>Submits the work tree in-process (same store the apphost opens later).</summary>
    public static ReviewId Submit(TempGitRepo repo, string summary)
    {
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        using var store = ArvStore.Open(info);
        return new ReviewService(info, store, git).Submit(summary, null).Review;
    }

    private static ArvStore OpenStore(TempGitRepo repo)
    {
        var git = new Git(environment: repo.GitEnvironment);
        return ArvStore.Open(RepoLocator.Locate(repo.Root, git));
    }

    private static void Bind(Microsoft.Data.Sqlite.SqliteCommand command, object[] parameters)
    {
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.AddWithValue("$p" + i.ToString(CultureInfo.InvariantCulture), parameters[i]);
        }
    }

    /// <summary>Runs SQL with positional parameters <c>$p0</c>, <c>$p1</c>, ….</summary>
    public static void Exec(TempGitRepo repo, string sql, params object[] parameters)
    {
        using var store = OpenStore(repo);
        using var connection = store.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Bind(command, parameters);
        command.ExecuteNonQuery();
    }

    /// <summary>Rows of a query, each row's columns joined with '|' (NULL as <c>null</c>).</summary>
    public static string[] Query(TempGitRepo repo, string sql, params object[] parameters)
    {
        using var store = OpenStore(repo);
        using var connection = store.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Bind(command, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            var cells = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                cells[i] = reader.IsDBNull(i) ? "null" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!;
            }

            rows.Add(string.Join('|', cells));
        }

        return rows.ToArray();
    }

    /// <summary>Inserts a thread on round 1 of <paramref name="review"/> with its first (human) comment.</summary>
    public static void Thread(TempGitRepo repo, long review, long id, string status, string body = "Fix this")
    {
        Exec(
            repo,
            "INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, status) "
            + "VALUES ($p0, $p1, (SELECT id FROM round WHERE review_id = $p1 AND number = 1), 'a.txt', 'new', 1, 1, 'blocking', $p2)",
            id, review, status);
        Exec(
            repo,
            "INSERT INTO comment (thread_id, round_id, author, body, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = $p1 AND number = 1), 'human', $p2, $p3)",
            id, review, body, Ts);
    }

    /// <summary>A snapshot of everything <c>reply</c> may change: every comment and every thread status.</summary>
    public static string[] DbState(TempGitRepo repo) =>
        Query(repo, "SELECT 'c', id, thread_id, round_id, author, body, created_at FROM comment "
            + "UNION ALL SELECT 't', id, status, NULL, NULL, NULL, NULL FROM thread ORDER BY 1, 2");

    public static ProcessResult Arv(TempGitRepo repo, params string[] args) =>
        ArvProcess.RunExecutable(
            ArvProcess.ApphostPath,
            repo.Root,
            args,
            repo.GitEnvironment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal),
            ArvProcess.DefaultTimeout);
}
