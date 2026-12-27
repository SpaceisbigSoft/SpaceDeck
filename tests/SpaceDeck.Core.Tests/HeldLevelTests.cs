using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class HeldLevelTests
{
    private readonly AlertRule _limits = new() { WarningAbove = 80, CriticalAbove = 90 };
    private readonly HeldLevel _held = new();

    [Fact]
    public void AReadingAtItsLimit_KeepsItsLevel_UntilItIsClearlyBack()
    {
        var (calm, warns, critical) = (AlertLevel.Normal, AlertLevel.Warning, AlertLevel.Critical);
        Assert.Equal([calm, warns, warns, warns, calm, calm, warns, critical, critical, warns, calm], Levels(79.9, 80, 79.9, 78.4, 78.3, 79.9, 80, 90, 89, 88, 60)); // 2 %
    }

    [Fact]
    public void AMissedReading_IsNormal_AndForgetsNothing()
    {
        Assert.Equal([AlertLevel.Warning, AlertLevel.Normal, AlertLevel.Normal, AlertLevel.Warning], Levels(80, null, double.NaN, 79));
        Assert.True(_held.IsMarked);
        _held.Forget();
        Assert.Equal([AlertLevel.Normal], Levels(79));
    }

    /// <summary>The app changes the user's rule in place, so the same object can have other limits.</summary>
    [Fact]
    public void OtherLimits_StartOver()
    {
        Assert.Equal([AlertLevel.Warning], Levels(80));
        _limits.WarningAbove = 81;
        Assert.Equal([AlertLevel.Normal, AlertLevel.Warning], Levels(80, 81));
        _limits.WarningAbove = 80;
        Assert.Equal([AlertLevel.Warning, AlertLevel.Warning], Levels(80, 79));
    }

    [Theory]
    [InlineData(80, 79, AlertLevel.Warning, AlertLevel.Normal)]
    [InlineData(90, 89, AlertLevel.Critical, AlertLevel.Warning)]
    public void ATouchOfALimit_MarksForTenSeconds(double touch, double after, AlertLevel marked, AlertLevel then)
    {
        Assert.Equal([marked, .. Enumerable.Repeat(marked, 9), then, then], Levels([touch, .. Enumerable.Repeat<double?>(after, 11)]));
        Assert.Equal(then != AlertLevel.Normal, _held.IsMarked);
    }

    /// <summary>A value shown again while a read is late: its mark stands, but the ten seconds go on.</summary>
    [Fact]
    public void ARepeatedValue_DoesNotStartTheTimeOver()
    {
        Assert.Equal(AlertLevel.Warning, Next(80));
        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(AlertLevel.Warning, Next(80, isRepeated: true)); // still past it
        }

        Assert.Equal(AlertLevel.Normal, Next(79));

        Next(80);
        Assert.Equal([.. Enumerable.Repeat(AlertLevel.Warning, 9), AlertLevel.Normal], Enumerable.Range(0, 10).Select(_ => Next(79, isRepeated: true)));
    }

    [Fact]
    public void AfterALongSilence_ItStartsOver()
    {
        Next(80);
        _nowMs += 30_000;
        Assert.Equal(AlertLevel.Normal, Next(79));
        Next(80);
        _nowMs += 30_000;
        Next(null);
        Assert.False(_held.IsMarked);
    }

    [Fact]
    public void ARail_IsBackNearerThanTwoPercent()
    {
        var rail = new AlertRule { WarningBelow = 11.4 };
        Assert.Equal([AlertLevel.Warning, AlertLevel.Warning, AlertLevel.Normal], new[] { 11.39, 11.51, 11.53 }.Select(v => _held.Next(rail, v, 12, _nowMs += 1000)));
    }

    private long _nowMs;

    private AlertLevel Next(double? value, bool isRepeated = false)
    {
        _nowMs += 1000;
        var level = _held.Next(_limits, value, null, _nowMs, isRepeated);
        Assert.Equal(level, _held.Next(_limits, value, null, _nowMs, isRepeated)); // asking again changes nothing
        return level;
    }

    private List<AlertLevel> Levels(params double?[] values) => [.. values.Select(v => Next(v))];
}
