namespace Ovi.Api.Data;

/// <summary>
/// A personal API key. Only a hash is stored, so a key can be shown once, when it is made, and never again.
/// A key acts as its owner for their own links; it is never an admin and can't manage keys.
/// </summary>
public class ApiKey
{
    public const int MaxNameLength = 64;

    public int Id { get; set; }
    public int UserId { get; set; }

    /// <summary>What the owner calls it ("CLI on my laptop").</summary>
    public required string Name { get; set; }

    /// <summary>SHA-256 of the key, in lowercase hex. The key itself has 192 bits of randomness, so a plain hash is enough.</summary>
    public required string KeyHash { get; set; }

    /// <summary>The first characters of the key ("ovi_ab12"), so the owner can tell their keys apart.</summary>
    public required string Prefix { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When the key last worked, written at most once an hour (so up to an hour out of date); null if it never has.</summary>
    public DateTime? LastUsedAt { get; set; }
}
