using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>A browser that follows a dead short link gets the UI with the real status; API clients keep the JSON.</summary>
[TestClass]
public sealed class DeadLinkPageTests : IDisposable
{
    private readonly OviApiFactory _factory;

    public DeadLinkPageTests()
    {
        var root = Directory.CreateTempSubdirectory("ovi-ui-").FullName;
        File.WriteAllText(Path.Combine(root, "index.html"),
            "<!doctype html><html><head><title>Ovi</title></head><body><div id=root></div></body></html>");
        _factory = new OviApiFactory(new() { ["Links:BlockedHosts"] = "banned.example" }, webRoot: root);
    }

    public void Dispose() => _factory.Dispose();

    private const string Html = "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8";

    /// <summary>Makes a route and the state it should show. Returns the path to GET.</summary>
    private async Task<string> SetUpAsync(string route, string state)
    {
        var api = _factory.CreateAuthedClient();
        if (route == "link")
        {
            if (state == "not-found") return "/nosuch";
            var expires = state == "expired" ? _factory.Time.GetUtcNow().AddHours(1) : (DateTimeOffset?)null;
            var res = await api.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com", "dead1", expires));
            Assert.AreEqual(HttpStatusCode.Created, res.StatusCode);
            if (state == "expired") _factory.Time.Advance(TimeSpan.FromHours(2));
            else await InDb(db => db.Links.ExecuteUpdateAsync(s => s.SetProperty(l => l.Url, "https://banned.example/x")));
            return "/dead1";
        }

        var user = await _factory.CreateUserClientAsync("ada");
        var save = await user.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", "d", [new BioEntryRequest(null, "Blog", "https://blog.example.com/")]));
        Assert.AreEqual(HttpStatusCode.OK, save.StatusCode);
        if (state == "not-found") return "/b/ada/999999";
        var id = await InDb(db => db.BioEntries.Select(e => e.Id).SingleAsync());
        await InDb(db => db.BioEntries.ExecuteUpdateAsync(s => s.SetProperty(e => e.Url, "https://banned.example/x")));
        return $"/b/ada/{id}";
    }

    private async Task<int> InDb(Func<AppDbContext, Task<int>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static HttpRequestMessage Get(string path, string? accept = null, bool csrf = false)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (accept is not null) req.Headers.TryAddWithoutValidation("Accept", accept);
        if (csrf) req.Headers.Add("X-Ovi-Request", "1");
        return req;
    }

    private static HttpStatusCode Expected(string state) => state == "not-found" ? HttpStatusCode.NotFound : HttpStatusCode.Gone;

