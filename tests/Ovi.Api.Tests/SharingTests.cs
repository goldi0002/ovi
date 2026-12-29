using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>What link previews, search engines and link checkers get: per-page share cards, bio cards and HEAD requests.</summary>
[TestClass]
public sealed class SharingTests
{
    private const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ovi.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Ovi.sln not found above the test output.");
    }

    /// <summary>The app with the real index.html, so a change to its markup that breaks a swap is caught.</summary>
    private static OviApiFactory WithUi(Dictionary<string, string?>? settings = null)
    {
        var root = Directory.CreateTempSubdirectory("ovi-ui-").FullName;
        File.Copy(Path.Combine(RepoRoot(), "web", "index.html"), Path.Combine(root, "index.html"));
        File.WriteAllText(Path.Combine(root, "favicon.svg"), "<svg xmlns='http://www.w3.org/2000/svg'/>");
        return new OviApiFactory(settings, webRoot: root);
    }

    private static Task<HttpResponseMessage> Head(HttpClient client, string path, string? userAgent = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Head, path);
        if (userAgent is not null) request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        return client.SendAsync(request);
    }

    private static async Task<Link> LinkInDb(OviApiFactory factory, string code)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Links.AsNoTracking().SingleAsync(l => l.Code == code);
    }

    [TestMethod]
    [DataRow("/privacy", true)]
    [DataRow("/terms", true)]
    [DataRow("/report", false)]
    public async Task Other_public_pages_have_their_own_title_and_only_indexable_ones_a_canonical(string path, bool indexable)
    {
        using var factory = WithUi();
        var res = await factory.CreateUnauthedClient().GetAsync(path);
        var body = await res.Content.ReadAsStringAsync();
        var title = WebUtility.HtmlEncode(PageMeta.Others[path].Title);

        Assert.Contains($"<title>{title}</title>", body);
        Assert.Contains($"name=\"twitter:title\" content=\"{title}\"", body);
        Assert.AreEqual(indexable, body.Contains("rel=\"canonical\""));
        Assert.AreEqual(!indexable, res.Headers.Contains("X-Robots-Tag"));
    }

    [TestMethod]
    public async Task Each_public_page_has_its_own_text_without_javascript_and_only_home_has_the_faq_data()
    {
        using var factory = WithUi();
        var client = factory.CreateUnauthedClient();

        var home = await client.GetStringAsync("/");
        Assert.Contains("\"FAQPage\"", home);
        Assert.Contains("<h1>Ovi — free, open-source short links", home);

        var headings = new HashSet<string>();
        foreach (var path in PageMeta.Guides.Keys.Concat(PageMeta.Others.Keys))
        {
            var body = await client.GetStringAsync(path);
            Assert.DoesNotContain("FAQPage", body, path);
            Assert.Contains("\"WebApplication\"", body, path);
            Assert.AreEqual(1, Regex.Count(body, "<noscript>"), path);
            Assert.IsTrue(headings.Add(Regex.Match(body, "<h1>(.*?)</h1>").Groups[1].Value), $"{path} repeats another page's heading");
        }
        Assert.DoesNotContain("FAQPage", await client.GetStringAsync("/links"));
    }

    [TestMethod]
    public void Every_guide_has_a_1200_by_630_share_image_of_its_own()
    {
        Assert.AreEqual(PageMeta.Guides.Count, PageMeta.Guides.Values.Select(m => m.Image).Distinct().Count());
        foreach (var meta in PageMeta.Guides.Values)
        {
            var bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "web", "public", meta.Image.TrimStart('/')));
            Assert.AreEqual(1200, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)), meta.Image);
            Assert.AreEqual(630, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)), meta.Image);
        }
    }

    [TestMethod]
    [DataRow("@getovi", "@getovi")]
    [DataRow("getovi", "@getovi")]
    [DataRow("", null)]
    [DataRow("\"><script>", null)]
    [DataRow("name_longer_than_15", null)]
    public async Task The_twitter_handle_is_named_only_when_it_is_set_and_valid(string setting, string? expected)
    {
        using var factory = WithUi(new() { ["App:TwitterHandle"] = setting });
        var body = await factory.CreateUnauthedClient().GetStringAsync("/");

        Assert.Contains("name=\"twitter:image:alt\"", body);
        if (expected is null) Assert.DoesNotContain("twitter:site", body);
        else Assert.Contains($"<meta name=\"twitter:site\" content=\"{expected}\">", body);
    }

    [TestMethod]
    public async Task Robots_lets_crawlers_read_the_noindex_on_private_pages()
    {
        using var factory = WithUi();
        var client = factory.CreateUnauthedClient();
        var robots = await client.GetStringAsync("/robots.txt");
        foreach (var path in new[] { "/links", "/admin", "/report", "/profile" })
        {
            Assert.DoesNotContain($"Disallow: {path}", robots);
            Assert.AreEqual("noindex, follow", (await client.GetAsync(path)).Headers.GetValues("X-Robots-Tag").Single(), path);
        }
        Assert.Contains("Disallow: /api/", robots);
        Assert.Contains("Disallow: /auth/", robots);
    }

    [TestMethod]
    public async Task A_bio_page_is_shared_under_its_own_title_with_the_owners_text_encoded()
    {
        using var factory = WithUi();
        var ada = await factory.CreateUserClientAsync("ada");
        var saved = await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada </title><script>x", "Maths \"&\" engines",
            [new BioEntryRequest(null, "My <b>blog</b>", "https://blog.example.com/secret-path")]));
        Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode);

        var res = await factory.CreateUnauthedClient().GetAsync("/b/Ada");
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("<title>Ada &lt;/title&gt;&lt;script&gt;x</title>", body);
        Assert.Contains("property=\"og:title\" content=\"Ada &lt;/title&gt;&lt;script&gt;x\"", body);
        Assert.Contains("name=\"twitter:description\" content=\"Maths &quot;&amp;&quot; engines\"", body);
        Assert.Contains("My &lt;b&gt;blog&lt;/b&gt;</a>", body);
        Assert.DoesNotContain("<script>x", body);
        Assert.DoesNotContain("secret-path", body, "destinations are reached through /b/handle/id");
        Assert.AreEqual("noindex, follow", res.Headers.GetValues("X-Robots-Tag").Single());
    }

    [TestMethod]
    public async Task A_missing_bio_page_and_a_suspended_owners_say_nothing_of_their_own()
    {
        using var factory = WithUi();
        var ada = await factory.CreateUserClientAsync("ada");
        await ada.PutAsJsonAsync("/api/bio", new SaveBioRequest("ada", "Ada's page", null, [new BioEntryRequest(null, "Blog", "https://blog.example.com/")]));
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.BlockedAt, DateTime.UtcNow));

        var client = factory.CreateUnauthedClient();
        foreach (var path in new[] { "/b/ada", "/b/nobody" })
        {
            var res = await client.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Ada", body);
            Assert.Contains("<title>Ovi — Short links with QR codes and click stats</title>", body);
        }
    }

    [TestMethod]
    [DataRow("/", HttpStatusCode.OK)]
    [DataRow("/self-host", HttpStatusCode.OK)]
    [DataRow("/favicon.svg", HttpStatusCode.OK)]
    [DataRow("/robots.txt", HttpStatusCode.OK)]
    [DataRow("/health/live", HttpStatusCode.OK)]
    [DataRow("/no-such-link", HttpStatusCode.NotFound)]
    [DataRow("/api/session", HttpStatusCode.MethodNotAllowed)]
    [DataRow("/api/links", HttpStatusCode.MethodNotAllowed)]
    [DataRow("/auth/login/google", HttpStatusCode.MethodNotAllowed)]
    public async Task Head_answers_like_get_without_a_body_except_on_the_api_and_sign_in(string path, HttpStatusCode expected)
    {
        using var factory = WithUi();
        var res = await Head(factory.CreateUnauthedClient(), path);

        Assert.AreEqual(expected, res.StatusCode);
        if (expected != HttpStatusCode.MethodNotAllowed) Assert.AreEqual(0, (await res.Content.ReadAsByteArrayAsync()).Length);
    }

    [TestMethod]
    public async Task Head_on_a_short_link_redirects_but_never_counts_or_uses_a_click()
    {
        using var factory = WithUi();
        var client = factory.CreateAuthedClient();
        await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/a", "checked"));
        await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/b", "one-time") { MaxClicks = 1 });

        var res = await Head(client, "/checked", Browser);
        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("https://example.com/a", res.Headers.Location!.ToString());
        Assert.AreEqual(0, (await LinkInDb(factory, "checked")).Clicks);

        var limited = await Head(client, "/one-time", Browser);
        Assert.AreEqual(HttpStatusCode.Forbidden, limited.StatusCode);
        Assert.IsNull(limited.Headers.Location);
        Assert.AreEqual(0, (await LinkInDb(factory, "one-time")).Uses);

        // The person who opens it afterwards still gets there, and is counted.
        var get = new HttpRequestMessage(HttpMethod.Get, "/one-time");
        get.Headers.TryAddWithoutValidation("User-Agent", Browser);
        Assert.AreEqual(HttpStatusCode.Redirect, (await client.SendAsync(get)).StatusCode);
        Assert.AreEqual(1, (await LinkInDb(factory, "one-time")).Uses);
    }
}
