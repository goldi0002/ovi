using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Ovi.Api.Data;
using Ovi.Api.Links;
using Ovi.Api.Security;

namespace Ovi.Api.Tests;

/// <summary>Password-protected links: the hash is stored and never shown, visitors get a form, and guesses are limited.</summary>
[TestClass]
public sealed class PasswordLinkTests
{
    private const string Html = "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8";
    private const string Secret = "open sesame";

    private static async Task<HttpResponseMessage> CreateAsync(HttpClient client, string code, string? password, string url = "https://example.com/secret-page")
    {
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest(url, code, Password: password));
        return res;
    }

    private static async Task CreateProtectedAsync(OviApiFactory factory, string code, string password = Secret, string url = "https://example.com/secret-page")
    {
        var res = await CreateAsync(await factory.CreateUserClientAsync(), code, password, url);
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static async Task<T> InDb<T>(OviApiFactory factory, Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static Task<Link> LinkAsync(OviApiFactory factory, string code) =>
        InDb(factory, db => db.Links.AsNoTracking().SingleAsync(l => l.Code == code));

    private static HttpRequestMessage Get(string path, string? accept = Html, string? referer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (accept is not null) req.Headers.Add("Accept", accept);
        if (referer is not null) req.Headers.Add("Referer", referer);
        return req;
    }

    private static HttpRequestMessage Unlock(string code, string? password, string? accept = Html, string? from = null)
    {
        var fields = new Dictionary<string, string>();
        if (password is not null) fields[LinkPasswordPage.PasswordField] = password;
        if (from is not null) fields[LinkPasswordPage.FromField] = from;
        var req = new HttpRequestMessage(HttpMethod.Post, "/" + code) { Content = new FormUrlEncodedContent(fields) };
        if (accept is not null) req.Headers.Add("Accept", accept);
        return req;
    }

    // ---- Making and changing ----

    [TestMethod]
    public async Task A_password_is_stored_as_a_pbkdf2_hash_and_never_returned()
    {
        using var factory = new OviApiFactory();
        var user = await factory.CreateUserClientAsync();
        var res = await CreateAsync(user, "locked", Secret);
        var body = await res.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, body);

        var hash = (await LinkAsync(factory, "locked")).PasswordHash;
        Assert.IsNotNull(hash);
        Assert.AreNotEqual(Secret, hash);
        // PasswordHasher's V3 format: a 0x01 marker byte, then PBKDF2 parameters, salt and subkey.
        Assert.AreEqual(0x01, Convert.FromBase64String(hash)[0]);
        Assert.IsTrue(LinkPasswords.Matches(hash, Secret));

        Assert.IsTrue(JsonDocument.Parse(body).RootElement.GetProperty("hasPassword").GetBoolean());
        foreach (var json in new[]
                 {
                     body,
                     await user.GetStringAsync("/api/links/locked"),
                     await user.GetStringAsync("/api/links"),
                     await factory.CreateAuthedClient().GetStringAsync("/api/admin/links"),
                     await user.GetStringAsync("/api/profile/export"),
                 })
        {
            Assert.IsFalse(json.Contains(hash, StringComparison.Ordinal), json);
            Assert.IsFalse(json.Contains(Secret, StringComparison.Ordinal), json);
            Assert.IsFalse(json.Contains("passwordHash", StringComparison.OrdinalIgnoreCase), json);
            StringAssert.Matches(json, new System.Text.RegularExpressions.Regex("\"hasPassword\":\\s*true"));
        }
    }

    [TestMethod]
    public async Task A_link_without_a_password_says_so()
    {
        using var factory = new OviApiFactory();
        var res = await CreateAsync(await factory.CreateUserClientAsync(), "open1", password: null);
        var link = await res.Content.ReadFromJsonAsync<LinkResponse>();
        Assert.IsFalse(link!.HasPassword);
        Assert.IsNull((await LinkAsync(factory, "open1")).PasswordHash);
    }

    [TestMethod]
    public async Task Only_signed_in_callers_can_protect_a_link()
    {
        using var factory = new OviApiFactory();
        var res = await factory.CreateUnauthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com", Password: Secret));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        StringAssert.Contains(await res.Content.ReadAsStringAsync(), "Sign in to protect a link with a password.");
        Assert.AreEqual(0, await InDb(factory, db => db.Links.CountAsync()));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("short")]
    [DataRow("tab\there")]
    public async Task A_password_that_breaks_the_rules_is_refused(string password)
    {
        using var factory = new OviApiFactory();
        var res = await CreateAsync(await factory.CreateUserClientAsync(), "badpw", password);
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        var errors = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.IsTrue(errors.TryGetProperty("password", out _), errors.ToString());
    }

    [TestMethod]
    public async Task Passwords_of_6_and_128_characters_are_fine_and_129_is_too_long()
    {
        using var factory = new OviApiFactory();
        var user = await factory.CreateUserClientAsync();
        Assert.AreEqual(HttpStatusCode.Created, (await CreateAsync(user, "min6", new string('a', LinkRules.MinPasswordLength))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, (await CreateAsync(user, "max128", new string('é', LinkRules.MaxPasswordLength))).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await CreateAsync(user, "max129", new string('a', LinkRules.MaxPasswordLength + 1))).StatusCode);
    }

    [TestMethod]
    public async Task Bulk_create_refuses_passwords_rather_than_ignoring_them()
    {
        using var factory = new OviApiFactory();
        var user = await factory.CreateUserClientAsync();
        var atTop = await user.PostAsJsonAsync("/api/links/bulk", new { urls = new[] { "https://example.com" }, password = Secret });
        var perItem = await user.PostAsJsonAsync("/api/links/bulk", new { items = new[] { new { url = "https://example.com", password = Secret } } });
        foreach (var res in new[] { atTop, perItem })
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
            StringAssert.Contains(await res.Content.ReadAsStringAsync(), "Bulk create can't protect links with a password");
        }
        Assert.AreEqual(0, await InDb(factory, db => db.Links.CountAsync()));
    }

    [TestMethod]
    public async Task Editing_sets_changes_and_removes_the_password()
    {
        using var factory = new OviApiFactory();
        var user = await factory.CreateUserClientAsync();
        Assert.AreEqual(HttpStatusCode.Created, (await CreateAsync(user, "edit1", password: null)).StatusCode);
        var visitor = factory.CreateUnauthedClient();

        var set = await user.PatchAsJsonAsync("/api/links/edit1", new UpdateLinkRequest(Password: "first-pass"));
        Assert.AreEqual(HttpStatusCode.OK, set.StatusCode, await set.Content.ReadAsStringAsync());
        Assert.IsTrue((await set.Content.ReadFromJsonAsync<LinkResponse>())!.HasPassword);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Get("/edit1"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("edit1", "first-pass"))).StatusCode);

        var changed = await user.PatchAsJsonAsync("/api/links/edit1", new UpdateLinkRequest(Password: "second-pass"));
        Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("edit1", "first-pass"))).StatusCode, "the old password stops working");
        Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("edit1", "second-pass"))).StatusCode);

        var cleared = await user.PatchAsJsonAsync("/api/links/edit1", new UpdateLinkRequest(ClearPassword: true));
        Assert.AreEqual(HttpStatusCode.OK, cleared.StatusCode);
        Assert.IsFalse((await cleared.Content.ReadFromJsonAsync<LinkResponse>())!.HasPassword);
        Assert.IsNull((await LinkAsync(factory, "edit1")).PasswordHash);
        Assert.AreEqual(HttpStatusCode.Redirect, (await visitor.SendAsync(Get("/edit1"))).StatusCode);
    }

    [TestMethod]
    public async Task Editing_checks_the_password_like_create_does()
    {
        using var factory = new OviApiFactory();
        var user = await factory.CreateUserClientAsync();
        await CreateProtectedAsync(factory, "edit2");
        var both = await user.PatchAsJsonAsync("/api/links/edit2", new UpdateLinkRequest(Password: "another-one", ClearPassword: true));
        Assert.AreEqual(HttpStatusCode.BadRequest, both.StatusCode);
        StringAssert.Contains(await both.Content.ReadAsStringAsync(), "either a password or clearPassword");
        var tooShort = await user.PatchAsJsonAsync("/api/links/edit2", new UpdateLinkRequest(Password: "abc"));
        Assert.AreEqual(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.IsTrue(LinkPasswords.Matches((await LinkAsync(factory, "edit2")).PasswordHash!, Secret), "unchanged");
    }

    [TestMethod]
    public async Task Nobody_else_can_change_or_remove_the_password()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "mine1");
        var other = await factory.CreateUserClientAsync("someone-else");
        Assert.AreEqual(HttpStatusCode.NotFound,
            (await other.PatchAsJsonAsync("/api/links/mine1", new UpdateLinkRequest(ClearPassword: true))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await factory.CreateUnauthedClient().PatchAsJsonAsync("/api/links/mine1", new UpdateLinkRequest(ClearPassword: true))).StatusCode);
        // A session cookie without the X-Ovi-Request header is still refused, as for every other change.
        var noCsrf = await factory.CreateUserClientAsync(csrfHeader: false);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await noCsrf.PatchAsJsonAsync("/api/links/mine1", new UpdateLinkRequest(ClearPassword: true))).StatusCode);
        Assert.IsNotNull((await LinkAsync(factory, "mine1")).PasswordHash);
    }

    [TestMethod]
    public async Task A_personal_api_key_can_protect_a_link()
    {
        using var factory = new OviApiFactory();
        var browser = await factory.CreateUserClientAsync();
        var made = await (await browser.PostAsJsonAsync("/api/keys", new { name = "script" })).Content.ReadFromJsonAsync<JsonElement>();
        var keyed = factory.CreateUnauthedClient();
        keyed.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, made.GetProperty("key").GetString());
        var res = await CreateAsync(keyed, "keyed1", Secret);
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        Assert.IsTrue((await res.Content.ReadFromJsonAsync<LinkResponse>())!.HasPassword);
    }

    // ---- Visiting ----

    [TestMethod]
    public async Task A_browser_gets_the_password_form_not_the_destination()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "form1");
        var res = await factory.CreateUnauthedClient().SendAsync(Get("/form1"));
        var html = await res.Content.ReadAsStringAsync();

        Assert.AreEqual(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.IsNull(res.Headers.Location);
        Assert.AreEqual("text/html", res.Content.Headers.ContentType!.MediaType);
        StringAssert.Contains(html, "<form method=\"post\" action=\"/form1\">");
        StringAssert.Contains(html, "type=\"password\"");
        StringAssert.Contains(html, "<meta name=\"robots\" content=\"noindex, nofollow\">");
        Assert.IsFalse(html.Contains("<script", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains(" style=", StringComparison.OrdinalIgnoreCase), "no inline styles under the CSP");
        Assert.IsFalse(html.Contains("example.com", StringComparison.Ordinal), "the destination stays secret");

        Assert.AreEqual("noindex, nofollow", res.Headers.GetValues("X-Robots-Tag").Single());
        Assert.AreEqual("no-store", res.Headers.CacheControl!.ToString());
        var csp = res.Headers.GetValues("Content-Security-Policy").Single();
        StringAssert.Contains(csp, "default-src 'none'");
        StringAssert.Contains(csp, "frame-ancestors 'none'");
        Assert.IsFalse(csp.Contains("script-src", StringComparison.Ordinal), "default-src 'none' allows no script at all");
        Assert.IsFalse(csp.Contains("unsafe", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Api_clients_get_a_401_problem_without_the_destination()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "json1");
        foreach (var accept in new string?[] { null, "*/*", "application/json" })
        {
            var res = await factory.CreateUnauthedClient().SendAsync(Get("/json1", accept));
            Assert.AreEqual(HttpStatusCode.Unauthorized, res.StatusCode, accept);
            Assert.IsNull(res.Headers.Location);
            Assert.AreEqual("application/problem+json", res.Content.Headers.ContentType!.MediaType);
            var body = await res.Content.ReadAsStringAsync();
            StringAssert.Contains(body, "protected by a password");
            Assert.IsFalse(body.Contains("example.com", StringComparison.Ordinal));
            CollectionAssert.Contains(res.Headers.Vary.ToList(), "Accept");
        }
    }

    [TestMethod]
    public async Task The_right_password_redirects_and_counts_one_click()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "right1");
        var visitor = factory.CreateUnauthedClient();

        // Seeing the form isn't a visit.
        await visitor.SendAsync(Get("/right1"));
        await visitor.SendAsync(Get("/right1", accept: null));
        Assert.AreEqual(0, (await LinkAsync(factory, "right1")).Clicks);

        // No X-Ovi-Request header and no cookie: a plain HTML form post.
        var res = await visitor.SendAsync(Unlock("right1", Secret));
        Assert.AreEqual(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.AreEqual("https://example.com/secret-page", res.Headers.Location!.ToString());
        Assert.AreEqual("no-store", res.Headers.CacheControl!.ToString());
        Assert.AreEqual(1, (await LinkAsync(factory, "right1")).Clicks);
        Assert.AreEqual(1, await InDb(factory, db => db.Clicks.CountAsync()));

        // An API client can unlock with the same form post.
        var api = await visitor.SendAsync(Unlock("right1", Secret, accept: null));
        Assert.AreEqual(HttpStatusCode.SeeOther, api.StatusCode);
        Assert.AreEqual(2, (await LinkAsync(factory, "right1")).Clicks);
    }

    [TestMethod]
    public async Task A_wrong_password_shows_the_form_again_and_counts_nothing()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "wrong1");
        var visitor = factory.CreateUnauthedClient();

        var res = await visitor.SendAsync(Unlock("wrong1", "not the one"));
        var html = await res.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.IsNull(res.Headers.Location);
        StringAssert.Contains(html, "role=\"alert\"");
        StringAssert.Contains(html, "That password isn&#39;t right.");
        StringAssert.Contains(html, "aria-invalid=\"true\"");

        var json = await visitor.SendAsync(Unlock("wrong1", "not the one", accept: "application/json"));
        Assert.AreEqual(HttpStatusCode.Unauthorized, json.StatusCode);
        StringAssert.Contains(await json.Content.ReadAsStringAsync(), "Wrong password.");

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("wrong1", password: null))).StatusCode, "no password at all");
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("wrong1", Secret.ToUpperInvariant()))).StatusCode, "case matters");
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("wrong1", " " + Secret))).StatusCode, "used exactly as typed");
        Assert.AreEqual(0, (await LinkAsync(factory, "wrong1")).Clicks);
    }

    [TestMethod]
    public async Task The_unlock_post_needs_a_form_body()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "body1");
        var res = await factory.CreateUnauthedClient().PostAsJsonAsync("/body1", new { password = Secret });
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.AreEqual(0, (await LinkAsync(factory, "body1")).Clicks);
    }

    [TestMethod]
    public async Task Unlocking_follows_the_same_dead_link_rules()
    {
        using var factory = new OviApiFactory(new() { ["Links:BlockedHosts"] = "banned.example" });
        var visitor = factory.CreateUnauthedClient();
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.SendAsync(Unlock("nosuch", Secret, accept: null))).StatusCode);

        var user = await factory.CreateUserClientAsync();
        var res = await user.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com", "dies1", factory.Time.GetUtcNow().AddHours(1), Secret));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode);
        await CreateProtectedAsync(factory, "block1");
        await InDb(factory, db => db.Links.Where(l => l.Code == "block1").ExecuteUpdateAsync(s => s.SetProperty(l => l.Url, "https://banned.example/x")));
        factory.Time.Advance(TimeSpan.FromHours(2));

        Assert.AreEqual(HttpStatusCode.Gone, (await visitor.SendAsync(Unlock("dies1", Secret, accept: null))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Gone, (await visitor.SendAsync(Get("/dies1", accept: null))).StatusCode, "expired beats the form");
        Assert.AreEqual(HttpStatusCode.Gone, (await visitor.SendAsync(Unlock("block1", Secret, accept: null))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Gone, (await visitor.SendAsync(Get("/block1", accept: null))).StatusCode);
    }

    [TestMethod]
    public async Task The_qr_code_still_points_at_the_short_link()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "qr1");
        var res = await factory.CreateUnauthedClient().GetAsync("/qr1/qr");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        Assert.AreEqual("image/png", res.Content.Headers.ContentType!.MediaType);
    }

    [TestMethod]
    public async Task The_referring_site_is_carried_through_the_form()
    {
        using var factory = new OviApiFactory();
        await CreateProtectedAsync(factory, "ref1");
        var visitor = factory.CreateUnauthedClient();
        var html = await (await visitor.SendAsync(Get("/ref1", referer: "https://www.news.example/story?id=1"))).Content.ReadAsStringAsync();
        StringAssert.Contains(html, "<input type=\"hidden\" name=\"from\" value=\"news.example\">");

        Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("ref1", Secret, from: "news.example"))).StatusCode);
        Assert.AreEqual("news.example", await InDb(factory, db => db.Clicks.Select(c => c.Referrer).SingleAsync()));
    }

    [TestMethod]
    public void The_page_encodes_everything_it_shows()
    {
        var html = LinkPasswordPage.Html("abc", "\"><script>x</script>", "<b>oops</b>");
        Assert.IsFalse(html.Contains("<script>", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("<b>", StringComparison.Ordinal));
        StringAssert.Contains(html, "&lt;b&gt;oops&lt;/b&gt;");
    }

    [TestMethod]
    public void A_malformed_hash_never_matches()
    {
        Assert.IsFalse(LinkPasswords.Matches("not base64 at all!", Secret));
        Assert.IsFalse(LinkPasswords.Matches("", Secret));
        Assert.IsFalse(LinkPasswords.Matches(LinkPasswords.Hash(Secret), ""));
        Assert.IsFalse(LinkPasswords.Matches(LinkPasswords.Hash(Secret), new string('a', LinkRules.MaxPasswordLength + 1)));
        Assert.AreNotEqual(LinkPasswords.Hash(Secret), LinkPasswords.Hash(Secret), "each hash has its own salt");
    }

    [TestMethod]
    public async Task The_stylesheet_is_served_and_codes_are_unaffected()
    {
        using var factory = new OviApiFactory();
        var res = await factory.CreateUnauthedClient().GetAsync(LinkPasswordPage.StylesheetPath);
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        Assert.AreEqual("text/css", res.Content.Headers.ContentType!.MediaType);
        StringAssert.Contains(await res.Content.ReadAsStringAsync(), "color-scheme: light dark");
    }

    // ---- The redirect cache ----

    [TestMethod]
    public async Task A_cached_link_stops_redirecting_as_soon_as_it_gets_a_password()
    {
        using var factory = new OviApiFactory(new() { ["Links:RedirectCacheSeconds"] = "15" });
        var user = await factory.CreateUserClientAsync();
        Assert.AreEqual(HttpStatusCode.Created, (await CreateAsync(user, "cache1", password: null)).StatusCode);
        var visitor = factory.CreateUnauthedClient();
        Assert.AreEqual(HttpStatusCode.Redirect, (await visitor.SendAsync(Get("/cache1"))).StatusCode);

        Assert.AreEqual(HttpStatusCode.OK, (await user.PatchAsJsonAsync("/api/links/cache1", new UpdateLinkRequest(Password: Secret))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Get("/cache1"))).StatusCode);
    }

    [TestMethod]
    public async Task A_protected_link_served_from_the_cache_still_asks_for_the_password()
    {
        using var factory = new OviApiFactory(new() { ["Links:RedirectCacheSeconds"] = "15" });
        await CreateProtectedAsync(factory, "cache2");
        var visitor = factory.CreateUnauthedClient();
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Get("/cache2"))).StatusCode);
        Assert.IsNotNull(factory.Services.GetRequiredService<RedirectCache>().Get("cache2"), "now cached");

        // Even with the password gone from the database (outside the API, so the cache isn't told), the cached copy
        // still asks for it; and with the database unreachable the stale copy can't be used to skip it either.
        await InDb(factory, db => db.Links.Where(l => l.Code == "cache2").ExecuteUpdateAsync(s => s.SetProperty(l => l.PasswordHash, (string?)null)));
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Get("/cache2"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Get("/cache2", accept: null))).StatusCode);
    }

    // ---- Guessing ----

    [TestMethod]
    public async Task Wrong_guesses_are_limited_per_client()
    {
        using var factory = new OviApiFactory(new()
        {
            ["RateLimits:LinkPasswordFailuresPerMinute"] = "3",
            ["RateLimits:LinkPasswordFailuresPerLinkPerMinute"] = "100",
        });
        await CreateProtectedAsync(factory, "guess1");
        await CreateProtectedAsync(factory, "guess2");
        var visitor = factory.CreateUnauthedClient();
        for (var i = 0; i < 3; i++)
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("guess1", "wrong-" + i))).StatusCode);

        // Locked out: even the right password is refused, on this link and every other, until the minute is over.
        var locked = await visitor.SendAsync(Unlock("guess1", Secret));
        Assert.AreEqual(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.IsNotNull(locked.Headers.RetryAfter);
        StringAssert.Contains(await locked.Content.ReadAsStringAsync(), "Too many wrong passwords");
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await visitor.SendAsync(Unlock("guess2", Secret, accept: null))).StatusCode);
        Assert.AreEqual(0, (await LinkAsync(factory, "guess1")).Clicks);

        factory.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("guess1", Secret))).StatusCode);
    }

    [TestMethod]
    public async Task Wrong_guesses_are_limited_per_link()
    {
        using var factory = new OviApiFactory(new()
        {
            ["RateLimits:LinkPasswordFailuresPerMinute"] = "100",
            ["RateLimits:LinkPasswordFailuresPerLinkPerMinute"] = "3",
        });
        await CreateProtectedAsync(factory, "guess3");
        await CreateProtectedAsync(factory, "guess4");
        var visitor = factory.CreateUnauthedClient();
        for (var i = 0; i < 3; i++)
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.SendAsync(Unlock("guess3", "wrong-" + i))).StatusCode);

        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await visitor.SendAsync(Unlock("guess3", Secret))).StatusCode);
        Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("guess4", Secret))).StatusCode, "other links are unaffected");
    }

    [TestMethod]
    public async Task The_right_password_is_never_counted_as_a_failure()
    {
        using var factory = new OviApiFactory(new() { ["RateLimits:LinkPasswordFailuresPerMinute"] = "2" });
        await CreateProtectedAsync(factory, "guess5");
        var visitor = factory.CreateUnauthedClient();
        for (var i = 0; i < 5; i++)
            Assert.AreEqual(HttpStatusCode.SeeOther, (await visitor.SendAsync(Unlock("guess5", Secret))).StatusCode);
    }

    private static LinkPasswordThrottle Throttle(FakeTimeProvider time, int perClient, int perLink) =>
        new(time, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimits:LinkPasswordFailuresPerMinute"] = perClient.ToString(),
            ["RateLimits:LinkPasswordFailuresPerLinkPerMinute"] = perLink.ToString(),
        }).Build());

    [TestMethod]
    public void Many_clients_guessing_one_link_share_its_budget()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 10, TimeSpan.Zero));
        var throttle = Throttle(time, perClient: 10, perLink: 5);
        for (var i = 0; i < 5; i++)
        {
            Assert.IsFalse(throttle.TooManyFailures($"10.0.0.{i}", 7));
            throttle.RecordFailure($"10.0.0.{i}", 7);
        }
        Assert.IsTrue(throttle.TooManyFailures("10.0.0.99", 7), "a new address can't continue the attack");
        Assert.IsFalse(throttle.TooManyFailures("10.0.0.99", 8), "another link is fine");
        Assert.AreEqual(50, throttle.SecondsUntilReset());

        time.Advance(TimeSpan.FromSeconds(50));
        Assert.IsFalse(throttle.TooManyFailures("10.0.0.99", 7), "a new minute");
    }

    [TestMethod]
    public void One_client_guessing_many_links_uses_its_own_budget()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var throttle = Throttle(time, perClient: 3, perLink: 100);
        for (var link = 1; link <= 3; link++) throttle.RecordFailure("10.0.0.1", link);
        Assert.IsTrue(throttle.TooManyFailures("10.0.0.1", 4));
        Assert.IsFalse(throttle.TooManyFailures("10.0.0.2", 4));
    }
}
