using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public class AppNoticesTests
{
    [Fact]
    public void ForAlerts_NoneWithoutActiveAlerts()
    {
        Assert.Null(AppNotices.ForAlerts([]));
        Assert.Null(AppNotices.ForAlerts([("CPU Package", AlertLevel.Normal)]));
    }

    [Fact]
    public void ForAlerts_NamesASingleAlert()
    {
        var notice = AppNotices.ForAlerts([("CPU Package", AlertLevel.Critical)]);

        Assert.NotNull(notice);
        Assert.Equal(NoticeSeverity.Critical, notice.Severity);
        Assert.Equal("CPU Package: critical alert.", notice.Text);
        Assert.Equal("View", notice.ActionText);

        Assert.Equal("GPU Core: warning alert.", AppNotices.ForAlerts([("GPU Core", AlertLevel.Warning)])?.Text);
    }

    [Fact]
    public void ForAlerts_CountsSeveralAndTakesTheHighestSeverity()
    {
        var mixed = AppNotices.ForAlerts([("A", AlertLevel.Warning), ("B", AlertLevel.Critical), ("C", AlertLevel.Warning)]);
        Assert.Equal(NoticeSeverity.Critical, mixed?.Severity);
        Assert.Equal("3 alerts active, 1 critical.", mixed?.Text);

        var warnings = AppNotices.ForAlerts([("A", AlertLevel.Warning), ("B", AlertLevel.Warning)]);
        Assert.Equal(NoticeSeverity.Warning, warnings?.Severity);
        Assert.Equal("2 alerts active (warnings).", warnings?.Text);

        Assert.Equal("2 alerts active, all critical.", AppNotices.ForAlerts([("A", AlertLevel.Critical), ("B", AlertLevel.Critical)])?.Text);
    }

    [Fact]
    public void ForPausedAutomation_OnlyWhileHoldingWithRulesInUse()
    {
        Assert.Null(AppNotices.ForPausedAutomation(holding: false, rulesInUse: true, "14:30"));
        Assert.Null(AppNotices.ForPausedAutomation(holding: true, rulesInUse: false, "14:30"));

        var timed = AppNotices.ForPausedAutomation(holding: true, rulesInUse: true, "14:30");
        Assert.Equal(new AppNotice(NoticeSeverity.Info, "Automation rules are paused until 14:30.", "Resume"), timed);

        Assert.Equal(
            "Automation rules are paused until you resume them.",
            AppNotices.ForPausedAutomation(holding: true, rulesInUse: true, null)?.Text);
    }

    [Fact]
    public void First_PicksTheFirstNoticeThatIsSet()
    {
        var alerts = new AppNotice(NoticeSeverity.Warning, "alerts", "View");
        var paused = new AppNotice(NoticeSeverity.Info, "paused", "Resume");

        Assert.Same(alerts, AppNotices.First(null, alerts, paused));
        Assert.Same(paused, AppNotices.First(null, null, paused));
        Assert.Null(AppNotices.First(null, null));
    }

    [Fact]
    public void SourceProblem_IgnoresAPluginThatNeverConnected()
    {
        SourceStatusEntry[] sources = [new("lhm", SourceStatus.Ok, null), new("lianli", SourceStatus.DeviceNotFound, "Not connected")];

        Assert.Null(AppNotices.SourceProblem(sources, [new("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")]));
        Assert.Equal("lianli", AppNotices.SourceProblem(sources, [new("lianli:/LianLi/0", "Cooler", HardwareKind.Other, null, "lianli")])?.Source);
    }

    [Fact]
    public void SourceProblem_AlwaysShowsAPluginError() =>
        Assert.NotNull(AppNotices.SourceProblem([new("lianli", SourceStatus.Error, "Failed")], []));

    [Fact]
    public void SourceProblem_PicksTheMostSevereAndSkipsTheScreenPipe()
    {
        SourceStatusEntry[] sources =
        [
            new("lianli-screen", SourceStatus.Error, null),
            new("gpu", SourceStatus.DeviceNotFound, null),
            new("lhm", SourceStatus.DriverMissing, null),
        ];

        Assert.Equal("lhm", AppNotices.SourceProblem(sources, [])?.Source);
        Assert.Null(AppNotices.SourceProblem(sources[..1], []));
    }
}
