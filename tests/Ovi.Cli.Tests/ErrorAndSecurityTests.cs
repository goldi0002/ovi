using System.Net;
using System.Text.Json.Nodes;

namespace Ovi.Cli.Tests;

/// <summary>How refusals read, the exit codes, and that the key stays where it belongs.</summary>
[TestClass]
public sealed class ErrorAndSecurityTests
{
    // ---- Errors ----

    [TestMethod]
    public async Task Validation_errors_print_one_line_per_problem_with_the_field()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.BadRequest, """
            {"title":"One or more validation errors occurred.","status":400,"errors":{
              "urls[1]":["Enter a full web address starting with http:// or https://."],
              "expiresAt":["The expiry date must be in the future.","Another."]}}
            """);

        var exit = await h.RunAsync("shorten", "https://example.com/a", "nope");

        Assert.AreEqual(1, exit);
        var lines = h.Err.ToString().Replace("ovi: ", "").TrimEnd().Split(Environment.NewLine);
        CollectionAssert.AreEqual(new[]
        {
            "urls[1]: Enter a full web address starting with http:// or https://.",
            "expiresAt: The expiry date must be in the future.",
            "expiresAt: Another.",
        }, lines);
        Assert.AreEqual("", h.Out.ToString());
    }

    [TestMethod]
    public async Task A_problem_with_only_a_title_prints_the_title()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Conflict, """{"title":"The code \"docs\" is already taken.","status":409}""");

        Assert.AreEqual(1, await h.RunAsync("shorten", "https://example.com", "--code", "docs"));
        StringAssert.Contains(h.Err.ToString(), "already taken");
    }

    [TestMethod]
    public async Task Too_many_requests_says_how_long_to_wait()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.TooManyRequests, """{"title":"Too many requests.","status":429}""", retryAfter: 30);

        Assert.AreEqual(1, await h.RunAsync("shorten", "https://example.com"));
        StringAssert.Contains(h.Err.ToString(), "Try again in 30 s.");
    }

    [TestMethod]
    public async Task A_wrong_key_points_at_login()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Unauthorized, """{"title":"The API key is wrong.","status":401}""");

        Assert.AreEqual(1, await h.RunAsync("list"));
        StringAssert.Contains(h.Err.ToString(), "ovi login");
    }

    [TestMethod]
    public async Task A_reply_that_is_not_json_still_gives_a_readable_error()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.BadGateway, "<html>Bad gateway</html>");

        Assert.AreEqual(1, await h.RunAsync("shorten", "https://example.com"));
        StringAssert.Contains(h.Err.ToString(), "502");
        Assert.IsFalse(h.AllOutput.Contains("<html>", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task A_server_that_cannot_be_reached_is_exit_code_3()
    {
        using var h = Harness.SignedIn();
        h.Fake.Throw(new HttpRequestException("Connection refused (ovi.example:443)"));

        Assert.AreEqual(3, await h.RunAsync("shorten", "https://example.com"));
        StringAssert.Contains(h.Err.ToString(), "Can't reach ovi.example");
    }

    [TestMethod]
    public async Task A_timeout_is_exit_code_3()
    {
        using var h = Harness.SignedIn();
        h.Fake.Throw(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing."));

        Assert.AreEqual(3, await h.RunAsync("list"));
    }

    // ---- The key ----

    [TestMethod]
    public async Task A_redirect_is_not_followed_and_is_reported()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            redirect.Headers.Location = new Uri("https://elsewhere.example/api/links");
            return redirect;
        });

        Assert.AreEqual(3, await h.RunAsync("shorten", "https://example.com"));
        Assert.AreEqual(1, h.Fake.Requests.Count, "Only the one request, to the configured server, was made.");
        StringAssert.Contains(h.Err.ToString(), "redirected");
        StringAssert.Contains(h.Err.ToString(), "not sent anywhere else");
    }

    [TestMethod]
    public void The_real_http_handler_never_follows_redirects_or_keeps_cookies()
    {
        using var handler = CliContext.CreateHandler();

        Assert.IsFalse(handler.AllowAutoRedirect);
        Assert.IsFalse(handler.UseCookies);
    }

    [TestMethod]
    public async Task The_key_is_only_ever_sent_to_the_configured_server_in_the_header()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("a"))
            .Reply(HttpStatusCode.OK, """{"items":[],"total":0}""")
            .Reply(HttpStatusCode.NoContent);

        await h.RunAsync("shorten", "https://example.com", "--code", "abc");
        await h.RunAsync("list", "--search", "x");
        await h.RunAsync("delete", "abc", "--yes");

        Assert.AreEqual(3, h.Fake.Requests.Count);
        foreach (var sent in h.Fake.Requests)
        {
            Assert.AreEqual("ovi.example", sent.Uri.Host, "No request goes to any other host: no telemetry, no update check.");
            Assert.AreEqual(Harness.Key, sent.ApiKey);
            Assert.IsFalse(sent.Body.Contains(Harness.Key, StringComparison.Ordinal), "The key is not in a body.");
            Assert.IsFalse(sent.Uri.Query.Contains(Harness.Key, StringComparison.Ordinal), "The key is not in a URL.");
        }
    }

    [TestMethod]
    public async Task The_key_never_appears_in_output_whatever_happens()
    {
        Func<Harness, Harness>[] scenarios =
        [
            h => { h.Fake.Reply(HttpStatusCode.Created, Harness.Link("a")); return h; },
            h => { h.Fake.Reply(HttpStatusCode.Unauthorized, """{"title":"The API key is wrong.","status":401}"""); return h; },
            h => { h.Fake.Reply(HttpStatusCode.InternalServerError, "boom"); return h; },
            h => { h.Fake.Throw(new HttpRequestException("Connection refused")); return h; },
            h => { h.Fake.Reply(HttpStatusCode.Found); return h; },
            h => { h.Fake.Reply(HttpStatusCode.BadRequest, """{"errors":{"url":["Bad."]}}"""); return h; },
        ];
        foreach (var scenario in scenarios)
        {
            using var h = scenario(Harness.SignedIn());
            await h.RunAsync("shorten", "https://example.com", "--json");
            Assert.IsFalse(h.AllOutput.Contains(Harness.Key, StringComparison.Ordinal), $"Leaked in: {h.AllOutput}");
        }
    }

    // ---- The server address ----

    [TestMethod]
    [DataRow("https://getovi.link", true)]
    [DataRow("https://links.example.com:8443", true)]
    [DataRow("https://getovi.link/", true)]
    [DataRow("http://localhost", true)]
    [DataRow("http://localhost:5080", true)]
    [DataRow("http://127.0.0.1:5080", true)]
    [DataRow("http://getovi.link", false)]
    [DataRow("http://192.168.1.10:8080", false)]
    [DataRow("http://localhost.evil.example", false)]
    [DataRow("ftp://getovi.link", false)]
    [DataRow("getovi.link", false)]
    [DataRow("https://user:pass@getovi.link", false)]
    [DataRow("https://getovi.link/some/path", false)]
    [DataRow("https://getovi.link/?x=1", false)]
    [DataRow("", false)]
    public void Only_https_is_accepted_except_for_this_machine(string server, bool accepted)
    {
        if (accepted) Assert.IsNotNull(Settings.ParseServer(server, "test"));
        else Assert.ThrowsExactly<UsageException>(() => Settings.ParseServer(server, "test"));
    }

    [TestMethod]
    public async Task A_plain_http_server_is_refused_before_any_request_and_the_message_does_not_leak_the_key()
    {
        using var h = Harness.SignedIn();
        h.Env["OVI_URL"] = "http://ovi.example";

        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com"));

        StringAssert.Contains(h.Err.ToString(), "unencrypted");
        Assert.AreEqual(0, h.Fake.Requests.Count);
        Assert.IsFalse(h.AllOutput.Contains(Harness.Key, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task A_server_flag_with_plain_http_is_refused_too()
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync("list", "--server", "http://ovi.example"));
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }
}
