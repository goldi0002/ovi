using System.Collections.Concurrent;

namespace Ovi.Api.Security;

/// <summary>
/// Counts wrong passwords on protected links, per client and per link, so a password can't be guessed online. Once
/// either budget for the current minute is used up, every further try is refused before the password is checked (a
/// right one included), until the minute is over. The per-link budget stops a guesser who spreads the work over many
/// addresses; the price is that such an attack can lock out real visitors of that one link for the rest of the minute.
/// </summary>
/// <remarks>Like <see cref="ApiKeyThrottle"/>, the counters are in memory and per server: they don't need to survive a restart.</remarks>
public sealed class LinkPasswordThrottle(TimeProvider time, IConfiguration config)
{
    private const int MaxTracked = 10_000;

    private readonly int _perClient = Math.Max(1, config.GetValue("RateLimits:LinkPasswordFailuresPerMinute", 10));
    private readonly int _perLink = Math.Max(1, config.GetValue("RateLimits:LinkPasswordFailuresPerLinkPerMinute", 30));
    private readonly ConcurrentDictionary<string, (long Minute, int Failures)> _clients = new();
    private readonly ConcurrentDictionary<int, (long Minute, int Failures)> _links = new();

    /// <summary>True once this client, or anyone on this link, has used up the wrong-password budget for this minute.</summary>
    public bool TooManyFailures(string client, int linkId)
    {
        var minute = Minute;
        return Over(_clients, client, minute, _perClient) || Over(_links, linkId, minute, _perLink);
    }

    public void RecordFailure(string client, int linkId)
    {
        var minute = Minute;
        Count(_clients, client, minute);
        Count(_links, linkId, minute);
    }

    /// <summary>Seconds until the current minute is over and both budgets start again.</summary>
    public int SecondsUntilReset()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return Math.Max(1, (int)Math.Ceiling((TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute) / (double)TimeSpan.TicksPerSecond));
    }

    private long Minute => time.GetUtcNow().UtcDateTime.Ticks / TimeSpan.TicksPerMinute;

    private static bool Over<TKey>(ConcurrentDictionary<TKey, (long Minute, int Failures)> counts, TKey key, long minute, int limit)
        where TKey : notnull =>
        counts.TryGetValue(key, out var entry) && entry.Minute == minute && entry.Failures >= limit;

    private static void Count<TKey>(ConcurrentDictionary<TKey, (long Minute, int Failures)> counts, TKey key, long minute)
        where TKey : notnull
    {
        counts.AddOrUpdate(key, _ => (minute, 1), (_, old) => old.Minute == minute ? (minute, old.Failures + 1) : (minute, 1));
        if (counts.Count <= MaxTracked) return;
        foreach (var (k, entry) in counts)
            if (entry.Minute != minute) counts.TryRemove(k, out _);
        // Still full of this minute's failures (a flood from many clients): start over rather than grow without bound.
        if (counts.Count > MaxTracked) counts.Clear();
    }
}
