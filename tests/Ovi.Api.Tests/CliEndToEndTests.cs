using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Ovi.Cli;

namespace Ovi.Api.Tests;

/// <summary>The real <c>ovi</c> command line against the real API and a real Postgres: what the CLI sends is what the server accepts.</summary>
[TestClass]
public sealed class CliEndToEndTests : IDisposable
{
    private readonly OviApiFactory _factory = new();
    private readonly string _configDirectory = Path.Combine(Path.GetTempPath(), "ovi-cli-e2e-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_configDirectory, "ovi", "config.json");

    public void Dispose()
    {
        _factory.Dispose();
        if (Directory.Exists(_configDirectory)) Directory.Delete(_configDirectory, recursive: true);
    }

    private sealed class NoClipboard : IClipboard { public bool TryCopy(string text) => false; }

    private sealed record Result(int Exit, string Out, string Err);

    private Task<Result> RunAsync(OviApiFactory factory, string? key, string input, params string[] args) =>
        RunAsync(factory, new Dictionary<string, string?> { ["OVI_URL"] = "http://localhost", ["OVI_API_KEY"] = key }, input, args);

    private async Task<Result> RunAsync(OviApiFactory factory, Dictionary<string, string?> env, string input, params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await OviCli.RunAsync(args, new CliContext
        {
            In = new StringReader(input),
            Out = output,
            Err = error,
            GetEnv = name => env.GetValueOrDefault(name),
            ConfigPath = ConfigPath,
            CreateHttp = () => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }),
            Clipboard = new NoClipboard(),
            Now = () => factory.Time.GetUtcNow(),
            InputRedirected = true,
            ReadSecret = () => new StringReader(input).ReadLine(),
        });
        return new Result(exit, output.ToString(), error.ToString());
    }

    /// <summary>A personal API key, made the way a person makes one on the profile page.</summary>
    private static async Task<(string Key, int Id)> MakeKeyAsync(OviApiFactory factory)
    {
        var browser = await factory.CreateUserClientAsync();
        var res = await browser.PostAsJsonAsync("/api/keys", new { name = "cli" });
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync());
        var made = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (made.GetProperty("key").GetString()!, made.GetProperty("info").GetProperty("id").GetInt32());
    }

    private static string CodeOf(string shortUrl) => new Uri(shortUrl.Trim()).AbsolutePath.TrimStart('/');

    [TestMethod]
    public async Task Shorten_makes_a_link_that_redirects_to_the_destination()
    {
        var (key, _) = await MakeKeyAsync(_factory);

        var result = await RunAsync(_factory, key, "", "shorten", "https://example.com/some/long/path?a=1");

        Assert.AreEqual(0, result.Exit, result.Err);
        Assert.AreEqual("", result.Err);
        var res = await _factory.CreateUnauthedClient().GetAsync("/" + CodeOf(result.Out));
        Assert.AreEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.AreEqual("https://example.com/some/long/path?a=1", res.Headers.Location!.ToString());
    }

    [TestMethod]
    public async Task A_custom_code_and_a_relative_expiry_are_accepted_and_shown_by_list()
    {
        var (key, _) = await MakeKeyAsync(_factory);

        var made = await RunAsync(_factory, key, "", "shorten", "https://example.com/docs", "--code", "my-docs", "--expires", "30d", "--json");

        Assert.AreEqual(0, made.Exit, made.Err);
        var link = JsonNode.Parse(made.Out)!;
        Assert.AreEqual("my-docs", link["code"]!.GetValue<string>());
        Assert.AreEqual(_factory.Time.GetUtcNow().AddDays(30).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss"), DateTime.Parse(link["expiresAt"]!.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal).ToString("yyyy-MM-dd'T'HH:mm:ss"));

        var list = await RunAsync(_factory, key, "", "list", "--search", "docs");
        Assert.AreEqual(0, list.Exit, list.Err);
        StringAssert.Contains(list.Out, "my-docs");
        StringAssert.Contains(list.Out, "https://example.com/docs");
        StringAssert.Contains(list.Out, _factory.Time.GetUtcNow().AddDays(30).ToString("yyyy-MM-dd"));
    }

    [TestMethod]
    public async Task Urls_from_standard_input_are_made_together_in_input_order()
    {
        var (key, _) = await MakeKeyAsync(_factory);

        var result = await RunAsync(_factory, key, "https://example.com/one\n\nhttps://example.com/two\nhttps://example.com/three\n", "shorten", "-");

        Assert.AreEqual(0, result.Exit, result.Err);
        var codes = result.Out.TrimEnd().Split('\n').Select(CodeOf).ToList();
        Assert.AreEqual(3, codes.Count);
        var browser = _factory.CreateUnauthedClient();
        var destinations = new List<string>();
        foreach (var code in codes) destinations.Add((await browser.GetAsync("/" + code)).Headers.Location!.ToString());
        CollectionAssert.AreEqual(new[] { "https://example.com/one", "https://example.com/two", "https://example.com/three" }, destinations);
    }

    [TestMethod]
    public async Task A_bad_url_is_reported_with_the_servers_reason_and_makes_nothing()
    {
        var (key, _) = await MakeKeyAsync(_factory);

        var result = await RunAsync(_factory, key, "", "shorten", "https://example.com/ok", "not a url");

        Assert.AreEqual(1, result.Exit);
        StringAssert.Contains(result.Err, "urls[1]: Enter a full web address");
        var list = await RunAsync(_factory, key, "", "list");
        StringAssert.Contains(list.Err, "No links.");
    }

    [TestMethod]
    public async Task A_taken_or_reserved_code_is_reported()
    {
        var (key, _) = await MakeKeyAsync(_factory);
        Assert.AreEqual(0, (await RunAsync(_factory, key, "", "shorten", "https://example.com/a", "--code", "taken")).Exit);

        var taken = await RunAsync(_factory, key, "", "shorten", "https://example.com/b", "--code", "taken");
        var reserved = await RunAsync(_factory, key, "", "shorten", "https://example.com/b", "--code", "admin");

        Assert.AreEqual(1, taken.Exit);
        StringAssert.Contains(taken.Err, "taken");
        Assert.AreEqual(1, reserved.Exit);
        Assert.IsTrue(reserved.Err.Length > 0);
    }

    [TestMethod]
    public async Task Delete_removes_the_link()
    {
        var (key, _) = await MakeKeyAsync(_factory);
        var made = await RunAsync(_factory, key, "", "shorten", "https://example.com/a", "--code", "gone-soon");
        Assert.AreEqual(0, made.Exit, made.Err);

        var deleted = await RunAsync(_factory, key, "", "delete", "gone-soon", "--yes");

        Assert.AreEqual(0, deleted.Exit, deleted.Err);
        StringAssert.Contains(deleted.Out, "Deleted gone-soon");
        var again = await RunAsync(_factory, key, "", "delete", "gone-soon", "--yes");
        Assert.AreEqual(1, again.Exit);
        Assert.AreNotEqual(HttpStatusCode.Redirect, (await _factory.CreateUnauthedClient().GetAsync("/gone-soon")).StatusCode);
    }

    [TestMethod]
    public async Task A_key_only_reaches_its_own_links()
    {
        var (mine, _) = await MakeKeyAsync(_factory);
        var otherBrowser = await _factory.CreateUserClientAsync("someone-else");
        var other = (await (await otherBrowser.PostAsJsonAsync("/api/keys", new { name = "other" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetString()!;
        await RunAsync(_factory, other, "", "shorten", "https://example.com/private", "--code", "theirs");

        var list = await RunAsync(_factory, mine, "", "list");
        var delete = await RunAsync(_factory, mine, "", "delete", "theirs", "--yes");

        Assert.IsFalse(list.Out.Contains("theirs", StringComparison.Ordinal));
        Assert.AreEqual(1, delete.Exit);
    }

    [TestMethod]
    public async Task The_admin_key_works_too()
    {
        var result = await RunAsync(_factory, OviApiFactory.ApiKey, "", "shorten", "https://example.com/admin");

        Assert.AreEqual(0, result.Exit, result.Err);
    }

    [TestMethod]
    public async Task A_wrong_or_revoked_key_is_refused_and_points_at_login()
    {
        var (key, id) = await MakeKeyAsync(_factory);
        Assert.AreEqual(0, (await RunAsync(_factory, key, "", "list")).Exit);

        var wrong = await RunAsync(_factory, "ovi_" + new string('x', 32), "", "shorten", "https://example.com");
        var browser = await _factory.CreateUserClientAsync();
        Assert.AreEqual(HttpStatusCode.NoContent, (await browser.DeleteAsync($"/api/keys/{id}")).StatusCode);
        var revoked = await RunAsync(_factory, key, "", "shorten", "https://example.com");

        foreach (var result in new[] { wrong, revoked })
        {
            Assert.AreEqual(1, result.Exit);
            StringAssert.Contains(result.Err, "ovi login");
            Assert.IsFalse(result.Err.Contains(key, StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public async Task Hitting_the_rate_limit_says_when_to_try_again()
    {
        using var limited = new OviApiFactory(new() { ["RateLimits:CreatePerMinute"] = "1" });
        var browser = await limited.CreateUserClientAsync();
        var key = (await (await browser.PostAsJsonAsync("/api/keys", new { name = "cli" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetString()!;

        var first = await RunAsync(limited, key, "", "shorten", "https://example.com/1");
        var second = await RunAsync(limited, key, "", "shorten", "https://example.com/2");

        Assert.AreEqual(0, first.Exit, first.Err);
        Assert.AreEqual(1, second.Exit);
        StringAssert.Matches(second.Err, new System.Text.RegularExpressions.Regex(@"Try again in \d+ s\."));
    }

    [TestMethod]
    public async Task Login_checks_the_key_saves_it_and_later_commands_use_the_saved_file()
    {
        var (key, _) = await MakeKeyAsync(_factory);
        var noEnv = new Dictionary<string, string?>();

        var login = await RunAsync(_factory, noEnv, key + "\n", "login", "--server", "http://localhost");
        Assert.AreEqual(0, login.Exit, login.Err);
        Assert.IsFalse((login.Out + login.Err).Contains(key, StringComparison.Ordinal));
        Assert.IsTrue(File.Exists(ConfigPath));

        var shorten = await RunAsync(_factory, noEnv, "", "shorten", "https://example.com/saved");
        Assert.AreEqual(0, shorten.Exit, shorten.Err);
    }

    [TestMethod]
    public async Task Login_with_a_wrong_key_saves_nothing()
    {
        var login = await RunAsync(_factory, new Dictionary<string, string?>(), "ovi_" + new string('y', 32) + "\n", "login", "--server", "http://localhost");

        Assert.AreEqual(1, login.Exit);
        Assert.IsFalse(File.Exists(ConfigPath));
    }

    [TestMethod]
    public async Task A_suspended_account_cannot_use_its_key()
    {
        var (key, _) = await MakeKeyAsync(_factory);
        var admin = _factory.CreateAuthedClient();
        var users = await admin.GetFromJsonAsync<JsonElement>("/api/admin/users");
        var id = users.GetProperty("items")[0].GetProperty("id").GetInt32();
        Assert.AreEqual(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/users/{id}/block", null)).StatusCode);

        var result = await RunAsync(_factory, key, "", "shorten", "https://example.com");

        Assert.AreEqual(1, result.Exit);
    }
}
