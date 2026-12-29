using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Accounts;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>Google and GitHub sign-ins with the same verified email open one account, and older duplicates are merged into it.</summary>
[TestClass]
public sealed class JoinedAccountTests : IDisposable
{
    private const string Ada = "ada@example.com";
    private readonly OviApiFactory _factory = new(new() { ["Auth:AdminEmails"] = "boss@example.com", ["Clicks:DedupeSeconds"] = "0" });

    public void Dispose() => _factory.Dispose();

    private Task<HttpClient> SignIn(string provider, string key, string email = Ada, bool verified = true) =>
        _factory.CreateUserClientAsync(key, emailVerified: verified, provider: provider, email: email);

    private async Task<T> InDb<T>(Func<AppDbContext, Task<T>> read)
    {
        using var scope = _factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> Users() => InDb(db => db.Users.CountAsync());

    private Task<int> UserOf(string key) => InDb(db => db.UserLogins.Where(l => l.ProviderKey == key).Select(l => l.UserId).SingleAsync());

    private static async Task<string> Shorten(HttpClient client, string code)
    {
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/" + code, code, Tags: ["work"]));
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        return code;
    }

    private static async Task<string[]> Codes(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>("/api/links")).GetProperty("items").EnumerateArray().Select(l => l.GetProperty("code").GetString()!).Order()];

