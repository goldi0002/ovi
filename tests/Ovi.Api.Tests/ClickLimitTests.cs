using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>One-time and click-limited links (maxClicks): validation, using them up, bots, concurrency, the cache and edits.</summary>
[TestClass]
public sealed class ClickLimitTests : IDisposable
{
    private readonly OviApiFactory _factory = new();
    private readonly HttpClient _admin;

    public ClickLimitTests() => _admin = _factory.CreateAuthedClient();

    public void Dispose() => _factory.Dispose();

    private static async Task<LinkResponse> CreateAsync(HttpClient client, CreateLinkRequest request)
    {
        var res = await client.PostAsJsonAsync("/api/links", request);
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
    }

    private static async Task<string> ErrorFor(HttpResponseMessage res, string field)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, await res.Content.ReadAsStringAsync());
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("errors").GetProperty(field)[0].GetString()!;
    }

    private static async Task<LinkResponse> PatchOkAsync(HttpClient client, string code, object body)
    {
        var res = await client.PatchAsJsonAsync($"/api/links/{code}", body);
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
    }

    private static async Task<HttpStatusCode> VisitAsync(OviApiFactory factory, string code, string? userAgent = null)
    {
        var client = factory.CreateUnauthedClient();
        if (userAgent is not null) client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return (await client.GetAsync("/" + code)).StatusCode;
    }

    private async Task<Link> StoredAsync(string code)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Links.AsNoTracking().SingleAsync(l => l.Code == code);
    }

    // ---- Create ----

    [TestMethod]
    public async Task A_link_without_a_limit_has_null_maxClicks_and_usesLeft()
    {
        var link = await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "plain"));
        Assert.IsNull(link.MaxClicks);
        Assert.IsNull(link.UsesLeft);

        var json = await (await _admin.GetAsync("/api/links/plain")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(JsonValueKind.Null, json.GetProperty("maxClicks").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, json.GetProperty("usesLeft").ValueKind);
    }

    [TestMethod]
    public async Task Create_accepts_1_to_a_million_and_refuses_anything_else()
    {
        var one = await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "once", MaxClicks: 1));
        Assert.AreEqual(1, one.MaxClicks);
        Assert.AreEqual(1, one.UsesLeft);
        var most = await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "most", MaxClicks: LinkRules.MaxClickLimit));
        Assert.AreEqual(1_000_000, most.MaxClicks);

        foreach (var bad in new[] { 0, -1, 1_000_001, int.MaxValue })
            StringAssert.Contains(await ErrorFor(await _admin.PostAsJsonAsync("/api/links",
                new CreateLinkRequest("https://example.com", MaxClicks: bad)), "maxClicks"), "1 to 1,000,000");
    }

    [TestMethod]
    public async Task Anonymous_visitors_cannot_set_a_limit_but_signed_in_users_can()
    {
        var anon = _factory.CreateUnauthedClient();
        StringAssert.Contains(await ErrorFor(await anon.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com", MaxClicks: 1)), "maxClicks"), "Sign in");

        var ada = await _factory.CreateUserClientAsync("ada");
        var link = await CreateAsync(ada, new CreateLinkRequest("https://example.com", MaxClicks: 3));
        Assert.AreEqual(3, link.UsesLeft);
    }

    // ---- Using it up ----

    [TestMethod]
    public async Task A_one_time_link_redirects_once_then_behaves_like_an_expired_one()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com/secret", "invite", MaxClicks: 1));

        var first = await _factory.CreateUnauthedClient().GetAsync("/invite");
        Assert.AreEqual(HttpStatusCode.Redirect, first.StatusCode);
        Assert.AreEqual("https://example.com/secret", first.Headers.Location?.ToString());
        Assert.IsTrue(first.Headers.CacheControl?.NoStore, "no cache may replay a limited redirect");

        var second = await _factory.CreateUnauthedClient().GetAsync("/invite");
        Assert.AreEqual(HttpStatusCode.Gone, second.StatusCode);
        StringAssert.Contains(await second.Content.ReadAsStringAsync(), "click limit");
        Assert.IsNull(second.Headers.Location);

        var details = await _admin.GetFromJsonAsync<LinkResponse>("/api/links/invite");
        Assert.AreEqual(0, details!.UsesLeft);
        Assert.AreEqual(1, details.Clicks);
        Assert.AreEqual(1, (await StoredAsync("invite")).Uses);
    }

    [TestMethod]
    public async Task The_qr_code_uses_nothing_and_stops_once_the_link_is_used_up()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "qrlimit", MaxClicks: 2));
        var anon = _factory.CreateUnauthedClient();

        for (var i = 0; i < 3; i++)
            Assert.AreEqual(HttpStatusCode.OK, (await anon.GetAsync("/qrlimit/qr")).StatusCode);
        Assert.AreEqual(0, (await StoredAsync("qrlimit")).Uses, "fetching the QR image is not a use");

        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "qrlimit"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "qrlimit"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(_factory, "qrlimit"));
        Assert.AreEqual(HttpStatusCode.Gone, (await anon.GetAsync("/qrlimit/qr")).StatusCode);
    }

    [TestMethod]
    public async Task A_browser_gets_the_expired_page_for_a_used_up_link()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "usedpage", MaxClicks: 1));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "usedpage"));

        var client = _factory.CreateUnauthedClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        var res = await client.GetAsync("/usedpage");
        Assert.AreEqual(HttpStatusCode.Gone, res.StatusCode);
    }

    [TestMethod]
    public async Task Bots_and_link_previews_are_refused_and_use_nothing()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com/file", "unfurl", MaxClicks: 1));

        foreach (var bot in new[] { "Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)", "facebookexternalhit/1.1", "WhatsApp/2.23.20.0 A", "WhatsApp/2.24.1.73 i", "curl/8.5.0", "Googlebot/2.1" })
        {
            var client = _factory.CreateUnauthedClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd(bot);
            var res = await client.GetAsync("/unfurl");
            Assert.AreEqual(HttpStatusCode.Forbidden, res.StatusCode, bot);
            Assert.IsNull(res.Headers.Location, "a bot never learns the destination");
            Assert.IsFalse((await res.Content.ReadAsStringAsync()).Contains("example.com/file"));
        }
        Assert.AreEqual(0, (await StoredAsync("unfurl")).Uses);

        // The person the link was sent to can still open it, once.
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "unfurl", "Mozilla/5.0 (Macintosh) Safari/605.1.15"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(_factory, "unfurl", "Mozilla/5.0 (Macintosh) Safari/605.1.15"));
    }

    [TestMethod]
    [DataRow("Sec-Purpose", "prefetch")]
    [DataRow("Sec-Purpose", "prefetch;prerender")]
    [DataRow("Purpose", "prefetch")]
    public async Task Browser_prefetches_are_refused_and_use_nothing(string header, string value)
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com/file", "prefetched", MaxClicks: 1));
        var client = _factory.CreateUnauthedClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation(header, value);
        var res = await client.GetAsync("/prefetched");
        Assert.AreEqual(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.IsNull(res.Headers.Location);
        Assert.AreEqual(0, (await StoredAsync("prefetched")).Uses);

        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "prefetched"), "the real visit still works");
    }

    [TestMethod]
    public async Task Bots_still_follow_links_without_a_limit()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "openbot"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "openbot", "Slackbot-LinkExpanding 1.0"));
    }

    [TestMethod]
    public async Task Repeat_visits_use_the_limit_even_when_stats_count_them_once()
    {
        using var factory = new OviApiFactory(new() { ["Clicks:DedupeSeconds"] = "30" });
        var admin = factory.CreateAuthedClient();
        await CreateAsync(admin, new CreateLinkRequest("https://example.com", "repeat", MaxClicks: 2));

        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "repeat"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "repeat"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(factory, "repeat"));

        var details = await admin.GetFromJsonAsync<LinkResponse>("/api/links/repeat");
        Assert.AreEqual(1, details!.Clicks, "the stats count one visitor once within the window");
        Assert.AreEqual(0, details.UsesLeft);
    }

    [TestMethod]
    public async Task Concurrent_visits_never_use_more_than_the_limit()
    {
        const int limit = 5, visitors = 60;
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "race", MaxClicks: limit));

        var start = new TaskCompletionSource();
        var visits = Enumerable.Range(0, visitors).Select(async _ =>
        {
            var client = _factory.CreateUnauthedClient();
            await start.Task;
            return (await client.GetAsync("/race")).StatusCode;
        }).ToList();
        start.SetResult();
        var results = await Task.WhenAll(visits);

        Assert.AreEqual(limit, results.Count(r => r == HttpStatusCode.Redirect));
        Assert.AreEqual(visitors - limit, results.Count(r => r == HttpStatusCode.Gone));
        Assert.AreEqual(limit, (await StoredAsync("race")).Uses);
    }

    [TestMethod]
    public async Task The_conditional_update_takes_exactly_the_limit_across_database_connections()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "dbrace", MaxClicks: 3));
        var id = (await StoredAsync("dbrace")).Id;

        // Each attempt has its own context (its own connection), as concurrent requests do.
        var start = new TaskCompletionSource();
        var attempts = Enumerable.Range(0, 30).Select(async _ =>
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await start.Task;
            return await ClickLimit.TryUseAsync(db, id);
        }).ToList();
        start.SetResult();

        Assert.AreEqual(3, (await Task.WhenAll(attempts)).Sum());
        Assert.AreEqual(3, (await StoredAsync("dbrace")).Uses);
    }

    [TestMethod]
    public async Task When_the_database_cannot_be_reached_the_visit_fails_closed_with_503()
    {
        // Nothing listens on port 1, so the conditional update can't run.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2").Options;
        await using var db = new AppDbContext(options);
        var http = new DefaultHttpContext { RequestServices = _factory.Services };
        var link = new Link { Id = 1, Code = "offline", Url = "https://example.com", MaxClicks = 1 };

        var result = await ClickLimit.GateAsync(http, db, link, "Desktop", NullLogger.Instance);

        Assert.IsInstanceOfType<ProblemHttpResult>(result);
        Assert.AreEqual(StatusCodes.Status503ServiceUnavailable, ((ProblemHttpResult)result).StatusCode);
        Assert.IsFalse(http.Response.Headers.ContainsKey("Location"));
    }

    [TestMethod]
    public async Task Clearing_the_limit_resets_uses_made_after_the_link_was_read()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "clearrace", MaxClicks: 5));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // The edit has read the link (Uses 0) when a visit uses one.
        var loaded = await db.Links.SingleAsync(l => l.Code == "clearrace");
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "clearrace"));
        loaded.MaxClicks = null;
        loaded.Uses = 0;
        db.Entry(loaded).Property(l => l.Uses).IsModified = true;
        await db.SaveChangesAsync();
        Assert.AreEqual(0, (await StoredAsync("clearrace")).Uses);
    }

    [TestMethod]
    public async Task A_deleted_limited_link_is_not_found_and_uses_nothing()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "gonelim", MaxClicks: 1));
        Assert.AreEqual(HttpStatusCode.NoContent, (await _admin.DeleteAsync("/api/links/gonelim")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, await VisitAsync(_factory, "gonelim"));

        using var scope = _factory.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Links.IgnoreQueryFilters().SingleAsync(l => l.Code == "gonelim");
        Assert.AreEqual(0, row.Uses);
    }

    // ---- The redirect cache ----

    [TestMethod]
    public async Task The_redirect_cache_never_serves_a_link_past_its_limit()
    {
        using var factory = new OviApiFactory(new() { ["Links:RedirectCacheSeconds"] = "15" });
        await CreateAsync(factory.CreateAuthedClient(), new CreateLinkRequest("https://example.com", "cachedlim", MaxClicks: 2));

        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "cachedlim"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "cachedlim"), "served from the cache, but the use is taken in the database");
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(factory, "cachedlim"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(factory, "cachedlim"));
    }

    [TestMethod]
    public async Task A_limit_set_on_a_cached_link_applies_at_once()
    {
        using var factory = new OviApiFactory(new() { ["Links:RedirectCacheSeconds"] = "15" });
        var admin = factory.CreateAuthedClient();
        await CreateAsync(admin, new CreateLinkRequest("https://example.com", "laterlim"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "laterlim"));

        await PatchOkAsync(admin, "laterlim", new UpdateLinkRequest(MaxClicks: 1));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(factory, "laterlim"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(factory, "laterlim"));
    }

    // ---- Edit ----

    [TestMethod]
    public async Task Editing_the_limit_keeps_the_uses_already_made()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "editlim", MaxClicks: 3));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "editlim"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "editlim"));

        var raised = await PatchOkAsync(_admin, "editlim", new UpdateLinkRequest(MaxClicks: 10));
        Assert.AreEqual(10, raised.MaxClicks);
        Assert.AreEqual(8, raised.UsesLeft);

        // Lowering it to the uses already made stops the link at once.
        var lowered = await PatchOkAsync(_admin, "editlim", new UpdateLinkRequest(MaxClicks: 2));
        Assert.AreEqual(0, lowered.UsesLeft);
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(_factory, "editlim"));

        // Raising it again opens it for the difference.
        await PatchOkAsync(_admin, "editlim", new UpdateLinkRequest(MaxClicks: 3));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "editlim"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(_factory, "editlim"));
    }

    [TestMethod]
    public async Task Removing_the_limit_reopens_the_link_and_resets_the_count()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "clearlim", MaxClicks: 1));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "clearlim"));
        Assert.AreEqual(HttpStatusCode.Gone, await VisitAsync(_factory, "clearlim"));

        var cleared = await PatchOkAsync(_admin, "clearlim", new UpdateLinkRequest(ClearMaxClicks: true));
        Assert.IsNull(cleared.MaxClicks);
        Assert.IsNull(cleared.UsesLeft);
        Assert.AreEqual(0, (await StoredAsync("clearlim")).Uses);
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "clearlim"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "clearlim"));
        Assert.AreEqual(0, (await StoredAsync("clearlim")).Uses, "links without a limit don't count uses");

        var again = await PatchOkAsync(_admin, "clearlim", new UpdateLinkRequest(MaxClicks: 1));
        Assert.AreEqual(1, again.UsesLeft, "a limit added later counts from zero");
    }

    [TestMethod]
    public async Task Edit_validates_the_limit()
    {
        await CreateAsync(_admin, new CreateLinkRequest("https://example.com", "badedit"));

        StringAssert.Contains(await ErrorFor(await _admin.PatchAsJsonAsync("/api/links/badedit", new UpdateLinkRequest(MaxClicks: 0)), "maxClicks"), "1 to 1,000,000");
        StringAssert.Contains(await ErrorFor(await _admin.PatchAsJsonAsync("/api/links/badedit",
            new UpdateLinkRequest(MaxClicks: 2, ClearMaxClicks: true)), "maxClicks"), "not both");
        Assert.IsNull((await StoredAsync("badedit")).MaxClicks, "nothing changed");

        // A body with only the limit is a valid edit.
        Assert.AreEqual(4, (await PatchOkAsync(_admin, "badedit", new { maxClicks = 4 })).MaxClicks);
    }

    [TestMethod]
    public async Task An_anonymous_link_cannot_be_given_a_limit()
    {
        var anon = await CreateAsync(_factory.CreateUnauthedClient(), new CreateLinkRequest("https://example.com"));
        StringAssert.Contains(await ErrorFor(await _admin.PatchAsJsonAsync($"/api/links/{anon.Code}",
            new UpdateLinkRequest(MaxClicks: 1)), "maxClicks"), "Sign in");
    }

    [TestMethod]
    public async Task Other_users_cannot_change_a_limit()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        var link = await CreateAsync(ada, new CreateLinkRequest("https://example.com", "adalim", MaxClicks: 1));

        Assert.AreEqual(HttpStatusCode.NotFound,
            (await bob.PatchAsJsonAsync($"/api/links/{link.Code}", new UpdateLinkRequest(ClearMaxClicks: true))).StatusCode);
        Assert.AreEqual(1, (await StoredAsync("adalim")).MaxClicks);
    }

    // ---- Lists and totals ----

    [TestMethod]
    public async Task A_used_up_link_is_listed_with_expired_ones()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, new CreateLinkRequest("https://example.com", "usedup", MaxClicks: 1));
        await CreateAsync(ada, new CreateLinkRequest("https://example.com", "hasuses", MaxClicks: 2));
        await CreateAsync(ada, new CreateLinkRequest("https://example.com", "nolimit"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "usedup"));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "hasuses"));

        async Task<string[]> Codes(string query) =>
            (await ada.GetFromJsonAsync<PagedResponse<LinkResponse>>($"/api/links?{query}"))!.Items.Select(l => l.Code).Order(StringComparer.Ordinal).ToArray();

        CollectionAssert.AreEqual(new[] { "usedup" }, await Codes("status=expired"));
        CollectionAssert.AreEqual(new[] { "hasuses", "nolimit" }, await Codes("status=active"));
        var expiring = (await ada.GetFromJsonAsync<PagedResponse<LinkResponse>>("/api/links?sort=expiring"))!.Items;
        Assert.AreEqual("usedup", expiring[^1].Code, "used-up links sort with the expired ones, last");

        var profile = await ada.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.AreEqual(3, profile.GetProperty("links").GetInt32());
        Assert.AreEqual(2, profile.GetProperty("activeLinks").GetInt32());

        var overview = await _admin.GetFromJsonAsync<JsonElement>("/api/admin/overview");
        Assert.AreEqual(1, overview.GetProperty("expiredLinks").GetInt32(), "the admin's expired count includes used-up links");
    }

    [TestMethod]
    public async Task The_data_export_includes_the_limit_and_uses()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, new CreateLinkRequest("https://example.com", "exported", MaxClicks: 5));
        Assert.AreEqual(HttpStatusCode.Redirect, await VisitAsync(_factory, "exported"));

        var export = await ada.GetFromJsonAsync<JsonElement>("/api/profile/export");
        var link = export.GetProperty("links")[0];
        Assert.AreEqual(5, link.GetProperty("maxClicks").GetInt32());
        Assert.AreEqual(1, link.GetProperty("uses").GetInt32());
    }
}
