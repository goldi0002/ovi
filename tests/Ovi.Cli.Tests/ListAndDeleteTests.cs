using System.Net;
using System.Text.Json.Nodes;

namespace Ovi.Cli.Tests;

[TestClass]
public sealed class ListAndDeleteTests
{
    private static string Page(int total, params string[] links) =>
        $$"""{"items":[{{string.Join(",", links)}}],"page":1,"pageSize":20,"total":{{total}}}""";

    [TestMethod]
    public async Task List_prints_a_table_of_links()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.OK, Page(2,
            Harness.Link("abc123", "https://example.com/a", clicks: 42),
            Harness.Link("docs", "https://example.com/docs", expiresAt: "2030-01-01T00:00:00Z", clicks: 7)));

        Assert.AreEqual(0, await h.RunAsync("list"));

        var lines = h.Out.ToString().TrimEnd().Split(Environment.NewLine);
        Assert.AreEqual(3, lines.Length);
        StringAssert.StartsWith(lines[0], "CODE");
        StringAssert.Contains(lines[0], "DESTINATION");
        StringAssert.Contains(lines[1], "abc123");
        StringAssert.Contains(lines[1], "42");
        StringAssert.Contains(lines[1], "never");
        StringAssert.Contains(lines[1], "https://ovi.example/abc123");
        StringAssert.EndsWith(lines[1], "https://example.com/a");
        StringAssert.Contains(lines[2], "2030-01-01");
        Assert.AreEqual("https://ovi.example/api/links?page=1&pageSize=20", h.Fake.Requests.Single().Uri.ToString());
        Assert.AreEqual(Harness.Key, h.Fake.Requests.Single().ApiKey);
    }

    [TestMethod]
    public async Task List_columns_line_up()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.OK, Page(2, Harness.Link("a1"), Harness.Link("a-much-longer-code")));

        await h.RunAsync("list");

        var lines = h.Out.ToString().TrimEnd().Split(Environment.NewLine);
        var column = lines[0].IndexOf("SHORT URL", StringComparison.Ordinal);
        Assert.AreEqual(column, lines[1].IndexOf("https://ovi.example/a1", StringComparison.Ordinal));
        Assert.AreEqual(column, lines[2].IndexOf("https://ovi.example/a-much-longer-code", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Limit_and_search_go_to_the_server()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.OK, Page(0));

        Assert.AreEqual(0, await h.RunAsync("list", "--limit", "5", "--search", "my docs&x"));

        Assert.AreEqual("https://ovi.example/api/links?page=1&pageSize=5&q=my%20docs%26x", h.Fake.Requests.Single().Uri.AbsoluteUri);
        StringAssert.Contains(h.Err.ToString(), "No links.");
        Assert.AreEqual("", h.Out.ToString());
    }

    [TestMethod]
    [DataRow("0")]
    [DataRow("101")]
    [DataRow("-1")]
    [DataRow("ten")]
    [DataRow("")]
    public async Task A_bad_limit_is_a_usage_error(string limit)
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync("list", "--limit", limit));
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task List_json_is_the_array_of_links()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.OK, Page(1, Harness.Link("abc123")));

        await h.RunAsync("list", "--json");

        var items = JsonNode.Parse(h.Out.ToString())!.AsArray();
        Assert.AreEqual("abc123", items.Single()!["code"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task List_says_when_there_are_more_links_than_shown()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.OK, Page(134, Harness.Link("abc123")));

        await h.RunAsync("list");

        StringAssert.Contains(h.Err.ToString(), "Showing 1 of 134");
    }

    [TestMethod]
    public async Task List_takes_no_positional_arguments()
    {
        using var h = Harness.SignedIn();
        Assert.AreEqual(2, await h.RunAsync("list", "docs"));
    }

    // ---- delete ----

    [TestMethod]
    public async Task Delete_with_yes_deletes_without_asking()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.NoContent);

        Assert.AreEqual(0, await h.RunAsync("delete", "abc123", "--yes"));

        var sent = h.Fake.Requests.Single();
        Assert.AreEqual(HttpMethod.Delete, sent.Method);
        Assert.AreEqual("https://ovi.example/api/links/abc123", sent.Uri.ToString());
        Assert.AreEqual(Harness.Key, sent.ApiKey);
        StringAssert.Contains(h.Out.ToString(), "Deleted abc123");
    }

    [TestMethod]
    public async Task Delete_asks_first_and_only_a_yes_deletes()
    {
        using var asked = Harness.SignedIn();
        asked.InputRedirected = false;
        asked.Input = "y\n";
        asked.Fake.Reply(HttpStatusCode.NoContent);
        Assert.AreEqual(0, await asked.RunAsync("delete", "abc123"));
        StringAssert.Contains(asked.Err.ToString(), "Delete abc123?");
        Assert.AreEqual(1, asked.Fake.Requests.Count);

        foreach (var answer in new[] { "n\n", "\n", "maybe\n", "" })
        {
            using var declined = Harness.SignedIn();
            declined.InputRedirected = false;
            declined.Input = answer;
            Assert.AreEqual(1, await declined.RunAsync("delete", "abc123"), $"answer \"{answer.Trim()}\"");
            StringAssert.Contains(declined.Err.ToString(), "Not deleted");
            Assert.AreEqual(0, declined.Fake.Requests.Count);
        }
    }

    [TestMethod]
    public async Task Delete_with_piped_input_and_no_yes_refuses_instead_of_guessing()
    {
        using var h = Harness.SignedIn();
        h.Input = "y\n";

        Assert.AreEqual(2, await h.RunAsync("delete", "abc123"));
        StringAssert.Contains(h.Err.ToString(), "--yes");
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task Delete_escapes_the_code_and_needs_exactly_one()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.NoContent);

        await h.RunAsync("delete", "a/b?c", "-y");
        Assert.AreEqual("https://ovi.example/api/links/a%2Fb%3Fc", h.Fake.Requests.Single().Uri.ToString());

        Assert.AreEqual(2, await h.RunAsync("delete", "--yes"));
        Assert.AreEqual(2, await h.RunAsync("delete", "one", "two", "--yes"));
    }

    [TestMethod]
    public async Task Deleting_a_link_that_is_not_there_reports_the_servers_reason()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.NotFound, """{"title":"Not Found","status":404}""");

        Assert.AreEqual(1, await h.RunAsync("delete", "nope", "--yes"));
        StringAssert.Contains(h.Err.ToString(), "Not Found");
    }
}
