using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Ovi.Api.Data;
using Ovi.Api.Infrastructure;
using Ovi.Api.Security;

namespace Ovi.Api.Links;

/// <summary>
/// The password form for protected links: <c>GET /{code}</c> shows it instead of redirecting, and <c>POST /{code}</c>
/// checks the password and redirects. The form is plain server-rendered HTML with no script, so it works under the CSP,
/// without JavaScript and without the web UI. See docs/decisions/0005-password-protected-links.md.
/// </summary>
public static class LinkPasswordPage
{
    /// <summary>The form field that carries the password.</summary>
    public const string PasswordField = "password";

    /// <summary>The form field that carries the referring site the visitor came from, so stats don't count Ovi itself.</summary>
    public const string FromField = "from";

    public const string StylesheetPath = "/link-password.css";

    public static void MapLinkPasswordEndpoints(this IEndpointRouteBuilder app)
    {
        // A plain form post: no session cookie is read and no account acts, so it is not part of the JSON API and its
        // X-Ovi-Request rule (see the decision record for why that is safe). Guesses are limited by LinkPasswordThrottle
        // on top of the usual per-client redirect limit. Cross-site browser posts are refused (IsCrossSite).
        app.MapPost("/" + LinkEndpoints.CodeRoute, Unlock)
            .WithTags("Public")
            .RequireRateLimiting(RateLimits.Redirect)
            .Produces(StatusCodes.Status303SeeOther)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status410Gone)
            .Produces(StatusCodes.Status429TooManyRequests)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        // Codes never contain a dot, so this can't shadow a short link.
        app.MapGet(StylesheetPath, (HttpContext ctx) =>
        {
            ctx.Response.Headers[HeaderNames.CacheControl] = "public, max-age=86400";
            return Results.Text(Stylesheet, "text/css; charset=utf-8");
        }).ExcludeFromDescription();
    }

    /// <summary>What <c>GET /{code}</c> answers for a protected link: the form for a browser, a 401 problem otherwise.</summary>
    public static IResult Prompt(HttpContext ctx, string code) =>
        Respond(ctx, code, ClientInfo.ParseReferrer(ctx.Request.Headers.Referer), message: null,
            StatusCodes.Status401Unauthorized, "This link is protected by a password.");

    private static async Task<IResult> Unlock(string code, HttpRequest request, AppDbContext db, TimeProvider time, BlockedSites blocked,
        ClickRecorder recorder, LinkPasswordThrottle throttle, ShortUrlBuilder urls, ILogger<Link> log)
    {
        var http = request.HttpContext;
        // The form is only ever posted from Ovi's own page, so a browser post from another site is refused: it could
        // spend a visitor's budget (locking them out) or count a click with a made-up referrer.
        if (IsCrossSite(request, urls))
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Open the short link and enter the password there.");
        if (!request.HasFormContentType) return NoForm();
        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(http.RequestAborted);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // A broken multipart body, no boundary, or too many fields: the client's mistake, not a 500.
            return NoForm();
        }
        var password = form[PasswordField].ToString();
        // The site the visitor came from, as the form carried it over. Only a host survives ParseReferrer.
        var from = form[FromField].ToString() is { Length: > 0 and <= ClientInfo.MaxReferrerLength } f
            ? ClientInfo.ParseReferrer("https://" + f)
            : null;

        // Always the database, never the redirect cache: the password and the link's state are checked fresh.
        var now = time.GetUtcNow().UtcDateTime;
        var link = await db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code);
        if (link is null) return DeadLinkPage.Respond(http, DeadLinkState.NotFound, Results.NotFound());
        if (link.IsExpired(now)) return DeadLinkPage.Respond(http, DeadLinkState.Expired, LinkEndpoints.Expired());
        if (await LinkEndpoints.UnavailableAsync(db, link, blocked))
            return DeadLinkPage.Respond(http, DeadLinkState.Disabled, LinkEndpoints.Disabled());
        // Used up: say so before taking a try (ClickLimit.GateAsync below is the check that counts).
        if (link.IsUsedUp) return DeadLinkPage.Respond(http, DeadLinkState.Expired, ClickLimit.UsedUp());

        if (link.PasswordHash is { } hash)
        {
            // The try is counted before the password is checked, atomically, so parallel requests can't slip past the
            // limit, and a locked-out guesser learns nothing, not even from a right guess.
            var client = ClientKey.For(http.Connection.RemoteIpAddress);
            var attempt = throttle.TryBeginAttempt(client, link.Id);
            if (attempt == LinkPasswordThrottle.Attempt.Refused)
            {
                http.Response.Headers.RetryAfter = throttle.SecondsUntilReset().ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Respond(http, link.Code, from, "Too many tries. Wait a minute, then try again.",
                    StatusCodes.Status429TooManyRequests, "Too many password tries; try again in a minute.");
            }
            // PBKDF2 is slow on purpose: only so many checks run at once, and the rest are turned away rather than queued.
            if (!throttle.TryEnterCheck())
            {
                throttle.NotChecked(client, link.Id, attempt);
                http.Response.Headers.RetryAfter = "1";
                return Respond(http, link.Code, from, "Ovi is busy. Try again in a moment.",
                    StatusCodes.Status503ServiceUnavailable, "Busy checking passwords; try again in a moment.");
            }
            bool right;
            try { right = LinkPasswords.Matches(hash, password); }
            finally { throttle.ExitCheck(); }
            if (!right)
            {
                throttle.Failed(client, link.Id);
                return Respond(http, link.Code, from, "That password isn't right. Check it and try again.",
                    StatusCodes.Status401Unauthorized, "Wrong password.");
            }
            throttle.Succeeded(link.Id, attempt);
        }
        // (A link whose password was removed meanwhile simply opens.)

        // A click-limited link uses one use here, only once the password is right, exactly as GET /{code} does for an
        // open link: bots and prefetches get 403 and use nothing, a used-up link gets 410, and the 303 is never cached.
        var (device, _) = ClientInfo.ParseUserAgent(request.Headers.UserAgent);
        if (link.MaxClicks is not null && await ClickLimit.GateAsync(http, db, link, device, log) is { } refused)
            return refused;

        await LinkEndpoints.RecordClickAsync(db, recorder, request, link, now, from, log);
        // 303, so the browser follows with a GET. Nothing is remembered: every visit needs the password again.
        http.Response.Headers[HeaderNames.CacheControl] = "no-store";
        http.Response.Headers.Location = LinkRules.RedirectTarget(link.Url);
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }

    private static IResult NoForm() =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Send the password as a form field named \"{PasswordField}\".");

    /// <summary>
    /// True for a browser post that didn't come from Ovi's own page: <c>Sec-Fetch-Site</c> other than <c>same-origin</c>, or
    /// an <c>Origin</c> whose host is neither this request's host nor the configured public address. Clients that send
    /// neither header (curl, scripts) aren't browsers acting for someone else, so they pass. Only the host is compared,
    /// since behind a proxy the request's scheme may not be the one the browser used.
    /// </summary>
    private static bool IsCrossSite(HttpRequest request, ShortUrlBuilder urls)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var site) &&
            !string.Equals(site.ToString(), "same-origin", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!request.Headers.TryGetValue(HeaderNames.Origin, out var origin)) return false;
        if (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var from)) return true; // "null" and anything odd
        return !string.Equals(from.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(from.Host, urls.ConfiguredBaseUrl?.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The form (for a browser) or a problem response (for anything else), never cached or indexed.</summary>
    private static IResult Respond(HttpContext ctx, string code, string? from, string? message, int status, string problemTitle)
    {
        var headers = ctx.Response.Headers;
        headers.Append(HeaderNames.Vary, "Accept");
        headers[HeaderNames.CacheControl] = "no-store";
        headers["X-Robots-Tag"] = "noindex, nofollow";
        if (!DeadLinkPage.WantsHtml(ctx.Request))
            return Results.Problem(statusCode: status, title: problemTitle);

        // No script at all. form-action is left out on purpose: browsers apply it to the redirect after the post, and
        // the destination can be any site. The page has no scripts and reflects nothing unencoded, so it adds little here.
        headers[HeaderNames.ContentSecurityPolicy] =
            "default-src 'none'; style-src 'self'; frame-ancestors 'none'; base-uri 'none'";
        return Results.Text(Html(code, from, message), "text/html; charset=utf-8", System.Text.Encoding.UTF8, status);
    }

    /// <summary>The page. Every value from the request or the database is HTML-encoded.</summary>
    public static string Html(string code, string? from, string? message)
    {
        var action = WebUtility.HtmlEncode("/" + code);
        var error = message is null
            ? ""
            : $"""<p class="error" id="password-error" role="alert">{WebUtility.HtmlEncode(message)}</p>""";
        var described = message is null ? "" : """ aria-invalid="true" aria-describedby="password-error" """;
        var fromInput = from is null
            ? ""
            : $"""<input type="hidden" name="{FromField}" value="{WebUtility.HtmlEncode(from)}">""";
        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex, nofollow">
            <meta name="color-scheme" content="light dark">
            <title>Password needed · Ovi</title>
            <link rel="stylesheet" href="{StylesheetPath}">
            </head>
            <body>
            <main>
            <h1>This link is protected</h1>
            <p>Enter the password you were given to open it.</p>
            <form method="post" action="{action}">
            <label for="password">Password</label>
            <input id="password" name="{PasswordField}" type="password" required autofocus autocomplete="off" maxlength="{LinkRules.MaxPasswordLength}"{described}>
            {error}
            {fromInput}
            <button type="submit">Open link</button>
            </form>
            </main>
            </body>
            </html>
            """;
    }

    /// <summary>
    /// The page's styles: the web UI's cobalt hero with a card on it. The colours are the tokens of web/src/styles.css, written
    /// with light-dark() so the page follows the visitor's light or dark setting. The font is the system's, since this page's
    /// CSP allows nothing but this stylesheet.
    /// </summary>
    private const string Stylesheet = """
        :root { color-scheme: light dark; font-family: system-ui, -apple-system, "Segoe UI", sans-serif;
                --hero: light-dark(#1739f2, #1a34c4); --surface: light-dark(#ffffff, #10162f); --field: light-dark(#ffffff, #0c1229);
                --ink: light-dark(#0b1033, #eef1ff); --muted: light-dark(#535c80, #a3add2); --edge: light-dark(#7d86a8, #6673a8);
                --accent: light-dark(#1739f2, #4260ff); --accent-hover: light-dark(#0f2dd0, #3752ee); --focus: light-dark(#1739f2, #9db0ff);
                --danger: light-dark(#b81d38, #ff8494); --danger-soft: light-dark(#fdeff2, #371a33); }
        * { box-sizing: border-box; }
        body { margin: 0; min-height: 100vh; min-height: 100dvh; padding: 1rem; display: grid; place-items: center; background: var(--hero); color: var(--ink); }
        main { width: min(26rem, 100%); padding: clamp(1.5rem, 6vw, 2.25rem); background: var(--surface); border-radius: 22px;
               box-shadow: 0 24px 56px -12px rgb(2 6 40 / 45%); }
        h1 { font-size: 1.625rem; line-height: 1.15; letter-spacing: -0.025em; margin: 0 0 0.5rem; }
        p { margin: 0 0 1.5rem; line-height: 1.5; color: var(--muted); }
        form { display: grid; gap: 0.5rem; }
        label { font-size: 0.875rem; font-weight: 600; }
        input { font: inherit; width: 100%; min-width: 0; height: 3rem; padding: 0 1.25rem; border: 1px solid var(--edge); border-radius: 999px; background: var(--field); color: var(--ink); }
        input[aria-invalid] { border-color: var(--danger); }
        .error { margin: 0; padding: 0.625rem 1rem; border-radius: 16px; background: var(--danger-soft); color: var(--danger); font-size: 0.875rem; font-weight: 600; }
        button { font: inherit; font-weight: 600; margin-top: 0.5rem; height: 3rem; border: 1px solid transparent; border-radius: 999px;
                 background: var(--accent); color: #ffffff; cursor: pointer; }
        button:hover { background: var(--accent-hover); }
        :focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
        """;
}
