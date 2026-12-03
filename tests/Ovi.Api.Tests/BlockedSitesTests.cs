using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Admin;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>The admin dashboard's "Block site": stops new links to a site and every existing one, at once.</summary>
[TestClass]
public sealed class BlockedSitesTests : IDisposable
{
    private readonly OviApiFactory _factory = new(new()
    {
        ["Auth:AdminEmails"] = "boss@example.com",
        ["Links:BlockedHosts"] = "configured.example",
        ["Links:BlockedSitesRefreshSeconds"] = "30",
        ["Clicks:DedupeSeconds"] = "0",
        ["RateLimits:CreatePerMinute"] = "100",
    });

    public void Dispose() => _factory.Dispose();

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private HttpClient Admin => _factory.CreateAuthedClient();

    private static async Task<BlockedSiteItem> BlockAsync(HttpClient admin, string site, string? reason = null)
    {
        var res = await admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest(site, reason));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<BlockedSiteItem>(Web))!;
    }

    private static async Task<IDictionary<string, string[]>> ErrorsAsync(HttpResponseMessage res)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
    }

    private static async Task<string> CreateLinkAsync(HttpClient client, string url)
    {
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest(url));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<LinkResponse>())!.Code;
    }

    private Task<HttpResponseMessage> VisitAsync(string code) => _factory.CreateUnauthedClient().GetAsync("/" + code);

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> work, OviApiFactory? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---- Who may ----

    [TestMethod]
    public async Task Only_admins_may_see_or_change_the_list()
    {
        var anon = _factory.CreateUnauthedClient();
        var user = await _factory.CreateUserClientAsync("pleb");
        foreach (var (client, expected) in new[] { (anon, HttpStatusCode.Unauthorized), (user, HttpStatusCode.Forbidden) })
        {
            Assert.AreEqual(expected, (await client.GetAsync("/api/admin/blocked-sites")).StatusCode);
            Assert.AreEqual(expected, (await client.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("evil.example", null))).StatusCode);
            Assert.AreEqual(expected, (await client.DeleteAsync("/api/admin/blocked-sites/1")).StatusCode);
        }
        Assert.IsFalse(await InDb(db => db.BlockedSites.AnyAsync()));
    }

    [TestMethod]
    public async Task A_signed_in_admin_may_block_and_is_named_in_the_list()
    {
        var boss = await _factory.CreateUserClientAsync("boss");
        var item = await BlockAsync(boss, "evil.example", "phishing");
        Assert.IsNotNull(item.BlockedBy);

        var list = (await boss.GetFromJsonAsync<BlockedSitesResponse>("/api/admin/blocked-sites", Web))!;
        Assert.AreEqual("evil.example", list.Items.Single().Host);
        Assert.AreEqual(item.BlockedBy, list.Items.Single().BlockedBy);
        Assert.AreEqual("phishing", list.Items.Single().Reason);
    }

    [TestMethod]
    public async Task Blocking_with_the_admin_key_leaves_no_name()
    {
        var item = await BlockAsync(Admin, "evil.example");
        Assert.IsNull(item.BlockedBy);
        Assert.IsNull(item.Reason);
    }

    [TestMethod]
    public async Task A_session_must_send_the_csrf_header_to_block()
    {
        var boss = await _factory.CreateUserClientAsync("boss", csrfHeader: false);
        var res = await boss.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("evil.example", null));
        Assert.AreEqual(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.IsFalse(await InDb(db => db.BlockedSites.AnyAsync()));
    }

    // ---- What blocking does ----

    [TestMethod]
    public async Task Blocking_a_site_stops_its_existing_links_and_unblocking_restores_them()
    {
        var code = await CreateLinkAsync(Admin, "https://evil.example/login");
        Assert.AreEqual(HttpStatusCode.Found, (await VisitAsync(code)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await _factory.CreateUnauthedClient().GetAsync($"/{code}/qr")).StatusCode);

        var item = await BlockAsync(Admin, "evil.example");
        // The redirect was just served (and cached), yet the block is in force on the next request.
        Assert.AreEqual(HttpStatusCode.Gone, (await VisitAsync(code)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Gone, (await _factory.CreateUnauthedClient().GetAsync($"/{code}/qr")).StatusCode);

        Assert.AreEqual(HttpStatusCode.NoContent, (await Admin.DeleteAsync($"/api/admin/blocked-sites/{item.Id}")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Found, (await VisitAsync(code)).StatusCode);
    }

    [TestMethod]
    public async Task New_links_to_a_blocked_site_and_its_subdomains_are_refused()
    {
        await BlockAsync(Admin, "evil.example");
        foreach (var url in new[] { "https://evil.example/a", "https://www.evil.example/a", "https://a.b.evil.example:8443/a", "http://EVIL.example./a" })
        {
            var res = await Admin.PostAsJsonAsync("/api/links", new CreateLinkRequest(url));
            Assert.AreEqual("Links to this site can't be created.", (await ErrorsAsync(res)).Single().Value.Single(), url);
        }
    }

    [TestMethod]
    public async Task Only_the_blocked_site_and_its_subdomains_are_blocked_not_look_alikes_or_parents()
    {
        await BlockAsync(Admin, "sub.evil.example");
        await CreateLinkAsync(Admin, "https://evil.example/ok");              // the parent
        await CreateLinkAsync(Admin, "https://notsub.evil.example/ok");        // a sibling
        await CreateLinkAsync(Admin, "https://xsub.evil.example/ok");          // shares the ending, not the label
        await CreateLinkAsync(Admin, "https://sub.evil.example.org/ok");       // a different domain
        await CreateLinkAsync(Admin, "https://other.example/sub.evil.example"); // only in the path
    }

    [TestMethod]
    public async Task A_name_can_be_given_as_a_link_in_any_spelling()
    {
        Assert.AreEqual("evil.example", (await BlockAsync(Admin, "https://Evil.Example./path?q=1#x")).Host);
        await Admin.DeleteAsync("/api/admin/blocked-sites/1");
        Assert.AreEqual("xn--bcher-kva.example", (await BlockAsync(Admin, "Bücher.example")).Host);
        // The punycode form of the same name is the same site, so it can't be blocked twice.
        Assert.AreEqual(HttpStatusCode.Conflict,
            (await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("xn--bcher-kva.example", null))).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await Admin.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://BÜCHER.example/x"))).StatusCode);
    }

    [TestMethod]
    public async Task A_link_with_a_port_blocks_the_site_not_just_that_port()
    {
        Assert.AreEqual("evil.example", (await BlockAsync(Admin, "https://evil.example:8443/login")).Host);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await Admin.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://evil.example/"))).StatusCode);
    }

    [TestMethod]
    public async Task Bulk_creation_and_editing_a_link_refuse_a_blocked_site()
    {
        await BlockAsync(Admin, "evil.example");
        var bulk = await Admin.PostAsJsonAsync("/api/links/bulk", new { urls = new[] { "https://fine.example/", "https://evil.example/x" } });
        Assert.AreEqual(HttpStatusCode.BadRequest, bulk.StatusCode, await bulk.Content.ReadAsStringAsync());
        // Nothing was made, not even the allowed one (all or nothing).
        Assert.AreEqual(0, await InDb(db => db.Links.CountAsync()));

        var code = await CreateLinkAsync(Admin, "https://fine.example/");
        var edit = await Admin.PatchAsJsonAsync($"/api/links/{code}", new UpdateLinkRequest(Url: "https://evil.example/y"));
        Assert.AreEqual(HttpStatusCode.BadRequest, edit.StatusCode, await edit.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task A_blocked_site_stops_working_on_link_in_bio_pages_too()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var save = await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, [new BioEntryRequest(null, "Blog", "https://evil.example/blog")]));
        Assert.AreEqual(HttpStatusCode.OK, save.StatusCode, await save.Content.ReadAsStringAsync());
        var entry = (await save.Content.ReadFromJsonAsync<BioPageResponse>(Web))!.Entries.Single();
        Assert.AreEqual(HttpStatusCode.Found, (await _factory.CreateUnauthedClient().GetAsync($"/b/ada/{entry.Id}")).StatusCode);

        await BlockAsync(Admin, "evil.example");
        Assert.AreEqual(HttpStatusCode.Gone, (await _factory.CreateUnauthedClient().GetAsync($"/b/ada/{entry.Id}")).StatusCode);
        // And a page can't be saved with it.
        var again = await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, [new BioEntryRequest(entry.Id, "Blog", "https://evil.example/blog")]));
        Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [TestMethod]
    public async Task The_admin_link_and_report_lists_say_which_links_are_on_a_blocked_site()
    {
        var bad = await CreateLinkAsync(Admin, "https://sub.evil.example/pay");
        var fine = await CreateLinkAsync(Admin, "https://fine.example/");
        foreach (var code in new[] { bad, fine })
            Assert.AreEqual(HttpStatusCode.Accepted, (await _factory.CreateUnauthedClient().SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/reports")
            {
                Headers = { { "X-Ovi-Request", "1" } },
                Content = JsonContent.Create(new { link = code, reason = "phishing" }),
            })).StatusCode);

        async Task<(Dictionary<string, bool> links, Dictionary<string, bool> reports)> ReadAsync() => (
            (await Admin.GetFromJsonAsync<PagedResponse<AdminLink>>("/api/admin/links", Web))!.Items.ToDictionary(i => i.Link.Code, i => i.SiteBlocked),
            (await Admin.GetFromJsonAsync<PagedResponse<AdminReport>>("/api/admin/reports", Web))!.Items.ToDictionary(i => i.Code, i => i.SiteBlocked));

        var (before, beforeReports) = await ReadAsync();
        Assert.IsFalse(before[bad] || before[fine]);
        Assert.IsFalse(beforeReports[bad] || beforeReports[fine]);

        await BlockAsync(Admin, "evil.example");
        var (after, afterReports) = await ReadAsync();
        Assert.IsTrue(after[bad]);
        Assert.IsFalse(after[fine]);
        Assert.IsTrue(afterReports[bad]);
        Assert.IsFalse(afterReports[fine]);
    }

    [TestMethod]
    public async Task The_setting_still_blocks_and_is_listed_but_cannot_be_unblocked_here()
    {
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await Admin.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://configured.example/x"))).StatusCode);
        var list = (await Admin.GetFromJsonAsync<BlockedSitesResponse>("/api/admin/blocked-sites", Web))!;
        Assert.AreEqual(0, list.Items.Count);
        CollectionAssert.AreEqual(new[] { "configured.example" }, list.ConfiguredHosts.ToArray());
        // Already covered, so blocking it again here is refused.
        Assert.AreEqual(HttpStatusCode.Conflict,
            (await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("configured.example", null))).StatusCode);
    }

    // ---- The list ----

    [TestMethod]
    public async Task The_list_is_newest_first()
    {
        await BlockAsync(Admin, "first.example");
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        await BlockAsync(Admin, "second.example");
        var list = (await Admin.GetFromJsonAsync<BlockedSitesResponse>("/api/admin/blocked-sites", Web))!;
        CollectionAssert.AreEqual(new[] { "second.example", "first.example" }, list.Items.Select(i => i.Host).ToArray());
    }

    [TestMethod]
    public async Task Blocking_twice_or_under_a_blocked_parent_gives_409_and_unblocking_a_missing_id_404()
    {
        await BlockAsync(Admin, "evil.example");
        foreach (var site in new[] { "evil.example", "https://evil.example/other", "deeper.evil.example" })
        {
            var res = await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest(site, null));
            Assert.AreEqual(HttpStatusCode.Conflict, res.StatusCode, site);
        }
        Assert.AreEqual(1, await InDb(db => db.BlockedSites.CountAsync()));
        Assert.AreEqual(HttpStatusCode.NotFound, (await Admin.DeleteAsync("/api/admin/blocked-sites/9999")).StatusCode);
    }

    // ---- What can't be blocked ----

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("com")]
    [DataRow("evil")]
    [DataRow("two words.example")]
    [DataRow("ftp://evil.example")]
    [DataRow("javascript:alert(1)")]
    [DataRow("[::1]")]
    [DataRow("https://[2001:db8::1]/x")]
    [DataRow("a_b.example")]
    [DataRow("-bad.example")]
    [DataRow("bad-.example")]
    [DataRow("evil..example")]
    [DataRow("evil.example‮")]
    public async Task Things_that_are_not_a_site_name_are_refused_and_nothing_is_stored(string? site)
    {
        var res = await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest(site, null));
        Assert.IsTrue((await ErrorsAsync(res)).ContainsKey("site"), site);
        Assert.AreEqual(0, await InDb(db => db.BlockedSites.CountAsync()));
    }

    [TestMethod]
    public async Task A_request_with_no_body_is_refused_with_400()
    {
        var res = await Admin.PostAsync("/api/admin/blocked-sites", null);
        Assert.IsTrue(res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType, res.StatusCode.ToString());
        Assert.AreEqual(0, await InDb(db => db.BlockedSites.CountAsync()));
    }

    [TestMethod]
    public async Task The_servers_own_address_cannot_be_blocked()
    {
        using var factory = new OviApiFactory(new() { ["App:PublicBaseUrl"] = "https://ovi.example/" });
        var res = await factory.CreateAuthedClient().PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("https://ovi.example/abc", null));
        Assert.IsTrue((await ErrorsAsync(res)).ContainsKey("site"));
    }

    [TestMethod]
    public async Task An_over_long_or_odd_reason_is_refused()
    {
        foreach (var reason in new[] { new string('x', BlockedSite.MaxReasonLength + 1), "line\nbreak", "bidi‮text" })
        {
            var res = await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("evil.example", reason));
            Assert.IsTrue((await ErrorsAsync(res)).ContainsKey("reason"), reason);
        }
        Assert.AreEqual(0, await InDb(db => db.BlockedSites.CountAsync()));
        var ok = await BlockAsync(Admin, "evil.example", "  " + new string('x', BlockedSite.MaxReasonLength) + "  ");
        Assert.AreEqual(BlockedSite.MaxReasonLength, ok.Reason!.Length);
    }

    [TestMethod]
    public async Task The_list_is_capped()
    {
        await InDb(async db =>
        {
            db.BlockedSites.AddRange(Enumerable.Range(0, BlockedSite.MaxSites).Select(i => new BlockedSite { Host = $"site{i}.example", CreatedAt = DateTime.UtcNow }));
            return await db.SaveChangesAsync();
        });
        var res = await Admin.PostAsJsonAsync("/api/admin/blocked-sites", new BlockSiteRequest("one-more.example", null));
        Assert.AreEqual(HttpStatusCode.Conflict, res.StatusCode);
    }

    [TestMethod]
    [DataRow("evil.example", "evil.example")]
    [DataRow("  Evil.EXAMPLE.  ", "evil.example")]
    [DataRow("https://Evil.Example:8080/a/b?c=d#e", "evil.example")]
    [DataRow("http://user:pw@evil.example/", "evil.example")]
    [DataRow("evil.example/path", "evil.example")]
    [DataRow("bücher.example", "xn--bcher-kva.example")]
    [DataRow("203.0.113.7", "203.0.113.7")]
    [DataRow("a1-b2.c3.example", "a1-b2.c3.example")]
    public void Host_names_are_read_the_same_way_however_they_are_typed(string input, string expected)
    {
        Assert.IsNull(BlockedSites.HostProblem(input, out var host), input);
        Assert.AreEqual(expected, host);
    }

    // ---- Staying in force ----

    [TestMethod]
    public async Task A_block_survives_a_restart()
    {
        string db;
        using (var first = new OviApiFactory(new() { ["Auth:AdminEmails"] = "boss@example.com" }))
        {
            await BlockAsync(first.CreateAuthedClient(), "evil.example");
            db = first.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["DATABASE_URL"]!;
        }
        using var second = new OviApiFactory(new() { ["DATABASE_URL"] = db });
        var res = await second.CreateAuthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest("https://evil.example/"));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [TestMethod]
    public async Task A_change_made_by_another_server_is_picked_up_after_the_refresh_period()
    {
        // Written straight to the table, as a second server would.
        await InDb(async db =>
        {
            db.BlockedSites.Add(new BlockedSite { Host = "elsewhere.example", CreatedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        });
        var blocked = _factory.Services.GetRequiredService<BlockedSites>();
        Assert.IsFalse(blocked.IsBlockedHost("elsewhere.example"), "not read yet: the copy is still fresh");

        _factory.Time.Advance(TimeSpan.FromSeconds(31));
        _ = blocked.IsBlockedHost("elsewhere.example"); // starts the background read
        for (var i = 0; i < 100 && !blocked.IsBlockedHost("elsewhere.example"); i++) await Task.Delay(50);
        Assert.IsTrue(blocked.IsBlockedHost("elsewhere.example"));

        // ...and a removal likewise.
        await InDb(db => db.BlockedSites.ExecuteDeleteAsync());
        _factory.Time.Advance(TimeSpan.FromSeconds(31));
        _ = blocked.IsBlockedHost("elsewhere.example");
        for (var i = 0; i < 100 && blocked.IsBlockedHost("elsewhere.example"); i++) await Task.Delay(50);
        Assert.IsFalse(blocked.IsBlockedHost("elsewhere.example"));
    }

    [TestMethod]
    public async Task Blocking_never_affects_other_sites_or_the_shorteners_own_pages()
    {
        await BlockAsync(Admin, "evil.example");
        var code = await CreateLinkAsync(Admin, "https://fine.example/");
        Assert.AreEqual(HttpStatusCode.Found, (await VisitAsync(code)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await _factory.CreateUnauthedClient().GetAsync("/health/live")).StatusCode);
    }
}
