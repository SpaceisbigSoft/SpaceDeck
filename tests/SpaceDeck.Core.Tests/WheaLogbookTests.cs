using System.Globalization;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

public class WheaLogbookTests
{
    // 2026-12-04 21:10:00 UTC
    private const long Now = 1_796_418_600_000;
    private const long Hour = 3_600_000;

    /// <summary>UTC+2, no daylight saving: local days are fixed for the test.</summary>
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test+2", "test+2");

    private static WheaEventInfo Event(long time, long recordId, bool fatal = false) =>
        new(time, fatal ? 18 : 19, fatal, "Processor Core", "Corrected Machine Check", null, null, recordId);

    [Fact]
    public void CountsOncePerRecord_PerLocalDay_AndThisBoot()
    {
        var logbook = new WheaLogbook(bootUnixMs: Now - (2 * Hour), Zone);

        Assert.True(logbook.Add(Event(Now - Hour, 3), Now));
        Assert.False(logbook.Add(Event(Now - Hour, 3), Now)); // the start scan and the live watch both saw it
        Assert.True(logbook.Add(Event(Now - (3 * Hour), 2, fatal: true), Now)); // 18:10 UTC = 20:10 local, same day, before boot
        Assert.True(logbook.Add(Event(Now - (22 * Hour), 1), Now)); // 23:10 UTC on the 3rd = 01:10 local on the 4th
        Assert.True(logbook.Add(Event(Now - (23 * Hour), 0), Now)); // 00:10 local on the 4th; record id 0 (unknown) is never taken for a duplicate

        Assert.Equal(4, logbook.Total);
        Assert.Equal(1, logbook.ThisBoot);
        Assert.Equal(Now - Hour, logbook.LastUnixMs);
        var days = logbook.PerDay();
        Assert.Equal(new[] { new WheaDayCount("2026-12-04", 3, 1) }, days);
    }

    [Fact]
    public void Recent_IsNewestFirst_WhateverTheOrderOfArrival()
    {
        var logbook = new WheaLogbook(0, Zone);
        logbook.Add(Event(Now - (5 * Hour), 1), Now);
        logbook.Add(Event(Now - Hour, 3), Now);
        logbook.Add(Event(Now - (3 * Hour), 2), Now);

        Assert.Equal(new long[] { 3, 2, 1 }, logbook.Recent().Select(e => e.RecordId));
    }

    [Fact]
    public void OldEvents_AreLeftOut_AndPrunedLater()
    {
        var logbook = new WheaLogbook(0, Zone);
        Assert.False(logbook.Add(Event(Now - (31L * 24 * Hour), 1), Now));
        Assert.True(logbook.Add(Event(Now - (29L * 24 * Hour), 2), Now));
        Assert.True(logbook.Add(Event(Now - Hour, 3), Now));

        logbook.Prune(Now + (2L * 24 * Hour)); // two days on: the 29-day-old one is now 31 days old

        Assert.Equal(1, logbook.Total);
        Assert.Single(logbook.Recent());
        Assert.Single(logbook.PerDay());
    }

    [Fact]
    public void Prune_LowersEveryCount_AndTheOldestDayIsCountedAgain()
    {
        const long day = 24 * Hour;
        var logbook = new WheaLogbook(bootUnixMs: 0, Zone); // running for more than 30 days
        logbook.Add(Event(Now - (29 * day) - (4 * Hour), 1, fatal: true), Now); // 19:10 local
        logbook.Add(Event(Now - (29 * day) - (2 * Hour), 2), Now); // 21:10 local, the same day
        logbook.Add(Event(Now, 3), Now);

        logbook.Prune(Now + day - (3 * Hour)); // the first one is 30 days old now, the second not yet

        Assert.Equal(2, logbook.Total);
        Assert.Equal(2, logbook.ThisBoot);
        Assert.Equal(new[] { new WheaDayCount("2026-12-04", 1, 0), new WheaDayCount("2026-11-05", 1, 0) }, logbook.PerDay());
    }

    [Fact]
    public void ARecordIdUsedAgain_AfterTheLogWasCleared_IsAnotherEvent()
    {
        var logbook = new WheaLogbook(0, Zone);
        Assert.True(logbook.Add(Event(Now - Hour, 7), Now));
        Assert.True(logbook.Add(Event(Now, 7), Now));
        Assert.False(logbook.Add(Event(Now, 7), Now));
    }

