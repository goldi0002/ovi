using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Text;
using Ovi.Api.Accounts;
using Ovi.Api.Data;

namespace Ovi.Api.Security;

/// <summary>Who is making an API request: an admin, a signed-in user (session cookie), or nobody.</summary>
public abstract record Caller
{
    /// <summary>The API key (<paramref name="UserId"/> null) or a signed-in user on the admin list.</summary>
    public sealed record Admin(int? UserId) : Caller;
    /// <param name="ViaApiKey">True when a personal API key was sent. Such a caller is never an admin, needs no CSRF header and can't manage keys.</param>
    public sealed record User(int Id, bool ViaApiKey = false) : Caller;
    public sealed record Anonymous : Caller;

    private const string ItemKey = "ovi.caller";

    /// <summary>The caller worked out by <see cref="CallerFilter"/> for this request.</summary>
    public static Caller From(HttpContext ctx) =>
        ctx.Items[ItemKey] as Caller ?? throw new InvalidOperationException("CallerFilter didn't run for this endpoint.");

    internal static void Set(HttpContext ctx, Caller caller) => ctx.Items[ItemKey] = caller;

    public bool SignedIn => this is Admin or User;

    /// <summary>A signed-in browser session (not an API key of any kind). Only a session may manage personal keys.</summary>
    public bool IsSession => this is User { ViaApiKey: false } or Admin { UserId: not null };

    /// <summary>The account behind the request, if it came with a session cookie.</summary>
    public int? AccountId => this switch { User u => u.Id, Admin a => a.UserId, _ => null };
}

public static class CallerQueries
{
    /// <summary>The links this caller may see: all for the admin, their own for a user, none when anonymous.</summary>
    public static IQueryable<Link> VisibleTo(this IQueryable<Link> links, Caller caller) => caller switch
    {
        Caller.Admin => links,
        Caller.User u => links.Where(l => l.OwnerId == u.Id),
        _ => links.Where(_ => false),
    };
}

/// <summary>Endpoint metadata marking routes that accept the admin API key (used for OpenAPI docs).</summary>
public sealed class AcceptsApiKey;

/// <summary>
/// Works out the <see cref="Caller"/>. A request that sends <c>X-Api-Key</c> must send the right one (no fallback to the
/// cookie). Requests that change data with a session cookie must carry <c>X-Ovi-Request</c>: other sites can't add that
/// header without a CORS preflight, which Ovi never allows, so a cross-site form or fetch can't act as the user.
/// </summary>
public class CallerFilter(IConfiguration config, ApiKeyThrottle apiKeyThrottle) : IEndpointFilter
{
    public const string ApiKeyHeader = "X-Api-Key";
    public const string CsrfHeader = "X-Ovi-Request";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var (caller, problem) = await ResolveAsync(http, config, apiKeyThrottle);
        if (problem is not null) return problem;

        // Cookies are sent by the browser automatically, so cookie-based changes need proof they came from Ovi's UI.
        // A personal key is sent on purpose in a header, which a cross-site request can't add, so it needs no CSRF header.
        if (caller!.AccountId is not null && caller is not Caller.User { ViaApiKey: true } && !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) &&
            !http.Request.Headers.ContainsKey(CsrfHeader))
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: $"Missing the {CsrfHeader} header.");

        Caller.Set(http, caller);
        return await next(context);
    }

    /// <summary>
    /// Works out the caller. A session is checked against the database on every request, so a suspended or deleted
    /// account, or an email taken off the admin list, loses access immediately rather than when the cookie expires.
    /// </summary>
    public static async Task<(Caller? Caller, IResult? Problem)> ResolveAsync(
        HttpContext http, IConfiguration config, ApiKeyThrottle apiKeyThrottle)
    {
        if (http.Request.Headers.TryGetValue(ApiKeyHeader, out var provided))
        {
            // Wrong keys are counted per client, so a short or human-chosen key can't be guessed online.
            var client = ClientKey.For(http.Connection.RemoteIpAddress);
            if (apiKeyThrottle.TooManyFailures(client))
                return (null, Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many wrong API keys; try again in a minute."));

            var expected = config["Auth:ApiKey"];
            if (!string.IsNullOrEmpty(expected) && KeysMatch(expected, provided.ToString()))
                return (new Caller.Admin(null), null);

            // A personal key belongs to an account: that account must still exist and not be suspended.
            if (PersonalApiKeys.LooksLikeKey(provided.ToString()))
            {
                var hash = PersonalApiKeys.Hash(provided.ToString());
                var keyDb = http.RequestServices.GetRequiredService<AppDbContext>();
                var found = await keyDb.ApiKeys.AsNoTracking().Where(k => k.KeyHash == hash)
                    .Join(keyDb.Users, k => k.UserId, u => u.Id, (k, u) => new { k.Id, k.KeyHash, k.LastUsedAt, UserId = u.Id, u.BlockedAt })
                    .FirstOrDefaultAsync();
                if (found is not null && PersonalApiKeys.HashesMatch(found.KeyHash, hash))
                {
                    if (found.BlockedAt is not null)
                        return (null, Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "This account is suspended."));

                    // "Last used" only needs to be roughly right, so it is written at most once an hour per key.
                    var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
                    if (found.LastUsedAt is null || now - found.LastUsedAt > TimeSpan.FromHours(1))
                        await keyDb.ApiKeys.Where(k => k.Id == found.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now));
                    return (new Caller.User(found.UserId, ViaApiKey: true), null);
                }
            }

            apiKeyThrottle.RecordFailure(client);
            return (null, Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Missing or invalid API key."));
        }

        if (UserSignIn.UserId(http.User) is not { } id) return (new Caller.Anonymous(), null);

        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var account = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new { u.Email, u.EmailVerified, u.BlockedAt, u.SecurityStamp }).FirstOrDefaultAsync();
        if (account is null)
        {
            // The account was deleted: end the session and carry on as a visitor.
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return (new Caller.Anonymous(), null);
        }
        if (account.BlockedAt is not null)
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return (null, Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "This account is suspended."));
        }
        if (!string.Equals(account.SecurityStamp, UserSignIn.SecurityStamp(http.User), StringComparison.Ordinal))
        {
            // Logging out bumps the stamp, so a cookie copied before it is no longer a session.
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return (new Caller.Anonymous(), null);
        }
        return (AdminAccess.IsAdmin(account.Email, account.EmailVerified, config) ? new Caller.Admin(id) : new Caller.User(id), null);
    }

    // Hash first so the comparison is constant-time regardless of key length.
    private static bool KeysMatch(string expected, string provided) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(provided)));
}

/// <summary>Endpoint metadata: the route is for admins only. Added together with <see cref="AdminOnlyFilter"/>.</summary>
public sealed class RequiresAdmin;

/// <summary>Lets only admins through: 401 for visitors, 403 for signed-in users. Runs after <see cref="CallerFilter"/>.</summary>
public sealed class AdminOnlyFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        Caller.From(context.HttpContext) switch
        {
            Caller.Admin => await next(context),
            Caller.User => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Admins only."),
            _ => Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in as an admin."),
        };
}

public static class AdminEndpointExtensions
{
    /// <summary>Works out the caller, then refuses everyone but admins. Use on every admin route group.</summary>
    public static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter<TBuilder, CallerFilter>().AddEndpointFilter<TBuilder, AdminOnlyFilter>().WithMetadata(new RequiresAdmin());
}
