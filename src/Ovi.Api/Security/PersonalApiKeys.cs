using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Ovi.Api.Security;

/// <summary>Making and checking personal API keys (see <see cref="Data.ApiKey"/>).</summary>
public static class PersonalApiKeys
{
    public const string Marker = "ovi_";

    /// <summary>"ovi_" plus 32 characters (24 random bytes, base64url).</summary>
    public const int KeyLength = 36;

    /// <summary>How many keys one account may have.</summary>
    public const int MaxPerUser = 5;

    /// <summary>"ovi_" and the first four characters after it: enough to tell keys apart, not enough to help a guess.</summary>
    public const int PrefixLength = 8;

    public static string NewKey() => Marker + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

    public static bool LooksLikeKey(string value) =>
        value.Length == KeyLength && value.StartsWith(Marker, StringComparison.Ordinal);

    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public static string PrefixOf(string key) => key[..PrefixLength];

    /// <summary>Compares two hashes in constant time.</summary>
    public static bool HashesMatch(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
}
