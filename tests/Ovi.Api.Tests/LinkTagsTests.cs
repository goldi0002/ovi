using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Accounts;
using Ovi.Api.Data;
using Ovi.Api.Links;
using Ovi.Api.Security;

namespace Ovi.Api.Tests;

/// <summary>Per-link tags: the rules, setting them on create and edit, the ?tag= filter, GET /api/tags and who sees what.</summary>
[TestClass]
public sealed class LinkTagsTests : IDisposable
{
    private readonly OviApiFactory _factory = new();
    private readonly HttpClient _admin;

    public LinkTagsTests() => _admin = _factory.CreateAuthedClient();

    public void Dispose() => _factory.Dispose();

    private static async Task<LinkResponse> CreateAsync(HttpClient client, string code, params string[] tags)
    {
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest($"https://example.com/{code}", code, Tags: [.. tags]));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
    }

    private static async Task<PagedResponse<LinkResponse>> ListAsync(HttpClient client, string query)
    {
        var res = await client.GetAsync($"/api/links?{query}");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<PagedResponse<LinkResponse>>())!;
    }

    private static async Task<string[]> Codes(HttpClient client, string query) =>
        (await ListAsync(client, query)).Items.Select(l => l.Code).Order(StringComparer.Ordinal).ToArray();

    private static async Task<string> ErrorFor(HttpResponseMessage res, string field)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, await res.Content.ReadAsStringAsync());
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("errors").GetProperty(field)[0].GetString()!;
    }

    private static async Task<List<TagCount>> TagsAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/tags");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<List<TagCount>>())!;
    }

    // ---- The rules ----

    [TestMethod]
    [DataRow("work", "work")]
    [DataRow("  Work ", "work")]
    [DataRow("Q4-launch_2026", "q4-launch_2026")]
    [DataRow("a", "a")]
    [DataRow("abcdefghijklmnopqrstuvwxyz012345", "abcdefghijklmnopqrstuvwxyz012345")]
    public void A_tag_is_trimmed_and_lowercased(string typed, string stored) =>
        Assert.AreEqual(stored, LinkRules.NormalizeTag(typed));

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("two words")]
    [DataRow("a,b")]
    [DataRow("café")]
    [DataRow("Kelvin")] // the Kelvin sign, which ToLowerInvariant would turn into a plain "k"
    [DataRow("emoji\U0001F600")]
    [DataRow("abcdefghijklmnopqrstuvwxyz0123456")] // 33 characters
    public void A_tag_with_other_characters_or_length_is_refused(string? typed) =>
        Assert.IsNull(LinkRules.NormalizeTag(typed));

    [TestMethod]
    public void Tags_are_deduplicated_and_sorted_and_the_count_is_after_deduplication()
    {
        Assert.IsNull(LinkRules.TagsProblem(["Work", "home", " work ", "HOME", "a"], out var tags));
        CollectionAssert.AreEqual(new[] { "a", "home", "work" }, tags);

        var ten = Enumerable.Range(0, LinkRules.MaxTags).Select(i => $"t{i}").ToList();
        Assert.IsNull(LinkRules.TagsProblem([.. ten, "T0", "t1"], out tags));
        Assert.AreEqual(LinkRules.MaxTags, tags.Length);
        Assert.IsNotNull(LinkRules.TagsProblem([.. ten, "eleven"], out tags));
        Assert.AreEqual(0, tags.Length);
        Assert.IsNotNull(LinkRules.TagsProblem(["ok", "not ok"], out _));
        Assert.IsNotNull(LinkRules.TagsProblem(["ok", null], out _));
    }

    // ---- Create ----

    [TestMethod]
    public async Task A_signed_in_user_can_tag_a_new_link_and_gets_the_normalised_tags_back()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var link = await CreateAsync(ada, "ada-one", " Work", "launch", "WORK");
        CollectionAssert.AreEqual(new[] { "launch", "work" }, link.Tags.ToArray());

        var read = await (await ada.GetAsync("/api/links/ada-one")).Content.ReadFromJsonAsync<LinkResponse>();
        CollectionAssert.AreEqual(new[] { "launch", "work" }, read!.Tags.ToArray());
        var untagged = await CreateAsync(ada, "ada-two");
        Assert.AreEqual(0, untagged.Tags.Count);
    }

    [TestMethod]
    public async Task Bad_tags_on_create_are_reported_under_tags_and_nothing_is_stored()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var tooMany = Enumerable.Range(0, LinkRules.MaxTags + 1).Select(i => (string?)$"t{i}").ToList();
        StringAssert.Contains(await ErrorFor(await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", "too-many", Tags: tooMany)), "tags"), "at most 10 tags");
        StringAssert.Contains(await ErrorFor(await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", "too-long", Tags: [new string('a', 33)])), "tags"), "1-32 characters");
        StringAssert.Contains(await ErrorFor(await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", "spaced", Tags: ["two words"])), "tags"), "1-32 characters");
        StringAssert.Contains(await ErrorFor(await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", "blank", Tags: [" "])), "tags"), "1-32 characters");

        Assert.AreEqual(0, (await ListAsync(ada, "")).Total);
    }

    [TestMethod]
    public async Task Only_callers_with_an_account_can_tag_links()
    {
        var visitor = _factory.CreateUnauthedClient();
        StringAssert.Contains(await ErrorFor(await visitor.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", Tags: ["work"])), "tags"), "Sign in");
        // The admin API key has no account, so its links have no owner to tag them for.
        StringAssert.Contains(await ErrorFor(await _admin.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/a", Tags: ["work"])), "tags"), "Sign in");
        // An empty list asks for nothing, so it is no reason to refuse.
        Assert.AreEqual(HttpStatusCode.Created, (await visitor.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/b", Tags: []))).StatusCode);
    }

    [TestMethod]
    public async Task A_personal_api_key_can_tag_its_accounts_links()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var key = await (await ada.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("CLI"))).Content.ReadFromJsonAsync<CreatedApiKeyResponse>();
        var withKey = _factory.CreateUnauthedClient();
        withKey.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, key!.Key);

        var link = await CreateAsync(withKey, "cli-one", "cli");
        CollectionAssert.AreEqual(new[] { "cli" }, link.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "cli-one" }, await Codes(ada, "tag=cli"));
    }

    // ---- Edit ----

    [TestMethod]
    public async Task Editing_replaces_clears_or_keeps_the_tags()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, "ada-one", "old");

        var res = await ada.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Tags: ["New", "other", "new"]));
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        CollectionAssert.AreEqual(new[] { "new", "other" }, (await res.Content.ReadFromJsonAsync<LinkResponse>())!.Tags.ToArray());

        // Leaving tags out keeps them.
        res = await ada.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Url: "https://example.com/moved"));
        CollectionAssert.AreEqual(new[] { "new", "other" }, (await res.Content.ReadFromJsonAsync<LinkResponse>())!.Tags.ToArray());

        // An empty list removes them all.
        res = await ada.PatchAsJsonAsync("/api/links/ada-one", new { tags = Array.Empty<string>() });
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        Assert.AreEqual(0, (await res.Content.ReadFromJsonAsync<LinkResponse>())!.Tags.Count);
        Assert.AreEqual(0, (await Codes(ada, "tag=new")).Length);
    }

    [TestMethod]
    public async Task Tags_live_alongside_a_click_limit_and_a_password()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var res = await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/both", "both", MaxClicks: 5, Password: "secret-pw", Tags: ["Work"]));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        var made = (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
        Assert.AreEqual(5, made.MaxClicks);
        Assert.IsTrue(made.HasPassword);
        CollectionAssert.AreEqual(new[] { "work" }, made.Tags.ToArray());

        // A body with only tags is a valid edit, and leaves the limit and the password alone.
        res = await ada.PatchAsJsonAsync("/api/links/both", new { tags = new[] { "home" } });
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        var edited = (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
        CollectionAssert.AreEqual(new[] { "home" }, edited.Tags.ToArray());
        Assert.AreEqual(5, edited.MaxClicks);
        Assert.IsTrue(edited.HasPassword);

        // And the other way round: clearing the limit and the password keeps the tags.
        res = await ada.PatchAsJsonAsync("/api/links/both", new UpdateLinkRequest(ClearMaxClicks: true, ClearPassword: true));
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        edited = (await res.Content.ReadFromJsonAsync<LinkResponse>())!;
        Assert.IsNull(edited.MaxClicks);
        Assert.IsFalse(edited.HasPassword);
        CollectionAssert.AreEqual(new[] { "home" }, edited.Tags.ToArray());

        // Several fields at once, with a bad tag: nothing changes.
        res = await ada.PatchAsJsonAsync("/api/links/both", new UpdateLinkRequest(MaxClicks: 3, Password: "another-pw", Tags: ["no way"]));
        StringAssert.Contains(await ErrorFor(res, "tags"), "1-32 characters");
        var read = (await (await ada.GetAsync("/api/links/both")).Content.ReadFromJsonAsync<LinkResponse>())!;
        Assert.IsNull(read.MaxClicks);
        Assert.IsFalse(read.HasPassword);
        CollectionAssert.AreEqual(new[] { "home" }, read.Tags.ToArray());
    }

    [TestMethod]
    public async Task Bad_tags_on_edit_are_refused_and_change_nothing()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, "ada-one", "keep");

        var res = await ada.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Url: "https://example.com/new", Tags: ["no way"]));
        StringAssert.Contains(await ErrorFor(res, "tags"), "1-32 characters");
        var link = await (await ada.GetAsync("/api/links/ada-one")).Content.ReadFromJsonAsync<LinkResponse>();
        Assert.AreEqual("https://example.com/ada-one", link!.Url);
        CollectionAssert.AreEqual(new[] { "keep" }, link.Tags.ToArray());
    }

    [TestMethod]
    public async Task Nobody_but_the_owner_can_change_a_links_tags()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await CreateAsync(ada, "ada-one", "mine");

        // Another user can't even see the link.
        Assert.AreEqual(HttpStatusCode.NotFound, (await bob.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Tags: ["bob"]))).StatusCode);
        // The admin can fix the destination, but not the owner's labels.
        StringAssert.Contains(await ErrorFor(await _admin.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Tags: ["admin"])), "tags"),
            "Only the link's owner");
        Assert.AreEqual(HttpStatusCode.OK, (await _admin.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Url: "https://example.com/fixed"))).StatusCode);

        var link = await (await ada.GetAsync("/api/links/ada-one")).Content.ReadFromJsonAsync<LinkResponse>();
        CollectionAssert.AreEqual(new[] { "mine" }, link!.Tags.ToArray());
    }

    // ---- Filter ----

    [TestMethod]
    public async Task The_tag_filter_matches_after_normalising_and_combines_with_search_and_status()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, "work-docs", "work", "docs");
        await CreateAsync(ada, "work-shop", "work");
        await CreateAsync(ada, "home", "home");
        await CreateAsync(ada, "untagged");

        CollectionAssert.AreEqual(new[] { "work-docs", "work-shop" }, await Codes(ada, "tag=work"));
        CollectionAssert.AreEqual(new[] { "work-docs", "work-shop" }, await Codes(ada, "tag=%20WORK%20"));
        CollectionAssert.AreEqual(new[] { "work-docs" }, await Codes(ada, "tag=work&q=docs"));
        CollectionAssert.AreEqual(new[] { "work-docs", "work-shop" }, await Codes(ada, "tag=work&status=active&sort=clicks"));
        CollectionAssert.AreEqual(Array.Empty<string>(), await Codes(ada, "tag=nothing"));
        Assert.AreEqual(4, (await Codes(ada, "tag=")).Length, "an empty tag means no filter");
        Assert.AreEqual(2, (await ListAsync(ada, "tag=work")).Total);
    }

    [TestMethod]
    [DataRow("two%20words")]
    [DataRow("a%2Cb")]
    [DataRow("caf%C3%A9")]
    [DataRow("abcdefghijklmnopqrstuvwxyz0123456")]
    public async Task A_bad_tag_filter_is_a_400(string tag)
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        StringAssert.Contains(await ErrorFor(await ada.GetAsync($"/api/links?tag={tag}"), "tag"), "1-32 characters");
    }

    [TestMethod]
    public async Task Tags_and_the_filter_never_reach_another_accounts_links()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await CreateAsync(ada, "ada-secret", "secret");
        await CreateAsync(bob, "bob-plain");

        CollectionAssert.AreEqual(new[] { "ada-secret" }, await Codes(ada, "tag=secret"));
        CollectionAssert.AreEqual(Array.Empty<string>(), await Codes(bob, "tag=secret"));
        Assert.AreEqual(0, (await TagsAsync(bob)).Count);

        // The admin sees every link, but not their owners' tags, and can't filter by them.
        var all = await ListAsync(_admin, "q=ada-secret");
        Assert.AreEqual(1, all.Total);
        Assert.AreEqual(0, all.Items[0].Tags.Count);
        Assert.AreEqual(0, (await (await _admin.GetAsync("/api/links/ada-secret")).Content.ReadFromJsonAsync<LinkResponse>())!.Tags.Count);
        CollectionAssert.AreEqual(Array.Empty<string>(), await Codes(_admin, "tag=secret"));
        Assert.AreEqual(0, (await TagsAsync(_admin)).Count);
        var adminLinks = await _admin.GetStringAsync("/api/admin/links?q=ada-secret");
        Assert.IsFalse(adminLinks.Contains("\"secret\""), adminLinks);
    }

    [TestMethod]
    public async Task The_tag_filter_uses_the_array_containment_operator_the_gin_index_serves()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tag = "work";
        var sql = db.Links.Where(l => l.Tags.Contains(tag)).ToQueryString();
        StringAssert.Contains(sql, "@>", sql);
    }

    // ---- GET /api/tags ----

    [TestMethod]
    public async Task The_tag_list_counts_the_callers_live_links_per_tag()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await CreateAsync(ada, "ada-one", "work", "docs");
        await CreateAsync(ada, "ada-two", "work");
        await CreateAsync(ada, "ada-gone", "gone", "work");
        await CreateAsync(bob, "bob-one", "bobs", "work");
        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.DeleteAsync("/api/links/ada-gone")).StatusCode);

        var tags = await TagsAsync(ada);
        CollectionAssert.AreEqual(new[] { new TagCount("docs", 1), new TagCount("work", 2) }, tags);
        CollectionAssert.AreEqual(new[] { new TagCount("bobs", 1), new TagCount("work", 1) }, await TagsAsync(bob));
    }

    [TestMethod]
    public async Task The_tag_list_needs_a_sign_in()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await _factory.CreateUnauthedClient().GetAsync("/api/tags")).StatusCode);
    }

    // ---- Data export ----

    [TestMethod]
    public async Task The_account_export_includes_each_links_tags()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, "ada-one", "work", "docs");
        await CreateAsync(ada, "ada-two");

        var json = JsonDocument.Parse(await ada.GetStringAsync("/api/profile/export")).RootElement;
        var links = json.GetProperty("links").EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!);
        CollectionAssert.AreEqual(new[] { "docs", "work" },
            links["ada-one"].GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray());
        Assert.AreEqual(0, links["ada-two"].GetProperty("tags").GetArrayLength());
    }

    [TestMethod]
    public async Task A_protected_limited_link_exports_its_tags_and_deleting_the_account_erases_them()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var res = await ada.PostAsJsonAsync("/api/links",
            new CreateLinkRequest("https://example.com/both", "both", MaxClicks: 5, Password: "secret-pw", Tags: ["private"]));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());

        var text = await ada.GetStringAsync("/api/profile/export");
        Assert.IsFalse(text.Contains("secret-pw"), "the export never holds a password");
        var link = JsonDocument.Parse(text).RootElement.GetProperty("links")[0];
        Assert.IsTrue(link.GetProperty("hasPassword").GetBoolean());
        Assert.AreEqual(5, link.GetProperty("maxClicks").GetInt32());
        CollectionAssert.AreEqual(new[] { "private" }, link.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray());

        var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/profile") { Content = JsonContent.Create(new { confirm = "delete" }) };
        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.SendAsync(delete)).StatusCode);
        using var scope = _factory.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Links.IgnoreQueryFilters().SingleAsync(l => l.Code == "both");
        Assert.AreEqual(0, row.Tags.Length);
        Assert.IsNull(row.PasswordHash);
        Assert.AreEqual("", row.Url);
    }

    // ---- The database ----

    [TestMethod]
    public async Task The_database_refuses_more_than_the_maximum_number_of_tags()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await CreateAsync(ada, "ada-one");
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tooMany = Enumerable.Range(0, LinkRules.MaxTags + 1).Select(i => $"t{i}").ToArray();
        await Assert.ThrowsExactlyAsync<Npgsql.PostgresException>(() =>
            db.Links.Where(l => l.Code == "ada-one").ExecuteUpdateAsync(s => s.SetProperty(l => l.Tags, tooMany)));
    }
}