    /// <summary>
    /// Two accounts of one person, as they were made before accounts were joined: Google first, then GitHub.
    /// They sign in with different emails, then get the same one in the database.
    /// </summary>
    private async Task<(HttpClient Google, HttpClient GitHub)> Duplicates()
    {
        var google = await SignIn("google", "g-1", "one@example.com");
        _factory.Time.Advance(TimeSpan.FromDays(1));
        var github = await SignIn("github", "h-1", "two@example.com");
        await InDb(async db =>
        {
            await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, Ada));
            return await db.UserLogins.ExecuteUpdateAsync(s => s.SetProperty(l => l.Email, Ada));
        });
        Assert.AreEqual(2, await Users());
        return (google, github);
    }

    [TestMethod]
    [DataRow("google", "github")]
    [DataRow("github", "google")]
    public async Task The_same_verified_email_opens_the_same_account_from_either_provider(string first, string second)
    {
        var before = await SignIn(first, "a-1", "Ada@Example.com");
        await Shorten(before, "mine");

        var after = await SignIn(second, "b-1", "ada@example.COM");

        Assert.AreEqual(1, await Users());
        CollectionAssert.AreEqual(new[] { "mine" }, await Codes(after));
        CollectionAssert.AreEqual(new[] { "mine" }, await Codes(before), "the first session goes on working");
        var profile = await after.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.AreEqual(second, profile.GetProperty("provider").GetString());
        CollectionAssert.AreEqual(new[] { "github", "google" }, profile.GetProperty("signIns").EnumerateArray().Select(p => p.GetString()).ToArray());
        // And back again: neither way in makes a new account.
        await SignIn(first, "a-1");
        Assert.AreEqual(1, await Users());
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task An_unverified_email_never_opens_or_joins_someone_elses_account(bool firstVerified, bool secondVerified)
    {
        var owner = await SignIn("google", "g-1", verified: firstVerified);
        await Shorten(owner, "private");

        var other = await SignIn("github", "h-1", verified: secondVerified);

        Assert.AreEqual(2, await Users());
        Assert.IsEmpty(await Codes(other));
        // Nor on a later sign-in.
        await SignIn("google", "g-1", verified: firstVerified);
        await SignIn("github", "h-1", verified: secondVerified);
        Assert.AreEqual(2, await Users());
    }

    [TestMethod]
    public async Task Different_emails_stay_different_accounts()
    {
        await SignIn("google", "g-1", "ada@example.com");
        await SignIn("github", "h-1", "ada@example.org");
        Assert.AreEqual(2, await Users());
    }

    [TestMethod]
    [DataRow("google", "g-1")]
    [DataRow("github", "h-1")]
    public async Task Duplicates_merge_into_the_older_account_with_everything_they_had(string provider, string key)
    {
        var (google, github) = await Duplicates();
        var oldest = await UserOf("g-1");
        await Shorten(google, "from-google");
        await Shorten(github, "from-github");
        await Shorten(github, "deleted");
        Assert.AreEqual(HttpStatusCode.NoContent, (await github.DeleteAsync("/api/links/deleted")).StatusCode);
        var visit = new HttpRequestMessage(HttpMethod.Get, "/from-github");
        visit.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0) Chrome/130.0 Safari/537.36");
        Assert.AreEqual(HttpStatusCode.Redirect, (await _factory.CreateUnauthedClient().SendAsync(visit)).StatusCode);
        var made = await (await github.PostAsJsonAsync("/api/keys", new { name = "ci" })).Content.ReadFromJsonAsync<JsonElement>();
        await github.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada", null, [new BioEntryRequest(null, "Blog", "https://blog.example.com/")]));

        var client = await SignIn(provider, key);

        Assert.AreEqual(1, await Users());
        Assert.AreEqual(oldest, await UserOf("g-1"));
        Assert.AreEqual(oldest, await UserOf("h-1"));
        CollectionAssert.AreEqual(new[] { "from-github", "from-google" }, await Codes(client));
        var profile = await client.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.AreEqual(1, profile.GetProperty("totalClicks").GetInt32());
        Assert.AreEqual(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), profile.GetProperty("createdAt").GetDateTime());
        Assert.AreEqual(1, (await client.GetFromJsonAsync<JsonElement>("/api/tags")).GetArrayLength(), "the tags came along");
        Assert.AreEqual(oldest, await InDb(db => db.Links.IgnoreQueryFilters().Where(l => l.Code == "deleted").Select(l => l.OwnerId).SingleAsync()));
        Assert.AreEqual("ada", (await client.GetFromJsonAsync<JsonElement>("/api/bio")).GetProperty("handle").GetString());
        // A key made on the merged account still works, for the joined account.
        var script = _factory.CreateUnauthedClient();
        script.DefaultRequestHeaders.Add("X-Api-Key", made.GetProperty("key").GetString());
        CollectionAssert.AreEqual(new[] { "from-github", "from-google" }, await Codes(script));
        // The browser on the older account stays signed in; the other one's account is gone.
        Assert.AreEqual(HttpStatusCode.OK, (await google.GetAsync("/api/profile")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await github.GetAsync("/api/profile")).StatusCode);
    }

    [TestMethod]
    public async Task Accounts_that_each_have_a_link_in_bio_page_are_left_apart()
    {
        var (google, github) = await Duplicates();
        foreach (var (client, handle) in new[] { (google, "ada-g"), (github, "ada-h") })
            Assert.AreEqual(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/bio",
                new SaveBioRequest(handle, handle, null, [new BioEntryRequest(null, "Blog", "https://blog.example.com/")]))).StatusCode);

        var again = await SignIn("github", "h-1");

        Assert.AreEqual(2, await Users());
        Assert.AreEqual("ada-h", (await again.GetFromJsonAsync<JsonElement>("/api/bio")).GetProperty("handle").GetString());
        // With one of the pages gone, the next sign-in merges them.
        Assert.AreEqual(HttpStatusCode.NoContent, (await again.DeleteAsync("/api/bio")).StatusCode);
        var merged = await SignIn("github", "h-1");
        Assert.AreEqual(1, await Users());
        Assert.AreEqual("ada-g", (await merged.GetFromJsonAsync<JsonElement>("/api/bio")).GetProperty("handle").GetString());
    }

    [TestMethod]
    [DataRow("g-1")]
    [DataRow("h-1")]
    public async Task Suspending_either_account_suspends_the_joined_one_and_stops_its_links(string suspended)
    {
        var (google, github) = await Duplicates();
        await Shorten(google, "from-google");
        await Shorten(github, "from-github");
        var visitor = _factory.CreateUnauthedClient();
        var admin = _factory.CreateAuthedClient();
        var id = await UserOf(suspended);
        Assert.AreEqual(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/users/{id}/block", null)).StatusCode);
        foreach (var code in new[] { "from-google", "from-github" }) await visitor.GetAsync("/" + code); // now remembered by the redirects

        var other = suspended == "g-1" ? ("github", "h-1") : ("google", "g-1");
        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => SignIn(other.Item1, other.Item2));

        Assert.AreEqual(1, await Users());
        foreach (var code in new[] { "from-google", "from-github" })
            Assert.AreEqual(HttpStatusCode.Gone, (await visitor.GetAsync("/" + code)).StatusCode, code);
        // Restoring the one account brings everything back.
        Assert.AreEqual(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/users/{await UserOf("g-1")}/unblock", null)).StatusCode);
        Assert.HasCount(2, await Codes(await SignIn("github", "h-1")));
        Assert.AreEqual(HttpStatusCode.Redirect, (await visitor.GetAsync("/from-github")).StatusCode);
    }

    [TestMethod]
    public async Task A_suspended_person_cannot_come_back_through_the_other_provider()
    {
        await SignIn("google", "g-1");
        await _factory.CreateAuthedClient().PostAsync($"/api/admin/users/{await UserOf("g-1")}/block", null);

        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => SignIn("github", "h-1"));

        Assert.AreEqual(1, await Users());
    }

    [TestMethod]
    public async Task A_provider_that_confirms_no_email_leaves_the_confirmed_one_and_its_admin_rights_alone()
    {
        await SignIn("google", "g-1", "boss@example.com");
        await SignIn("github", "h-1", "boss@example.com");

        var client = await SignIn("github", "h-1", "", verified: false);

        var profile = await client.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.AreEqual("boss@example.com", profile.GetProperty("email").GetString());
        Assert.IsTrue(profile.GetProperty("isAdmin").GetBoolean());
        Assert.AreEqual(1, await Users());
    }

    [TestMethod]
    public async Task Many_first_sign_ins_at_once_make_one_account()
    {
        var clients = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => i % 2 == 0 ? SignIn("google", "g-1") : SignIn("github", "h-1")));

        Assert.AreEqual(1, await Users());
        Assert.AreEqual(2, await InDb(db => db.UserLogins.CountAsync()));
        foreach (var c in clients) Assert.AreEqual(HttpStatusCode.OK, (await c.GetAsync("/api/profile")).StatusCode);
    }

    [TestMethod]
    public async Task Merging_at_once_from_both_sides_works_and_loses_nothing()
    {
        var (google, github) = await Duplicates();
        await Shorten(google, "from-google");
        await Shorten(github, "from-github");

        var clients = await Task.WhenAll(SignIn("google", "g-1"), SignIn("github", "h-1"), SignIn("google", "g-1"), SignIn("github", "h-1"));

        Assert.AreEqual(1, await Users());
        foreach (var c in clients) Assert.HasCount(2, await Codes(c));
    }

    [TestMethod]
    public async Task An_account_without_a_login_row_is_found_and_given_one()
    {
        // The version before this one made accounts without login rows, and can still be running while this one is deployed.
        var id = await InDb(async db =>
        {
            var user = new User { Provider = "github", ProviderKey = "h-9", Name = "Ada", Email = Ada, EmailVerified = true, CreatedAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user.Id;
        });

        await SignIn("github", "h-9");

        Assert.AreEqual(1, await Users());
        Assert.AreEqual(id, await UserOf("h-9"));
    }

    [TestMethod]
    public async Task The_export_lists_every_sign_in_and_deleting_the_account_forgets_them()
    {
        await SignIn("google", "g-1");
        var client = await SignIn("github", "h-1");

        var export = await client.GetFromJsonAsync<JsonElement>("/api/profile/export");
        CollectionAssert.AreEqual(new[] { "github", "google" },
            export.GetProperty("account").GetProperty("signIns").EnumerateArray().Select(s => s.GetProperty("provider").GetString()).ToArray());

        var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/profile") { Content = JsonContent.Create(new { confirm = "delete" }) };
        Assert.AreEqual(HttpStatusCode.NoContent, (await client.SendAsync(delete)).StatusCode);
        Assert.AreEqual(0, await InDb(db => db.UserLogins.CountAsync()));
        Assert.IsEmpty(await Codes(await SignIn("google", "g-1")));
    }

    [TestMethod]
    public async Task The_migration_gives_every_existing_account_its_sign_in()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(PostgresFixture.NewDatabase()).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("AddLinkTags");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Provider", "ProviderKey", "Name", "Email", "EmailVerified", "SecurityStamp", "CreatedAt", "LastLoginAt")
            VALUES ('google', 'g-1', 'Ada', 'Ada@Example.com', true, 'a', now() - interval '2 days', now()),
                   ('github', 'h-1', 'Ada', 'ada@example.com', true, 'b', now(), now()),
                   ('github', 'h-2', 'Bob', NULL, false, 'c', now(), now())
            """);

        await migrator.MigrateAsync();

        Assert.AreEqual(3, await db.UserLogins.CountAsync());
        Assert.AreEqual(2, await db.UserLogins.CountAsync(l => l.Email == Ada && l.EmailVerified));
        Assert.AreEqual(3, await db.Users.CountAsync(), "the migration itself merges nothing");
        // The next sign-in does.
        var user = await UserSignIn.UpsertAsync(db, TimeProvider.System, "github", "h-1", "Ada", Ada, emailVerified: true);
        Assert.AreEqual("a", user.SecurityStamp);
        Assert.AreEqual(2, await db.Users.CountAsync());
        await db.Database.EnsureDeletedAsync();
    }
}
