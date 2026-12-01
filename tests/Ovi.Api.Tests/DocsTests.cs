using System.Net.Http.Json;
using System.Text.Json;

namespace Ovi.Api.Tests;

/// <summary>Keeps the endpoint reference in <c>docs/api/endpoints.md</c> in step with the routes the app really serves.</summary>
[TestClass]
public sealed class DocsTests
{
    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ovi.sln"))) dir = dir.Parent;
        Assert.IsNotNull(dir, "Couldn't find the repository root (Ovi.sln) above the test output.");
        return Path.Combine([dir.FullName, .. parts]);
    }

    [TestMethod]
    public async Task Every_route_the_app_serves_is_in_the_endpoint_reference()
    {
        using var factory = new OviApiFactory(new() { ["Swagger:Enabled"] = "true" });
        var spec = await factory.CreateUnauthedClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var rows = (await File.ReadAllLinesAsync(RepoFile("docs", "api", "endpoints.md"))).Where(l => l.StartsWith('|')).ToList();

        var missing = new List<string>();
        foreach (var path in spec.GetProperty("paths").EnumerateObject())
            foreach (var operation in path.Value.EnumerateObject())
            {
                var method = operation.Name.ToUpperInvariant();
                // A route is documented as `/path` or `/path?query...` on a row that names the method.
                var documented = rows.Any(r => r.Contains($"`{method}`", StringComparison.Ordinal) &&
                    (r.Contains($"`{path.Name}`", StringComparison.Ordinal) || r.Contains($"`{path.Name}?", StringComparison.Ordinal)));
                if (!documented) missing.Add($"{method} {path.Name}");
            }

        Assert.AreEqual(0, missing.Count,
            "These routes are served but not in docs/api/endpoints.md (add a row for each): " + string.Join(", ", missing));
    }

    [TestMethod]
    public async Task Every_documented_api_route_still_exists()
    {
        using var factory = new OviApiFactory(new() { ["Swagger:Enabled"] = "true" });
        var spec = await factory.CreateUnauthedClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var served = spec.GetProperty("paths").EnumerateObject()
            .SelectMany(p => p.Value.EnumerateObject().Select(o => $"{o.Name.ToUpperInvariant()} {p.Name}")).ToHashSet();

        var stale = new List<string>();
        foreach (var row in File.ReadAllLines(RepoFile("docs", "api", "endpoints.md")).Where(l => l.StartsWith("| `", StringComparison.Ordinal)))
        {
            var cells = row.Split('|', StringSplitOptions.TrimEntries);
            var method = cells[1].Trim('`');
            // Only plain "METHOD path" rows are checked; a few rows document files and pages that aren't API operations.
            var path = cells[2].Split(',')[0].Trim().Trim('`');
            var bare = path.Split('?')[0];
            if (bare.StartsWith("/api/", StringComparison.Ordinal) && !served.Contains($"{method} {bare}")) stale.Add($"{method} {bare}");
        }

        Assert.AreEqual(0, stale.Count, "These documented routes don't exist any more: " + string.Join(", ", stale));
    }
}