    [TestMethod]
    [DataRow("link", "not-found")]
    [DataRow("link", "expired")]
    [DataRow("link", "disabled")]
    [DataRow("bio", "not-found")]
    [DataRow("bio", "disabled")]
    public async Task Browser_gets_the_ui_page_with_the_real_status(string route, string state)
    {
        var path = await SetUpAsync(route, state);
        var res = await _factory.CreateUnauthedClient().SendAsync(Get(path, Html));

        Assert.AreEqual(Expected(state), res.StatusCode);
        Assert.AreEqual("text/html", res.Content.Headers.ContentType!.MediaType);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("<div id=root>", body);
        Assert.Contains($"<meta name=\"ovi-link-state\" content=\"{state}\">", body);
        Assert.AreEqual("no-store", res.Headers.CacheControl!.ToString());
        Assert.Contains("Accept", res.Headers.Vary);
        Assert.Contains("noindex", res.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Contains("script-src 'self'", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.AreEqual("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [TestMethod]
    [DataRow("link", "not-found")]
    [DataRow("link", "expired")]
    [DataRow("link", "disabled")]
    [DataRow("bio", "not-found")]
    [DataRow("bio", "disabled")]
    public async Task Api_clients_and_the_ui_keep_the_json(string route, string state)
    {
        var path = await SetUpAsync(route, state);
        var client = _factory.CreateUnauthedClient();

        foreach (var req in new[] { Get(path, "application/json"), Get(path), Get(path, Html, csrf: true) })
        {
            var res = await client.SendAsync(req);
            Assert.AreEqual(Expected(state), res.StatusCode);
            Assert.AreNotEqual("text/html", res.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain("ovi-link-state", await res.Content.ReadAsStringAsync());
            Assert.Contains("Accept", res.Headers.Vary);
            Assert.IsFalse(res.Headers.CacheControl?.NoStore ?? false);
        }

        if (state != "not-found")
        {
            var json = await client.SendAsync(Get(path, "application/json"));
            Assert.AreEqual("application/problem+json", json.Content.Headers.ContentType!.MediaType);
        }
    }

    [TestMethod]
    public async Task An_odd_code_is_not_reflected()
    {
        var client = _factory.CreateUnauthedClient();
        foreach (var path in new[] { "/zzz-<b>x</b>", "/b/ada_%3Cscript%3E/1", "/b/ada/%3Cscript%3E" })
        {
            var res = await client.SendAsync(Get(path, Html));
            var body = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("<b>x</b>", body);
            Assert.DoesNotContain("<script>", body);
            Assert.DoesNotContain("zzz-", body);
        }

        var link = await client.SendAsync(Get("/reflect-me-9", Html));
        Assert.AreEqual(HttpStatusCode.NotFound, link.StatusCode);
        Assert.DoesNotContain("reflect-me-9", await link.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Qr_stays_json_for_browsers()
    {
        var res = await _factory.CreateUnauthedClient().SendAsync(Get("/nosuch/qr", Html));
        Assert.AreEqual(HttpStatusCode.NotFound, res.StatusCode);
        Assert.AreNotEqual("text/html", res.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task Without_a_built_ui_a_browser_still_gets_json()
    {
        using var api = new OviApiFactory();
        var res = await api.CreateUnauthedClient().SendAsync(Get("/nosuch", Html));
        Assert.AreEqual(HttpStatusCode.NotFound, res.StatusCode);
        Assert.AreNotEqual("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Accept", res.Headers.Vary);
    }

    [TestMethod]
    [DataRow("text/html;q=0", false)]
    [DataRow("*/*", false)]
    [DataRow("text/htmlx", false)]
    [DataRow("application/json, text/html;q=0.1", false)]
    [DataRow("text/html,application/xhtml+xml;q=0.9,*/*;q=0.8", true)]
    [DataRow("TEXT/HTML", true)]
    public async Task Accept_is_parsed_not_substring_matched(string accept, bool expectHtml)
    {
        var res = await _factory.CreateUnauthedClient().SendAsync(Get("/nosuch", accept));
        Assert.AreEqual(HttpStatusCode.NotFound, res.StatusCode);
        Assert.AreEqual(expectHtml, res.Content.Headers.ContentType?.MediaType == "text/html");
        Assert.Contains("Accept", res.Headers.Vary);
    }

    [TestMethod]
    public async Task A_suspended_owners_link_shows_the_disabled_page()
    {
        var user = await _factory.CreateUserClientAsync("owner");
        var made = await user.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com", "owned1"));
        Assert.AreEqual(HttpStatusCode.Created, made.StatusCode);
        await InDb(db => db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.BlockedAt, DateTime.UtcNow)));

        var res = await _factory.CreateUnauthedClient().SendAsync(Get("/owned1", Html));
        Assert.AreEqual(HttpStatusCode.Gone, res.StatusCode);
        Assert.Contains("<meta name=\"ovi-link-state\" content=\"disabled\">", await res.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task A_working_link_is_still_a_plain_redirect()
    {
        var made = await _factory.CreateAuthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com", "fine1"));
        Assert.AreEqual(HttpStatusCode.Created, made.StatusCode);

        var res = await _factory.CreateUnauthedClient().SendAsync(Get("/fine1", Html));
        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.IsFalse(res.Headers.Vary.Contains("Accept"));
        Assert.IsFalse(res.Headers.CacheControl?.NoStore ?? false);
    }
}
