using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arv.Cli.Tests.TestSupport;
using Arv.Cli.Web;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T026 (004, FR-003, R-ROUTE-1): a real <c>arv serve</c> serves the embedded UI: every UI address
/// (ui-routes.md) gets the embedded <c>index.html</c>, and every asset it references is absolute
/// (vite <c>base: '/'</c>, so deep links like <c>/reviews/r_1</c> load) and served with a script/style type.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed partial class WebUiServingTests
{
    private static readonly string[] UiRoutes = ["/", "/reviews/r_1", "/reviews/r_1?from=1&to=2", "/reviews/r_1?round=1"];

    [GeneratedRegex("\\b(?:src|href)=\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex AssetReference();

    private static byte[] EmbeddedIndex()
    {
        if (!EmbeddedWeb.IsAvailable || !EmbeddedWeb.TryRead("index.html", out var index))
        {
            Assert.Inconclusive("the web UI is not embedded in this build (-p:ArvSkipWeb=true without a prior web build).");
            return [];
        }

        return index;
    }

    [TestMethod]
    [Timeout(2 * 60 * 1000, CooperativeCancellation = true)]
    public async Task UiRoutes_ServeEmbeddedIndex_AndAssetsAreAbsoluteAndServed()
    {
        var expected = EmbeddedIndex();

        using var repo = new TempGitRepo(withInitialCommit: true);
        var port = ServeProcess.FreePort();
        using var serve = await ServeProcess.StartAsync(repo, json: false, null, "serve", "--port", port.ToString(CultureInfo.InvariantCulture));
        using var http = new HttpClient { BaseAddress = new Uri(serve.Url), Timeout = TimeSpan.FromSeconds(30) };

        foreach (var route in UiRoutes)
        {
            using var response = await http.GetAsync(new Uri(route, UriKind.Relative));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, route);
            Assert.AreEqual("text/html", response.Content.Headers.ContentType?.MediaType, route);
            CollectionAssert.AreEqual(expected, await response.Content.ReadAsByteArrayAsync(), route);
        }

        var html = Encoding.UTF8.GetString(expected);
        var references = AssetReference().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.IsTrue(references.Count >= 2, "expected at least a script and a stylesheet in index.html: " + html);
        Assert.IsTrue(references.Any(r => r.EndsWith(".js", StringComparison.Ordinal)), "no script in index.html");
        Assert.IsTrue(references.Any(r => r.EndsWith(".css", StringComparison.Ordinal)), "no stylesheet in index.html");

        foreach (var reference in references)
        {
            Assert.IsTrue(
                reference.StartsWith('/') && !reference.StartsWith("//", StringComparison.Ordinal),
                $"'{reference}' must be an absolute same-origin path (vite base '/'), or deep links break");

            using var response = await http.GetAsync(new Uri(reference, UriKind.Relative));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, reference);
            var type = response.Content.Headers.ContentType?.MediaType;
            Assert.IsTrue(
                type is "text/javascript" or "application/javascript" or "text/css",
                $"'{reference}' served as '{type}'");

            var path = reference[1..].Split('?', '#')[0];
            Assert.IsTrue(EmbeddedWeb.TryRead(path, out var asset), $"'{reference}' is not an embedded file");
            CollectionAssert.AreEqual(asset, await response.Content.ReadAsByteArrayAsync(), reference);
        }
    }
}
