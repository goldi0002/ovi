using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ovi.Api.Data;
using Ovi.Api.Links;

namespace Ovi.Api.Accounts;

/// <summary>Turns a Google or GitHub identity into an Ovi account and the claims kept in the session cookie.</summary>
public static class UserSignIn
{
    public const string UserIdClaim = "ovi:uid";
    public const string SecurityStampClaim = "ovi:stamp";
    public const int MaxNameLength = 100;

    /// <summary>A fresh value for <see cref="User.SecurityStamp"/>.</summary>
    public static string NewStamp() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// Finds the account this provider identity opens, creating it on first sign-in, and refreshes its name and email.
    /// Identities whose provider confirmed the same email open the same account; accounts made before that was so are merged
    /// into the oldest one here. An unconfirmed email never joins anything: anyone could claim it.
    /// </summary>
    public static async Task<User> UpsertAsync(
        AppDbContext db, TimeProvider time, string provider, string providerKey, string? name, string? email, bool emailVerified,
        RedirectCache? cache = null, ILogger? log = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var displayName = Clean(name) ?? Clean(email?.Split('@')[0]) ?? "Ovi user";
        email = email?.Trim() is { Length: > 0 and <= 320 } e ? e : null;
        emailVerified = emailVerified && email is not null;
        var emailKey = email?.ToLowerInvariant();

        for (var attempt = 0; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            // Two sign-ins with the same email take turns, so they can't both decide to make an account.
            if (emailVerified) await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({emailKey}, 0))");

            var login = await db.UserLogins.FirstOrDefaultAsync(l => l.Provider == provider && l.ProviderKey == providerKey);
            // An account made by the previous version while this one was being deployed has no login row yet.
            var own = login?.UserId ?? await db.Users.Where(u => u.Provider == provider && u.ProviderKey == providerKey)
                .OrderBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync();
            var ids = emailVerified
                ? await db.UserLogins.Where(l => l.EmailVerified && l.Email == emailKey).Select(l => l.UserId).Distinct().ToListAsync()
                : [];
            if (own is { } mine && !ids.Contains(mine)) ids.Add(mine);

            // Lock the accounts first. A request making a link or a key for one of them needs a share lock on its row, so it
            // waits and then fails, instead of leaving something behind that belongs to nobody.
            var locked = ids.ToArray();
            await db.Database.ExecuteSqlAsync($"SELECT \"Id\" FROM \"Users\" WHERE \"Id\" = ANY({locked}) ORDER BY \"Id\" FOR UPDATE");
            var accounts = await db.Users.Where(u => locked.Contains(u.Id)).OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).ToListAsync();
            if (own is not null && accounts.All(u => u.Id != own) && attempt < 3)
            {
                // Deleted or merged by another request while this one waited for the lock: look again.
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                continue;
            }

            var merged = accounts.Count > 1 && await MergeAsync(db, accounts, log);
            var user = accounts.FirstOrDefault(u => u.Id == own) ?? accounts.FirstOrDefault();
            if (user is null)
            {
                user = new User { Provider = provider, ProviderKey = providerKey, Name = displayName, CreatedAt = now };
                db.Users.Add(user);
            }
            user.Provider = provider;
            user.ProviderKey = providerKey;
            user.Name = displayName;
            user.LastLoginAt = now;
            // A provider that confirms no email this time doesn't take away one that another sign-in of the account confirmed.
            if (emailVerified || !await db.UserLogins.AnyAsync(l =>
                    l.UserId == user.Id && l.EmailVerified && !(l.Provider == provider && l.ProviderKey == providerKey)))
            {
                user.Email = email;
                user.EmailVerified = emailVerified;
            }

            try
            {
                await db.SaveChangesAsync(); // gives a new account its id
                if (login is null) db.UserLogins.Add(login = new UserLogin { Provider = provider, ProviderKey = providerKey });
                login.UserId = user.Id;
                login.Email = emailKey;
                login.EmailVerified = emailVerified;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                // Redirects remember whose link it is and whether that account is suspended.
                if (merged) cache?.Clear();
                return user;
            }
            catch (DbUpdateException ex) when (attempt < 3 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // The same person signed in twice at once and the other request created the row; load it instead.
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Merges accounts of one person, oldest first, into the oldest: links (deleted ones too), API keys, the link-in-bio page and
    /// the sign-ins move, then the emptied account goes. An account has room for one link-in-bio page, so a second account with
    /// a page of its own is left alone rather than losing it. Leaves the surviving accounts in the list. If any of them was
    /// suspended, all that survive are: signing in another way must not lift a suspension.
    /// </summary>
    private static async Task<bool> MergeAsync(AppDbContext db, List<User> accounts, ILogger? log)
    {
        var blockedAt = accounts.Min(u => u.BlockedAt);
        var target = accounts[0];
        var targetHasPage = await db.BioPages.AnyAsync(b => b.UserId == target.Id);
        foreach (var other in accounts.Skip(1).ToList())
        {
            var hasPage = await db.BioPages.AnyAsync(b => b.UserId == other.Id);
            if (hasPage && targetHasPage) continue;
            targetHasPage |= hasPage;

            await db.Links.IgnoreQueryFilters().Where(l => l.OwnerId == other.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.OwnerId, target.Id));
            await db.ApiKeys.Where(k => k.UserId == other.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.UserId, target.Id));
            await db.BioPages.Where(b => b.UserId == other.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.UserId, target.Id));
            await db.BlockedSites.Where(b => b.BlockedByUserId == other.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.BlockedByUserId, target.Id));
            await db.UserLogins.Where(l => l.UserId == other.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.UserId, target.Id));
            db.Entry(other).State = EntityState.Detached;
            await db.Users.Where(u => u.Id == other.Id).ExecuteDeleteAsync();
            accounts.Remove(other);
            log?.LogInformation("Merged account {From} into {To}: the same verified email", other.Id, target.Id);
        }
        foreach (var user in accounts) user.BlockedAt ??= blockedAt;
        return true;
    }

    /// <summary>The session holds the account id, its security stamp and the display name; everything else is read from the database.</summary>
    public static ClaimsPrincipal SessionPrincipal(User user) =>
        new(new ClaimsIdentity(
            [
                new Claim(UserIdClaim, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new Claim(SecurityStampClaim, user.SecurityStamp),
                new Claim(ClaimTypes.Name, user.Name)
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));

    public static int? UserId(ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(UserIdClaim), out var id) ? id : null;

    /// <summary>The session version the cookie was issued for, if it carries one (cookies from before this existed don't).</summary>
    public static string? SecurityStamp(ClaimsPrincipal principal) => principal.FindFirstValue(SecurityStampClaim);

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }
}
