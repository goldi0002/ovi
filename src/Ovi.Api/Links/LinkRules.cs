using Ovi.Api.Infrastructure;

namespace Ovi.Api.Links;

/// <summary>Limits on what a link may be.</summary>
public static class LinkRules
{
    public const int MaxUrlLength = 2048;

    /// <summary>Links made without signing in expire after this many days.</summary>
    public const int AnonymousLinkDays = 30;

    /// <summary>The URI with a Unicode host replaced by its punycode form; other URIs come back unchanged.</summary>
    public static Uri WithAsciiHost(Uri uri) =>
        uri.HostNameType == UriHostNameType.Dns && uri.IdnHost != uri.Host ? new UriBuilder(uri) { Host = uri.IdnHost }.Uri : uri;

    /// <summary>
    /// A stored URL as it can be sent in a Location header. Links stored before hosts were kept as punycode may have a
    /// Unicode host; this converts those, and leaves every other URL exactly as stored.
    /// </summary>
    public static string RedirectTarget(string url) =>
        url.Any(c => c > '\u007F') && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? WithAsciiHost(uri).AbsoluteUri : url;

    /// <summary>
    /// True when a stored URL is an absolute http or https address, the only kind Ovi redirects to. The API never stores
    /// anything else, but a row changed outside it (a manual fix, an import, a compromised database) could hold a
    /// <c>javascript:</c> or <c>data:</c> URL, and a redirect must not pass that on.
    /// </summary>
    public static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>The furthest ahead an expiry date may be.</summary>
    public const int MaxExpiryYears = 10;

