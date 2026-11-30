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

[TestClass]
public sealed class ApiKeyTests : IDisposable
{
    private readonly OviApiFactory _factory = new(new()
    {
        ["Auth:AdminEmails"] = "boss@example.com",
    });

    public void Dispose() => _factory.Dispose();

    private static async Task<CreatedApiKeyResponse> MakeKeyAsync(HttpClient session, string name = "CLI")
    {
        var res = await session.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest(name));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<CreatedApiKeyResponse>())!;
    }

    private HttpClient WithKey(string key)
    {
        var client = _factory.CreateUnauthedClient();
        client.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, key);
        return client;
    }

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // ---- Making and listing ----

    [TestMethod]
    public async Task A_new_key_is_shown_once_and_stored_only_as_a_hash()
    {
        var session = await _factory.CreateUserClientAsync("ada");
        var made = await MakeKeyAsync(session, "  Laptop  ");

        Assert.IsTrue(PersonalApiKeys.LooksLikeKey(made.Key), made.Key);
        Assert.AreEqual("Laptop", made.Info.Name);
        Assert.AreEqual(made.Key[..8], made.Info.Prefix);

        var listJson = await (await session.GetAsync("/api/keys")).Content.ReadAsStringAsync();
        Assert.IsFalse(listJson.Contains(made.Key), "the list must never contain the key");
        var list = JsonSerializer.Deserialize<List<ApiKeyResponse>>(listJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.AreEqual(1, list.Count);
        Assert.AreEqual("Laptop", list[0].Name);
        Assert.IsNull(list[0].LastUsedAt);

        var row = await InDb(db => db.ApiKeys.SingleAsync());
        Assert.AreNotEqual(made.Key, row.KeyHash);
        Assert.AreEqual(PersonalApiKeys.Hash(made.Key), row.KeyHash);
        Assert.AreEqual(64, row.KeyHash.Length);
    }

    [TestMethod]
    public async Task Every_key_is_different()
    {
        var session = await _factory.CreateUserClientAsync("ada");
        var a = await MakeKeyAsync(session, "a");
        var b = await MakeKeyAsync(session, "b");
        Assert.AreNotEqual(a.Key, b.Key);
        Assert.AreNotEqual(a.Info.Id, b.Info.Id);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("bad\nname")]
    [DataRow("evil\u202Ename")]
    [DataRow("zero\u200Bwidth")]
    public async Task A_key_needs_a_clean_name(string? name)
    {
        var session = await _factory.CreateUserClientAsync("ada");
        var res = await session.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest(name));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.AreEqual(0, await InDb(db => db.ApiKeys.CountAsync()));
    }

    [TestMethod]
    public async Task A_name_over_64_characters_is_refused_and_exactly_64_is_fine()
    {
        var session = await _factory.CreateUserClientAsync("ada");
        Assert.AreEqual(HttpStatusCode.BadRequest, (await session.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest(new string('x', 65)))).StatusCode);
        await MakeKeyAsync(session, new string('x', 64));
    }

    [TestMethod]
    public async Task An_account_can_have_five_keys_and_a_sixth_is_refused_until_one_is_revoked()
    {
        var session = await _factory.CreateUserClientAsync("ada");
        var made = new List<CreatedApiKeyResponse>();
        for (var i = 0; i < PersonalApiKeys.MaxPerUser; i++) made.Add(await MakeKeyAsync(session, $"k{i}"));

        var sixth = await session.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("one too many"));
        Assert.AreEqual(HttpStatusCode.Conflict, sixth.StatusCode);
        Assert.AreEqual(PersonalApiKeys.MaxPerUser, await InDb(db => db.ApiKeys.CountAsync()));

        Assert.AreEqual(HttpStatusCode.NoContent, (await session.DeleteAsync($"/api/keys/{made[0].Info.Id}")).StatusCode);
        await MakeKeyAsync(session, "fits now");

        // The limit is per account: someone else still has all five.
        var bob = await _factory.CreateUserClientAsync("bob");
        await MakeKeyAsync(bob, "bobs");
    }

    [TestMethod]
    public async Task Keys_are_listed_per_account()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        await MakeKeyAsync(ada, "adas");
        var list = await bob.GetFromJsonAsync<List<ApiKeyResponse>>("/api/keys");
        Assert.AreEqual(0, list!.Count);
    }

    // ---- Using a key ----

    [TestMethod]
    public async Task A_key_acts_as_its_owner_and_sees_only_their_links()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        var adaKey = WithKey((await MakeKeyAsync(ada)).Key);

        // No X-Ovi-Request header: a key doesn't need the browser's CSRF header.
        var created = await adaKey.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/from-key"));
        Assert.AreEqual(HttpStatusCode.Created, created.StatusCode, await created.Content.ReadAsStringAsync());
        var mine = (await created.Content.ReadFromJsonAsync<LinkResponse>())!;
        var bobs = (await (await bob.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/bobs"))).Content.ReadFromJsonAsync<LinkResponse>())!;

        // The link belongs to Ada's account, so Ada's browser session sees it too.
        var adaList = await ada.GetFromJsonAsync<PagedResponse<LinkResponse>>("/api/links");
        CollectionAssert.AreEqual(new[] { mine.Code }, adaList!.Items.Select(l => l.Code).ToArray());

        var keyList = await adaKey.GetFromJsonAsync<PagedResponse<LinkResponse>>("/api/links");
        CollectionAssert.AreEqual(new[] { mine.Code }, keyList!.Items.Select(l => l.Code).ToArray());

        // Another user's link can't be read, changed, measured or deleted.
        Assert.AreEqual(HttpStatusCode.NotFound, (await adaKey.GetAsync($"/api/links/{bobs.Code}")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await adaKey.GetAsync($"/api/links/{bobs.Code}/stats")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await adaKey.PatchAsJsonAsync($"/api/links/{bobs.Code}", new UpdateLinkRequest(Url: "https://evil.example"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await adaKey.DeleteAsync($"/api/links/{bobs.Code}")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await bob.GetAsync($"/api/links/{bobs.Code}")).StatusCode);

        // Its own link can be changed and removed.
        Assert.AreEqual(HttpStatusCode.OK, (await adaKey.PatchAsJsonAsync($"/api/links/{mine.Code}", new UpdateLinkRequest(Url: "https://example.com/changed"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, (await adaKey.DeleteAsync($"/api/links/{mine.Code}")).StatusCode);
    }

    [TestMethod]
    public async Task A_key_can_use_custom_codes_like_a_signed_in_user()
    {
        var key = WithKey((await MakeKeyAsync(await _factory.CreateUserClientAsync("ada"))).Key);
        var res = await key.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/x", CustomCode: "my-code"));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task A_key_never_reaches_admin_routes_even_when_its_owner_is_an_admin()
    {
        var boss = await _factory.CreateUserClientAsync("boss");
        Assert.AreEqual(HttpStatusCode.OK, (await boss.GetAsync("/api/admin/overview")).StatusCode, "the session is an admin");

        var key = WithKey((await MakeKeyAsync(boss)).Key);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.GetAsync("/api/admin/overview")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.GetAsync("/api/admin/links")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.PostAsync("/api/admin/users/1/block", null)).StatusCode);

        var session = await key.GetFromJsonAsync<SessionResponse>("/api/session");
        Assert.IsFalse(session!.Admin);
        Assert.IsFalse(session.User!.IsAdmin);
    }

    [TestMethod]
    public async Task A_key_sees_only_its_owners_links_even_when_the_owner_is_an_admin()
    {
        var boss = await _factory.CreateUserClientAsync("boss");
        var bob = await _factory.CreateUserClientAsync("bob");
        var bobs = (await (await bob.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/bobs"))).Content.ReadFromJsonAsync<LinkResponse>())!;

        Assert.AreEqual(HttpStatusCode.OK, (await boss.GetAsync($"/api/links/{bobs.Code}")).StatusCode, "an admin session sees every link");
        var key = WithKey((await MakeKeyAsync(boss)).Key);
        Assert.AreEqual(HttpStatusCode.NotFound, (await key.GetAsync($"/api/links/{bobs.Code}")).StatusCode);
    }

    [TestMethod]
    public async Task A_key_cannot_make_list_or_revoke_keys()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await MakeKeyAsync(ada);
        var key = WithKey(made.Key);

        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.GetAsync("/api/keys")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("sneaky"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.DeleteAsync($"/api/keys/{made.Info.Id}")).StatusCode);
        Assert.AreEqual(1, await InDb(db => db.ApiKeys.CountAsync()));
    }

    [TestMethod]
    public async Task Visitors_and_the_admin_api_key_cannot_manage_keys()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await _factory.CreateUnauthedClient().GetAsync("/api/keys")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await _factory.CreateUnauthedClient().PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("x"))).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await _factory.CreateAuthedClient().GetAsync("/api/keys")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await _factory.CreateAuthedClient().PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("x"))).StatusCode);
    }

    [TestMethod]
    public async Task Managing_keys_from_a_browser_session_needs_the_csrf_header()
    {
        var noHeader = await _factory.CreateUserClientAsync("ada", csrfHeader: false);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await noHeader.PostAsJsonAsync("/api/keys", new CreateApiKeyRequest("x"))).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.ApiKeys.CountAsync()));
    }

    // ---- Revoking ----

    [TestMethod]
    public async Task A_revoked_key_stops_working_at_once()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await MakeKeyAsync(ada);
        var key = WithKey(made.Key);
        Assert.AreEqual(HttpStatusCode.OK, (await key.GetAsync("/api/session")).StatusCode);

        Assert.AreEqual(HttpStatusCode.NoContent, (await ada.DeleteAsync($"/api/keys/{made.Info.Id}")).StatusCode);

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await key.GetAsync("/api/links")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await key.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com"))).StatusCode);
        Assert.AreEqual(0, (await ada.GetFromJsonAsync<List<ApiKeyResponse>>("/api/keys"))!.Count);
    }

    [TestMethod]
    public async Task Revoking_one_key_leaves_the_others_working()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var first = await MakeKeyAsync(ada, "first");
        var second = await MakeKeyAsync(ada, "second");
        await ada.DeleteAsync($"/api/keys/{first.Info.Id}");
        Assert.AreEqual(HttpStatusCode.OK, (await WithKey(second.Key).GetAsync("/api/links")).StatusCode);
    }

    [TestMethod]
    public async Task Nobody_can_revoke_someone_elses_key()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var bob = await _factory.CreateUserClientAsync("bob");
        var made = await MakeKeyAsync(ada);

        Assert.AreEqual(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/keys/{made.Info.Id}")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await bob.DeleteAsync("/api/keys/99999")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await WithKey(made.Key).GetAsync("/api/links")).StatusCode);
    }

    // ---- Wrong keys, suspended accounts, bookkeeping ----

    [TestMethod]
    public async Task A_key_that_was_never_issued_is_refused()
    {
        var forged = WithKey(PersonalApiKeys.NewKey());
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/links")).StatusCode);
        // A key with the right look but one character changed is just as wrong.
        var real = (await MakeKeyAsync(await _factory.CreateUserClientAsync("ada"))).Key;
        var tampered = real[..^1] + (real[^1] == 'A' ? 'B' : 'A');
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await WithKey(tampered).GetAsync("/api/links")).StatusCode);
    }

    [TestMethod]
    public async Task Keys_that_are_cut_short_extended_or_in_the_wrong_case_are_refused()
    {
        var real = (await MakeKeyAsync(await _factory.CreateUserClientAsync("ada"))).Key;
        foreach (var bad in new[] { real[..^1], real + "x", real.ToUpperInvariant(), "OVI_" + real[4..] })
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await WithKey(bad).GetAsync("/api/links")).StatusCode, bad);
    }

    [TestMethod]
    public async Task Wrong_keys_are_throttled_per_client()
    {
        using var factory = new OviApiFactory(new() { ["RateLimits:ApiKeyFailuresPerMinute"] = "3" });
        var real = (await MakeKeyAsync(await factory.CreateUserClientAsync("ada"))).Key;
        HttpClient With(string key)
        {
            var client = factory.CreateUnauthedClient();
            client.DefaultRequestHeaders.Add(CallerFilter.ApiKeyHeader, key);
            return client;
        }

        var wrong = With(PersonalApiKeys.NewKey());
        for (var i = 0; i < 3; i++) Assert.AreEqual(HttpStatusCode.Unauthorized, (await wrong.GetAsync("/api/links")).StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await wrong.GetAsync("/api/links")).StatusCode);
        // Once a client has used up its wrong-key budget it is refused for the minute, whatever key it sends.
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await With(real).GetAsync("/api/links")).StatusCode);
        factory.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.AreEqual(HttpStatusCode.OK, (await With(real).GetAsync("/api/links")).StatusCode);
    }

    [TestMethod]
    public async Task A_suspended_account_s_keys_stop_working_and_work_again_when_unsuspended()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var key = WithKey((await MakeKeyAsync(ada)).Key);
        Assert.AreEqual(HttpStatusCode.OK, (await key.GetAsync("/api/links")).StatusCode);

        var id = await InDb(db => db.Users.Where(u => u.ProviderKey == "ada").Select(u => u.Id).SingleAsync());
        await InDb(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.BlockedAt, _factory.Time.GetUtcNow().UtcDateTime)));
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.GetAsync("/api/links")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await key.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com"))).StatusCode);

        await InDb(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.BlockedAt, (DateTime?)null)));
        Assert.AreEqual(HttpStatusCode.OK, (await key.GetAsync("/api/links")).StatusCode);
    }

    [TestMethod]
    public async Task Last_used_is_recorded_but_written_at_most_once_an_hour()
    {
        var ada = await _factory.CreateUserClientAsync("ada");
        var made = await MakeKeyAsync(ada);
        var key = WithKey(made.Key);

        await key.GetAsync("/api/links");
        var first = (await InDb(db => db.ApiKeys.SingleAsync())).LastUsedAt;
        Assert.AreEqual(_factory.Time.GetUtcNow().UtcDateTime, first);

        _factory.Time.Advance(TimeSpan.FromMinutes(30));
        await key.GetAsync("/api/links");
        Assert.AreEqual(first, (await InDb(db => db.ApiKeys.SingleAsync())).LastUsedAt);

        _factory.Time.Advance(TimeSpan.FromMinutes(31));
        await key.GetAsync("/api/links");
        Assert.AreEqual(_factory.Time.GetUtcNow().UtcDateTime, (await InDb(db => db.ApiKeys.SingleAsync())).LastUsedAt);
        Assert.IsNotNull((await ada.GetFromJsonAsync<List<ApiKeyResponse>>("/api/keys"))![0].LastUsedAt);
    }

    [TestMethod]
    public async Task Deleting_an_account_deletes_its_keys()
    {
        var made = await MakeKeyAsync(await _factory.CreateUserClientAsync("ada"));
        await InDb(db => db.Users.Where(u => u.ProviderKey == "ada").ExecuteDeleteAsync());
        Assert.AreEqual(0, await InDb(db => db.ApiKeys.CountAsync()));
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await WithKey(made.Key).GetAsync("/api/links")).StatusCode);
    }

    [TestMethod]
    public async Task The_admin_api_key_still_works_as_before()
    {
        Assert.AreEqual(HttpStatusCode.OK, (await _factory.CreateAuthedClient().GetAsync("/api/admin/overview")).StatusCode);
    }

    [TestMethod]
    public async Task Keys_are_never_written_to_the_logs()
    {
        var made = await MakeKeyAsync(await _factory.CreateUserClientAsync("ada"));
        await WithKey(made.Key).GetAsync("/api/links");
        await WithKey(PersonalApiKeys.NewKey()).GetAsync("/api/links");
        Assert.IsFalse(_factory.Logs.Entries.Any(e => e.Text.Contains(made.Key)), "the key was logged");
    }
}
