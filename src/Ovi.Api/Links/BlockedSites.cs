using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Ovi.Api.Data;

namespace Ovi.Api.Links;

/// <summary>
/// The sites that can't be shortened and whose links don't work: the <c>Links:BlockedHosts</c> setting plus the sites an
/// admin blocked from the dashboard (the <c>BlockedSites</c> table). A blocked site also blocks its subdomains.
/// </summary>
/// <remarks>
/// Redirects ask this on every request, so the table is kept in memory and read again when an admin changes it (at once,
/// on this server) and after <c>Links:BlockedSitesRefreshSeconds</c> (default 30), so another server picks the change up
/// soon. A failed read keeps the last copy and tries again later; a site never becomes unblocked because the database was busy.
/// </remarks>
public sealed partial class BlockedSites(IConfiguration config, IServiceScopeFactory scopes, TimeProvider time, ILogger<BlockedSites> log) : IHostedService
{
    private sealed record Snapshot(HashSet<string> Hosts, DateTime LoadedAt);

    private readonly TimeSpan _refreshEvery = TimeSpan.FromSeconds(Math.Max(1, config.GetValue("Links:BlockedSitesRefreshSeconds", 30)));
    private volatile Snapshot _snapshot = new([], DateTime.MinValue);
    private int _refreshing;

    /// <summary>True if the site is on the setting's list or the dashboard's list, or is a subdomain of one.</summary>
    public bool IsBlockedHost(string host)
    {
        var normalized = LinkRules.NormalizeHost(host);
        if (normalized.Length == 0) return false;
        RefreshIfStale();
        return InSetting(normalized) || InTable(normalized);
    }

    /// <summary>
    /// <c>Links:AllowPrivateHosts</c> (default false): whether new links may point at localhost or a private network,
    /// for a server that only people on that network use. It is checked when a link is made or changed, not on redirect.
    /// </summary>
    public bool AllowsPrivateHosts => config.GetValue("Links:AllowPrivateHosts", false);

    /// <summary>True if the stored URL's host is blocked (also used at redirect time, so blocking applies to old links).</summary>
    public bool IsBlockedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsBlockedHost(uri.IdnHost);

    /// <summary>The hosts from <c>Links:BlockedHosts</c>, normalized. They can only be changed in the settings.</summary>
    public IReadOnlyList<string> ConfiguredHosts() =>
        (config["Links:BlockedHosts"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(LinkRules.NormalizeHost)
            .Where(h => h.Length > 0)
            .Distinct()
            .ToList();

    private bool InSetting(string normalized) =>
        ConfiguredHosts().Any(b => normalized == b || normalized.EndsWith("." + b, StringComparison.Ordinal));

    private bool InTable(string normalized)
    {
        var hosts = _snapshot.Hosts;
        if (hosts.Count == 0) return false;
        // "a.b.example.com" is blocked if "a.b.example.com", "b.example.com", "example.com" or "com" is.
        for (var rest = normalized; ; )
        {
            if (hosts.Contains(rest)) return true;
            var dot = rest.IndexOf('.');
            if (dot < 0) return false;
            rest = rest[(dot + 1)..];
        }
    }

    /// <summary>Reads the table again. Called when an admin adds or removes a site, so the change is in force before the answer is sent.</summary>
    public async Task ReloadAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hosts = await db.BlockedSites.AsNoTracking().Select(b => b.Host).ToListAsync(ct);
        _snapshot = new Snapshot(hosts.ToHashSet(StringComparer.Ordinal), time.GetUtcNow().UtcDateTime);
    }

    private void RefreshIfStale()
    {
        if (time.GetUtcNow().UtcDateTime - _snapshot.LoadedAt < _refreshEvery) return;
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await ReloadAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Keep the last copy, and wait a full period before asking a struggling database again.
                log.LogWarning(ex, "Couldn't read the blocked sites; using the last copy");
                _snapshot = _snapshot with { LoadedAt = time.GetUtcNow().UtcDateTime };
            }
            finally
            {
                Volatile.Write(ref _refreshing, 0);
            }
        });
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ReloadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The first redirect after start tries again.
            log.LogWarning(ex, "Couldn't read the blocked sites at start");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// What a person typed (a site name such as "evil.example", or any URL on it) as the name to store, or why it can't
    /// be used. Needs at least one dot, so "com" can't be blocked by accident, and refuses IPv6 and odd characters.
    /// </summary>
    public static string? HostProblem(string? input, out string host)
    {
        host = "";
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text)) return "Enter the site to block, such as evil.example or a link to it.";
        if (text.Length > LinkRules.MaxUrlLength || text.Any(char.IsWhiteSpace) || LinkRules.HasUnsafeCharacters(text))
            return "Enter just the site's name, such as evil.example, or one link to it.";
        if (!Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return "Enter just the site's name, such as evil.example, or one link to it.";
        var normalized = LinkRules.NormalizeHost(uri.IdnHost);
        var isIpv4 = uri.HostNameType == UriHostNameType.IPv4;
        if (normalized.Length > BlockedSite.MaxHostLength || !(isIpv4 || DnsName().IsMatch(normalized)))
            return "That isn't a site name. Use a name such as evil.example (letters, digits, dots and hyphens).";
        host = normalized;
        return null;
    }

    // Two or more labels, each 1 to 63 letters, digits or hyphens that doesn't start or end with one.
    [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex DnsName();
}
