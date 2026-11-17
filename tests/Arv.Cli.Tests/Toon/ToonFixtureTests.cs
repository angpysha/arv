using System.Globalization;
using System.Text;
using System.Text.Json;
using Arv.Cli.Output.Toon;

namespace Arv.Cli.Tests.Toon;

/// <summary>
/// Runs the official TOON v4.4 encode fixtures (vendored in <c>Toon/Fixtures</c>, see its README)
/// against <see cref="ToonEncoder"/>. Every case is named <c>file#index (name)</c>.
/// </summary>
[TestClass]
public sealed class ToonFixtureTests
{
    private const int ExpectedFiles = 9;
    private const int ExpectedCases = 160;
    private static readonly Version SupportedSpec = new(4, 4);

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Toon", "Fixtures");

    [TestMethod]
    public void AllEncodeFixturesPass()
    {
        var files = Directory.GetFiles(FixtureDir, "*.json");
        Array.Sort(files, StringComparer.Ordinal);
        Assert.AreEqual(ExpectedFiles, files.Length, "Fixture files missing from " + FixtureDir);

        var total = 0;
        var passed = 0;
        var skipped = new List<string>();
        var failures = new List<string>();
        foreach (var path in files)
        {
            var file = Path.GetFileName(path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var index = 0;
            foreach (var test in doc.RootElement.GetProperty("tests").EnumerateArray())
            {
                var id = file + "#" + index.ToString(CultureInfo.InvariantCulture)
                    + " (" + test.GetProperty("name").GetString() + ")";
                index++;
                total++;

                if (test.TryGetProperty("minSpecVersion", out var min)
                    && Version.Parse(min.GetString()!) > SupportedSpec)
                {
                    skipped.Add(id + ": requires spec " + min.GetString());
                    continue;
                }

                var expected = test.GetProperty("expected").GetString()!;
                try
                {
                    var actual = ToonEncoder.Encode(ToValue(test.GetProperty("input")), Options(test));
                    if (string.Equals(expected, actual, StringComparison.Ordinal))
                    {
                        passed++;
                    }
                    else
                    {
                        failures.Add(id + "\n  expected: " + Visible(expected) + "\n  actual:   " + Visible(actual));
                    }
                }
                catch (ArgumentException ex)
                {
                    failures.Add(id + "\n  threw: " + ex.Message);
                }
            }
        }

        Assert.AreEqual(
            0,
            failures.Count,
            failures.Count.ToString(CultureInfo.InvariantCulture) + " fixture(s) failed:\n" + string.Join("\n", failures));
        Assert.AreEqual(0, skipped.Count, "Skipped:\n" + string.Join("\n", skipped));
        Assert.AreEqual(ExpectedCases, total);
        Assert.AreEqual(ExpectedCases, passed);
    }

    private static ToonOptions? Options(JsonElement test)
    {
        if (!test.TryGetProperty("options", out var options))
        {
            return null;
        }

        var result = new ToonOptions();
        foreach (var option in options.EnumerateObject())
        {
            result = option.Name switch
            {
                "delimiter" => result with { Delimiter = SingleChar(option.Value.GetString()!) },
                "indentSize" => result with { IndentSize = option.Value.GetInt32() },
                _ => throw new InvalidOperationException("Unsupported fixture option '" + option.Name + "'."),
            };
        }

        return result;
    }

    private static char SingleChar(string s) =>
        s.Length == 1 ? s[0] : throw new InvalidOperationException("Unsupported delimiter '" + s + "'.");

    /// <summary>JSON → model: integers that fit in <c>long</c> stay integers, other numbers become doubles.</summary>
    private static ToonValue ToValue(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Null:
                return ToonValue.Null;
            case JsonValueKind.True:
                return ToonValue.From(true);
            case JsonValueKind.False:
                return ToonValue.From(false);
            case JsonValueKind.String:
                return ToonValue.From(e.GetString()!);
            case JsonValueKind.Number:
                return e.TryGetInt64(out var l) ? ToonValue.From(l) : ToonValue.From(e.GetDouble());
            case JsonValueKind.Array:
                var array = new ToonArray();
                foreach (var item in e.EnumerateArray())
                {
                    array.Add(ToValue(item));
                }

                return array;
            case JsonValueKind.Object:
                var obj = new ToonObject();
                foreach (var property in e.EnumerateObject())
                {
                    obj.Add(property.Name, ToValue(property.Value));
                }

                return obj;
            default:
                throw new InvalidOperationException("Unexpected JSON value kind " + e.ValueKind + ".");
        }
    }

    private static string Visible(string s) =>
        "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal) + "\"";
}
