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

    private List<AlertLevel> Levels(params double?[] values) => [.. values.Select(v => _held.Next(_limits, v))];
}
