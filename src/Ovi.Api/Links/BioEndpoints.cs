using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;
using Ovi.Api.Security;

namespace Ovi.Api.Links;

/// <param name="Id">The entry's id when it is already on the page (it keeps its click count); leave out for a new one.</param>
public record BioEntryRequest(int? Id, string? Label, string? Url);

/// <param name="Handle">The page's address, 3 to 32 letters, digits, - or _ (kept lowercase).</param>
public record SaveBioRequest(string? Handle, string? Title, string? Description, List<BioEntryRequest>? Entries);

public record BioEntryResponse(int Id, string Label, string Url, int Clicks);

/// <summary>The owner's view of their page, with each entry's destination and click count.</summary>
public record BioPageResponse(string Handle, string PageUrl, string Title, string? Description, DateTime UpdatedAt, List<BioEntryResponse> Entries);

/// <summary>What a visitor sees: the destination is reached through <c>/b/{handle}/{id}</c>, so only its site is shown.</summary>
public record PublicBioEntry(int Id, string Label, string Host);

public record PublicBioResponse(string Handle, string Title, string? Description, List<PublicBioEntry> Entries);

/// <summary>Link-in-bio: one page of links under /b/{handle}. Made from a signed-in browser session; read by anyone.</summary>
public static class BioEndpoints
{
    public static void MapBioEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/bio").WithTags("Link in bio");

        // ---- The owner's page ----
        var mine = api.MapGroup("/").AddEndpointFilter<CallerFilter>();

