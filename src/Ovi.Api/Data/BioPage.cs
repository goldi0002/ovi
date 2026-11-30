namespace Ovi.Api.Data;

/// <summary>
/// A link-in-bio page: one public page of links under a handle ("/b/ada"), for places that allow a single link. An
/// account has at most one. It goes away with the account.
/// </summary>
public class BioPage
{
    public const int MaxTitleLength = 60;
    public const int MaxDescriptionLength = 200;
    public const int MaxEntries = 20;
    public const int MaxLabelLength = 80;

    public int Id { get; set; }
    public int UserId { get; set; }

    /// <summary>The page's address, lowercase (3 to 32 letters, digits, - or _). Unique.</summary>
    public required string Handle { get; set; }

    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<BioEntry> Entries { get; set; } = [];
}

/// <summary>One button on a bio page. Visitors reach the destination through Ovi, which counts the click.</summary>
public class BioEntry
{
    public int Id { get; set; }
    public int BioPageId { get; set; }

    /// <summary>Order on the page, from 0.</summary>
    public int Position { get; set; }

    public required string Label { get; set; }
    public required string Url { get; set; }
    public int Clicks { get; set; }
}
