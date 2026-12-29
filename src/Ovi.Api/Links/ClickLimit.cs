using Microsoft.EntityFrameworkCore;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;

namespace Ovi.Api.Links;

/// <summary>
/// One-time and click-limited links (<see cref="Link.MaxClicks"/>). The redirect calls <see cref="GateAsync"/> for a
/// link with a limit, and only redirects when it returns null.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Every redirect to a person uses one, whether or not it is recorded as a click: repeats within the dedupe window
/// and visits past the click-recording caps still reveal the destination, so they still count.</item>
/// <item>Bots and link previews (Slack, iMessage, WhatsApp, curl and the like, as <see cref="ClientInfo"/> tells them
/// apart, and anything that asks with HEAD) are refused with 403 and use nothing. If they were redirected, a chat app unfurling a one-time link would
/// use it up before the recipient clicked; if they were redirected for free, anyone could skip the limit by sending a
/// bot's User-Agent.</item>
/// <item>Browser prefetches and prerenders (<c>Sec-Purpose</c> or <c>Purpose</c> saying prefetch) are refused the
/// same way: the person hasn't opened the link yet, and the browser loads it for real when they do.</item>
/// <item>The redirect is sent with <c>Cache-Control: no-store</c>, so no browser or proxy cache can replay it.</item>
/// <item>Email security scanners (Safe Links, Proofpoint, Mimecast) open links with ordinary browser User-Agents, so
/// they do use one; a one-time link sent by email may be used up before the recipient opens it.</item>
/// <item>Each use is always taken against the database (<see cref="TryUseAsync"/>), never decided from the redirect
/// cache, and fails closed: if the database can't be reached the visitor gets 503 rather than a redirect that might go
/// past the limit. The redirect also refuses a link early when its possibly cached copy is already used up; a stale
/// entry can only refuse early (a 410 shortly after the limit was raised elsewhere), never let a visit past the limit.</item>
/// </list>
/// </remarks>
public static class ClickLimit
{
    /// <summary>
    /// Uses one of the link's clicks, or says why the visitor can't have one. Returns null when the redirect may go
    /// ahead. The use is taken in a single conditional UPDATE, so concurrent requests can never take more than the limit.
    /// </summary>
    public static async Task<IResult?> GateAsync(HttpContext http, AppDbContext db, Link link, string device, ILogger log)
    {
        if (device == ClientInfo.BotDevice) return NotForBots();
        if (IsSpeculative(http.Request)) return NotForPrefetch();

        int taken;
        try
        {
            taken = await TryUseAsync(db, link.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Couldn't check the click limit on {Code}", link.Code);
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Couldn't open this link right now; try again.");
        }
        if (taken == 0) return DeadLinkPage.Respond(http, DeadLinkState.Expired, UsedUp());
        http.Response.Headers.CacheControl = "no-store";
        return null;
    }

    /// <summary>A prefetch or prerender the browser made on its own (Sec-Purpose: prefetch / prefetch;prerender, or the older Purpose: prefetch).</summary>
    public static bool IsSpeculative(HttpRequest request) =>
        request.Headers["Sec-Purpose"].Any(v => v?.Contains("prefetch", StringComparison.OrdinalIgnoreCase) == true) ||
        request.Headers["Purpose"].Any(v => v?.Contains("prefetch", StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>
    /// <c>UPDATE "Links" SET "Uses" = "Uses" + 1 WHERE "Id" = @id AND "MaxClicks" IS NOT NULL AND "Uses" &lt; "MaxClicks"</c>
    /// (deleted links are skipped by the query filter). Returns 1 when a use was taken, 0 when none was left.
    /// </summary>
    public static Task<int> TryUseAsync(AppDbContext db, int linkId) =>
        db.Links.Where(l => l.Id == linkId && l.MaxClicks != null && l.Uses < l.MaxClicks)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Uses, l => l.Uses + 1));

    /// <summary>The 410 for a link whose uses are all gone: the same status and page as an expired link.</summary>
    public static IResult UsedUp() =>
        Results.Problem(statusCode: StatusCodes.Status410Gone, title: "This link has reached its click limit.");

    private static IResult NotForPrefetch() =>
        Results.Problem(statusCode: StatusCodes.Status403Forbidden,
            title: "This link can only be opened a limited number of times, so it isn't prefetched.");

    private static IResult NotForBots() =>
        Results.Problem(statusCode: StatusCodes.Status403Forbidden,
            title: "This link can only be opened a limited number of times, so it isn't opened for bots or link previews.");
}
