using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ovi.Cli;

internal static class Commands
{
    /// <summary>The most URLs one <c>shorten</c> may send (the API's bulk limit).</summary>
    public const int MaxUrls = 25;

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    // ---- login ----

    public static async Task LoginAsync(Args args, CliContext ctx, CancellationToken ct)
    {
        args.Allow("login", "--server");
        if (args.Positional.Count > 0) throw new UsageException("ovi login takes no arguments.");

        var serverText = args.Value("--server");
        if (serverText is null)
        {
            var current = Config.Load(ctx)?.Server is { Length: > 0 } saved ? saved : Config.DefaultServer;
            if (!ctx.InputRedirected) ctx.Err.Write($"Server [{current}]: ");
            serverText = ctx.In.ReadLine() is { Length: > 0 } line ? line : current;
        }
        var server = Settings.ParseServer(serverText, "the server prompt");

        var key = ctx.GetEnv("OVI_API_KEY") is { Length: > 0 } envKey ? envKey : null;
        if (key is null)
        {
            if (!ctx.InputRedirected) ctx.Err.Write("API key (made on your profile page; not shown as you type): ");
            key = ctx.ReadSecret();
        }
        key = key?.Trim();
        if (string.IsNullOrEmpty(key)) throw new UsageException("No API key given.");

        // Check it before saving, so a typo isn't kept.
        var api = new ApiClient(ctx.CreateHttp(), server, key);
        var response = await api.SendAsync(HttpMethod.Get, "/api/links?pageSize=1", null, ct);
        if (response.Status == System.Net.HttpStatusCode.Unauthorized)
            throw new CliFailure($"{server.Host} rejected that key. Nothing was saved.", ExitCode.Refused);
        ApiClient.Ensure(response);

        Config.Save(ctx, new StoredConfig(server.GetLeftPart(UriPartial.Authority), key));
        ctx.Out.WriteLine($"Signed in to {server.Host}. Saved to {ctx.ConfigPath}");
    }

    // ---- shorten ----

    public static async Task ShortenAsync(Args args, CliContext ctx, CancellationToken ct)
    {
        args.Allow("shorten", "--server", "--code", "--expires", "--copy", "--json");
        var urls = args.Positional.Count == 1 && args.Positional[0] == "-" ? ReadLines(ctx.In) : args.Positional;
        if (urls.Count == 0) throw new UsageException("Give at least one URL, or \"-\" to read them from standard input. Example: ovi shorten https://example.com/long/path");
        if (urls.Count > MaxUrls) throw new UsageException($"You can shorten at most {MaxUrls} URLs at once (got {urls.Count}).");
        if (args.Value("--code") is not null && urls.Count != 1) throw new UsageException("--code works with one URL.");
        var expires = args.Value("--expires") is { } text ? ExpiryParser.ToApiValue(text, ctx.Now()) : null;

        var settings = Settings.Resolve(ctx, args.Value("--server"));
        var api = new ApiClient(ctx.CreateHttp(), settings.Server, settings.Key);

        JsonNode result;
        List<string> shortUrls;
        if (urls.Count == 1)
        {
            var body = ApiClient.Ensure(await api.SendAsync(HttpMethod.Post, "/api/links",
                JsonSerializer.Serialize(new CreateLinkRequest(urls[0], args.Value("--code"), expires), CliJson.Default.CreateLinkRequest), ct));
            result = JsonNode.Parse(body)!;
            shortUrls = [ShortUrl(result)];
        }
        else
        {
            var body = ApiClient.Ensure(await api.SendAsync(HttpMethod.Post, "/api/links/bulk", JsonSerializer.Serialize(new BulkLinksRequest(urls, expires), CliJson.Default.BulkLinksRequest), ct));
            var items = JsonNode.Parse(body)!["items"]!.AsArray();
            result = items;
            shortUrls = [.. items.Select(item => ShortUrl(item!))];
        }

        if (args.Has("--json")) ctx.Out.WriteLine(result.ToJsonString(Pretty));
        else foreach (var url in shortUrls) ctx.Out.WriteLine(url);

        if (args.Has("--copy"))
            ctx.Err.WriteLine(ctx.Clipboard.TryCopy(shortUrls[0])
                ? "Copied to the clipboard."
                : "Couldn't copy: no clipboard tool found (pbcopy, clip, wl-copy or xclip).");
    }

