namespace Ovi.Cli.Tests;

[TestClass]
public sealed class UsageTests
{
    [TestMethod]
    public async Task Help_prints_the_usage_and_succeeds()
    {
        foreach (var args in new[] { new[] { "--help" }, ["-h"], ["help"], ["shorten", "--help"] })
        {
            using var h = new Harness();
            Assert.AreEqual(0, await h.RunAsync(args), string.Join(" ", args));
            StringAssert.Contains(h.Out.ToString(), "ovi shorten <url>");
            StringAssert.Contains(h.Out.ToString(), "Exit codes");
        }
    }

    [TestMethod]
    public async Task Version_prints_the_version()
    {
        using var h = new Harness();

        Assert.AreEqual(0, await h.RunAsync("--version"));
        StringAssert.Matches(h.Out.ToString().Trim(), new System.Text.RegularExpressions.Regex(@"^ovi \d+\.\d+\.\d+"));
    }

    [TestMethod]
    public async Task No_command_prints_the_usage_on_stderr_and_exits_2()
    {
        using var h = new Harness();

        Assert.AreEqual(2, await h.RunAsync());
        StringAssert.Contains(h.Err.ToString(), "Usage:");
        Assert.AreEqual("", h.Out.ToString());
    }

    [TestMethod]
    [DataRow("frobnicate")]
    public async Task An_unknown_command_is_a_usage_error(string command)
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync(command));
        StringAssert.Contains(h.Err.ToString(), "Unknown command");
    }

    [TestMethod]
    public async Task Unknown_options_options_without_values_and_options_the_command_does_not_use_are_refused()
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com", "--frobnicate"));
        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com", "--code"));
        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com", "--json=yes"));
        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com", "--limit", "3"));
        Assert.AreEqual(2, await h.RunAsync("list", "--copy"));
        Assert.AreEqual(2, await h.RunAsync("delete", "abc", "--json"));
        Assert.AreEqual(2, await h.RunAsync("login", "--yes"));
        Assert.AreEqual(2, await h.RunAsync("--key", "ovi_x", "list"), "There is deliberately no --key flag.");
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task Login_takes_no_arguments()
    {
        using var h = new Harness();
        Assert.AreEqual(2, await h.RunAsync("login", "extra"));
    }

    [TestMethod]
    public void Usage_text_names_every_command_and_exit_code()
    {
        foreach (var word in new[] { "login", "shorten", "list", "delete", "OVI_URL", "OVI_API_KEY", "--expires", "--code", "--copy", "--json" })
            StringAssert.Contains(OviCli.Usage, word);
    }
}
