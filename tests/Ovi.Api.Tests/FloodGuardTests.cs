using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Ovi.Api.Links;
using Ovi.Api.Security;

namespace Ovi.Api.Tests;

/// <summary>
/// The in-memory guards stay bounded: when a flood of distinct clients fills them, they drop old entries or start over
/// instead of growing without limit, and they keep working afterwards.
/// </summary>
[TestClass]
public sealed class FloodGuardTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, (string?)v.Value))).Build();

    // ---- Wrong API key attempts ----

    [TestMethod]
    public void Throttle_starts_over_when_one_minute_fills_it_with_clients()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var throttle = new ApiKeyThrottle(time, Config(("RateLimits:ApiKeyFailuresPerMinute", "1")));
        throttle.RecordFailure("first");
        Assert.IsTrue(throttle.TooManyFailures("first"));

        for (var i = 0; i < 10_000; i++) throttle.RecordFailure($"client-{i}");

        Assert.IsFalse(throttle.TooManyFailures("first"), "The table was cleared rather than allowed to grow.");
        throttle.RecordFailure("after");
        Assert.IsTrue(throttle.TooManyFailures("after"), "It keeps counting after starting over.");
    }

    [TestMethod]
    public void Throttle_drops_clients_from_earlier_minutes_when_it_fills_up()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var throttle = new ApiKeyThrottle(time, Config(("RateLimits:ApiKeyFailuresPerMinute", "1")));
        for (var i = 0; i < 10_000; i++) throttle.RecordFailure($"old-{i}");

        time.Advance(TimeSpan.FromMinutes(2));
        throttle.RecordFailure("now");

        Assert.IsTrue(throttle.TooManyFailures("now"), "This minute's failure survives the pruning.");
        Assert.IsFalse(throttle.TooManyFailures("old-0"));
    }

    // ---- Click recording ----

    /// <summary>A recorder with every cap off except the ones the test sets.</summary>
    private static ClickRecorder Recorder(FakeTimeProvider time, params (string Key, string Value)[] extra)
    {
        (string Key, string Value)[] caps = [("Clicks:MaxRecordedPerMinute", "100000000"), ("Clicks:MaxRecordedPerDay", "0"), ("Clicks:MaxRecordedPerLinkPerMinute", "0")];
        return new(time, Config([.. caps.Where(c => extra.All(e => e.Key != c.Key)), .. extra]));
    }

    [TestMethod]
    public void Recorder_starts_over_when_fresh_entries_fill_it()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var recorder = Recorder(time, ("Clicks:DedupeSeconds", "30"));
        Assert.IsTrue(recorder.ShouldRecord("visitor", 1, "Desktop"));
        Assert.IsFalse(recorder.ShouldRecord("visitor", 1, "Desktop"), "A repeat within the window counts once.");

        for (var i = 0; i < 100_000; i++) recorder.ShouldRecord($"client-{i}", 2, "Desktop");

        Assert.IsTrue(recorder.ShouldRecord("visitor", 1, "Desktop"), "The table was cleared rather than allowed to grow.");
    }

    [TestMethod]
    public void Recorder_prunes_stale_entries_but_keeps_fresh_ones()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var recorder = Recorder(time, ("Clicks:DedupeSeconds", "30"));
        for (var i = 0; i < 100_000; i++) recorder.ShouldRecord($"client-{i}", 2, "Desktop");

        time.Advance(TimeSpan.FromSeconds(31));
        Assert.IsTrue(recorder.ShouldRecord("fresh", 1, "Desktop"));

        Assert.IsFalse(recorder.ShouldRecord("fresh", 1, "Desktop"), "The new entry survives the pruning.");
    }

    [TestMethod]
    public void Per_link_counters_start_over_when_a_flood_of_links_fills_them()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var recorder = Recorder(time, ("Clicks:DedupeSeconds", "0"), ("Clicks:MaxRecordedPerLinkPerMinute", "1"));
        Assert.IsTrue(recorder.ShouldRecord("a", 1, "Desktop"));
        Assert.IsFalse(recorder.ShouldRecord("b", 1, "Desktop"), "One link is capped per minute.");

        for (var id = 2; id <= 100_002; id++) recorder.ShouldRecord("c", id, "Desktop");

        Assert.IsTrue(recorder.ShouldRecord("d", 1, "Desktop"), "The per-link table was cleared rather than allowed to grow.");
    }
}
