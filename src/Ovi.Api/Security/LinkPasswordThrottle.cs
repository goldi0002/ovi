using System.Collections.Concurrent;

namespace Ovi.Api.Security;

/// <summary>
/// Limits password tries on protected links, so a password can't be guessed online and checking passwords (PBKDF2, slow
/// on purpose) can't be used to burn the server's CPU.
/// </summary>
/// <remarks>
/// <para>
/// A try is counted <em>before</em> the password is checked, atomically, so parallel requests can't all slip past the
/// limit. Per client every try counts, right or wrong (<c>RateLimits:LinkPasswordTriesPerMinute</c>), which also bounds the
/// hashing work one client can cause. Per link only wrong tries count (<c>RateLimits:LinkPasswordFailuresPerLinkPerMinute</c>):
/// a right password gives its slot back, so a busy link's real visitors don't use up its budget, while a guesser spread
/// over many addresses is still slowed down.
/// </para>
/// <para>
/// While a link is over its budget, a client that has had no wrong password on that link this minute still gets one try
/// a minute (its own per-client budget still applies), so a real visitor isn't locked out for as long as an attacker keeps
/// the link's budget used up. Grace tries are capped per link too (as many as the link's own budget), so an attacker
/// with many addresses can't use them to lift the link's limit; a grace try with the right password gives its slot back.
/// </para>
/// <para>
/// Separately, at most <c>RateLimits:LinkPasswordConcurrentChecks</c> passwords are checked at once on the whole server;
/// past that, a try is turned away (503) instead of queueing.
/// </para>
/// <para>
/// The counters are in memory and per server, like <see cref="ApiKeyThrottle"/>. When a table is full of this minute's
/// entries, unknown keys are treated as over the limit rather than the table being cleared, so a flood can't reset
/// anyone's budget (it fails closed).
/// </para>
/// </remarks>
public sealed class LinkPasswordThrottle(TimeProvider time, IConfiguration config)
{
    /// <summary>How a try was let through, which decides what a right or wrong password gives back or records.</summary>
    public enum Attempt { Refused, Allowed, Grace }

    public const int DefaultMaxTracked = 100_000;

    private readonly int _perClient = Math.Max(1, config.GetValue("RateLimits:LinkPasswordTriesPerMinute", 10));
    private readonly int _perLink = Math.Max(1, config.GetValue("RateLimits:LinkPasswordFailuresPerLinkPerMinute", 30));
    private readonly SemaphoreSlim _checks = new(Math.Max(1, config.GetValue("RateLimits:LinkPasswordConcurrentChecks", Environment.ProcessorCount)));

    /// <summary>The most keys a table holds; only tests lower it.</summary>
    public int MaxTracked { get; init; } = DefaultMaxTracked;

