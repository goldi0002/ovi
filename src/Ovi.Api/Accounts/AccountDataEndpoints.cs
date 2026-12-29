using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;
using Ovi.Api.Links;
using Ovi.Api.Security;

namespace Ovi.Api.Accounts;

/// <param name="Confirm">Must be <see cref="AccountDataEndpoints.ConfirmWord"/>, so a stray request can't delete an account.</param>
public record DeleteAccountRequest(string? Confirm);

/// <summary>Accounts with an export in progress (one app-wide instance).</summary>
public sealed class ExportGuard
{
    private readonly HashSet<int> _ids = [];
    public bool TryAdd(int id) { lock (_ids) return _ids.Add(id); }
    public void Remove(int id) { lock (_ids) _ids.Remove(id); }
}

/// <summary>What Ovi holds about you: download it all, or delete the account.</summary>
public static class AccountDataEndpoints
{
    public const string ConfirmWord = "delete";


    public static void MapAccountDataEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/profile").WithTags("Auth").AddEndpointFilter<CallerFilter>();

        // Everything tied to the account as one JSON file: the account, API key names (never the keys), every link
        // (deleted ones are marked) and the click rows behind them. It is written as it is read, so a big account
        // doesn't have to fit in memory.
        api.MapGet("/export", (HttpContext http, AppDbContext db, ShortUrlBuilder urls, TimeProvider time, ExportGuard exporting) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var id = Caller.From(http).AccountId!.Value;
            // The export holds a database connection while the browser reads, so an account runs one at a time.
            if (!exporting.TryAdd(id))
                return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "An export is already running. Wait for it to finish.");
            http.Response.Headers.CacheControl = "no-store";
            var now = time.GetUtcNow().UtcDateTime;
            return Results.Stream(async stream =>
                {
                    try { await WriteExportAsync(stream, id, now, db, urls, http.RequestAborted); }
                    finally { exporting.Remove(id); }
                },
                "application/json", $"ovi-export-{now:yyyy-MM-dd}.json");
        })
        .RequireRateLimiting(RateLimits.Auth)
        .Produces(StatusCodes.Status200OK, contentType: "application/json")
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden);

        // Deleting removes the account, its API keys and every click, signs everyone out, and erases the destination
        // of each link (and its password hash). The short codes stay reserved (as deleted links), so nobody can take over a code that is
        // printed or shared somewhere and point it at something else.
        api.MapDelete("/", async ([FromBody] DeleteAccountRequest? request, HttpContext http, AppDbContext db, TimeProvider time, RedirectCache cache) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            if (!string.Equals(request?.Confirm?.Trim(), ConfirmWord, StringComparison.OrdinalIgnoreCase))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["confirm"] = [$"Type \"{ConfirmWord}\" to confirm."] });
            var id = Caller.From(http).AccountId!.Value;

            await using var tx = await db.Database.BeginTransactionAsync();
            // Lock the account row first. A request that is making a link for this account right now needs a share
            // lock on it, so it waits for this transaction and then fails, instead of leaving a live link behind.
            await db.Database.ExecuteSqlAsync($"SELECT \"Id\" FROM \"Users\" WHERE \"Id\" = {id} FOR UPDATE");
            var codes = await db.Links.IgnoreQueryFilters().Where(l => l.OwnerId == id).Select(l => l.Code).ToListAsync();
            var now = time.GetUtcNow().UtcDateTime;
            var mine = db.Links.IgnoreQueryFilters().Where(l => l.OwnerId == id);
            await db.Clicks.Where(c => mine.Any(l => l.Id == c.LinkId)).ExecuteDeleteAsync();
            await mine.ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Url, "")
                .SetProperty(l => l.PasswordHash, (string?)null)
                .SetProperty(l => l.Clicks, 0)
                .SetProperty(l => l.LastClickedAt, (DateTime?)null)
                .SetProperty(l => l.Tags, Array.Empty<string>())
                .SetProperty(l => l.DeletedAt, l => l.DeletedAt ?? now)
                .SetProperty(l => l.OwnerId, (int?)null));
            var removed = await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync(); // API keys go with it
            await tx.CommitAsync();

            foreach (var code in codes) cache.Remove(code);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return removed > 0 ? Results.NoContent() : Results.NotFound();
        })
        .RequireRateLimiting(RateLimits.Auth)
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden);
    }

    /// <summary>A signed-in browser session only: an API key can't export or delete the account, and the admin API key has none.</summary>
    private static IResult? Refuse(HttpContext http) => Caller.From(http) switch
    {
        { IsSession: true } => null,
        Caller.Anonymous => Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to manage your account."),
        _ => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Manage your account from a signed-in browser session, not with an API key."),
    };

    private static void WriteDate(Utf8JsonWriter w, string name, DateTime? value)
    {
        if (value is { } v) w.WriteString(name, v);
        else w.WriteNull(name);
    }

    private static async Task WriteExportAsync(Stream stream, int userId, DateTime now, AppDbContext db, ShortUrlBuilder urls, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        await using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WriteString("exportedAt", now);

        w.WriteStartObject("account");
        w.WriteString("name", user.Name);
        w.WriteString("email", user.Email);
        w.WriteString("provider", user.Provider);
        w.WriteString("createdAt", user.CreatedAt);
        w.WriteString("lastLoginAt", user.LastLoginAt);
        w.WriteStartArray("signIns");
        foreach (var login in await db.UserLogins.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.Provider).ToListAsync(ct))
        {
            w.WriteStartObject();
            w.WriteString("provider", login.Provider);
            w.WriteString("email", login.Email);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();

        w.WriteStartArray("apiKeys");
        await foreach (var k in db.ApiKeys.AsNoTracking().Where(k => k.UserId == userId).OrderBy(k => k.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            w.WriteStartObject();
            w.WriteString("name", k.Name);
            w.WriteString("prefix", k.Prefix);
            w.WriteString("createdAt", k.CreatedAt);
            WriteDate(w, "lastUsedAt", k.LastUsedAt);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        // The link-in-bio page, if there is one, with how often each entry was followed.
        if (await db.BioPages.AsNoTracking().Include(b => b.Entries).FirstOrDefaultAsync(b => b.UserId == userId, ct) is { } bio)
        {
            w.WriteStartObject("bioPage");
            w.WriteString("handle", bio.Handle);
            w.WriteString("title", bio.Title);
            w.WriteString("description", bio.Description);
            w.WriteString("createdAt", bio.CreatedAt);
            w.WriteStartArray("entries");
            foreach (var e in bio.Entries.OrderBy(e => e.Position))
            {
                w.WriteStartObject();
                w.WriteString("label", e.Label);
                w.WriteString("url", e.Url);
                w.WriteNumber("clicks", e.Clicks);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        else w.WriteNull("bioPage");

        w.WriteStartArray("links");
        var links = db.Links.IgnoreQueryFilters().AsNoTracking().Where(l => l.OwnerId == userId).OrderBy(l => l.Id);
        await foreach (var l in links.AsAsyncEnumerable().WithCancellation(ct))
        {
            w.WriteStartObject();
            w.WriteString("code", l.Code);
            w.WriteString("shortUrl", urls.For(l.Code));
            w.WriteString("url", l.Url);
            // Whether the link has a password, never the password's hash.
            w.WriteBoolean("hasPassword", l.PasswordHash is not null);
            w.WriteNumber("clicks", l.Clicks);
            w.WriteString("createdAt", l.CreatedAt);
            WriteDate(w, "expiresAt", l.ExpiresAt);
            if (l.MaxClicks is { } maxClicks) w.WriteNumber("maxClicks", maxClicks);
            else w.WriteNull("maxClicks");
            w.WriteNumber("uses", l.Uses);
            WriteDate(w, "lastClickedAt", l.LastClickedAt);
            WriteDate(w, "deletedAt", l.DeletedAt);
            w.WriteStartArray("tags");
            foreach (var t in l.Tags) w.WriteStringValue(t);
            w.WriteEndArray();
            w.WriteEndObject();
            if (w.BytesPending > 16 * 1024) await w.FlushAsync(ct);
        }
        w.WriteEndArray();

        // One row per visit, as stored: no IP address or full user agent was ever kept.
        w.WriteStartArray("clicks");
        var clicks = db.Clicks.AsNoTracking()
            .Join(db.Links.IgnoreQueryFilters().Where(l => l.OwnerId == userId), c => c.LinkId, l => l.Id, (c, l) => new { l.Code, c.At, c.Referrer, c.Device, c.Browser })
            .OrderBy(c => c.Code).ThenBy(c => c.At);
        await foreach (var c in clicks.AsAsyncEnumerable().WithCancellation(ct))
        {
            w.WriteStartObject();
            w.WriteString("code", c.Code);
            w.WriteString("at", c.At);
            w.WriteString("referrer", c.Referrer);
            w.WriteString("device", c.Device);
            w.WriteString("browser", c.Browser);
            w.WriteEndObject();
            if (w.BytesPending > 16 * 1024) await w.FlushAsync(ct);
        }
        w.WriteEndArray();

        // Last, so a file that was cut short (no marker, or not valid JSON) can be told from a whole one.
        w.WriteBoolean("complete", true);
        w.WriteEndObject();
        await w.FlushAsync(ct);
    }
}
