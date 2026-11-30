using Microsoft.EntityFrameworkCore;
using Ovi.Api.Data;
using Ovi.Api.Security;

namespace Ovi.Api.Accounts;

/// <param name="Name">What you call the key (1 to 64 characters).</param>
public record CreateApiKeyRequest(string? Name);

public record ApiKeyResponse(int Id, string Name, string Prefix, DateTime CreatedAt, DateTime? LastUsedAt);

/// <param name="Key">The whole key. It is shown this once and can't be looked up again.</param>
public record CreatedApiKeyResponse(ApiKeyResponse Info, string Key);

/// <summary>Personal API keys: made, listed and revoked from a signed-in session, and used in the X-Api-Key header.</summary>
public static class ApiKeyEndpoints
{
    public static void MapApiKeyEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/keys").WithTags("API keys").AddEndpointFilter<CallerFilter>();

        api.MapGet("/", async (HttpContext http, AppDbContext db) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var id = Caller.From(http).AccountId!.Value;
            var keys = await db.ApiKeys.AsNoTracking().Where(k => k.UserId == id).OrderByDescending(k => k.CreatedAt).ThenByDescending(k => k.Id)
                .Select(k => new ApiKeyResponse(k.Id, k.Name, k.Prefix, k.CreatedAt, k.LastUsedAt)).ToListAsync();
            return Results.Ok(keys);
        })
        .RequireRateLimiting(RateLimits.Read)
        .Produces<List<ApiKeyResponse>>();

        api.MapPost("/", async (CreateApiKeyRequest request, HttpContext http, AppDbContext db, TimeProvider time) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var id = Caller.From(http).AccountId!.Value;

            var name = request.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > ApiKey.MaxNameLength || name.Any(IsHidden))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["name"] = [$"Give the key a name of 1 to {ApiKey.MaxNameLength} characters."],
                });
            if (await db.ApiKeys.CountAsync(k => k.UserId == id) >= PersonalApiKeys.MaxPerUser) return TooMany();

            var key = PersonalApiKeys.NewKey();
            var row = new ApiKey
            {
                UserId = id, Name = name, KeyHash = PersonalApiKeys.Hash(key), Prefix = PersonalApiKeys.PrefixOf(key),
                CreatedAt = time.GetUtcNow().UtcDateTime,
            };
            db.ApiKeys.Add(row);
            await db.SaveChangesAsync();

            // Two requests at once can both pass the check above, so count again: the limit is exact, and a loser is simply refused.
            if (await db.ApiKeys.CountAsync(k => k.UserId == id) > PersonalApiKeys.MaxPerUser)
            {
                db.ApiKeys.Remove(row);
                await db.SaveChangesAsync();
                return TooMany();
            }
            return Results.Created($"/api/keys/{row.Id}",
                new CreatedApiKeyResponse(new ApiKeyResponse(row.Id, row.Name, row.Prefix, row.CreatedAt, null), key));
        })
        // Making keys is rare, so it shares the sign-in budget per client address.
        .RequireRateLimiting(RateLimits.Auth)
        .Produces<CreatedApiKeyResponse>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .Produces(StatusCodes.Status409Conflict);

        // Revoking takes effect on the very next request, because every key request looks the key up.
        api.MapDelete("/{id:int}", async (int id, HttpContext http, AppDbContext db) =>
        {
            if (Refuse(http) is { } refusal) return refusal;
            var owner = Caller.From(http).AccountId!.Value;
            return await db.ApiKeys.Where(k => k.Id == id && k.UserId == owner).ExecuteDeleteAsync() > 0
                ? Results.NoContent()
                : Results.NotFound();
        })
        .RequireRateLimiting(RateLimits.Auth)
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound);
    }

    /// <summary>Keys are managed from a signed-in session only: a key can't make or revoke keys, and the admin API key has no account.</summary>
    private static IResult? Refuse(HttpContext http) => Caller.From(http) switch
    {
        { IsSession: true } => null,
        Caller.Anonymous => Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to manage API keys."),
        _ => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Manage API keys from a signed-in browser session, not with an API key."),
    };

    /// <summary>Control characters and invisible formatting characters (such as right-to-left overrides) have no place in a name.</summary>
    private static bool IsHidden(char c) =>
        char.IsControl(c) || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    private static IResult TooMany() =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: $"You can have up to {PersonalApiKeys.MaxPerUser} API keys. Revoke one first.");
}
