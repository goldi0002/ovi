using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ovi.Api.Accounts;

namespace Ovi.Api.Tests;

/// <summary>
/// The real OAuth handshake (login redirect, state, callback, token exchange, profile and email lookups) against a fake
/// provider, so the code that decides whose email counts as verified is exercised, not skipped by the test-only login.
/// </summary>
[TestClass]
public sealed class OAuthSignInTests
{
    private const string AdminEmail = "ada@example.com";

    /// <summary>Answers the provider's token, profile and email calls from a table keyed by request path.</summary>
    private sealed class FakeProvider : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Status, string Body)> Routes { get; } = new()
        {
            ["/login/oauth/access_token"] = (HttpStatusCode.OK, """{"access_token":"gho_test","token_type":"bearer","scope":"read:user,user:email"}"""),
            ["/token"] = (HttpStatusCode.OK, """{"access_token":"ya29.test","token_type":"Bearer","expires_in":3600}"""),
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (!Routes.TryGetValue(path, out var route))
                route = path.Contains("userinfo", StringComparison.Ordinal) && Routes.TryGetValue("userinfo", out var google)
                    ? google
                    : (HttpStatusCode.NotFound, "{}");
            return Task.FromResult(new HttpResponseMessage(route.Status)
            {
                Content = new StringContent(route.Body, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private static WebApplicationFactory<Program> Factory(FakeProvider provider) =>
        new OviApiFactory(new()
        {
            ["Auth:Google:ClientId"] = "google-id",
            ["Auth:Google:ClientSecret"] = "google-secret",
            ["Auth:GitHub:ClientId"] = "github-id",
            ["Auth:GitHub:ClientSecret"] = "github-secret",
            ["Auth:AdminEmails"] = AdminEmail,
        }).WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.Configure<OAuthOptions>("GitHub", o => o.BackchannelHttpHandler = provider);
            s.Configure<GoogleOptions>("Google", o => o.BackchannelHttpHandler = provider);
        }));

    /// <summary>
    /// Keeps and sends cookies by name and value only. The provider's state cookie is <c>Secure</c> and dated by the test's
    /// fake clock, so the normal cookie container would never send it back over plain HTTP.
    /// </summary>
    private sealed class CookieJar : DelegatingHandler
    {
        private readonly Dictionary<string, string> _cookies = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_cookies.Count > 0) request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var header in set)
                {
                    var pair = header.Split(';')[0];
                    var eq = pair.IndexOf('=');
                    var (name, value) = (pair[..eq], pair[(eq + 1)..]);
                    if (value.Length == 0 || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)) _cookies.Remove(name);
                    else _cookies[name] = value;
                }
            return response;
        }
    }

    private static HttpClient Browser(WebApplicationFactory<Program> factory) => factory.CreateDefaultClient(new CookieJar());

    private static FakeProvider GitHub(string emails, string login = "ada", HttpStatusCode emailStatus = HttpStatusCode.OK)
    {
        var p = new FakeProvider();
        p.Routes["/user"] = (HttpStatusCode.OK, $$"""{"id":4242,"login":"{{login}}","name":"Ada Lovelace"}""");
        p.Routes["/user/emails"] = (emailStatus, emails);
        return p;
    }

    private static FakeProvider Google(bool verified)
    {
        var p = new FakeProvider();
        p.Routes["userinfo"] = (HttpStatusCode.OK,
            $$"""{"sub":"g-1","name":"Ada Lovelace","email":"{{AdminEmail}}","email_verified":{{verified.ToString().ToLowerInvariant()}}}""");
        return p;
    }

    /// <summary>Starts sign-in, then comes back from the provider the way the browser would (cookies are kept by the client).</summary>
    private static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string provider, string? providerError = null)
    {
        var start = await client.GetAsync($"/auth/login/{provider}?returnUrl=/links");
        Assert.AreEqual(HttpStatusCode.Redirect, start.StatusCode);
        var state = HttpUtility.ParseQueryString(start.Headers.Location!.Query)["state"]!;
        var query = providerError is null ? "code=abc" : $"error={providerError}";
        return await client.GetAsync($"/auth/callback/{provider}?{query}&state={Uri.EscapeDataString(state)}");
    }

    private static async Task<JsonElement> ProfileAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/profile");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [TestMethod]
    public async Task GitHub_primary_verified_email_signs_in_and_makes_an_admin_of_a_listed_address()
    {
        using var factory = Factory(GitHub($$"""[{"email":"old@example.com","primary":false,"verified":true},{"email":"{{AdminEmail}}","primary":true,"verified":true}]"""));
        var client = Browser(factory);

        var res = await SignInAsync(client, "github");

        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("/links", res.Headers.Location!.OriginalString);
        var profile = await ProfileAsync(client);
        Assert.AreEqual(AdminEmail, profile.GetProperty("email").GetString());
        Assert.AreEqual("github", profile.GetProperty("provider").GetString());
        Assert.AreEqual("Ada Lovelace", profile.GetProperty("name").GetString());
        Assert.IsTrue(profile.GetProperty("isAdmin").GetBoolean());
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/api/admin/overview")).StatusCode);
    }

    [TestMethod]
    public async Task GitHub_unverified_primary_email_is_not_used_so_the_account_is_not_an_admin()
    {
        using var factory = Factory(GitHub($$"""[{"email":"{{AdminEmail}}","primary":true,"verified":false}]"""));
        var client = Browser(factory);

        Assert.AreEqual(HttpStatusCode.Redirect, (await SignInAsync(client, "github")).StatusCode);

        var profile = await ProfileAsync(client);
        Assert.AreEqual(JsonValueKind.Null, profile.GetProperty("email").ValueKind);
        Assert.IsFalse(profile.GetProperty("isAdmin").GetBoolean());
        Assert.AreEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/overview")).StatusCode);
    }

    [TestMethod]
    public async Task GitHub_verified_but_not_primary_email_is_not_used()
    {
        using var factory = Factory(GitHub($$"""[{"email":"{{AdminEmail}}","primary":false,"verified":true}]"""));
        var client = Browser(factory);

        await SignInAsync(client, "github");

        Assert.AreEqual(JsonValueKind.Null, (await ProfileAsync(client)).GetProperty("email").ValueKind);
    }

    [TestMethod]
    public async Task GitHub_without_the_email_scope_still_signs_in_with_no_email()
    {
        using var factory = Factory(GitHub("{}", emailStatus: HttpStatusCode.Forbidden));
        var client = Browser(factory);

        Assert.AreEqual(HttpStatusCode.Redirect, (await SignInAsync(client, "github")).StatusCode);

        var profile = await ProfileAsync(client);
        Assert.AreEqual(JsonValueKind.Null, profile.GetProperty("email").ValueKind);
        Assert.AreEqual("Ada Lovelace", profile.GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task GitHub_without_a_display_name_uses_the_login()
    {
        var provider = GitHub("[]");
        provider.Routes["/user"] = (HttpStatusCode.OK, """{"id":7,"login":"octocat","name":null}""");
        using var factory = Factory(provider);
        var client = Browser(factory);

        await SignInAsync(client, "github");

        Assert.AreEqual("octocat", (await ProfileAsync(client)).GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task Google_verified_email_signs_in_and_an_unverified_one_is_not_an_admin()
    {
        using (var factory = Factory(Google(verified: true)))
        {
            var client = Browser(factory);
            Assert.AreEqual(HttpStatusCode.Redirect, (await SignInAsync(client, "google")).StatusCode);
            var profile = await ProfileAsync(client);
            Assert.AreEqual("google", profile.GetProperty("provider").GetString());
            Assert.IsTrue(profile.GetProperty("isAdmin").GetBoolean());
        }

        using (var factory = Factory(Google(verified: false)))
        {
            var client = Browser(factory);
            Assert.AreEqual(HttpStatusCode.Redirect, (await SignInAsync(client, "google")).StatusCode);
            Assert.IsFalse((await ProfileAsync(client)).GetProperty("isAdmin").GetBoolean());
            Assert.AreEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/overview")).StatusCode);
        }
    }

    [TestMethod]
    public async Task A_cancelled_sign_in_goes_back_to_the_app_with_a_flag_and_no_session()
    {
        using var factory = Factory(GitHub("[]"));
        var client = Browser(factory);

        var res = await SignInAsync(client, "github", providerError: "access_denied");

        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("/?login=failed", res.Headers.Location!.OriginalString);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/profile")).StatusCode);
    }

    [TestMethod]
    public async Task A_suspended_account_cannot_sign_in_again()
    {
        using var factory = Factory(GitHub("[]"));
        var first = Browser(factory);
        await SignInAsync(first, "github");
        var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Api-Key", OviApiFactory.ApiKey);
        var users = await admin.GetFromJsonAsync<JsonElement>("/api/admin/users");
        var userId = users.GetProperty("items")[0].GetProperty("id").GetInt32();
        Assert.AreEqual(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/users/{userId}/block", null)).StatusCode);

        var res = await SignInAsync(Browser(factory), "github");

        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("/?login=blocked", res.Headers.Location!.OriginalString);
    }

    [TestMethod]
    public async Task A_callback_with_a_state_that_was_not_issued_is_refused()
    {
        using var factory = Factory(GitHub("[]"));
        var client = Browser(factory);

        var res = await client.GetAsync("/auth/callback/github?code=abc&state=forged");

        Assert.AreEqual("/?login=failed", res.Headers.Location!.OriginalString);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/profile")).StatusCode);
    }
}
