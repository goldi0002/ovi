using System.Linq.Expressions;

namespace Ovi.Api.Data;

public class Link
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Url { get; set; }
    public int Clicks { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastClickedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Set when the link is deleted. Deleted links are kept (soft delete) but hidden by a query filter.</summary>
    public DateTime? DeletedAt { get; set; }

    /// <summary>The account that made the link; null for links made with the admin API key or anonymously.</summary>
    public int? OwnerId { get; set; }

    /// <summary>Made without signing in. Such links always expire and only the admin can list them.</summary>
    public bool Anonymous { get; set; }

    /// <summary>
    /// The PBKDF2 hash of the password a visitor must enter before being redirected (see <c>LinkPasswords</c>), or null
    /// for a link that opens straight away. Never returned by any API: responses only say whether there is one.
    /// </summary>
    public string? PasswordHash { get; set; }

    /// <summary>
    /// How many times the link may be followed, or null for no limit (1 makes a one-time link). See
    /// <see cref="Links.ClickLimit"/> for what counts as a use.
    /// </summary>
    public int? MaxClicks { get; set; }

    /// <summary>
    /// Redirects served while the link had a limit. Only <see cref="Links.ClickLimit.TryUseAsync"/> raises it, in one
    /// conditional UPDATE; it is separate from <see cref="Clicks"/>, which skips repeats and stops at the recording caps.
    /// </summary>
    public int Uses { get; set; }

    /// <summary>
    /// The owner's labels for the link, normalised by <see cref="Ovi.Api.Links.LinkRules.TagsProblem"/>: lowercase,
    /// unique and sorted. Stored as a Postgres <c>text[]</c> with a GIN index; empty when the link has none.
    /// </summary>
    public string[] Tags { get; set; } = [];

    public bool IsExpired(DateTime utcNow) => ExpiresAt is { } e && e <= utcNow;

    /// <summary>The link has a click limit and every use has been made.</summary>
    public bool IsUsedUp => MaxClicks is { } max && Uses >= max;

    /// <summary>Uses left before the link stops working, or null when it has no limit.</summary>
    public int? UsesLeft => MaxClicks is { } max ? Math.Max(0, max - Uses) : null;

    // The same rules as IsExpired and IsUsedUp, as expressions the database runs. A link that has expired or is used up
    // has stopped working; every query that splits links into working and stopped ones uses these.

    /// <summary>Neither expired nor used up at <paramref name="utcNow"/>.</summary>
    public static Expression<Func<Link, bool>> WorkingAt(DateTime utcNow) =>
        l => (l.ExpiresAt == null || l.ExpiresAt > utcNow) && (l.MaxClicks == null || l.Uses < l.MaxClicks);

    /// <summary>Expired or used up at <paramref name="utcNow"/>.</summary>
    public static Expression<Func<Link, bool>> StoppedAt(DateTime utcNow) =>
        l => (l.ExpiresAt != null && l.ExpiresAt <= utcNow) || (l.MaxClicks != null && l.Uses >= l.MaxClicks);

    /// <summary>For the "expiring" sort: 0 will expire, 1 never expires, 2 has stopped (expired or used up).</summary>
    public static Expression<Func<Link, int>> ExpiryGroupAt(DateTime utcNow) =>
        l => (l.ExpiresAt != null && l.ExpiresAt <= utcNow) || (l.MaxClicks != null && l.Uses >= l.MaxClicks) ? 2
            : l.ExpiresAt == null ? 1 : 0;
}
