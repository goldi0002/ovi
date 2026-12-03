namespace Ovi.Api.Data;

/// <summary>
/// A site an admin blocked from the dashboard: nobody can shorten links to it (or its subdomains) and every link to it
/// stops working. It adds to the <c>Links:BlockedHosts</c> setting, which stays in force and can't be removed here.
/// </summary>
public class BlockedSite
{
    public int Id { get; set; }

    /// <summary>The site's name as <see cref="Ovi.Api.Links.LinkRules.NormalizeHost"/> writes it: lowercase, punycode, no trailing dot.</summary>
    public required string Host { get; set; }

    /// <summary>Why, in the admin's words (optional).</summary>
    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The admin account that blocked it; null when the admin API key did. Not a foreign key, so deleting that account keeps the block.</summary>
    public int? BlockedByUserId { get; set; }

    public const int MaxHostLength = 253;
    public const int MaxReasonLength = 200;

    /// <summary>The most sites that can be blocked here, so the list and the in-memory copy stay small.</summary>
    public const int MaxSites = 1000;
}
