using Npgsql;
using Microsoft.EntityFrameworkCore;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;
using Ovi.Api.Security;
using QRCoder;

namespace Ovi.Api.Links;

public static class LinkEndpoints
{
    public const int MaxUrlLength = LinkRules.MaxUrlLength;
    public const int MaxPageSize = 100;
    public const int MaxPage = 100_000;
    public const int MaxStatsDays = 365;
    public const int TopN = 8;
    public const string DirectReferrer = "Direct";

    /// <summary>The most URLs one bulk request may shorten (25 x 2048 characters fits the 64 KB body limit).</summary>
    public const int MaxBulkUrls = 25;

    /// <summary>Rounds of picking new random codes before giving up (each round replaces only the taken ones).</summary>
    public const int MaxCodeRounds = 5;

    // Codes never contain dots, so files like /favicon.svg don't match and reach the static-file middleware.
    internal const string CodeRoute = "{code:regex(^[A-Za-z0-9_-]+$)}";

    public static void MapLinkEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/links")
            .WithTags("Links")
            .WithMetadata(new AcceptsApiKey())
            .AddEndpointFilter<CallerFilter>();

        api.MapPost("/", CreateLink)
            .RequireCreateBudget()
            .Produces<LinkResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        // No per-request limit: the handler charges one permit per URL from the same budget, after validating.
        api.MapPost("/bulk", CreateLinks)
            .Produces<BulkCreateLinksResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status429TooManyRequests)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        api.MapGet("/", ListLinks)
            .RequireRateLimiting(RateLimits.Read)
            .Produces<PagedResponse<LinkResponse>>()
            .ProducesValidationProblem();

        api.MapGet("/{code}", async (string code, HttpContext http, AppDbContext db, ShortUrlBuilder urls) =>
            Caller.From(http) is not { SignedIn: true } caller ? SignInRequired()
            : await db.Links.AsNoTracking().VisibleTo(caller).FirstOrDefaultAsync(l => l.Code == code) is { } link
                ? Results.Ok(LinkResponse.From(link, urls, caller.AccountId))
                : Results.NotFound())
            .RequireRateLimiting(RateLimits.Read)
            .Produces<LinkResponse>()
            .Produces(StatusCodes.Status404NotFound);

        api.MapGet("/{code}/stats", LinkStats)
            .RequireRateLimiting(RateLimits.Stats)
            .Produces<LinkStatsResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound);

        // The caller's own tags with how many links carry each, for the filter on My Links. Tags are private to the
        // link's owner, so this never lists anyone else's (the admin API key, with no account, gets none).
        app.MapGet("/api/tags", ListTags)
            .WithTags("Links")
            .WithMetadata(new AcceptsApiKey())
            .AddEndpointFilter<CallerFilter>()
            .RequireRateLimiting(RateLimits.Read)
            .Produces<List<TagCount>>()
            .Produces(StatusCodes.Status401Unauthorized);

        api.MapPatch("/{code}", UpdateLink)
            .RequireCreateBudget()
            .Produces<LinkResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound);

        // Soft delete: the row stays, marked deleted, and disappears from every other endpoint. Each delete is a write,
        // so it is charged to the same per-caller budget as making and editing links.
        api.MapDelete("/{code}", async (string code, HttpContext http, AppDbContext db, TimeProvider time, RedirectCache cache) =>
        {
            if (Caller.From(http) is not { SignedIn: true } caller) return SignInRequired();
            var deleted = await db.Links.VisibleTo(caller).Where(l => l.Code == code)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, time.GetUtcNow().UtcDateTime));
            cache.Remove(code);
            return deleted > 0 ? Results.NoContent() : Results.NotFound();
        })
            .RequireCreateBudget()
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        var pub = app.MapGroup("/").WithTags("Public").RequireRateLimiting(RateLimits.Redirect);

        pub.MapGet("/" + CodeRoute, async (string code, HttpRequest request, AppDbContext db, TimeProvider time,
            BlockedSites blocked, ClickRecorder recorder, RedirectCache cache, ILogger<Link> log) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var cached = cache.Get(code);
            Link? link;
            bool ownerBlocked;
            if (cached is not null && cache.IsFresh(cached))
                (link, ownerBlocked) = (cached.Link, cached.OwnerBlocked);
            else
            {
                var generation = cache.Generation;
                try
                {
                    link = await db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code);
                    ownerBlocked = link?.OwnerId is { } owner && await db.Users.AnyAsync(u => u.Id == owner && u.BlockedAt != null);
                }
                catch (Exception ex) when (cached is not null && ex is not OperationCanceledException)
                {
                    // The database is struggling: keep an already-known link working rather than failing it.
                    log.LogWarning(ex, "Serving {Code} from the cache; the database didn't answer", code);
                    (link, ownerBlocked) = (cached.Link, cached.OwnerBlocked);
                }
                // Only a cached code needs removing; an unknown one was never cached, and Remove moves the cache's
                // generation, which anonymous requests for made-up codes must not be able to keep doing.
                if (link is null) { if (cached is not null) cache.Remove(code); }
                else if (!ReferenceEquals(link, cached?.Link)) cache.Set(code, link, ownerBlocked, generation);
            }
            if (link is null) return DeadLinkPage.Respond(request.HttpContext, DeadLinkState.NotFound, Results.NotFound());
            if (link.IsExpired(now)) return DeadLinkPage.Respond(request.HttpContext, DeadLinkState.Expired, Expired());
            if (ownerBlocked || blocked.IsBlockedUrl(link.Url) || !LinkRules.IsWebUrl(link.Url))
                return DeadLinkPage.Respond(request.HttpContext, DeadLinkState.Disabled, Disabled());

            // A used-up link says so at once, rather than asking for a password it can no longer use. This reads the
            // possibly cached Link, for every click-limited link, so a stale entry can only refuse early (a 410 for a
            // few seconds after the limit was raised on another server); it can never let a visit past the limit,
            // because each use is always taken against the database by ClickLimit.GateAsync.
            if (link.IsUsedUp) return DeadLinkPage.Respond(request.HttpContext, DeadLinkState.Expired, ClickLimit.UsedUp());
            // Protected links never redirect from here, cached or not: the visitor gets the password form (POST /{code}).
            if (link.PasswordHash is not null) return LinkPasswordPage.Prompt(request.HttpContext, link.Code);

            var device = ClientInfo.DeviceOf(request);
            // A click-limited link checks and uses its limit in the database, never from the cache.
            if (link.MaxClicks is not null && await ClickLimit.GateAsync(request.HttpContext, db, link, device, log) is { } refused)
                return refused;
            await RecordClickAsync(db, recorder, request, link, now, ClientInfo.ParseReferrer(request.Headers.Referer), log);
            return Results.Redirect(LinkRules.RedirectTarget(link.Url));
        })
        .Produces(StatusCodes.Status302Found)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status410Gone)
        .Produces(StatusCodes.Status429TooManyRequests)
        .Produces(StatusCodes.Status503ServiceUnavailable);

        pub.MapGet("/" + CodeRoute + "/qr", async (string code, AppDbContext db, ShortUrlBuilder urls, TimeProvider time, BlockedSites blocked) =>
        {
            var link = await db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code);
            if (link is null) return Results.NotFound();
            if (link.IsExpired(time.GetUtcNow().UtcDateTime)) return Expired();
            if (link.IsUsedUp) return ClickLimit.UsedUp();
            if (await UnavailableAsync(db, link, blocked)) return Disabled();

            using var data = QRCodeGenerator.GenerateQrCode(urls.For(link.Code), QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(10);
            return Results.File(png, "image/png");
        })
        .Produces(StatusCodes.Status200OK, contentType: "image/png")
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status410Gone)
        .Produces(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Counts one visit (unless the dedupe window says it's a repeat) just before a redirect. Shared by the plain
    /// redirect and the password form, so a protected link counts only visitors who got through.
    /// </summary>
    /// <param name="referrer">The referring site, as <see cref="ClientInfo.ParseReferrer"/> gives it (null for direct).</param>
    internal static async Task RecordClickAsync(AppDbContext db, ClickRecorder recorder, HttpRequest request, Link link, DateTime now,
        string? referrer, ILogger log)
    {
        var device = ClientInfo.DeviceOf(request);
        var (_, browser) = ClientInfo.ParseUserAgent(request.Headers.UserAgent);
        if (recorder.ShouldRecord(ClientKey.For(request.HttpContext.Connection.RemoteIpAddress), link.Id, device))
        {
            try
            {
                await db.Links.Where(l => l.Id == link.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(l => l.Clicks, l => l.Clicks + 1)
                        .SetProperty(l => l.LastClickedAt, now));
                db.Clicks.Add(new Click
                {
                    LinkId = link.Id,
                    At = now,
                    Referrer = referrer,
                    Device = device,
                    Browser = browser,
                });
                await db.SaveChangesAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Counting is secondary: a full or struggling database must not stop the link from working.
                log.LogWarning(ex, "Couldn't record a click on {Code}", link.Code);
            }
        }
    }

    private static IResult SignInRequired() =>
        Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to see and manage your links.");

    /// <summary>
    /// Links stop working when their site is on the blocklist (including links made before it was blocked) or their
    /// owner is suspended, so an admin can stop abuse in one step. A stored URL that isn't http or https is never served.
    /// </summary>
    internal static async Task<bool> UnavailableAsync(AppDbContext db, Link link, BlockedSites blocked) =>
        blocked.IsBlockedUrl(link.Url) || !LinkRules.IsWebUrl(link.Url) ||
        (link.OwnerId is { } owner && await db.Users.AnyAsync(u => u.Id == owner && u.BlockedAt != null));

    internal static IResult Disabled() =>
        Results.Problem(statusCode: StatusCodes.Status410Gone, title: "This link has been disabled.");

    internal static IResult Expired() =>
        Results.Problem(statusCode: StatusCodes.Status410Gone, title: "This link has expired.");

    private static async Task<IResult> LinkStats(string code, HttpContext http, AppDbContext db, TimeProvider time, int days = 30)
    {
        if (Caller.From(http) is not { SignedIn: true } caller) return SignInRequired();

        if (days < 1 || days > MaxStatsDays)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["days"] = [$"days must be between 1 and {MaxStatsDays}."]
            });
        }

        var link = await db.Links.AsNoTracking().VisibleTo(caller).FirstOrDefaultAsync(l => l.Code == code);
        if (link is null) return Results.NotFound();

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var firstDay = today.AddDays(1 - days);
        var from = firstDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var clicks = db.Clicks.Where(c => c.LinkId == link.Id && c.At >= from);

        var perDay = await clicks
            .GroupBy(c => c.At.Date)
            .Select(g => new { Day = g.Key, Clicks = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Clicks);
        var daily = Enumerable.Range(0, days)
            .Select(i => firstDay.AddDays(i))
            .Select(d => new DailyClicks(d, perDay.GetValueOrDefault(d)))
            .ToList();

        var referrers = await CountByAsync(clicks.Select(c => c.Referrer), TopN);
        var devices = await CountByAsync(clicks.Select(c => c.Device), take: null);
        var browsers = await CountByAsync(clicks.Where(c => c.Browser != null).Select(c => c.Browser), TopN);

        return Results.Ok(new LinkStatsResponse(
            link.Code,
            link.Clicks,
            days,
            daily.Sum(d => d.Clicks),
            daily,
            referrers.Select(r => r with { Name = r.Name ?? DirectReferrer }).ToList(),
            devices,
            browsers));
    }

    /// <summary>Counts each distinct value, most common first (ties alphabetical, null last), optionally keeping only the top few.</summary>
    private static async Task<List<NamedCount>> CountByAsync(IQueryable<string?> values, int? take)
    {
        var grouped = values
            .GroupBy(v => v)
            .Select(g => new { Name = g.Key, Clicks = g.Count() })
            .OrderByDescending(x => x.Clicks).ThenBy(x => x.Name);
        var rows = await (take is { } n ? grouped.Take(n) : grouped).ToListAsync();
        return rows.Select(r => new NamedCount(r.Name!, r.Clicks)).ToList();
    }

    /// <param name="q">Optional search: links whose code or destination contains this, ignoring case (max 100 characters).</param>
    /// <param name="status">"all" (the default), "active" (not expired or used up) or "expired" (expired or used up).</param>
    /// <param name="sort">"newest" (the default), "clicks" (most clicked first) or "expiring" (soonest to expire first, then links that never expire, then expired and used-up ones). Ties fall back to newest.</param>
    /// <param name="tag">Optional: only the caller's own links that carry this tag (matched after trimming and lowercasing).</param>
    private static async Task<IResult> ListLinks(HttpContext http, AppDbContext db, ShortUrlBuilder urls, TimeProvider time,
        int page = 1, int pageSize = 50, string? q = null, string? status = null, string? sort = null, string? tag = null)
    {
        if (Caller.From(http) is not { SignedIn: true } caller) return SignInRequired();

        var errors = new Dictionary<string, string[]>();
        if (page < 1 || page > MaxPage || pageSize < 1 || pageSize > MaxPageSize)
            errors["paging"] = [$"page must be between 1 and {MaxPage} and pageSize between 1 and {MaxPageSize}."];
        if (q?.Trim().Length > Search.MaxLength)
            errors["q"] = [$"The search can be at most {Search.MaxLength} characters."];
        var filter = status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => StatusFilter.All,
            "active" => StatusFilter.Active,
            "expired" => StatusFilter.Expired,
            _ => (StatusFilter?)null,
        };
        if (filter is null)
            errors["status"] = ["status must be all, active or expired."];
        var order = sort?.Trim().ToLowerInvariant() switch
        {
            null or "" or "newest" => LinkSort.Newest,
            "clicks" => LinkSort.Clicks,
            "expiring" => LinkSort.Expiring,
            _ => (LinkSort?)null,
        };
        if (order is null)
            errors["sort"] = ["sort must be newest, clicks or expiring."];
        string? tagFilter = null;
        if (!string.IsNullOrWhiteSpace(tag) && (tagFilter = LinkRules.NormalizeTag(tag)) is null)
            errors["tag"] = [$"tag must be 1-{LinkRules.MaxTagLength} characters of {LinkRules.TagCharacters}."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var visible = db.Links.AsNoTracking().VisibleTo(caller);
        // Tags are private to the link's owner, so the filter only ever matches the caller's own links, even for the
        // admin (who otherwise sees every link). Contains on a text[] column becomes Tags @> ARRAY[tag], which the GIN index serves.
        if (tagFilter is not null)
        {
            var me = caller.AccountId;
            visible = visible.Where(l => l.OwnerId != null && l.OwnerId == me && l.Tags.Contains(tagFilter));
        }
        if (Search.ContainsPattern(q) is { } pattern)
            visible = visible.Where(l => EF.Functions.ILike(l.Code, pattern, "\\") || EF.Functions.ILike(l.Url, pattern, "\\"));
        var now = time.GetUtcNow().UtcDateTime;
        // The same rules as Link.IsExpired and Link.IsUsedUp, written so they run in the database. A used-up link
        // behaves like an expired one, so it is listed with them.
        visible = filter switch
        {
            StatusFilter.Active => visible.Where(Link.WorkingAt(now)),
            StatusFilter.Expired => visible.Where(Link.StoppedAt(now)),
            _ => visible,
        };

        var total = await visible.CountAsync();
        // A fixed set of orders, each ending on CreatedAt and Id so paging is stable. "expiring" lists links that will
        // expire (soonest first), then those that never do, then those already expired.
        var ordered = order switch
        {
            LinkSort.Clicks => visible.OrderByDescending(l => l.Clicks).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id),
            LinkSort.Expiring => visible
                .OrderBy(Link.ExpiryGroupAt(now))
                .ThenBy(l => l.ExpiresAt).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id),
            _ => visible.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id),
        };
        var links = await ordered
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync();

        return Results.Ok(new PagedResponse<LinkResponse>(links.Select(l => LinkResponse.From(l, urls, caller.AccountId)).ToList(), page, pageSize, total));
    }

    private static async Task<IResult> ListTags(HttpContext http, AppDbContext db)
    {
        if (Caller.From(http) is not { SignedIn: true } caller) return SignInRequired();
        if (caller.AccountId is not { } me) return Results.Ok(new List<TagCount>());
        // EF can't group the elements of an array column, so unnest them in SQL. Deleted links are skipped by hand: the
        // query filter doesn't apply to raw SQL. The OwnerId index narrows the rows to this account's links first.
        var tags = await db.Database.SqlQuery<TagCount>($"""
            SELECT t AS "Name", count(*)::int AS "Links"
            FROM "Links" AS l, unnest(l."Tags") AS t
            WHERE l."OwnerId" = {me} AND l."DeletedAt" IS NULL
            GROUP BY t
            ORDER BY t COLLATE "C"
            """).ToListAsync();
        return Results.Ok(tags);
    }

    private static async Task<IResult> CreateLink(
        CreateLinkRequest? request, HttpContext http, AppDbContext db, ShortUrlBuilder urls, TimeProvider time, BlockedSites blocked,
        CodeSource codeSource, IUrlThreatCheck threats)
    {
        if (request is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["body"] = ["Send a JSON body with a url."] });

        var caller = Caller.From(http);
        var anonymous = caller is Caller.Anonymous;
        var now = time.GetUtcNow().UtcDateTime;
        var errors = new Dictionary<string, string[]>();

        if (LinkRules.UrlProblem(request.Url, urls, blocked, out var uri) is { } urlProblem)
            errors["url"] = [urlProblem];

        var code = request.CustomCode?.Trim();
        if (!string.IsNullOrEmpty(code))
        {
            if (anonymous)
                errors["customCode"] = ["Sign in to choose a custom code."];
            else if (!CodeGenerator.IsValidCustomCode(code))
                errors["customCode"] = ["Code must be 3-32 characters of letters, digits, '-' or '_', and not a reserved word."];
        }

        var expiresAt = request.ExpiresAt?.UtcDateTime;
        if (LinkRules.ExpiryProblem(expiresAt, now, anonymous) is { } expiryProblem)
            errors["expiresAt"] = [expiryProblem];
        if (anonymous) expiresAt ??= LinkRules.LatestExpiry(now, anonymous);

        if (LinkRules.MaxClicksProblem(request.MaxClicks, anonymous) is { } maxClicksProblem)
            errors["maxClicks"] = [maxClicksProblem];
        if (request.Password is not null && LinkRules.PasswordProblem(request.Password, anonymous) is { } passwordProblem)
            errors["password"] = [passwordProblem];

        string[] tags = [];
        if (request.Tags is { Count: > 0 })
        {
            // Tags belong to an account: anonymous links and the admin API key's ownerless links have none.
            if (caller.AccountId is null)
                errors["tags"] = ["Sign in to tag your links."];
            else if (LinkRules.TagsProblem(request.Tags, out tags) is { } tagsProblem)
                errors["tags"] = [tagsProblem];
        }

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        // After local validation and after the create budget (the route's filter), so this is no free lookup service.
        if ((await threats.FindUnsafeAsync([uri!.AbsoluteUri], http.RequestAborted)).Count > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = [SafeBrowsingUrlThreatCheck.FlaggedMessage] });

        // Deleted links keep their code, so check against every row, deleted or not.
        var allLinks = db.Links.IgnoreQueryFilters();
        if (!string.IsNullOrEmpty(code))
        {
            if (await allLinks.Where(l => l.Code == code).Select(l => new { l.DeletedAt }).FirstOrDefaultAsync() is { } existing)
                return existing.DeletedAt is null ? Taken(code) : TakenByDeleted(code);
        }
        else if (await NewCodesAsync(db, 1, codeSource.Next) is [var generated])
            code = generated;
        else
            return NoCodes();

        var link = NewLink(uri!, code, now, expiresAt, caller);
        link.MaxClicks = request.MaxClicks;
        // Hashed only now, after every other check, since PBKDF2 is deliberately slow.
        if (request.Password is not null) link.PasswordHash = LinkPasswords.Hash(request.Password);
        link.Tags = tags;
        db.Links.Add(link);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Lost a race with a concurrent request that took the same code.
            return Taken(code);
        }

        return Results.Created($"/api/links/{code}", LinkResponse.From(link, urls, caller.AccountId));
    }

    /// <summary>
    /// Shortens up to <see cref="MaxBulkUrls"/> URLs, all or nothing, for signed-in callers. Checks run in a fixed order:
    /// caller, body shape, every URL and the expiry (all errors reported), then the create budget (one permit per URL,
    /// none taken unless all are granted), then one transaction. See docs/decisions/0002-bulk-link-creation.md.
    /// </summary>
    private static async Task<IResult> CreateLinks(
        BulkCreateLinksRequest? request, HttpContext http, AppDbContext db, ShortUrlBuilder urls, TimeProvider time,
        BlockedSites blocked, CreateBudget budget, CodeSource codeSource, IUrlThreatCheck threats)
    {
        var caller = Caller.From(http);
        if (!caller.SignedIn)
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to shorten many links at once.");

        if (request is { Urls: not null, Items: not null })
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["items"] = ["Send either urls or items, not both."] });
        // Refused rather than ignored, so nobody ends up with unprotected links they believe are protected.
        if (request?.Password is not null || request?.Items?.Any(it => it?.Password is not null) == true)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["password"] = ["Bulk create can't protect links with a password. Make the links, then set a password on each one."]
            });

        // Both shapes become one list: a URL, an optional custom code and an optional expiry per link.
        var usingItems = request?.Items is not null;
        var rows = usingItems
            ? request!.Items!.Select(it => (Url: it?.Url, Code: it?.CustomCode?.Trim(), Expiry: it?.ExpiresAt?.UtcDateTime)).ToList()
            : request?.Urls?.Select(u => (Url: u, Code: (string?)null, Expiry: (DateTime?)null)).ToList();
        var listKey = usingItems ? "items" : "urls";
        if (rows is not { Count: > 0 })
            return Results.ValidationProblem(new Dictionary<string, string[]> { [listKey] = ["Add at least one URL."] });
        // A batch can never take more permits than the budget holds, so a lower configured limit lowers the batch size.
        var max = Math.Min(MaxBulkUrls, budget.PermitLimit);
        if (rows.Count > max)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [listKey] = [$"You can shorten at most {max} URLs at once."] });

        var now = time.GetUtcNow().UtcDateTime;
        var errors = new Dictionary<string, string[]>();
        var uris = new Uri[rows.Count];
        var expiries = new DateTime?[rows.Count];
        var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
        var requestExpiry = request!.ExpiresAt?.UtcDateTime;
        for (var i = 0; i < rows.Count; i++)
        {
            var urlKey = usingItems ? $"items[{i}].url" : $"urls[{i}]";
            if (LinkRules.UrlProblem(rows[i].Url, urls, blocked, out var uri) is { } urlProblem)
                errors[urlKey] = [urlProblem];
            else
                uris[i] = uri!;

            expiries[i] = rows[i].Expiry ?? requestExpiry;
            if (LinkRules.ExpiryProblem(expiries[i], now, anonymous: false) is { } itemExpiryProblem)
                errors[rows[i].Expiry is null ? "expiresAt" : $"items[{i}].expiresAt"] = [itemExpiryProblem];

            if (string.IsNullOrEmpty(rows[i].Code)) continue;
            if (!CodeGenerator.IsValidCustomCode(rows[i].Code!))
                errors[$"items[{i}].customCode"] = ["Code must be 3-32 characters of letters, digits, '-' or '_', and not a reserved word."];
            else if (!wanted.TryAdd(rows[i].Code!, i))
                errors[$"items[{i}].customCode"] = [$"Code '{rows[i].Code}' is used twice in this batch."];
        }
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        // Chosen codes must be free, deleted links included (they keep their codes). One query, before any budget is used.
        if (wanted.Count > 0)
        {
            var codes = wanted.Keys.ToList();
            var taken = await db.Links.IgnoreQueryFilters().Where(l => codes.Contains(l.Code))
                .Select(l => new { l.Code, l.DeletedAt }).ToListAsync();
            foreach (var t in taken)
                errors[$"items[{wanted[t.Code]}].customCode"] = [t.DeletedAt is null
                    ? $"Code '{t.Code}' is already taken."
                    : $"Code '{t.Code}' belonged to a deleted link and can't be reused."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);
        }

        if (!budget.TryAcquire(http, rows.Count, out var retryAfter))
            return CreateBudget.TooMany(http, retryAfter);

        // One lookup for the whole batch, only after the budget is taken. Flagged lines are reported like any other.
        var flagged = await threats.FindUnsafeAsync(uris.Select(u => u.AbsoluteUri).ToList(), http.RequestAborted);
        if (flagged.Count > 0)
        {
            for (var i = 0; i < uris.Length; i++)
                if (flagged.Contains(uris[i].AbsoluteUri))
                    errors[usingItems ? $"items[{i}].url" : $"urls[{i}]"] = [SafeBrowsingUrlThreatCheck.FlaggedMessage];
            return Results.ValidationProblem(errors);
        }

        var random = rows.Count - wanted.Count;
        var generated = random > 0 ? await NewCodesAsync(db, random, codeSource.Next) : [];
        if (generated.Count < random) return NoCodes();
        // A random code can land on a code someone chose in this batch; the chosen one wins, so draw again.
        if (generated.Any(wanted.ContainsKey)) return NoCodes();

        var next = 0;
        var links = uris.Select((uri, i) =>
            NewLink(uri, string.IsNullOrEmpty(rows[i].Code) ? generated[next++] : rows[i].Code!, now, expiries[i], caller)).ToList();
        db.Links.AddRange(links);
        try
        {
            // One SaveChanges is one transaction: either every link is stored or none is.
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request took one of the codes after it was checked. Nothing was stored, so a retry is safe.
            return NoCodes();
        }

        return Results.Json(new BulkCreateLinksResponse(links.Select(l => LinkResponse.From(l, urls, caller.AccountId)).ToList()),
            statusCode: StatusCodes.Status201Created);
    }

    /// <summary>
    /// Picks <paramref name="count"/> distinct random codes that no link uses, deleted links included (they keep their
    /// codes). Each round checks the whole set in one query and replaces only the taken ones. Returns fewer than
    /// <paramref name="count"/> codes if it gives up after <see cref="MaxCodeRounds"/> rounds.
    /// </summary>
    /// <param name="generate">Makes one candidate code; <see cref="CodeGenerator.Generate"/> unless a test supplies one.</param>
    public static async Task<List<string>> NewCodesAsync(AppDbContext db, int count, Func<string>? generate = null)
    {
        generate ??= () => CodeGenerator.Generate();
        var free = new List<string>(count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var allLinks = db.Links.IgnoreQueryFilters();
        for (var round = 0; round < MaxCodeRounds && free.Count < count; round++)
        {
            var candidates = new List<string>();
            // Repeats within the batch are dropped; a bounded number of tries keeps a broken generator from spinning.
            for (var tries = 0; candidates.Count < count - free.Count && tries < 4 * count; tries++)
            {
                var c = generate();
                if (seen.Add(c)) candidates.Add(c);
            }
            if (candidates.Count == 0) continue;
            var taken = await allLinks.Where(l => candidates.Contains(l.Code)).Select(l => l.Code).ToListAsync();
            free.AddRange(candidates.Except(taken, StringComparer.Ordinal));
        }
        return free;
    }

    /// <summary>A new link row, built the same way for single and bulk create.</summary>
    private static Link NewLink(Uri uri, string code, DateTime now, DateTime? expiresAt, Caller caller) => new()
    {
        Code = code,
        // LinkRules.UrlProblem gives a punycode host, and AbsoluteUri percent-encodes the rest, so this is ASCII. Kestrel
        // refuses to send a non-ASCII Location header, so such links would 500 on every visit.
        Url = uri.AbsoluteUri,
        CreatedAt = now,
        ExpiresAt = expiresAt,
        OwnerId = caller.AccountId,
        Anonymous = caller is Caller.Anonymous,
    };

    private static IResult NoCodes() =>
        Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Couldn't make short codes; try again.");

    private enum StatusFilter { All, Active, Expired }

    private enum LinkSort { Newest, Clicks, Expiring }

    /// <summary>
    /// Changes where a link goes, when it expires, how many times it can be used, its password and its tags. The code,
    /// clicks and stats stay. Who may do it follows the same rule as delete: the owner or the admin; anyone else gets
    /// 404. Only the owner may change the tags.
    /// </summary>
    private static async Task<IResult> UpdateLink(
        string code, UpdateLinkRequest? request, HttpContext http, AppDbContext db, ShortUrlBuilder urls, TimeProvider time,
        BlockedSites blocked, IUrlThreatCheck threats, RedirectCache cache)
    {
        if (Caller.From(http) is not { SignedIn: true } caller) return SignInRequired();
        if (request is null || (request.Url is null && request.ExpiresAt is null && !request.ClearExpiry
                                && request.MaxClicks is null && !request.ClearMaxClicks
                                && request.Password is null && !request.ClearPassword && request.Tags is null))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["body"] = ["Send a JSON body with a url, an expiresAt, clearExpiry: true, a maxClicks, clearMaxClicks: true, a password, clearPassword: true, or tags."]
            });

        var link = await db.Links.VisibleTo(caller).FirstOrDefaultAsync(l => l.Code == code);
        if (link is null) return Results.NotFound();

        var now = time.GetUtcNow().UtcDateTime;
        var errors = new Dictionary<string, string[]>();

        Uri? uri = null;
        if (request.Url is not null && LinkRules.UrlProblem(request.Url, urls, blocked, out uri) is { } urlProblem)
            errors["url"] = [urlProblem];

        var expiresAt = request.ExpiresAt?.UtcDateTime;
        if (request.ClearExpiry && expiresAt is not null)
            errors["expiresAt"] = ["Send either an expiresAt or clearExpiry, not both."];
        else if (request.ClearExpiry && link.Anonymous)
            errors["expiresAt"] = ["Links made without signing in always expire."];
        else if (LinkRules.ExpiryProblem(expiresAt, now, link.Anonymous) is { } expiryProblem)
            errors["expiresAt"] = [expiryProblem];

        if (request.ClearMaxClicks && request.MaxClicks is not null)
            errors["maxClicks"] = ["Send either a maxClicks or clearMaxClicks, not both."];
        else if (LinkRules.MaxClicksProblem(request.MaxClicks, link.Anonymous) is { } maxClicksProblem)
            errors["maxClicks"] = [maxClicksProblem];
        if (request.ClearPassword && request.Password is not null)
            errors["password"] = ["Send either a password or clearPassword, not both."];
        else if (request.Password is not null && LinkRules.PasswordProblem(request.Password, link.Anonymous) is { } passwordProblem)
            errors["password"] = [passwordProblem];

        string[]? tags = null;
        if (request.Tags is not null)
        {
            // The admin can fix any link's destination or expiry, but tags are the owner's own labels.
            if (link.OwnerId is null || link.OwnerId != caller.AccountId)
                errors["tags"] = ["Only the link's owner can change its tags."];
            else if (LinkRules.TagsProblem(request.Tags, out var normalized) is { } tagsProblem)
                errors["tags"] = [tagsProblem];
            else
                tags = normalized;
        }

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        // Only a changed destination is looked up, after the route's create budget has been taken.
        if (uri is not null && uri.AbsoluteUri != link.Url
            && (await threats.FindUnsafeAsync([uri.AbsoluteUri], http.RequestAborted)).Count > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = [SafeBrowsingUrlThreatCheck.FlaggedMessage] });

        if (uri is not null) link.Url = uri.AbsoluteUri;
        if (request.ClearExpiry) link.ExpiresAt = null;
        else if (expiresAt is not null) link.ExpiresAt = expiresAt;
        // A new limit keeps the uses already made (raise it to give more, lower it to stop the link sooner). Removing
        // the limit starts the count again, so a limit added later counts from zero.
        if (request.ClearMaxClicks)
        {
            link.MaxClicks = null;
            link.Uses = 0;
            // Written even when the loaded value was already 0, in case a visit used one since it was read.
            db.Entry(link).Property(l => l.Uses).IsModified = true;
        }
        else if (request.MaxClicks is not null) link.MaxClicks = request.MaxClicks;
        if (request.ClearPassword) link.PasswordHash = null;
        else if (request.Password is not null) link.PasswordHash = LinkPasswords.Hash(request.Password);
        if (tags is not null && !tags.SequenceEqual(link.Tags)) link.Tags = tags;
        // Only the changed columns are written, so clicks (and uses) counted meanwhile aren't lost.
        await db.SaveChangesAsync();
        cache.Remove(code);

        return Results.Ok(LinkResponse.From(link, urls, caller.AccountId));
    }

    private static IResult Taken(string code) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: $"Code '{code}' is already taken.");

    private static IResult TakenByDeleted(string code) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict,
            title: $"Code '{code}' belonged to a deleted link and can't be reused.");
}