        mine.MapGet("/", async (HttpContext http, AppDbContext db, ShortUrlBuilder urls) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var id = Caller.From(http).AccountId!.Value;
            var page = await db.BioPages.AsNoTracking().Include(b => b.Entries).FirstOrDefaultAsync(b => b.UserId == id);
            return page is null ? Results.NotFound() : Results.Ok(ToOwnerResponse(page, urls));
        })
        .RequireRateLimiting(RateLimits.Read)
        .Produces<BioPageResponse>()
        .Produces(StatusCodes.Status404NotFound);

        // One call makes or replaces the whole page, so the editor never leaves a half-edited page online.
        mine.MapPut("/", SavePage)
        .RequireCreateBudget()
        .Produces<BioPageResponse>()
        .ProducesValidationProblem()
        .Produces(StatusCodes.Status409Conflict);

        mine.MapDelete("/", async (HttpContext http, AppDbContext db) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var id = Caller.From(http).AccountId!.Value;
            return await db.BioPages.Where(b => b.UserId == id).ExecuteDeleteAsync() > 0 ? Results.NoContent() : Results.NotFound();
        })
        .RequireRateLimiting(RateLimits.Auth)
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound);

        // ---- Visitors ----
        app.MapGet("/api/bio/{handle}", async (string handle, AppDbContext db) =>
        {
            if (!CodeGenerator.IsValidCode(handle)) return Results.NotFound();
            var page = await FindPublicAsync(db, handle);
            return page is null
                ? Results.NotFound()
                : Results.Ok(new PublicBioResponse(page.Handle, page.Title, page.Description,
                    [.. page.Entries.Select(e => new PublicBioEntry(e.Id, e.Label, HostOf(e.Url)))]));
        })
        .WithTags("Link in bio")
        .RequireRateLimiting(RateLimits.Redirect)
        .Produces<PublicBioResponse>()
        .Produces(StatusCodes.Status404NotFound);

        // The click on an entry: counted, then sent on. Blocked sites and suspended owners stop working like short links do.
        app.MapGet("/b/{handle}/{id:int}", async (string handle, int id, HttpRequest request, AppDbContext db, BlockedSites blocked,
            ClickRecorder recorder, ILogger<BioPage> log) =>
        {
            var http = request.HttpContext;
            if (!CodeGenerator.IsValidCode(handle)) return DeadLinkPage.Respond(http, DeadLinkState.NotFound, Results.NotFound());
            var page = await FindPublicAsync(db, handle);
            var entry = page?.Entries.FirstOrDefault(e => e.Id == id);
            if (entry is null) return DeadLinkPage.Respond(http, DeadLinkState.NotFound, Results.NotFound());
            if (blocked.IsBlockedUrl(entry.Url) || !LinkRules.IsWebUrl(entry.Url))
                return DeadLinkPage.Respond(http, DeadLinkState.Disabled,
                    Results.Problem(statusCode: StatusCodes.Status410Gone, title: "This link has been disabled."));

            var device = ClientInfo.DeviceOf(request);
            // Entry ids share the recorder with link ids, so they go in as negative numbers (link ids are never negative).
            if (recorder.ShouldRecord(ClientKey.For(request.HttpContext.Connection.RemoteIpAddress), -entry.Id, device))
            {
                try
                {
                    await db.BioEntries.Where(e => e.Id == entry.Id).ExecuteUpdateAsync(s => s.SetProperty(e => e.Clicks, e => e.Clicks + 1));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogWarning(ex, "Couldn't count a click on bio entry {Id}", entry.Id);
                }
            }
            return Results.Redirect(LinkRules.RedirectTarget(entry.Url));
        })
        .WithTags("Link in bio")
        .RequireRateLimiting(RateLimits.Redirect)
        .Produces(StatusCodes.Status302Found)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status410Gone);
    }

    private static async Task<IResult> SavePage(SaveBioRequest? request, HttpContext http, AppDbContext db, ShortUrlBuilder urls,
        IConfiguration config, BlockedSites blocked, IUrlThreatCheck threats, CreateBudget budget, TimeProvider time)
    {
        if (Refuse(http) is { } refusal) return refusal;
        if (request is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["body"] = ["Send a JSON body with a handle, a title and entries."] });
        var userId = Caller.From(http).AccountId!.Value;
        var errors = new Dictionary<string, string[]>();

        var handle = request.Handle?.Trim().ToLowerInvariant() ?? "";
        if (!CodeGenerator.IsValidCode(handle))
            errors["handle"] = ["The handle must be 3 to 32 letters, digits, - or _."];
        else if (IsReservedHandle(handle, config))
            errors["handle"] = ["That handle is reserved. Choose another."];

        var title = request.Title?.Trim() ?? "";
        if (title.Length == 0 || title.Length > BioPage.MaxTitleLength || title.Any(IsHidden))
            errors["title"] = [$"Give the page a title of 1 to {BioPage.MaxTitleLength} characters."];

        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (description is not null && (description.Length > BioPage.MaxDescriptionLength || description.Any(c => IsHidden(c) && c != '\n')))
            errors["description"] = [$"The description can be up to {BioPage.MaxDescriptionLength} characters."];

        var entries = request.Entries ?? [];
        var uris = new Uri?[entries.Count];
        if (entries.Count is 0 or > BioPage.MaxEntries)
            errors["entries"] = [$"Add 1 to {BioPage.MaxEntries} links."];
        else
        {
            var seenIds = new HashSet<int>();
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] is null)
                {
                    errors[$"entries[{i}]"] = ["Each link needs a label and an address."];
                    continue;
                }
                var label = entries[i].Label?.Trim() ?? "";
                if (label.Length == 0 || label.Length > BioPage.MaxLabelLength || label.Any(IsHidden))
                    errors[$"entries[{i}].label"] = [$"Give the link a label of 1 to {BioPage.MaxLabelLength} characters."];
                if (LinkRules.UrlProblem(entries[i].Url, urls, blocked, out var uri) is { } problem)
                    errors[$"entries[{i}].url"] = [problem];
                uris[i] = uri;
                if (entries[i].Id is { } entryId && !seenIds.Add(entryId))
                    errors[$"entries[{i}].id"] = ["The same link is listed twice."];
            }
        }
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var page = await db.BioPages.Include(b => b.Entries).FirstOrDefaultAsync(b => b.UserId == userId);
        if (page is not null && entries.Any(e => e.Id is { } id && page.Entries.All(x => x.Id != id)))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["entries"] = ["The page changed in another window. Reload it and try again."] });

        // Only destinations that are new or changed are looked up, after the budget (the route's filter) was taken.
        var changed = Enumerable.Range(0, entries.Count)
            .Where(i => entries[i].Id is not { } id || page!.Entries.First(x => x.Id == id).Url != uris[i]!.AbsoluteUri)
            .Select(i => uris[i]!.AbsoluteUri).Distinct().ToList();
        // The route took one permit. Each further new destination costs one more (and a Safe Browsing lookup), like bulk links.
        if (changed.Count > 1 && !budget.TryAcquire(http, changed.Count - 1, out var retryAfter))
            return CreateBudget.TooMany(http, retryAfter);
        var flagged = await threats.FindUnsafeAsync(changed, http.RequestAborted);
        if (flagged.Count > 0)
        {
            for (var i = 0; i < uris.Length; i++)
                if (flagged.Contains(uris[i]!.AbsoluteUri))
                    errors[$"entries[{i}].url"] = [SafeBrowsingUrlThreatCheck.FlaggedMessage];
            return Results.ValidationProblem(errors);
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (page is null)
        {
            page = new BioPage { UserId = userId, Handle = handle, Title = title, Description = description, CreatedAt = now, UpdatedAt = now };
            db.BioPages.Add(page);
        }
        else
        {
            page.Handle = handle;
            page.Title = title;
            page.Description = description;
            page.UpdatedAt = now;
        }

        var keep = entries.Where(e => e.Id is not null).Select(e => e.Id!.Value).ToHashSet();
        foreach (var gone in page.Entries.Where(e => !keep.Contains(e.Id)).ToList())
        {
            page.Entries.Remove(gone);
            db.BioEntries.Remove(gone);
        }
        for (var i = 0; i < entries.Count; i++)
        {
            var url = uris[i]!.AbsoluteUri;
            var row = entries[i].Id is { } id ? page.Entries.First(e => e.Id == id) : null;
            if (row is null)
            {
                row = new BioEntry { Label = "", Url = url };
                page.Entries.Add(row);
            }
            // The count belongs to the destination: pointing an entry somewhere else starts it again from zero.
            else if (row.Url != url) row.Clicks = 0;
            row.Label = entries[i].Label!.Trim();
            row.Url = url;
            row.Position = i;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // The account's own page is unique too: a second first-time save from another window lost the race.
            return pg.ConstraintName?.Contains("UserId", StringComparison.Ordinal) == true
                ? Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Your page was just made in another window. Reload and edit it.")
                : Results.Problem(statusCode: StatusCodes.Status409Conflict, title: $"The handle \"{handle}\" is taken. Choose another.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "The page changed in another window. Reload it and try again.");
        }
        return Results.Ok(ToOwnerResponse(page, urls));
    }

    /// <summary>Names that would pass for Ovi itself or a well-known service on a trusted domain, plus any in <c>Links:ReservedBioHandles</c> (comma-separated).</summary>
    private static readonly HashSet<string> ReservedHandles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ovi", "getovi", "official", "support", "help", "security", "staff", "team", "login", "signin", "signup", "account", "billing",
        "root", "system", "moderator", "abuse", "contact", "paypal", "google", "github", "apple", "microsoft", "amazon", "facebook", "instagram",
        "twitter", "youtube", "bank", "verify",
    };

    private static bool IsReservedHandle(string handle, IConfiguration config) =>
        ReservedHandles.Contains(handle) || !CodeGenerator.IsValidCustomCode(handle) ||
        (config["Links:ReservedBioHandles"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(handle, StringComparer.OrdinalIgnoreCase);

    /// <summary>What a link preview or a reader without JavaScript gets of a page, or null when there is no such page.</summary>
    internal static async Task<PageMeta?> ShareMetaAsync(AppDbContext db, string handle)
    {
        if (!CodeGenerator.IsValidCode(handle) || await FindPublicAsync(db, handle) is not { } page) return null;
        // Everything here is the owner's own text, so all of it is encoded.
        var links = string.Concat(page.Entries.Select(e =>
            $"<li><a href=\"/b/{WebUtility.HtmlEncode(page.Handle)}/{e.Id}\" rel=\"nofollow noopener\">{WebUtility.HtmlEncode(e.Label)}</a></li>"));
        var description = string.IsNullOrWhiteSpace(page.Description) ? $"Links from {page.Title}, on one page." : page.Description;
        return new PageMeta(page.Title, description,
            $"<h1>{WebUtility.HtmlEncode(page.Title)}</h1><p>{WebUtility.HtmlEncode(description)}</p><ul>{links}</ul>");
    }

    private static async Task<BioPage?> FindPublicAsync(AppDbContext db, string handle)
    {
        var key = handle.ToLowerInvariant();
        var page = await db.BioPages.AsNoTracking().Include(b => b.Entries).FirstOrDefaultAsync(b => b.Handle == key);
        if (page is null || await db.Users.AnyAsync(u => u.Id == page.UserId && u.BlockedAt != null)) return null;
        page.Entries = [.. page.Entries.OrderBy(e => e.Position)];
        return page;
    }

    private static BioPageResponse ToOwnerResponse(BioPage page, ShortUrlBuilder urls) =>
        new(page.Handle, urls.ForBio(page.Handle), page.Title, page.Description, page.UpdatedAt,
            [.. page.Entries.OrderBy(e => e.Position).Select(e => new BioEntryResponse(e.Id, e.Label, e.Url, e.Clicks))]);

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.IdnHost.StartsWith("www.", StringComparison.Ordinal) ? uri.IdnHost[4..] : uri.IdnHost : "";

    /// <summary>A page is managed from a signed-in browser session only, like API keys.</summary>
    private static IResult? Refuse(HttpContext http) => Caller.From(http) switch
    {
        { IsSession: true } => null,
        Caller.Anonymous => Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to make a link-in-bio page."),
        _ => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Manage your page from a signed-in browser session, not with an API key."),
    };

    private static bool IsHidden(char c) =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
}