    /// <summary>
    /// Checks a destination typed by a person (when a link is made or changed). Returns why it can't be used, or null
    /// with <paramref name="uri"/> set to the URL to store (as <see cref="Uri.AbsoluteUri"/>).
    /// </summary>
    public static string? UrlProblem(string? url, ShortUrlBuilder urls, BlockedSites blocked, out Uri? uri)
    {
        uri = null;
        var rawUrl = url?.Trim();
        if (string.IsNullOrEmpty(rawUrl))
            return "Enter a URL to shorten.";
        if (rawUrl.Length > MaxUrlLength)
            return $"The URL is too long; the limit is {MaxUrlLength} characters.";
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(parsed.Host) || rawUrl.Any(char.IsWhiteSpace))
            return "Enter a full web address starting with http:// or https://.";
        if (HasUnsafeCharacters(rawUrl))
            return "The URL contains characters that can't be shortened.";
        // AbsoluteUri percent-encodes the path but keeps a Unicode host as typed, and Kestrel refuses to send a non-ASCII
        // Location header. Store the punycode host, so the stored form is all ASCII.
        parsed = WithAsciiHost(parsed);
        // Percent-encoding and punycode can make the stored form longer than what was typed.
        if (parsed.AbsoluteUri.Length > MaxUrlLength)
            return $"The URL is too long once encoded; the limit is {MaxUrlLength} characters.";
        // https://bank.com@evil.com looks like bank.com but goes to evil.com: a common phishing trick.
        if (!string.IsNullOrEmpty(parsed.UserInfo))
            return "URLs with a user name or password in them can't be shortened.";
        if (urls.IsSelf(parsed))
            return "That URL is already an Ovi link.";
        if (blocked.IsBlockedHost(parsed.IdnHost))
            return "Links to this site can't be created.";
        // A short link to a router, a local dev server or a cloud metadata address makes the visitor's browser call it.
        if (!blocked.AllowsPrivateHosts && IsPrivateHost(parsed))
            return "Links to local or private network addresses can't be shortened.";
        uri = parsed;
        return null;
    }

    /// <summary>
    /// True when the URL points at this machine or a private network rather than the public internet: loopback, private,
    /// link-local (including cloud metadata), carrier-grade NAT, benchmarking, multicast and reserved IP addresses, names
    /// with no dot ("intranet"), and the local-only names localhost, .localhost, .local, .internal, .lan and .home.arpa.
    /// </summary>
    public static bool IsPrivateHost(Uri uri)
    {
        // DnsSafeHost drops the brackets around an IPv6 address; Uri has already turned "2130706433" or "0x7f.1" into 127.0.0.1.
        var host = uri.DnsSafeHost;
        if (System.Net.IPAddress.TryParse(host, out var ip))
            return IsPrivateAddress(ip);

        var name = NormalizeHost(host);
        return !name.Contains('.') ||
               LocalSuffixes.Any(s => name == s[1..] || name.EndsWith(s, StringComparison.Ordinal));
    }

    private static readonly string[] LocalSuffixes = [".localhost", ".local", ".internal", ".lan", ".home.arpa"];

    private static bool IsPrivateAddress(System.Net.IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return b[0] is 0 or 10 or 127 or >= 224 ||               // "this network", private, loopback, multicast and reserved
                   (b[0] == 100 && b[1] is >= 64 and <= 127) ||      // carrier-grade NAT
                   (b[0] == 169 && b[1] == 254) ||                   // link-local, including 169.254.169.254 (cloud metadata)
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||       // private
                   (b[0] == 192 && b[1] == 168) ||                   // private
                   (b[0] == 192 && b[1] == 0 && b[2] == 0) ||        // IETF protocol assignments
                   (b[0] == 198 && b[1] is 18 or 19);                // benchmarking
        return System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.IPv6None) ||
               ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal;
    }

    /// <summary>The furthest ahead a link's expiry may be set, from <paramref name="utcNow"/>.</summary>
    public static DateTime LatestExpiry(DateTime utcNow, bool anonymous) =>
        anonymous ? utcNow.AddDays(AnonymousLinkDays) : utcNow.AddYears(MaxExpiryYears);

    /// <summary>
    /// Checks a requested expiry (UTC, or null for none) for a link that is or will be <paramref name="anonymous"/>.
    /// Returns why it can't be used, or null. Anonymous links must always expire.
    /// </summary>
    public static string? ExpiryProblem(DateTime? expiresAt, DateTime utcNow, bool anonymous)
    {
        if (expiresAt is not { } e)
            return null;
        if (e <= utcNow)
            return "The expiry date must be in the future.";
        if (e > LatestExpiry(utcNow, anonymous))
            return anonymous
                ? $"Links made without signing in last at most {AnonymousLinkDays} days."
                : $"The expiry date can be at most {MaxExpiryYears} years away.";
        return null;
    }

    /// <summary>The shortest password a link may have. Wrong guesses are rate limited per client and per link.</summary>
    public const int MinPasswordLength = 6;

    /// <summary>The longest password a link may have, so hashing one stays cheap.</summary>
    public const int MaxPasswordLength = 128;

    /// <summary>
    /// Checks a password someone wants to put on a link (when it is made or changed). Returns why it can't be used, or
    /// null. Only signed-in callers may protect a link, since an anonymous link has nobody to manage it. The password is
    /// used exactly as typed: no trimming, so what the visitor types must match.
    /// </summary>
    public static string? PasswordProblem(string password, bool anonymous)
    {
        if (anonymous)
            return "Sign in to protect a link with a password.";
        if (password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
            return $"The password must be {MinPasswordLength} to {MaxPasswordLength} characters.";
        if (password.Any(char.IsControl))
            return "The password can't contain control characters.";
        return null;
    }

    /// <summary>The highest click limit a link may have.</summary>
    public const int MaxClickLimit = 1_000_000;

    /// <summary>
    /// Checks a requested click limit (null for none) for a link that is or will be <paramref name="anonymous"/>.
    /// Returns why it can't be used, or null. Only signed-in users and the admin may set one, like a custom code: an
    /// anonymous visitor can't see or edit their links, so they couldn't tell when a limited link had stopped working.
    /// </summary>
    public static string? MaxClicksProblem(int? maxClicks, bool anonymous)
    {
        if (maxClicks is not { } max)
            return null;
        if (anonymous)
            return "Sign in to limit how many times a link can be used.";
        if (max is < 1 or > MaxClickLimit)
            return $"The click limit must be a whole number from 1 to {MaxClickLimit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}.";
        return null;
    }

    /// <summary>The most tags one link may have.</summary>
    public const int MaxTags = 10;

    /// <summary>The longest a tag may be, in characters.</summary>
    public const int MaxTagLength = 32;

    /// <summary>What a tag may contain, once trimmed and lowercased.</summary>
    public const string TagCharacters = "letters a-z (any case, stored lowercase), digits, '-' and '_'";

    /// <summary>
    /// A tag as it is stored and compared: trimmed and lowercased. Returns null when it is empty, too long or has other
    /// characters than <see cref="TagCharacters"/> (so no spaces, commas or lookalike letters).
    /// </summary>
    public static string? NormalizeTag(string? tag)
    {
        var t = tag?.Trim();
        if (string.IsNullOrEmpty(t) || t.Length > MaxTagLength) return null;
        // Checked before lowercasing: ToLowerInvariant turns some non-ASCII letters (the Kelvin sign) into ASCII ones.
        return t.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_') ? t.ToLowerInvariant() : null;
    }

    /// <summary>
    /// Checks the tags typed for a link. Each is trimmed and lowercased, repeats are dropped, and the rest are sorted.
    /// Returns why they can't be used, or null with <paramref name="normalized"/> set to what to store.
    /// </summary>
    public static string? TagsProblem(IEnumerable<string?> tags, out string[] normalized)
    {
        normalized = [];
        var unique = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            if (NormalizeTag(tag) is not { } t)
                return $"Each tag must be 1-{MaxTagLength} characters of {TagCharacters}.";
            // Stop as soon as there are too many, so a body full of tags isn't worked through to the end.
            if (unique.Add(t) && unique.Count > MaxTags)
                return $"A link can have at most {MaxTags} tags.";
        }
        normalized = [.. unique];
        return null;
    }

    /// <summary>
    /// True when a URL contains control characters or bidi overrides. Browsers strip the control characters (so a stored
    /// URL can point somewhere other than it looks) and Kestrel refuses to send a header containing them.
    /// </summary>
    public static bool HasUnsafeCharacters(string url) => url.Any(c => char.IsControl(c) || IsBidiControl(c));

    private static bool IsBidiControl(char c) =>
        c is '\u061C' or '\u200E' or '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>
    /// The form two names for the same site share: punycode, lowercase, without the trailing dot of a fully
    /// qualified name ("Evil.COM." and "evil.com" are the same site to a browser).
    /// </summary>
    public static string NormalizeHost(string host)
    {
        var trimmed = host.Trim().TrimEnd('.');
        if (trimmed.Length == 0) return "";
        try
        {
            return new System.Globalization.IdnMapping().GetAscii(trimmed).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return trimmed.ToLowerInvariant();
        }
    }
}
