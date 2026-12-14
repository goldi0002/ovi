using Ovi.Api.Data;
using Ovi.Api.Infrastructure;

namespace Ovi.Api.Links;

/// <param name="Url">Absolute http or https URL to redirect to (max 2048 characters).</param>
/// <param name="CustomCode">Optional short code; one is generated if omitted.</param>
/// <param name="ExpiresAt">Optional time (with offset, e.g. 2030-01-01T00:00:00Z) after which the link stops redirecting.</param>
/// <param name="MaxClicks">Optional limit, 1 to 1,000,000, on how many times the link can be followed (1 for a one-time link); signed-in callers only.</param>
public record CreateLinkRequest(string Url, string? CustomCode = null, DateTimeOffset? ExpiresAt = null, int? MaxClicks = null);

/// <summary>Shortens many URLs at once, all or nothing. Each gets a random code.</summary>
/// <param name="Urls">1 to 25 absolute http or https URLs, each checked like a new link's. Repeats each get their own link.</param>
/// <param name="ExpiresAt">Optional time (with offset) set on every link; without it the links never expire.</param>
/// <param name="Items">Alternative to <paramref name="Urls"/> (send one or the other): 1 to 25 links, each with its own optional custom code and expiry.</param>
public record BulkCreateLinksRequest(List<string?>? Urls, DateTimeOffset? ExpiresAt = null, List<BulkLinkItem?>? Items = null);

/// <param name="Url">Absolute http or https URL, checked like a new link's.</param>
/// <param name="CustomCode">Optional code, checked like a single link's; one is generated if omitted.</param>
/// <param name="ExpiresAt">Optional expiry for this link; falls back to the request's <c>expiresAt</c>.</param>
public record BulkLinkItem(string? Url, string? CustomCode = null, DateTimeOffset? ExpiresAt = null);

/// <param name="Items">The new links, in the same order as the request's URLs.</param>
public record BulkCreateLinksResponse(IReadOnlyList<LinkResponse> Items);

/// <summary>
/// Changes to a link; leave a field out (or null) to keep it as it is. The code, clicks and stats never change.
/// </summary>
/// <param name="Url">New absolute http or https URL to redirect to, checked like a new link's.</param>
/// <param name="ExpiresAt">New expiry time (with offset). Must be in the future.</param>
/// <param name="ClearExpiry">True to remove the expiry so the link never expires; can't be combined with ExpiresAt.</param>
/// <param name="MaxClicks">New click limit, 1 to 1,000,000. Uses already made still count against it.</param>
/// <param name="ClearMaxClicks">True to remove the click limit (and reset its use count); can't be combined with MaxClicks.</param>
public record UpdateLinkRequest(
    string? Url = null, DateTimeOffset? ExpiresAt = null, bool ClearExpiry = false, int? MaxClicks = null, bool ClearMaxClicks = false);

/// <param name="MaxClicks">The click limit, or null when the link has none.</param>
/// <param name="UsesLeft">How many more times the link can be followed (0 once used up), or null when it has no limit.</param>
public record LinkResponse(
    string Code,
    string ShortUrl,
    string QrCodeUrl,
    string Url,
    int Clicks,
    DateTime CreatedAt,
    DateTime? LastClickedAt,
    DateTime? ExpiresAt,
    int? MaxClicks = null,
    int? UsesLeft = null)
{
    public static LinkResponse From(Link link, ShortUrlBuilder urls)
    {
        var shortUrl = urls.For(link.Code);
        return new(link.Code, shortUrl, $"{shortUrl}/qr", link.Url, link.Clicks, link.CreatedAt, link.LastClickedAt, link.ExpiresAt,
            link.MaxClicks, link.UsesLeft);
    }
}

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public record DailyClicks(DateOnly Date, int Clicks);

public record NamedCount(string Name, int Clicks);

/// <param name="TotalClicks">Every click since the link was created, including ones before detailed stats were recorded.</param>
/// <param name="Days">Length of the range, ending today (UTC).</param>
/// <param name="ClicksInRange">Clicks recorded within the range.</param>
/// <param name="Daily">One entry per day in the range, oldest first, including days with no clicks.</param>
/// <param name="Referrers">Top referring sites in the range; "Direct" means no referrer.</param>
public record LinkStatsResponse(
    string Code,
    int TotalClicks,
    int Days,
    int ClicksInRange,
    IReadOnlyList<DailyClicks> Daily,
    IReadOnlyList<NamedCount> Referrers,
    IReadOnlyList<NamedCount> Devices,
    IReadOnlyList<NamedCount> Browsers);
