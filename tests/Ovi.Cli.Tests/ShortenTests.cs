using System.Net;
using System.Text.Json.Nodes;

namespace Ovi.Cli.Tests;

[TestClass]
public sealed class ShortenTests
{
    [TestMethod]
    public async Task One_url_prints_only_the_short_url_and_sends_the_key_in_the_header()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc123"));

        var exit = await h.RunAsync("shorten", "https://example.com/long/path");

        Assert.AreEqual(0, exit);
        Assert.AreEqual("https://ovi.example/abc123" + Environment.NewLine, h.Out.ToString());
        Assert.AreEqual("", h.Err.ToString());
        var sent = h.Fake.Requests.Single();
        Assert.AreEqual(HttpMethod.Post, sent.Method);
        Assert.AreEqual("https://ovi.example/api/links", sent.Uri.ToString());
        Assert.AreEqual(Harness.Key, sent.ApiKey);
        Assert.AreEqual("https://example.com/long/path", JsonNode.Parse(sent.Body)!["url"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task Json_prints_the_link_object_the_api_returned()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc123"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com/a", "--json"));

        var link = JsonNode.Parse(h.Out.ToString())!;
        Assert.AreEqual("abc123", link["code"]!.GetValue<string>());
        Assert.AreEqual("https://ovi.example/abc123", link["shortUrl"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task A_custom_code_and_an_expiry_are_sent_with_a_single_url()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("docs"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com", "--code", "docs", "--expires=2030-01-01"));

        var body = JsonNode.Parse(h.Fake.Requests.Single().Body)!;
        Assert.AreEqual("docs", body["customCode"]!.GetValue<string>());
        Assert.AreEqual("2030-01-01T00:00:00Z", body["expiresAt"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task Several_urls_use_the_bulk_endpoint_and_come_back_in_input_order()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, $$"""{"items":[{{Harness.Link("one")}},{{Harness.Link("two")}},{{Harness.Link("three")}}]}""");

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com/1", "https://example.com/2", "https://example.com/3"));

        Assert.AreEqual(string.Join(Environment.NewLine, "https://ovi.example/one", "https://ovi.example/two", "https://ovi.example/three") + Environment.NewLine, h.Out.ToString());
        var sent = h.Fake.Requests.Single();
        Assert.AreEqual("https://ovi.example/api/links/bulk", sent.Uri.ToString());
        CollectionAssert.AreEqual(new[] { "https://example.com/1", "https://example.com/2", "https://example.com/3" },
            JsonNode.Parse(sent.Body)!["urls"]!.AsArray().Select(u => u!.GetValue<string>()).ToArray());
    }

    [TestMethod]
    public async Task A_dash_reads_one_url_per_line_from_standard_input_skipping_blank_lines()
    {
        using var h = Harness.SignedIn();
        h.Input = "  https://example.com/1  \n\nhttps://example.com/2\n   \n";
        h.Fake.Reply(HttpStatusCode.Created, $$"""{"items":[{{Harness.Link("one")}},{{Harness.Link("two")}}]}""");

        Assert.AreEqual(0, await h.RunAsync("shorten", "-"));

        CollectionAssert.AreEqual(new[] { "https://example.com/1", "https://example.com/2" },
            JsonNode.Parse(h.Fake.Requests.Single().Body)!["urls"]!.AsArray().Select(u => u!.GetValue<string>()).ToArray());
    }

    [TestMethod]
    public async Task Bulk_json_is_an_array_of_links()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, $$"""{"items":[{{Harness.Link("one")}},{{Harness.Link("two")}}]}""");

        await h.RunAsync("shorten", "https://example.com/1", "https://example.com/2", "--json");

        var array = JsonNode.Parse(h.Out.ToString())!.AsArray();
        Assert.AreEqual(2, array.Count);
        Assert.AreEqual("two", array[1]!["code"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task More_than_25_urls_is_refused_before_any_request()
    {
        using var h = Harness.SignedIn();
        var urls = Enumerable.Range(0, 26).Select(i => $"https://example.com/{i}").ToArray();

        var exit = await h.RunAsync(["shorten", .. urls]);

        Assert.AreEqual(2, exit);
        StringAssert.Contains(h.Err.ToString(), "at most 25");
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task Exactly_25_urls_are_sent()
    {
        using var h = Harness.SignedIn();
        var urls = Enumerable.Range(0, 25).Select(i => $"https://example.com/{i}").ToArray();
        h.Fake.Reply(HttpStatusCode.Created, $$"""{"items":[{{string.Join(",", urls.Select((_, i) => Harness.Link("c" + i)))}}]}""");

        Assert.AreEqual(0, await h.RunAsync(["shorten", .. urls]));
        Assert.AreEqual(1, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task A_code_with_several_urls_and_no_urls_at_all_are_usage_errors()
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com/1", "https://example.com/2", "--code", "abc"));
        Assert.AreEqual(2, await h.RunAsync("shorten"));
        Assert.AreEqual(2, await h.RunAsync("shorten", "-")); // standard input is empty
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    [DataRow("2030-01-01", "2030-01-01T00:00:00Z")]
    [DataRow("2030-01-01T09:30:00Z", "2030-01-01T09:30:00Z")]
    [DataRow("2030-01-01T09:30:00+02:00", "2030-01-01T07:30:00Z")]
    [DataRow("2030-01-01 09:30", "2030-01-01T09:30:00Z")]
    [DataRow("12h", "2026-01-02T00:00:00Z")]
    [DataRow("30d", "2026-01-31T12:00:00Z")]
    [DataRow("2W", "2026-01-15T12:00:00Z")]
    public async Task Expiry_is_sent_as_utc(string given, string sent)
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com", "--expires", given));

        Assert.AreEqual(sent, JsonNode.Parse(h.Fake.Requests.Single().Body)!["expiresAt"]!.GetValue<string>());
    }

    [TestMethod]
    [DataRow("2025-12-31")]
    [DataRow("2026-01-01T12:00:00Z")] // exactly now is not in the future
    [DataRow("0d")]
    [DataRow("soon")]
    [DataRow("1y")]
    [DataRow("Jan 5")]
    [DataRow("-3d")]
    [DataRow("99999999999999999999d")]
    public async Task A_bad_or_past_expiry_is_refused_before_any_request(string given)
    {
        using var h = Harness.SignedIn();

        Assert.AreEqual(2, await h.RunAsync("shorten", "https://example.com", "--expires", given));
        Assert.AreEqual(0, h.Fake.Requests.Count);
    }

    [TestMethod]
    public async Task Copy_puts_the_first_short_url_on_the_clipboard()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, $$"""{"items":[{{Harness.Link("one")}},{{Harness.Link("two")}}]}""");

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com/1", "https://example.com/2", "--copy"));

        CollectionAssert.AreEqual(new[] { "https://ovi.example/one" }, h.Clipboard.Copied);
        StringAssert.Contains(h.Err.ToString(), "Copied");
    }

    [TestMethod]
    public async Task Copy_without_a_clipboard_tool_still_prints_the_url_and_succeeds()
    {
        using var h = Harness.SignedIn();
        h.Clipboard.Available = false;
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc123"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "https://example.com/a", "--copy"));

        Assert.AreEqual("https://ovi.example/abc123" + Environment.NewLine, h.Out.ToString());
        StringAssert.Contains(h.Err.ToString(), "no clipboard tool");
    }

    [TestMethod]
    public async Task Two_dashes_end_the_options()
    {
        using var h = Harness.SignedIn();
        h.Fake.Reply(HttpStatusCode.Created, Harness.Link("abc"));

        Assert.AreEqual(0, await h.RunAsync("shorten", "--", "https://example.com/a"));
        Assert.AreEqual("https://example.com/a", JsonNode.Parse(h.Fake.Requests.Single().Body)!["url"]!.GetValue<string>());
    }
}