    private readonly ConcurrentDictionary<string, (long Minute, int Count)> _clients = new();
    private readonly ConcurrentDictionary<int, (long Minute, int Count)> _links = new();
    // Per client and link: wrong passwords this minute, and grace tries used this minute.
    private readonly ConcurrentDictionary<string, (long Minute, int Count)> _pairFailures = new();
    private readonly ConcurrentDictionary<string, (long Minute, int Count)> _pairGrace = new();
    // Grace tries per link this minute, capped like the link's own budget, so fresh addresses can't lift its limit.
    private readonly ConcurrentDictionary<int, (long Minute, int Count)> _linkGrace = new();
    // The minute each table was last pruned, so a table full of this minute's entries isn't scanned on every request.
    private readonly ConcurrentDictionary<object, long> _prunedAt = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Takes one try from this client's budget and one from the link's (or the client's one grace try on a link that is
    /// over its budget). <see cref="Attempt.Refused"/> takes nothing; the caller must then refuse without checking.
    /// </summary>
    public Attempt TryBeginAttempt(string client, int linkId)
    {
        var minute = Minute;
        if (!TryTake(_clients, client, minute, _perClient)) return Attempt.Refused;
        if (TryTake(_links, linkId, minute, _perLink)) return Attempt.Allowed;

        var pair = Pair(client, linkId);
        if (!(_pairFailures.TryGetValue(pair, out var failed) && failed.Minute == minute && failed.Count > 0) &&
            TryTake(_pairGrace, pair, minute, 1))
        {
            if (TryTake(_linkGrace, linkId, minute, _perLink)) return Attempt.Grace;
            Give(_pairGrace, pair, minute);
        }

        Give(_clients, client, minute);
        return Attempt.Refused;
    }

    /// <summary>
    /// The password was right: the link's slot (or its grace slot) goes back, so real visitors don't use up the room
    /// left for each other. The client's stays spent, since the check cost CPU.
    /// </summary>
    public void Succeeded(int linkId, Attempt attempt)
    {
        if (attempt == Attempt.Allowed) Give(_links, linkId, Minute);
        else if (attempt == Attempt.Grace) Give(_linkGrace, linkId, Minute);
    }

    /// <summary>The password was wrong: the slots stay spent, and this client gets no grace try on this link this minute.</summary>
    public void Failed(string client, int linkId) => TryTake(_pairFailures, Pair(client, linkId), Minute, int.MaxValue);

    /// <summary>The password was never checked (the server was busy): every slot taken goes back.</summary>
    public void NotChecked(string client, int linkId, Attempt attempt)
    {
        var minute = Minute;
        Give(_clients, client, minute);
        if (attempt == Attempt.Allowed) Give(_links, linkId, minute);
        else if (attempt == Attempt.Grace)
        {
            Give(_pairGrace, Pair(client, linkId), minute);
            Give(_linkGrace, linkId, minute);
        }
    }

    /// <summary>A slot to check one password now, or false when the server is already checking as many as it allows.</summary>
    public bool TryEnterCheck() => _checks.Wait(0);

    public void ExitCheck() => _checks.Release();

    /// <summary>Seconds until the current minute is over and the budgets start again.</summary>
    public int SecondsUntilReset()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return Math.Max(1, (int)Math.Ceiling((TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute) / (double)TimeSpan.TicksPerSecond));
    }

    private long Minute => time.GetUtcNow().UtcDateTime.Ticks / TimeSpan.TicksPerMinute;

    private static string Pair(string client, int linkId) => linkId + "|" + client;

    /// <summary>Adds one to the key's count for this minute if it is below <paramref name="limit"/>, with compare-and-swap.</summary>
    private bool TryTake<TKey>(ConcurrentDictionary<TKey, (long Minute, int Count)> counts, TKey key, long minute, int limit)
        where TKey : notnull
    {
        while (true)
        {
            if (!counts.TryGetValue(key, out var entry))
            {
                // Full of this minute's entries: an unknown key counts as over the limit (fail closed, never clear).
                if (counts.Count >= MaxTracked && !Prune(counts, minute)) return false;
                if (counts.TryAdd(key, (minute, 1))) return true;
                continue;
            }
            (long, int) next;
            if (entry.Minute != minute) next = (minute, 1);
            else if (entry.Count >= limit) return false;
            else next = (minute, entry.Count + 1);
            if (counts.TryUpdate(key, next, entry)) return true;
        }
    }

    private static void Give<TKey>(ConcurrentDictionary<TKey, (long Minute, int Count)> counts, TKey key, long minute)
        where TKey : notnull
    {
        while (counts.TryGetValue(key, out var entry) && entry.Minute == minute && entry.Count > 0)
            if (counts.TryUpdate(key, (minute, entry.Count - 1), entry)) return;
    }

    /// <summary>Drops entries from earlier minutes only, at most once a minute per table. True when that made room.</summary>
    private bool Prune<TKey>(ConcurrentDictionary<TKey, (long Minute, int Count)> counts, long minute) where TKey : notnull
    {
        if (_prunedAt.TryGetValue(counts, out var last) && last == minute) return counts.Count < MaxTracked;
        _prunedAt[counts] = minute;
        foreach (var (k, entry) in counts)
            if (entry.Minute != minute) counts.TryRemove(k, out _);
        return counts.Count < MaxTracked;
    }
}
