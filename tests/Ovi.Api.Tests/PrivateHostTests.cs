using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>
/// Links can't point at localhost or a private network unless <c>Links:AllowPrivateHosts</c> is on: a short link to a
/// router, a dev server or a cloud metadata address makes the visitor's own browser call it.
/// </summary>
[TestClass]
public sealed class PrivateHostTests
{
    private const string Refused = "Links to local or private network addresses can't be shortened.";

    // The test server answers on "localhost", so these use other names and addresses: the self-link check would
    // otherwise refuse them first, with a different message.
    public static IEnumerable<object[]> PrivateUrls =>
    [
        ["http://127.0.0.2/"],
        ["http://10.0.0.1/admin"],
        ["http://172.16.0.1/"],
        ["http://172.31.255.255/"],
        ["http://192.168.1.1/"],
        ["http://169.254.169.254/latest/meta-data/"],
        ["http://100.64.0.1/"],
        ["http://0.0.0.0/"],
        ["http://224.0.0.1/"],
        ["http://198.18.0.1/"],
        ["http://3232235777/"],          // 192.168.1.1 written as one number
        ["http://0xa000001/"],           // 10.0.0.1 in hex
        ["http://[::]/"],
        ["http://[fd00::1]/"],
        ["http://[fe80::1]/"],
        ["http://[::ffff:10.0.0.1]/"],
        ["http://[ff02::1]/"],
        ["http://foo.localhost/"],
        ["http://printer.local/"],
        ["http://metadata.google.internal/computeMetadata/v1/"],
        ["http://router.lan/"],
        ["http://nas.home.arpa/"],
        ["http://intranet/"],
        ["https://Printer.LOCAL./"],
    ];

    public static IEnumerable<object[]> PublicUrls =>
    [
        ["https://example.com/"],
        ["https://93.184.215.14/"],
        ["https://172.32.0.1/"],         // just past 172.16.0.0/12
        ["https://100.128.0.1/"],        // just past 100.64.0.0/10
        ["https://[2606:4700:4700::1111]/"],
        ["https://local.example/"],      // "local" is only special as the last label
        ["https://localhost.example.com/"],
        ["https://internal.example/"],
    ];

    [TestMethod]
    [DynamicData(nameof(PrivateUrls))]
    public void IsPrivateHost_spots_local_and_private_addresses(string url) =>
        Assert.IsTrue(LinkRules.IsPrivateHost(new Uri(url)), url);

    [TestMethod]
    [DynamicData(nameof(PublicUrls))]
    public void IsPrivateHost_leaves_public_sites_alone(string url) =>
        Assert.IsFalse(LinkRules.IsPrivateHost(new Uri(url)), url);

    [TestMethod]
    [DynamicData(nameof(PrivateUrls))]
    public async Task Creating_a_link_to_a_private_address_is_refused(string url)
    {
        using var factory = new OviApiFactory();
        var res = await factory.CreateAuthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest(url));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, url);
        CollectionAssert.Contains((await res.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["url"], Refused);
    }

    [TestMethod]
    public async Task Anonymous_visitors_are_refused_too()
    {
        using var factory = new OviApiFactory();
        var client = factory.CreateUnauthedClient();
        client.DefaultRequestHeaders.Add("X-Ovi-Request", "1");
        var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("http://192.168.0.1/"));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [TestMethod]
    public async Task Editing_a_link_to_point_at_a_private_address_is_refused_and_keeps_the_old_url()
    {
        using var factory = new OviApiFactory();
        var client = factory.CreateAuthedClient();
        Assert.AreEqual(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/", "edited"))).StatusCode);

        var res = await client.PatchAsJsonAsync("/api/links/edited", new { url = "http://10.1.2.3/" });

        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.AreEqual("https://example.com/", (await db.Links.SingleAsync(l => l.Code == "edited")).Url);
    }

    [TestMethod]
    public async Task A_bulk_request_with_one_private_address_creates_nothing()
    {
        using var factory = new OviApiFactory();
        var res = await factory.CreateAuthedClient().PostAsJsonAsync("/api/links/bulk",
            new BulkCreateLinksRequest(["https://example.com/a", "http://169.254.169.254/"]));

        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.AreEqual(0, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Links.CountAsync());
    }

    [TestMethod]
    public async Task A_link_in_bio_entry_can_not_point_at_a_private_address()
    {
        using var factory = new OviApiFactory();
        var client = await factory.CreateUserClientAsync();
        var res = await client.PutAsJsonAsync("/api/bio", new SaveBioRequest("mypage", "Me", null,
            [new BioEntryRequest(null, "Router", "http://192.168.1.1/")]));
        Assert.AreEqual(HttpStatusCode.BadRequest, res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task The_setting_allows_private_addresses_for_a_server_on_a_private_network()
    {
        using var factory = new OviApiFactory(new() { ["Links:AllowPrivateHosts"] = "true" });
        var client = factory.CreateAuthedClient();

        foreach (var url in new[] { "http://192.168.1.1/", "http://intranet/wiki", "http://nas.home.arpa/" })
        {
            var res = await client.PostAsJsonAsync("/api/links", new CreateLinkRequest(url));
            Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, url + ": " + await res.Content.ReadAsStringAsync());
        }

        // Pointing back at the shortener itself is still refused.
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/links", new CreateLinkRequest("http://localhost/abc"))).StatusCode);
    }

    [TestMethod]
    public async Task Links_made_before_the_rule_keep_redirecting()
    {
        using var factory = new OviApiFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Links.Add(new Link { Code = "oldlan", Url = "http://192.168.1.10/wiki", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var res = await factory.CreateUnauthedClient().GetAsync("/oldlan");

        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("http://192.168.1.10/wiki", res.Headers.Location!.OriginalString);
    }
}
