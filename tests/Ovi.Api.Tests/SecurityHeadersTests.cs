using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ovi.Api.Links;

namespace Ovi.Api.Tests;

/// <summary>The baseline security headers are on every kind of response: API, redirect, error, page and static file.</summary>
[TestClass]
public sealed class SecurityHeadersTests
{
    private const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), browsing-topics=()";

    private static string FakeBuiltUi()
    {
        var root = Directory.CreateTempSubdirectory("ovi-ui-").FullName;
        File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><html><head><title>Ovi</title></head><body></body></html>");
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        File.WriteAllText(Path.Combine(root, "assets", "index-abc123.js"), "console.log('ovi')");
        return root;
    }

    private static void AssertBaseline(HttpResponseMessage res, string what)
    {
        Assert.AreEqual(PermissionsPolicy, res.Headers.GetValues("Permissions-Policy").Single(), what);
        Assert.AreEqual("same-origin", res.Headers.GetValues("Cross-Origin-Opener-Policy").Single(), what);
        Assert.AreEqual("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single(), what);
        Assert.AreEqual("DENY", res.Headers.GetValues("X-Frame-Options").Single(), what);
        Assert.AreEqual("strict-origin-when-cross-origin", res.Headers.GetValues("Referrer-Policy").Single(), what);
        // QR images are meant to be embedded on other sites, so they must not be locked to Ovi's origin.
        Assert.IsFalse(res.Headers.Contains("Cross-Origin-Resource-Policy"), what);
    }

    [TestMethod]
    public async Task Every_kind_of_response_carries_the_baseline_headers()
    {
        using var factory = new OviApiFactory(webRoot: FakeBuiltUi());
        var created = await factory.CreateAuthedClient().PostAsJsonAsync("/api/links", new CreateLinkRequest("https://example.com/", "hdrs"));
        Assert.AreEqual(HttpStatusCode.Created, created.StatusCode);
        var client = factory.CreateUnauthedClient();

        foreach (var (path, status) in new[]
        {
            ("/health/live", HttpStatusCode.OK),
            ("/hdrs", HttpStatusCode.Redirect),
            ("/hdrs/qr", HttpStatusCode.OK),
            ("/api/links", HttpStatusCode.Unauthorized),
            ("/no-such-code", HttpStatusCode.NotFound),
            ("/", HttpStatusCode.OK),
            ("/assets/index-abc123.js", HttpStatusCode.OK),
        })
        {
            var res = await client.GetAsync(path);
            Assert.AreEqual(status, res.StatusCode, path);
            AssertBaseline(res, path);
        }
    }

    [TestMethod]
    public void Kestrel_does_not_announce_itself()
    {
        using var factory = new OviApiFactory();
        _ = factory.Server; // builds the host
        Assert.IsFalse(factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader);
    }
}
