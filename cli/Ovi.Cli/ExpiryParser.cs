using System.Globalization;
using System.Text.RegularExpressions;

namespace Ovi.Cli;

/// <summary>Reads <c>--expires</c>: an ISO date or time, or a span from now such as 12h, 30d or 2w.</summary>
public static partial class ExpiryParser
{
    /// <summary>The expiry as the API takes it (UTC, ISO 8601). Throws a usage error for anything else, or a time that has passed.</summary>
    public static string ToApiValue(string text, DateTimeOffset now)
    {
        text = text.Trim();
        DateTimeOffset value;
        if (Relative().Match(text) is { Success: true } span)
        {
            // Far beyond the server's 10-year limit; this only stops overflow, the server enforces the real limit.
            if (!long.TryParse(span.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount > 100_000)
                throw new UsageException($"The expiry \"{text}\" is too far away.");
            value = char.ToLowerInvariant(span.Groups[2].Value[0]) switch
            {
                'h' => now.AddHours(amount),
                'd' => now.AddDays(amount),
                _ => now.AddDays(amount * 7),
            };
        }
        else if (!Iso().IsMatch(text) || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                     DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value))
        {
            throw new UsageException($"Can't read the expiry \"{text}\". Use a date such as 2030-01-01, a time such as 2030-01-01T09:00:00Z, or a span such as 12h, 30d or 2w.");
        }

        if (value <= now) throw new UsageException("The expiry date must be in the future.");
        return value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(\d+)([hdwHDW])$")]
    private static partial Regex Relative();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})?)?$")]
    private static partial Regex Iso();
}
