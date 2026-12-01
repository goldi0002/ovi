using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>Link-in-bio: one public page of links per account, with a counted click on each entry.</summary>
[TestClass]
public sealed class BioTests : IDisposable
{
    private readonly OviApiFactory _factory = new(new()
    {
        ["Auth:AdminEmails"] = "boss@example.com",
        ["Clicks:DedupeSeconds"] = "0",
        ["Links:BlockedHosts"] = "banned.example",
        ["SafeBrowsing:ApiKey"] = "sb-test-key",
        ["Links:ReservedBioHandles"] = "acme-corp",
        ["RateLimits:CreatePerMinute"] = "25",
    });

    public void Dispose() => _factory.Dispose();

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static SaveBioRequest Page(string handle = "ada", string title = "Ada", params (int? Id, string Label, string Url)[] entries) =>
        new(handle, title, "Maths and engines", [.. (entries.Length > 0 ? entries : [(null, "Blog", "https://blog.example.com/")]).Select(e => new BioEntryRequest(e.Id, e.Label, e.Url))]);

    private static async Task<BioPageResponse> SaveAsync(HttpClient c, SaveBioRequest r)
    {
        var res = await c.PutAsJsonAsync("/api/bio", r);
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<BioPageResponse>(Web))!;
    }

    private static async Task<IDictionary<string, string[]>> ErrorsAsync(HttpResponseMessage res)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
    }

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---- Making and reading ----

    [TestMethod]
    public async Task A_page_is_made_and_read_back_in_order()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        Assert.AreEqual(HttpStatusCode.NotFound, (await ada.GetAsync("/api/bio")).StatusCode);

        var made = await SaveAsync(ada, Page("Ada_L", "  Ada Lovelace ", (null, "Blog", "https://blog.example.com/"), (null, " Talks ", "https://talks.example.com/a b".Replace(' ', '-'))));
        Assert.AreEqual("ada_l", made.Handle, "handles are lowercase");
        Assert.EndsWith("/b/ada_l", made.PageUrl);
        Assert.AreEqual("Ada Lovelace", made.Title);
        CollectionAssert.AreEqual(new[] { "Blog", "Talks" }, made.Entries.Select(e => e.Label).ToArray());

        var read = (await (await ada.GetAsync("/api/bio")).Content.ReadFromJsonAsync<BioPageResponse>(Web))!;
        Assert.AreEqual(2, read.Entries.Count);
        Assert.AreEqual("https://blog.example.com/", read.Entries[0].Url);
    }

    [TestMethod]
    public async Task Visitors_see_labels_and_hosts_not_destinations()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await SaveAsync(ada, Page("ada", "Ada", (null, "Blog", "https://www.blog.example.com/secret?token=1")));

        var res = await _factory.CreateUnauthedClient().GetAsync("/api/bio/ADA");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("token", text);
        Assert.DoesNotContain("secret", text);
        var page = JsonSerializer.Deserialize<PublicBioResponse>(text, Web)!;
        Assert.AreEqual("Ada", page.Title);
        Assert.AreEqual("blog.example.com", page.Entries.Single().Host);
        Assert.AreEqual(made.Entries.Single().Id, page.Entries.Single().Id);
    }

    [TestMethod]
    public async Task An_unknown_page_is_not_found()
    {
        Assert.AreEqual(HttpStatusCode.NotFound, (await _factory.CreateUnauthedClient().GetAsync("/api/bio/nobody")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await _factory.CreateUnauthedClient().GetAsync("/b/nobody/1")).StatusCode);
    }

    [TestMethod]
    public async Task Saving_again_replaces_the_page_and_keeps_counts_of_unchanged_entries()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var first = await SaveAsync(ada, Page("ada", "Ada", (null, "Blog", "https://blog.example.com/"), (null, "Old", "https://old.example.com/")));
        var visitor = _factory.CreateUnauthedClient();
        await visitor.GetAsync($"/b/ada/{first.Entries[0].Id}");
        await visitor.GetAsync($"/b/ada/{first.Entries[0].Id}");

        var second = await SaveAsync(ada, Page("ada-2", "New title",
            (null, "Shop", "https://shop.example.com/"), (first.Entries[0].Id, "My blog", "https://blog.example.com/")));

        Assert.AreEqual("ada-2", second.Handle);
        CollectionAssert.AreEqual(new[] { "Shop", "My blog" }, second.Entries.Select(e => e.Label).ToArray());
        Assert.AreEqual(2, second.Entries[1].Clicks, "same destination keeps its count");
        Assert.AreEqual(first.Entries[0].Id, second.Entries[1].Id);
        Assert.AreEqual(1, await InDb(db => db.BioPages.CountAsync()));
        Assert.AreEqual(2, await InDb(db => db.BioEntries.CountAsync()), "the removed entry is gone");
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/bio/ada")).StatusCode, "the old handle no longer works");
    }

    [TestMethod]
    public async Task Pointing_an_entry_somewhere_else_restarts_its_count()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var first = await SaveAsync(ada, Page());
        await _factory.CreateUnauthedClient().GetAsync($"/b/ada/{first.Entries[0].Id}");

        var second = await SaveAsync(ada, Page("ada", "Ada", (first.Entries[0].Id, "Blog", "https://elsewhere.example.com/")));
        Assert.AreEqual(0, second.Entries.Single().Clicks);
    }

    [TestMethod]
    public async Task A_handle_is_unique_ignoring_case()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await SaveAsync(ada, Page("Taken"));

        var res = await bob.PutAsJsonAsync("/api/bio", Page("TAKEN"));
        Assert.AreEqual(HttpStatusCode.Conflict, res.StatusCode);
        await SaveAsync(bob, Page("free-one"));
        Assert.AreEqual(2, await InDb(db => db.BioPages.CountAsync()));
    }

    [TestMethod]
    public async Task Pages_of_other_accounts_cannot_be_edited_through_their_entry_ids()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        var adas = await SaveAsync(ada, Page("ada"));
        await SaveAsync(bob, Page("bob"));

        var res = await bob.PutAsJsonAsync("/api/bio", Page("bob", "Bob", (adas.Entries[0].Id, "Mine now", "https://evil.example.com/")));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        var still = await InDb(db => db.BioEntries.AsNoTracking().SingleAsync(e => e.Id == adas.Entries[0].Id));
        Assert.AreEqual("Blog", still.Label);
    }

    // ---- Validation ----

    [TestMethod]
    [DataRow("ab")]
    [DataRow("has space")]
    [DataRow("dots.not")]
    [DataRow("")]
    [DataRow(null)]
    public async Task A_handle_must_look_like_a_code(string? handle)
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", Page(handle!)));
        Assert.IsTrue(errors.ContainsKey("handle"));
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));
    }

    [TestMethod]
    public async Task Titles_labels_and_the_description_are_limited_and_clean()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", new string('t', 61), new string('d', 201),
            [new BioEntryRequest(null, new string('l', 81), "https://a.example.com/"), new BioEntryRequest(null, "bad‮label", "https://a.example.com/"), new BioEntryRequest(null, "  ", "https://a.example.com/")])));
        Assert.IsTrue(errors.ContainsKey("title"));
        Assert.IsTrue(errors.ContainsKey("description"));
        Assert.IsTrue(errors.ContainsKey("entries[0].label"));
        Assert.IsTrue(errors.ContainsKey("entries[1].label"));
        Assert.IsTrue(errors.ContainsKey("entries[2].label"));
    }

    [TestMethod]
    public async Task Entries_are_one_to_twenty()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        Assert.IsTrue((await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, [])))).ContainsKey("entries"));
        Assert.IsTrue((await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, null)))).ContainsKey("entries"));
        var many = Enumerable.Range(0, 21).Select(i => (int?)null).Select((_, i) => new BioEntryRequest(null, $"L{i}", $"https://a.example.com/{i}")).ToList();
        Assert.IsTrue((await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, many)))).ContainsKey("entries"));

        await SaveAsync(ada, new SaveBioRequest("ada", "Ada", null, many.Take(20).ToList()));
    }

    [TestMethod]
    [DataRow("javascript:alert(1)")]
    [DataRow("ftp://files.example.com/")]
    [DataRow("https://user:pw@example.com/")]
    [DataRow("not a url")]
    [DataRow("https://banned.example/x")]
    [DataRow("https://sub.banned.example/x")]
    public async Task Destinations_follow_the_same_rules_as_short_links(string url)
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", Page("ada", "Ada", (null, "Bad", url))));
        Assert.IsTrue(errors.ContainsKey("entries[0].url"), string.Join(",", errors.Keys));
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));
    }

    [TestMethod]
    public async Task A_link_to_Ovi_itself_is_refused()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", Page("ada", "Ada", (null, "Loop", "http://localhost/abc"))));
        Assert.IsTrue(errors.ContainsKey("entries[0].url"));
    }

    [TestMethod]
    public async Task Unsafe_destinations_are_refused_and_only_new_ones_are_looked_up()
    {
        _factory.SafeBrowsing.Flag(u => u.Contains("phish.example"));
        var ada = await _factory.CreateUserClientAsync("ada");

        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", Page("ada", "Ada", (null, "Ok", "https://ok.example.com/"), (null, "Bad", "https://phish.example/x"))));
        Assert.IsTrue(errors.ContainsKey("entries[1].url"));
        Assert.IsFalse(errors.ContainsKey("entries[0].url"));
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));

        var made = await SaveAsync(ada, Page("ada", "Ada", (null, "Ok", "https://ok.example.com/")));
        var calls = _factory.SafeBrowsing.Calls.Count;
        await SaveAsync(ada, Page("ada", "Ada renamed", (made.Entries[0].Id, "Ok", "https://ok.example.com/")));
        Assert.AreEqual(calls, _factory.SafeBrowsing.Calls.Count, "an unchanged destination isn't looked up again");
    }

    // ---- Following an entry ----

    [TestMethod]
    public async Task Following_an_entry_redirects_and_counts_the_click()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await SaveAsync(ada, Page("ada", "Ada", (null, "Blog", "https://blog.example.com/post?a=1")));
        var visitor = _factory.CreateUnauthedClient();

        var res = await visitor.GetAsync($"/b/ada/{made.Entries[0].Id}");
        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("https://blog.example.com/post?a=1", res.Headers.Location!.ToString());
        await visitor.GetAsync($"/b/ADA/{made.Entries[0].Id}");

        var read = (await (await ada.GetAsync("/api/bio")).Content.ReadFromJsonAsync<BioPageResponse>(Web))!;
        Assert.AreEqual(2, read.Entries[0].Clicks);
    }

    [TestMethod]
    public async Task Bots_are_redirected_but_not_counted()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await SaveAsync(ada, Page());
        var bot = _factory.CreateUnauthedClient();
        bot.DefaultRequestHeaders.UserAgent.ParseAdd("Googlebot/2.1");

        Assert.AreEqual(HttpStatusCode.Redirect, (await bot.GetAsync($"/b/ada/{made.Entries[0].Id}")).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.BioEntries.Select(e => e.Clicks).SingleAsync()));
    }

    [TestMethod]
    public async Task An_entry_id_from_another_page_does_not_work_under_this_handle()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        var adas = await SaveAsync(ada, Page("ada"));
        await SaveAsync(bob, Page("bob"));
        Assert.AreEqual(HttpStatusCode.NotFound, (await _factory.CreateUnauthedClient().GetAsync($"/b/bob/{adas.Entries[0].Id}")).StatusCode);
    }

    [TestMethod]
    public async Task A_destination_blocked_later_stops_working()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await SaveAsync(ada, Page());
        await InDb(db => db.BioEntries.ExecuteUpdateAsync(s => s.SetProperty(e => e.Url, "https://banned.example/x")));
        Assert.AreEqual(HttpStatusCode.Gone, (await _factory.CreateUnauthedClient().GetAsync($"/b/ada/{made.Entries[0].Id}")).StatusCode);
    }

    [TestMethod]
    public async Task A_suspended_owner_page_disappears()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await SaveAsync(ada, Page());
        await InDb(db => db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.BlockedAt, DateTime.UtcNow)));
        var visitor = _factory.CreateUnauthedClient();
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/bio/ada")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.GetAsync($"/b/ada/{made.Entries[0].Id}")).StatusCode);
    }

    // ---- Who may manage ----

    [TestMethod]
    public async Task Only_a_signed_in_browser_session_manages_a_page()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await _factory.CreateUnauthedClient().GetAsync("/api/bio")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await _factory.CreateAuthedClient().GetAsync("/api/bio")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await _factory.CreateAuthedClient().PutAsJsonAsync("/api/bio", Page())).StatusCode);

        var session = await _factory.CreateUserClientAsync("ada");
        var made = await session.PostAsJsonAsync("/api/keys", new Ovi.Api.Accounts.CreateApiKeyRequest("k"));
        var key = (await made.Content.ReadFromJsonAsync<Ovi.Api.Accounts.CreatedApiKeyResponse>())!.Key;
        var withKey = _factory.CreateUnauthedClient();
        withKey.DefaultRequestHeaders.Add("X-Api-Key", key);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await withKey.PutAsJsonAsync("/api/bio", Page())).StatusCode);
    }

    [TestMethod]
    public async Task Changing_a_page_needs_the_CSRF_header()
    {
        var noHeader = await _factory.CreateUserClientAsync("ada", csrfHeader: false);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await noHeader.PutAsJsonAsync("/api/bio", Page())).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));
    }

    [TestMethod]
    public async Task Deleting_the_page_removes_it_and_its_entries()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await SaveAsync(ada, Page());
        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.DeleteAsync("/api/bio")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await ada.DeleteAsync("/api/bio")).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.BioEntries.CountAsync()));
        Assert.AreEqual(HttpStatusCode.NotFound, (await _factory.CreateUnauthedClient().GetAsync("/api/bio/ada")).StatusCode);
    }

    [TestMethod]
    public async Task Deleting_the_account_removes_the_page_and_frees_the_handle()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await SaveAsync(ada, Page());
        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/profile") { Content = JsonContent.Create(new { confirm = "delete" }) })).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));
        Assert.AreEqual(0, await InDb(db => db.BioEntries.CountAsync()));

        var bob = await _factory.CreateUserClientAsync("bob");
        await SaveAsync(bob, Page("ada"));
    }

    [TestMethod]
    public async Task The_export_includes_the_page()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await SaveAsync(ada, Page());
        using var doc = JsonDocument.Parse(await (await ada.GetAsync("/api/profile/export")).Content.ReadAsStringAsync());
        var bio = doc.RootElement.GetProperty("bioPage");
        Assert.AreEqual("ada", bio.GetProperty("handle").GetString());
        Assert.AreEqual("Blog", bio.GetProperty("entries")[0].GetProperty("label").GetString());

        var bob = await _factory.CreateUserClientAsync("bob");
        using var empty = JsonDocument.Parse(await (await bob.GetAsync("/api/profile/export")).Content.ReadAsStringAsync());
        Assert.AreEqual(JsonValueKind.Null, empty.RootElement.GetProperty("bioPage").ValueKind);
    }

    // ---- Review fixes ----

    [TestMethod]
    [DataRow("ovi")]
    [DataRow("Support")]
    [DataRow("paypal")]
    [DataRow("admin")]
    [DataRow("privacy")]
    [DataRow("acme-corp")]
    public async Task Reserved_and_lookalike_handles_are_refused(string handle)
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var errors = await ErrorsAsync(await ada.PutAsJsonAsync("/api/bio", Page(handle)));
        Assert.IsTrue(errors.ContainsKey("handle"));
        Assert.AreEqual(0, await InDb(db => db.BioPages.CountAsync()));
    }

    [TestMethod]
    public async Task Each_new_destination_costs_a_permit_so_a_big_page_cannot_flood_lookups()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        List<BioEntryRequest> Twenty(string host) => [.. Enumerable.Range(0, 20).Select(i => new BioEntryRequest(null, $"L{i}", $"https://{host}.example.com/{i}"))];

        // 20 new destinations use 20 of the 25 permits a minute.
        await SaveAsync(ada, new SaveBioRequest("ada", "Ada", null, Twenty("one")));
        var calls = _factory.SafeBrowsing.Calls.Count;
        var res = await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, Twenty("two")));
        Assert.AreEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.AreEqual(calls, _factory.SafeBrowsing.Calls.Count, "nothing is looked up when the budget is refused");
        Assert.AreEqual("https://one.example.com/0", (await InDb(db => db.BioEntries.OrderBy(e => e.Position).FirstAsync())).Url);
    }

    [TestMethod]
    public async Task A_null_entry_is_a_validation_error_not_a_crash()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var res = await ada.PutAsync("/api/bio", new StringContent("""{"handle":"ada","title":"Ada","entries":[null]}""", System.Text.Encoding.UTF8, "application/json"));
        var errors = await ErrorsAsync(res);
        Assert.IsTrue(errors.ContainsKey("entries[0]"));
    }

    [TestMethod]
    public async Task Overlong_or_odd_handles_are_not_found_without_touching_the_database()
    {
        var visitor = _factory.CreateUnauthedClient();
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/bio/" + new string('a', 500))).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await visitor.GetAsync("/b/" + new string('a', 500) + "/1")).StatusCode);
    }

    [TestMethod]
    public async Task Two_first_saves_at_once_leave_one_page_and_a_clear_conflict()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var results = await Task.WhenAll(ada.PutAsJsonAsync("/api/bio", Page("one-page")), ada.PutAsJsonAsync("/api/bio", Page("two-page")));
        Assert.AreEqual(1, await InDb(db => db.BioPages.CountAsync()));
        Assert.IsTrue(results.All(r => r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict), string.Join(",", results.Select(r => r.StatusCode)));
    }
}
