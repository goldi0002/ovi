using Microsoft.Extensions.Caching.Memory;
using Ovi.Api.Data;

namespace Ovi.Api.Links;

/// <summary>
/// Keeps recently followed links in memory, so a popular link (or a flood against one) doesn't query the database on
/// every redirect, and so links keep working for a while if the database is briefly unreachable.
/// </summary>
/// <remarks>
/// An entry is fresh for <c>Links:RedirectCacheSeconds</c> (default 15; 0 turns the cache off). A click-limited link
/// still takes each use from the database (<see cref="ClickLimit"/>), so the cache never serves it past its limit. Changing, deleting or
/// blocking a link, or suspending an account, clears it at once on this server. After the fresh period the database is
/// asked again; if that fails, the stale entry is served for up to <see cref="StaleFor"/>.
/// </remarks>
public sealed class RedirectCache(IConfiguration config, TimeProvider time) : IDisposable
{
    public static readonly TimeSpan StaleFor = TimeSpan.FromHours(1);
    private const int MaxEntries = 10_000;

    /// <param name="OwnerBlocked">The owner was suspended when this was cached.</param>
    public sealed record Entry(Link Link, bool OwnerBlocked, DateTime FetchedAt);

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = MaxEntries });
    // Raised by every Remove and Clear. A redirect notes it before reading the database and only caches what it read if
    // nothing was removed meanwhile, so an edit racing a redirect can't leave the pre-edit row cached.
    private long _generation;
    private readonly TimeSpan _fresh = TimeSpan.FromSeconds(Math.Max(0, config.GetValue("Links:RedirectCacheSeconds", 15)));

    public bool Enabled => _fresh > TimeSpan.Zero;

    public Entry? Get(string code) => Enabled && _cache.TryGetValue(code, out Entry? e) ? e : null;

    /// <summary>Take this before reading a link from the database, and pass it to <see cref="Set"/>.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    public bool IsFresh(Entry entry) => time.GetUtcNow().UtcDateTime - entry.FetchedAt < _fresh;

    /// <summary>
    /// Caches a link read from the database, unless something was removed from the cache since <paramref name="generation"/>
    /// (taken before the read): the row may then predate an edit, a delete or a block.
    /// </summary>
    public void Set(string code, Link link, bool ownerBlocked, long generation)
    {
        if (!Enabled || Generation != generation) return;
        _cache.Set(code, new Entry(link, ownerBlocked, time.GetUtcNow().UtcDateTime),
            new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = StaleFor });
        // A Remove between the check and the store bumped the generation first, so it is seen here.
        if (Generation != generation) _cache.Remove(code);
    }

    public void Remove(string code)
    {
        Interlocked.Increment(ref _generation);
        _cache.Remove(code);
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _cache.Clear();
    }

    public void Dispose() => _cache.Dispose();
}
