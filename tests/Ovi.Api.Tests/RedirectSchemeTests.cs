using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>
/// The redirects only ever send visitors to http or https addresses. The API never stores anything else, so these tests
/// write the rows straight into the database, as a manual fix, an import or an attacker with database access could.
/// </summary>
[TestClass]
public sealed class RedirectSchemeTests
{
    public static IEnumerable<object[]> UnsafeUrls =>
    [
        ["javascript:alert(document.domain)"],
        ["JavaScript:alert(1)"],
        ["data:text/html,<script>alert(1)</script>"],
        ["vbscript:msgbox(1)"],
        ["file:///etc/passwd"],
        ["ftp://files.example/"],
        ["/relative/path"],                 // an absolute file:// URI to .NET on Linux, never a web address
        ["//evil.example/"],
        ["not a url"],
        [""],
    ];

    [TestMethod]
    [DataRow("https://example.com/x")]
    [DataRow("http://example.com/x")]
    [DataRow("HTTPS://EXAMPLE.COM/")]
    public void IsWebUrl_accepts_http_and_https(string url) => Assert.IsTrue(LinkRules.IsWebUrl(url), url);

    [TestMethod]
    [DynamicData(nameof(UnsafeUrls))]
    public void IsWebUrl_refuses_everything_else(string url) => Assert.IsFalse(LinkRules.IsWebUrl(url), url);

    private static async Task AddLinkAsync(OviApiFactory factory, string code, string url)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Links.Add(new Link { Code = code, Url = url, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    [TestMethod]
    [DynamicData(nameof(UnsafeUrls))]
    public async Task A_short_link_with_a_stored_non_web_url_is_disabled_not_followed(string url)
    {
        using var factory = new OviApiFactory();
        await AddLinkAsync(factory, "badscheme", url);
        var client = factory.CreateUnauthedClient();

        var visit = await client.GetAsync("/badscheme");
        Assert.AreEqual(HttpStatusCode.Gone, visit.StatusCode, url);
        Assert.IsNull(visit.Headers.Location, url);
        Assert.AreEqual(HttpStatusCode.Gone, (await client.GetAsync("/badscheme/qr")).StatusCode, url);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.AreEqual(0, (await db.Links.SingleAsync(l => l.Code == "badscheme")).Clicks, "a refused visit isn't a click");
    }

    [TestMethod]
    public async Task A_browser_gets_the_disabled_page()
    {
        using var factory = new OviApiFactory(webRoot: FakeUi());
        await AddLinkAsync(factory, "jsscheme", "javascript:alert(1)");
        var req = new HttpRequestMessage(HttpMethod.Get, "/jsscheme");
        req.Headers.TryAddWithoutValidation("Accept", "text/html");

        var res = await factory.CreateUnauthedClient().SendAsync(req);

        Assert.AreEqual(HttpStatusCode.Gone, res.StatusCode);
        Assert.AreEqual("text/html", res.Content.Headers.ContentType!.MediaType);
        Assert.IsFalse((await res.Content.ReadAsStringAsync()).Contains("javascript:alert", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task A_link_in_bio_entry_with_a_stored_non_web_url_is_disabled_not_followed()
    {
        using var factory = new OviApiFactory();
        int entryId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = new User { Provider = "github", ProviderKey = "bio-owner", Name = "Owner", CreatedAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            var page = new BioPage
            {
                UserId = user.Id, Handle = "schemes", Title = "Mine", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                Entries = [new BioEntry { Position = 0, Label = "Bad", Url = "javascript:alert(1)" }],
            };
            db.BioPages.Add(page);
            await db.SaveChangesAsync();
            entryId = page.Entries[0].Id;
        }

        var res = await factory.CreateUnauthedClient().GetAsync($"/b/schemes/{entryId}");

        Assert.AreEqual(HttpStatusCode.Gone, res.StatusCode);
        Assert.IsNull(res.Headers.Location);
    }

    [TestMethod]
    public async Task Ordinary_links_still_redirect()
    {
        using var factory = new OviApiFactory();
        await AddLinkAsync(factory, "goodscheme", "https://example.com/ok");

        var res = await factory.CreateUnauthedClient().GetAsync("/goodscheme");

        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("https://example.com/ok", res.Headers.Location!.OriginalString);
    }

    private static string FakeUi()
    {
        var root = Directory.CreateTempSubdirectory("ovi-ui-").FullName;
        File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><html><head><title>Ovi</title></head><body></body></html>");
        return root;
    }
}
