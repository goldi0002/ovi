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
        // on top of the usual per-client redirect limit.
        app.MapPost("/" + LinkEndpoints.CodeRoute, Unlock)
            .WithTags("Public")
            .RequireRateLimiting(RateLimits.Redirect)
            .Produces(StatusCodes.Status303SeeOther)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status410Gone)
            .Produces(StatusCodes.Status429TooManyRequests);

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
        ClickRecorder recorder, LinkPasswordThrottle throttle, ILogger<Link> log)
    {
        var http = request.HttpContext;
        if (!request.HasFormContentType)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"Send the password as a form field named \"{PasswordField}\".");
        var form = await request.ReadFormAsync(http.RequestAborted);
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

        if (link.PasswordHash is { } hash)
        {
            // Checked before the password, so a locked-out guesser learns nothing, not even from a right guess.
            var client = ClientKey.For(http.Connection.RemoteIpAddress);
            if (throttle.TooManyFailures(client, link.Id))
            {
                http.Response.Headers.RetryAfter = throttle.SecondsUntilReset().ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Respond(http, link.Code, from, "Too many wrong passwords. Wait a minute, then try again.",
                    StatusCodes.Status429TooManyRequests, "Too many wrong passwords; try again in a minute.");
            }
            if (!LinkPasswords.Matches(hash, password))
            {
                throttle.RecordFailure(client, link.Id);
                return Respond(http, link.Code, from, "That password isn't right. Check it and try again.",
                    StatusCodes.Status401Unauthorized, "Wrong password.");
            }
        }
        // (A link whose password was removed meanwhile simply opens.)

        await LinkEndpoints.RecordClickAsync(db, recorder, request, link, now, from, log);
        // 303, so the browser follows with a GET. Nothing is remembered: every visit needs the password again.
        http.Response.Headers[HeaderNames.CacheControl] = "no-store";
        http.Response.Headers.Location = LinkRules.RedirectTarget(link.Url);
        return Results.StatusCode(StatusCodes.Status303SeeOther);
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
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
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
    /// The page's styles. System colours only (Canvas, Field, AccentColor and friends) with color-scheme, so the page
    /// follows the visitor's light or dark setting without hard-coded colours.
    /// </summary>
    private const string Stylesheet = """
        :root { color-scheme: light dark; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; }
        body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: Canvas; color: CanvasText; }
        main { box-sizing: border-box; width: min(24rem, 100% - 2rem); padding: 1.5rem; border: 1px solid GrayText; border-radius: 12px; }
        h1 { font-size: 1.25rem; margin: 0 0 0.5rem; }
        p { margin: 0 0 1rem; line-height: 1.5; }
        form { display: grid; gap: 0.5rem; }
        label { font-weight: 600; }
        input { font: inherit; padding: 0.5rem 0.625rem; border: 1px solid GrayText; border-radius: 8px; background: Field; color: FieldText; }
        .error { margin: 0; font-weight: 600; }
        button { font: inherit; font-weight: 600; margin-top: 0.5rem; padding: 0.6rem 1rem; border: 1px solid ButtonBorder; border-radius: 8px;
                 background: ButtonFace; color: ButtonText; background: AccentColor; color: AccentColorText; cursor: pointer; }
        :focus-visible { outline: 2px solid Highlight; outline-offset: 2px; }
        """;
}
