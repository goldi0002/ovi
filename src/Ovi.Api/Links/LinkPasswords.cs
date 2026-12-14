using Microsoft.AspNetCore.Identity;
using Ovi.Api.Data;

namespace Ovi.Api.Links;

/// <summary>
/// Hashes and checks link passwords with ASP.NET Core's <see cref="PasswordHasher{TUser}"/>: PBKDF2 with HMAC-SHA512,
/// a random salt per hash and 100,000 iterations (format V3). The plain password is never stored or logged.
/// </summary>
public static class LinkPasswords
{
    /// <summary>Room for the V3 format (84 characters) and a future one with a longer salt or subkey.</summary>
    public const int MaxHashLength = 256;

    // The hasher keeps no per-user state (the TUser argument is unused), so one instance serves every request.
    private static readonly PasswordHasher<Link> Hasher = new();

    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    /// <summary>True when <paramref name="password"/> matches <paramref name="hash"/>. A malformed hash never matches.</summary>
    public static bool Matches(string hash, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > LinkRules.MaxPasswordLength) return false;
        try
        {
            return Hasher.VerifyHashedPassword(null!, hash, password) != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            // A row changed outside the API (not valid base64): fail closed.
            return false;
        }
    }
}
