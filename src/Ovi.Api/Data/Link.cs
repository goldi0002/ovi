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
    /// How many times the link may be followed, or null for no limit (1 makes a one-time link). See
    /// <see cref="Links.ClickLimit"/> for what counts as a use.
    /// </summary>
    public int? MaxClicks { get; set; }

    /// <summary>
    /// Redirects served while the link had a limit. Only <see cref="Links.ClickLimit.TryUseAsync"/> raises it, in one
    /// conditional UPDATE; it is separate from <see cref="Clicks"/>, which skips bots and repeats and can be reset.
    /// </summary>
    public int Uses { get; set; }

    public bool IsExpired(DateTime utcNow) => ExpiresAt is { } e && e <= utcNow;

    /// <summary>The link has a click limit and every use has been made.</summary>
    public bool IsUsedUp => MaxClicks is { } max && Uses >= max;

    /// <summary>Uses left before the link stops working, or null when it has no limit.</summary>
    public int? UsesLeft => MaxClicks is { } max ? Math.Max(0, max - Uses) : null;
}