    [Fact]
    public void CleanTime_StopsWhenTheLogIsNoLongerRead()
    {
        var fine = Message(0, null, null);
        var broken = fine with { Problem = "Windows' System log couldn't be read." };

        Assert.Equal(Now, StabilityText.CleanUntilUnixMs(fine, connected: true, Now - Hour, Now));
        Assert.Equal(Now - Hour, StabilityText.CleanUntilUnixMs(broken, connected: true, Now - Hour, Now));
        Assert.Equal(Now - Hour, StabilityText.CleanUntilUnixMs(fine, connected: false, Now - Hour, Now));
        Assert.Null(StabilityText.CleanUntilUnixMs(broken, connected: true, null, Now));
        Assert.Null(StabilityText.CleanUntilUnixMs(broken with { LastUnexpectedShutdownUnixMs = Now - 1 }, connected: true, Now - Hour, Now)); // a crash since
    }

    [Fact]
    public void CountBetween_IncludesBothEnds()
    {
        var logbook = new WheaLogbook(0, Zone);
        logbook.Add(Event(Now - (2 * Hour), 1), Now);
        logbook.Add(Event(Now - Hour, 2), Now);
        logbook.Add(Event(Now - Hour, 3), Now);
        logbook.Add(Event(Now, 4), Now);

        Assert.Equal(3, logbook.CountBetween(Now - Hour, Now));
        Assert.Equal(1, logbook.CountBetween(Now - (2 * Hour), Now - (2 * Hour)));
        Assert.Equal(0, logbook.CountBetween(Now + 1, Now + Hour));
    }

    /// <summary>It stands below an alert too: it must say what was counted.</summary>
    [Fact]
    public void TheHeadline_NamesWhatItCountsFrom()
    {
        string Of(long? whea, long? crash) => StabilityText.Headline(Message(Now - (290 * Hour), whea, crash), Now, CultureInfo.InvariantCulture);
        Assert.Equal("290 hours (12 days) without a hardware error or crash", Of(null, null));
        Assert.Equal("74 hours (3 days) since the last hardware error", Of(Now - (74 * Hour), Now - (80 * Hour)));
        Assert.Equal("5 hours since the last crash", Of(Now - (74 * Hour), Now - (5 * Hour)));
        Assert.Equal("290 hours (12 days) without a hardware error or crash", Of(Now - (400 * Hour), null)); // older than the logbook
    }

    [Fact]
    public void CleanSince_IsTheNewestIncident_OrTheStartOfTheLogbook()
    {
        var clean = Message(logbookFrom: Now - (30L * 24 * Hour), lastWhea: null, lastCrash: null);
        Assert.Equal(Now - (30L * 24 * Hour), StabilityText.CleanSinceUnixMs(clean));
        Assert.False(StabilityText.HasIncidents(clean));

        var whea = Message(Now - (30L * 24 * Hour), lastWhea: Now - (5 * Hour), lastCrash: Now - (50 * Hour));
        Assert.Equal(Now - (5 * Hour), StabilityText.CleanSinceUnixMs(whea));
        Assert.True(StabilityText.HasIncidents(whea));

        var crash = Message(Now - (30L * 24 * Hour), lastWhea: Now - (50 * Hour), lastCrash: Now - (2 * Hour));
        Assert.Equal(Now - (2 * Hour), StabilityText.CleanSinceUnixMs(crash));
    }

    [Theory]
    [InlineData(0, "0 minutes")]
    [InlineData(1, "1 minute")]
    [InlineData(59, "59 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(37 * 60 + 59, "37 hours")]
    [InlineData(290 * 60, "290 hours (12 days)")]
    [InlineData(-5, "0 minutes")]
    public void Duration_ReadsNaturally(int minutes, string expected)
    {
        Assert.Equal(expected, StabilityText.Duration(TimeSpan.FromMinutes(minutes), CultureInfo.InvariantCulture));
    }

    private static StabilityMessage Message(long logbookFrom, long? lastWhea, long? lastCrash) =>
        new(0, logbookFrom, 0, 0, lastWhea, lastCrash, [], [], [], null, false);
}
