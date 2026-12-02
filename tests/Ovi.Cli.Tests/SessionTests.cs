using System.Net;
using System.Text.Json.Nodes;

namespace Ovi.Cli.Tests;

/// <summary>Login, the saved file and which setting wins.</summary>
[TestClass]
public sealed class SessionTests
{
    private const string OtherKey = "ovi_other_key_9876543210fedcba9876";

    [TestMethod]
    public async Task Login_checks_the_key_then_saves_the_server_and_key()
    {
        using var h = new Harness { Input = $"{Harness.Key}\n" };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":1,"total":0}""");

        var exit = await h.RunAsync("login", "--server", Harness.Server);

        Assert.AreEqual(0, exit);
        var check = h.Fake.Requests.Single();
        Assert.AreEqual("https://ovi.example/api/links?pageSize=1", check.Uri.ToString());
        Assert.AreEqual(Harness.Key, check.ApiKey);
        var saved = JsonNode.Parse(File.ReadAllText(h.ConfigPath))!;
        Assert.AreEqual("https://ovi.example", saved["server"]!.GetValue<string>());
        Assert.AreEqual(Harness.Key, saved["apiKey"]!.GetValue<string>());
        StringAssert.Contains(h.Out.ToString(), "Signed in to ovi.example");
        Assert.IsFalse(h.AllOutput.Contains(Harness.Key, StringComparison.Ordinal), "The key must never be printed.");
    }

    [TestMethod]
    public async Task Login_asks_for_the_server_and_a_hidden_key_when_there_is_a_person_to_ask()
    {
        using var h = new Harness { InputRedirected = false, Input = "https://my.example\n", SecretTyped = Harness.Key };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        Assert.AreEqual(0, await h.RunAsync("login"));

        StringAssert.Contains(h.Err.ToString(), "Server [https://getovi.link]:");
        StringAssert.Contains(h.Err.ToString(), "not shown as you type");
        Assert.AreEqual("https://my.example/api/links?pageSize=1", h.Fake.Requests.Single().Uri.ToString());
        Assert.AreEqual("https://my.example", JsonNode.Parse(File.ReadAllText(h.ConfigPath))!["server"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task An_empty_server_answer_means_the_default_server()
    {
        using var h = new Harness { InputRedirected = false, Input = "\n", SecretTyped = Harness.Key };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        Assert.AreEqual(0, await h.RunAsync("login"));

        Assert.AreEqual("https://getovi.link/api/links?pageSize=1", h.Fake.Requests.Single().Uri.ToString());
    }

    [TestMethod]
    public async Task Piped_input_gives_the_server_then_the_key()
    {
        using var h = new Harness { Input = $"{Harness.Server}\n{Harness.Key}\n" };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        Assert.AreEqual(0, await h.RunAsync("login"));

        Assert.AreEqual(Harness.Key, h.Fake.Requests.Single().ApiKey);
        Assert.AreEqual("", h.Err.ToString(), "No prompts are printed when input is piped.");
    }

    [TestMethod]
    public async Task Login_takes_the_key_from_the_environment_when_it_is_set()
    {
        using var h = new Harness();
        h.Env["OVI_API_KEY"] = Harness.Key;
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        Assert.AreEqual(0, await h.RunAsync("login", "--server", Harness.Server));

        Assert.AreEqual(Harness.Key, h.Fake.Requests.Single().ApiKey);
    }

    [TestMethod]
    public async Task A_rejected_key_is_not_saved()
    {
        const string typo = "ovi_typo_key_00000000000000000000";
        using var h = new Harness { Input = typo + "\n" };
        h.Fake.Reply(HttpStatusCode.Unauthorized, """{"title":"The API key is wrong.","status":401}""");

        var exit = await h.RunAsync("login", "--server", Harness.Server);

        Assert.AreEqual(1, exit);
        StringAssert.Contains(h.Err.ToString(), "rejected that key");
        Assert.IsFalse(File.Exists(h.ConfigPath));
        Assert.IsFalse(h.AllOutput.Contains(typo, StringComparison.Ordinal), "The key must never be printed.");
    }

    [TestMethod]
    public async Task Login_with_no_key_is_a_usage_error_and_saves_nothing()
    {
        using var h = new Harness { Input = "\n" };

        Assert.AreEqual(2, await h.RunAsync("login", "--server", Harness.Server));
        Assert.AreEqual(0, h.Fake.Requests.Count);
        Assert.IsFalse(File.Exists(h.ConfigPath));
    }

    [TestMethod]
    public async Task Saved_settings_are_used_when_nothing_else_is_set()
    {
        using var h = new Harness { Input = $"{Harness.Key}\n" };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""").Reply(HttpStatusCode.Created, Harness.Link("abc"));
        await h.RunAsync("login", "--server", Harness.Server);
        h.Input = "";

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com"));

        Assert.AreEqual(Harness.Key, h.Fake.Requests[1].ApiKey);
        Assert.AreEqual("ovi.example", h.Fake.Requests[1].Uri.Host);
    }

    [TestMethod]
    public async Task Environment_beats_the_saved_file_and_the_server_flag_beats_the_environment()
    {
        using var h = new Harness { Input = $"{Harness.Key}\n" };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");
        await h.RunAsync("login", "--server", Harness.Server);
        h.Env["OVI_URL"] = "https://env.example";
        h.Env["OVI_API_KEY"] = OtherKey;
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("a")).Reply(HttpStatusCode.Created, Harness.Link("b"));

        await h.RunAsync("shorten", "https://example.com");
        await h.RunAsync("shorten", "https://example.com", "--server", "https://flag.example");

        Assert.AreEqual("env.example", h.Fake.Requests[1].Uri.Host);
        Assert.AreEqual(OtherKey, h.Fake.Requests[1].ApiKey);
        Assert.AreEqual("flag.example", h.Fake.Requests[2].Uri.Host);
    }

    [TestMethod]
    public async Task Without_a_key_or_a_server_the_exit_code_is_3_and_nothing_is_sent()
    {
        using var h = new Harness();
        Assert.AreEqual(3, await h.RunAsync("shorten", "https://example.com"));
        StringAssert.Contains(h.Err.ToString(), "ovi login");

        h.Env["OVI_URL"] = Harness.Server;
        Assert.AreEqual(3, await h.RunAsync("list"));

        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task A_damaged_config_file_is_reported_not_ignored()
    {
        using var h = new Harness();
        Directory.CreateDirectory(Path.GetDirectoryName(h.ConfigPath)!);
        File.WriteAllText(h.ConfigPath, "{ not json");

        Assert.AreEqual(3, await h.RunAsync("list"));
        StringAssert.Contains(h.Err.ToString(), "Couldn't read");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_config_file_and_its_folder_are_private_to_the_owner()
    {
        using var h = new Harness { Input = $"{Harness.Key}\n" };
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        await h.RunAsync("login", "--server", Harness.Server);

        Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(h.ConfigPath));
        Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(h.ConfigPath)!));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Logging_in_again_tightens_a_file_that_was_too_open()
    {
        using var h = new Harness { Input = $"{Harness.Key}\n" };
        Directory.CreateDirectory(Path.GetDirectoryName(h.ConfigPath)!);
        File.WriteAllText(h.ConfigPath, "{}");
        File.SetUnixFileMode(h.ConfigPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        h.Fake.Reply(HttpStatusCode.OK, """{"items":[]}""");

        await h.RunAsync("login", "--server", Harness.Server);

        Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(h.ConfigPath));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_config_file_other_users_can_read_gets_a_warning_but_still_works()
    {
        using var h = new Harness();
        Directory.CreateDirectory(Path.GetDirectoryName(h.ConfigPath)!);
        File.WriteAllText(h.ConfigPath, $$"""{"server":"{{Harness.Server}}","apiKey":"{{Harness.Key}}"}""");
        File.SetUnixFileMode(h.ConfigPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com"));

        StringAssert.Contains(h.Err.ToString(), "chmod 600");
        Assert.IsFalse(h.AllOutput.Contains(Harness.Key, StringComparison.Ordinal));
    }
}