    private static string ShortUrl(JsonNode link) => link["shortUrl"]!.GetValue<string>();

    private static List<string> ReadLines(TextReader input)
    {
        var lines = new List<string>();
        while (input.ReadLine() is { } line)
            if (line.Trim() is { Length: > 0 } url) lines.Add(url);
        return lines;
    }

    // ---- list ----

    public static async Task ListAsync(Args args, CliContext ctx, CancellationToken ct)
    {
        args.Allow("list", "--server", "--limit", "--search", "--json");
        if (args.Positional.Count > 0) throw new UsageException("ovi list takes no arguments. Use --search to filter.");
        var limit = 20;
        if (args.Value("--limit") is { } limitText && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > 100))
            throw new UsageException("--limit must be a number from 1 to 100.");

        var settings = Settings.Resolve(ctx, args.Value("--server"));
        var api = new ApiClient(ctx.CreateHttp(), settings.Server, settings.Key);
        var query = $"/api/links?page=1&pageSize={limit}" + (args.Value("--search") is { Length: > 0 } search ? $"&q={Uri.EscapeDataString(search)}" : "");
        var page = JsonNode.Parse(ApiClient.Ensure(await api.SendAsync(HttpMethod.Get, query, null, ct)))!;
        var items = page["items"]!.AsArray();

        if (args.Has("--json")) { ctx.Out.WriteLine(items.ToJsonString(Pretty)); return; }
        if (items.Count == 0) { ctx.Err.WriteLine("No links."); return; }

        var rows = items.Select(item => new[]
        {
            item!["code"]!.GetValue<string>(),
            item["clicks"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture),
            item["expiresAt"] is { } expiry && expiry.GetValueKind() == JsonValueKind.String
                ? DateTime.Parse(expiry.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "never",
            ShortUrl(item),
            item["url"]!.GetValue<string>(),
        }).Prepend(["CODE", "CLICKS", "EXPIRES", "SHORT URL", "DESTINATION"]).ToList();
        var widths = Enumerable.Range(0, 4).Select(c => rows.Max(r => r[c].Length)).ToArray();
        foreach (var row in rows)
            ctx.Out.WriteLine(string.Join("  ", Enumerable.Range(0, 4).Select(c => row[c].PadRight(widths[c]))) + "  " + row[4]);

        var total = page["total"]!.GetValue<int>();
        if (total > items.Count) ctx.Err.WriteLine($"Showing {items.Count} of {total}. Use --limit or --search to see more.");
    }

    // ---- delete ----

    public static async Task DeleteAsync(Args args, CliContext ctx, CancellationToken ct)
    {
        args.Allow("delete", "--server", "--yes", "-y");
        if (args.Positional.Count != 1) throw new UsageException("Give the code of the link to delete. Example: ovi delete abc123");
        var code = args.Positional[0];
        var yes = args.Has("--yes") || args.Has("-y");
        if (!yes)
        {
            if (ctx.InputRedirected) throw new UsageException("Pass --yes to delete without a prompt.");
            ctx.Err.Write($"Delete {code}? Its short link and QR code stop working. [y/N] ");
            if (ctx.In.ReadLine()?.Trim().ToLowerInvariant() is not ("y" or "yes"))
                throw new CliFailure("Not deleted.", ExitCode.Refused);
        }

        var settings = Settings.Resolve(ctx, args.Value("--server"));
        var api = new ApiClient(ctx.CreateHttp(), settings.Server, settings.Key);
        ApiClient.Ensure(await api.SendAsync(HttpMethod.Delete, $"/api/links/{Uri.EscapeDataString(code)}", null, ct));
        ctx.Out.WriteLine($"Deleted {code}");
    }
}
