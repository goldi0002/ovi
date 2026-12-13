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

/// <summary>Downloading everything tied to an account (GET /api/profile/export) and deleting it (DELETE /api/profile).</summary>
[TestClass]
public sealed class AccountDataTests : IDisposable
{
    private readonly OviApiFactory _factory = new(new() { ["Auth:AdminEmails"] = "boss@example.com" });

    public void Dispose() => _factory.Dispose();

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task MakeLinkAsync(HttpClient client, string code, string url = "https://example.com/private-page")
    {
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest(url, code));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> DeleteAccount(HttpClient client, string? confirm = "delete") =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/profile") { Content = JsonContent.Create(new { confirm }) });

    private async Task ClickAsync(string code)
    {
        var res = await _factory.CreateUnauthedClient().GetAsync("/" + code);
        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
    }

    private static async Task<JsonElement> ExportAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/profile/export");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    // ---- Export ----

    [TestMethod]
    public async Task The_export_holds_the_account_links_clicks_and_key_names_as_a_download()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await MakeLinkAsync(ada, "ada-one");
        await MakeLinkAsync(ada, "ada-gone");
        await ClickAsync("ada-one");
        await ClickAsync("ada-one");
        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.DeleteAsync("/api/links/ada-gone")).StatusCode);
        var key = await (await ada.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("Laptop"))).Content.ReadFromJsonAsync<CreatedApiKeyResponse>();

        var res = await ada.GetAsync("/api/profile/export");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        StringAssert.Contains(res.Content.Headers.ContentDisposition!.ToString(), "attachment");
        StringAssert.Contains(res.Content.Headers.ContentDisposition!.FileName!, "ovi-export-2026-01-01.json");
        StringAssert.Contains(res.Headers.CacheControl!.ToString(), "no-store");
        var text = await res.Content.ReadAsStringAsync();
        Assert.IsFalse(text.Contains(key!.Key), "an export must never contain a whole API key");

        var json = JsonDocument.Parse(text).RootElement;
        Assert.IsFalse(string.IsNullOrEmpty(json.GetProperty("account").GetProperty("provider").GetString()));
        var keys = json.GetProperty("apiKeys").EnumerateArray().ToList();
        Assert.AreEqual(1, keys.Count);
        Assert.AreEqual("Laptop", keys[0].GetProperty("name").GetString());
        Assert.AreEqual(key.Info.Prefix, keys[0].GetProperty("prefix").GetString());

        var links = json.GetProperty("links").EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!);
        Assert.AreEqual(2, links.Count, "deleted links are part of what is held, and are marked");
        Assert.AreEqual(JsonValueKind.Null, links["ada-one"].GetProperty("deletedAt").ValueKind);
        Assert.AreNotEqual(JsonValueKind.Null, links["ada-gone"].GetProperty("deletedAt").ValueKind);
        Assert.AreEqual("https://example.com/private-page", links["ada-one"].GetProperty("url").GetString());
        StringAssert.EndsWith(links["ada-one"].GetProperty("shortUrl").GetString(), "/ada-one");
        Assert.AreEqual(2, links["ada-one"].GetProperty("clicks").GetInt32());

        var clicks = json.GetProperty("clicks").EnumerateArray().ToList();
        Assert.AreEqual(2, clicks.Count);
        Assert.IsTrue(clicks.All(c => c.GetProperty("code").GetString() == "ada-one"));
        Assert.IsTrue(clicks.All(c => c.TryGetProperty("device", out _) && c.TryGetProperty("referrer", out _)));
    }

    [TestMethod]
    public async Task The_export_has_nothing_from_other_accounts_or_the_admin()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await MakeLinkAsync(bob, "bob-secret", "https://example.com/bobs");
        await ClickAsync("bob-secret");
        await _factory.CreateAuthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/admins", "admin-one"));

        var json = await ExportAsync(ada);
        Assert.AreEqual(0, json.GetProperty("links").GetArrayLength());
        Assert.AreEqual(0, json.GetProperty("clicks").GetArrayLength());
        Assert.AreEqual(0, json.GetProperty("apiKeys").GetArrayLength());
    }

    [TestMethod]
    public async Task An_empty_account_exports_empty_lists()
    {
        var json = await ExportAsync(await _factory.CreateUserClientAsync("ada"));
        Assert.AreEqual(0, json.GetProperty("links").GetArrayLength());
        Assert.AreEqual(0, json.GetProperty("clicks").GetArrayLength());
        Assert.IsTrue(json.GetProperty("complete").GetBoolean(), "the marker that tells a whole file from a cut-off one");
    }

    [TestMethod]
    public async Task An_account_can_export_again_after_one_finishes()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        for (var i = 0; i < 3; i++) await ExportAsync(ada);
    }

    [TestMethod]
    public void Only_one_export_runs_per_account_at_a_time()
    {
        var guard = new ExportGuard();
        Assert.IsTrue(guard.TryAdd(1));
        Assert.IsFalse(guard.TryAdd(1));
        Assert.IsTrue(guard.TryAdd(2), "another account is not held up");
        guard.Remove(1);
        Assert.IsTrue(guard.TryAdd(1));
    }

    [TestMethod]
    public async Task The_admin_can_export_their_own_account()
    {
        var boss = await _factory.CreateUserClientAsync("boss");
        await MakeLinkAsync(boss, "boss-one");
        var json = await ExportAsync(boss);
        Assert.AreEqual(1, json.GetProperty("links").GetArrayLength());
    }

    [TestMethod]
    public async Task Export_and_delete_are_for_a_signed_in_session_only()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var key = await (await ada.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("CLI"))).Content.ReadFromJsonAsync<CreatedApiKeyResponse>();
        var withKey = _factory.CreateUnauthedClient();
        withKey.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, key!.Key);
        withKey.DefaultRequestHeaders.Add(CallerFilter.CsrfHeader, "1");
        var admin = _factory.CreateAuthedClient();
        var visitor = _factory.CreateUnauthedClient();
        visitor.DefaultRequestHeaders.Add(CallerFilter.CsrfHeader, "1");

        Assert.AreEqual(HttpStatusCode.Forbidden, (await withKey.GetAsync("/api/profile/export")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await DeleteAccount(withKey)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/profile/export")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await DeleteAccount(admin)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/profile/export")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await DeleteAccount(visitor)).StatusCode);

        Assert.AreEqual(1, await InDb(db => db.Users.CountAsync()), "a refused request deletes nothing");
        Assert.AreEqual(1, await InDb(db => db.ApiKeys.CountAsync()));
    }

    // ---- Delete ----

    [TestMethod]
    public async Task Deleting_needs_the_confirmation_word_and_nothing_goes_without_it()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await MakeLinkAsync(ada, "ada-one");

        foreach (var confirm in new string?[] { null, "", "yes", "deleted", "delete my account" })
        {
            var res = await DeleteAccount(ada, confirm);
            Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, $"confirm = {confirm ?? "null"}");
        }
        var noBody = await ada.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/profile"));
        Assert.IsTrue((int)noBody.StatusCode is 400 or 415, noBody.StatusCode.ToString());

        Assert.AreEqual(1, await InDb(db => db.Users.CountAsync()));
        Assert.AreEqual(HttpStatusCode.Redirect, (await _factory.CreateUnauthedClient().GetAsync("/ada-one")).StatusCode);
    }

    [TestMethod]
    public async Task Deleting_needs_the_csrf_header()
    {
        var ada = await _factory.CreateUserClientAsync("ada", csrfHeader: false);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await DeleteAccount(ada)).StatusCode);
        Assert.AreEqual(1, await InDb(db => db.Users.CountAsync()));
    }

    [TestMethod]
    public async Task Deleting_removes_the_account_keys_and_clicks_and_erases_where_links_pointed()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await MakeLinkAsync(ada, "ada-one", "https://example.com/adas-private-page");
        await MakeLinkAsync(ada, "ada-two");
        await MakeLinkAsync(bob, "bob-one", "https://example.com/bobs");
        await ClickAsync("ada-one");
        await ClickAsync("bob-one");
        var key = await (await ada.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("CLI"))).Content.ReadFromJsonAsync<CreatedApiKeyResponse>();
        // Tags are free text the owner chose, so they go with the account too, deleted link or not.
        Assert.AreEqual(HttpStatusCode.OK, (await ada.PatchAsJsonAsync("/api/links/ada-one", new UpdateLinkRequest(Tags: ["divorce-lawyer"]))).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await ada.PatchAsJsonAsync("/api/links/ada-two", new UpdateLinkRequest(Tags: ["job-hunt"]))).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await bob.PatchAsJsonAsync("/api/links/bob-one", new UpdateLinkRequest(Tags: ["bobs"]))).StatusCode);
        await ada.DeleteAsync("/api/links/ada-two"); // already soft-deleted: its destination must go too

        Assert.AreEqual(HttpStatusCode.NoContent, (await DeleteAccount(ada)).StatusCode);

        Assert.AreEqual(0, await InDb(db => db.Users.CountAsync(u => u.ProviderKey == "ada")));
        Assert.AreEqual(0, await InDb(db => db.ApiKeys.CountAsync()));
        var adas = await InDb(db => db.Links.IgnoreQueryFilters().Where(l => l.Code.StartsWith("ada-")).ToListAsync());
        Assert.AreEqual(2, adas.Count, "the codes stay reserved");
        Assert.IsTrue(adas.All(l => l.Url == "" && l.DeletedAt != null && l.OwnerId == null && l.Clicks == 0 && l.LastClickedAt == null));
        Assert.IsTrue(adas.All(l => l.Tags.Length == 0), "tags are erased with the account");
        CollectionAssert.AreEqual(new[] { "bobs" }, (await InDb(db => db.Links.SingleAsync(l => l.Code == "bob-one"))).Tags, "other accounts keep theirs");
        Assert.AreEqual(1, await InDb(db => db.Clicks.CountAsync()), "only bob's click is left");
        var text = await InDb(async db => string.Join("|", await db.Links.IgnoreQueryFilters().Select(l => l.Url).ToListAsync()));
        Assert.IsFalse(text.Contains("adas-private-page"));

        // Their short link no longer redirects, their key no longer works, and their session is over.
        Assert.AreEqual(HttpStatusCode.NotFound, (await _factory.CreateUnauthedClient().GetAsync("/ada-one")).StatusCode);
        var withKey = _factory.CreateUnauthedClient();
        withKey.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, key!.Key);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await withKey.GetAsync("/api/links")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await ada.GetAsync("/api/links")).StatusCode);
        var session = await (await ada.GetAsync("/api/session")).Content.ReadFromJsonAsync<SessionResponse>();
        Assert.IsNull(session!.User);

        // Nobody else is affected.
        Assert.AreEqual(HttpStatusCode.Redirect, (await _factory.CreateUnauthedClient().GetAsync("/bob-one")).StatusCode);
        Assert.AreEqual(1, (await bob.GetFromJsonAsync<JsonElement>("/api/links")).GetProperty("total").GetInt32());
    }

    [TestMethod]
    public async Task A_deleted_accounts_codes_cannot_be_taken_over()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await MakeLinkAsync(ada, "printed-on-posters");
        await DeleteAccount(ada);

        var mallory = await _factory.CreateUserClientAsync("mallory");
        var res = await mallory.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://evil.example.com", "printed-on-posters"));
        Assert.AreEqual(HttpStatusCode.Conflict, res.StatusCode);
    }

    [TestMethod]
    public async Task Signing_in_again_after_deleting_starts_a_fresh_empty_account()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await MakeLinkAsync(ada, "ada-one");
        var before = await InDb(db => db.Users.Where(u => u.ProviderKey == "ada").Select(u => u.Id).SingleAsync());
        await DeleteAccount(ada);

        var again = await _factory.CreateUserClientAsync("ada");
        var profile = await again.GetFromJsonAsync<ProfileResponse>("/api/profile");
        Assert.AreEqual(0, profile!.Links);
        Assert.AreNotEqual(before, await InDb(db => db.Users.Where(u => u.ProviderKey == "ada").Select(u => u.Id).SingleAsync()));
    }

    [TestMethod]
    public async Task Reports_about_a_deleted_accounts_links_are_kept_for_the_admin()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        await MakeLinkAsync(ada, "ada-one");
        var visitor = _factory.CreateUnauthedClient();
        visitor.DefaultRequestHeaders.Add(CallerFilter.CsrfHeader, "1");
        Assert.AreEqual(HttpStatusCode.Accepted, (await visitor.PostAsJsonAsync("/api/reports", new { link = "ada-one", reason = "spam" })).StatusCode);

        await DeleteAccount(ada);

        Assert.AreEqual(1, await InDb(db => db.LinkReports.CountAsync()));
    }

    [TestMethod]
    public async Task The_admin_can_delete_their_own_account_but_the_admin_key_keeps_working()
    {
        var boss = await _factory.CreateUserClientAsync("boss");
        await MakeLinkAsync(boss, "boss-one");
        Assert.AreEqual(HttpStatusCode.NoContent, (await DeleteAccount(boss)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await _factory.CreateAuthedClient().GetAsync("/api/admin/overview")).StatusCode);
    }
}
