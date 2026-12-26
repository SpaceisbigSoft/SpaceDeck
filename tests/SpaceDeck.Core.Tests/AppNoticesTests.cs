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

    [Theory]
    // No readings: alerts and everything else on screen are old.
    [InlineData(SystemNoticeRank.NoReadings, true, AlertLevel.Critical, NoticeKind.System)]
    // A critical alert goes before everything else there can be.
    [InlineData(SystemNoticeRank.Error, true, AlertLevel.Critical, NoticeKind.Alerts)]
    [InlineData(SystemNoticeRank.Info, true, AlertLevel.Critical, NoticeKind.Alerts)]
    [InlineData(null, true, AlertLevel.Critical, NoticeKind.Alerts)]
    // Then the user's files, errors, warnings, information.
    [InlineData(SystemNoticeRank.Error, true, AlertLevel.Warning, NoticeKind.Storage)]
    [InlineData(SystemNoticeRank.Error, false, AlertLevel.Warning, NoticeKind.System)]
    [InlineData(SystemNoticeRank.Info, false, AlertLevel.Warning, NoticeKind.Alerts)]
    [InlineData(SystemNoticeRank.Info, false, AlertLevel.Normal, NoticeKind.System)]
    [InlineData(null, false, AlertLevel.Normal, NoticeKind.PausedAutomation)]
    // A replay's alerts aren't about this PC.
    [InlineData(SystemNoticeRank.Replay, false, AlertLevel.Critical, NoticeKind.System)]
    [InlineData(SystemNoticeRank.Replay, true, AlertLevel.Critical, NoticeKind.Storage)]
    public void Pick_ShowsTheMostImportant(SystemNoticeRank? system, bool storage, AlertLevel alerts, NoticeKind shown) =>
        Assert.Equal(shown, AppNotices.Pick(system, storage, alerts, paused: true));

    [Fact]
    public void WithAlerts_AlertsStayInViewBesideALastingError()
    {
        var problem = new AppNotice(NoticeSeverity.Info, "The cooler stopped answering.", null);
        Assert.Same(problem, AppNotices.WithAlerts(problem, null));

        var shown = AppNotices.WithAlerts(problem, AppNotices.ForAlerts([("CPU Package", AlertLevel.Warning)]));
        Assert.Equal(new AppNotice(NoticeSeverity.Warning, "The cooler stopped answering. Also: CPU Package: warning alert.", null), shown);

        var critical = new AppNotice(NoticeSeverity.Critical, "History isn't being saved.", "View");
        Assert.Equal(NoticeSeverity.Critical, AppNotices.WithAlerts(critical, AppNotices.ForAlerts([("SSD", AlertLevel.Warning)])).Severity);
        Assert.Equal("View", AppNotices.WithAlerts(critical, AppNotices.ForAlerts([("SSD", AlertLevel.Warning)])).ActionText);
    }

    [Fact]
    public void ASwappedCard_GoesBeforeTheAlertsItMayHaveMixedUp()
    {
        Assert.Equal(NoticeKind.Swapped, AppNotices.Pick(null, storage: false, AlertLevel.Warning, paused: true, swapped: true));
        Assert.Equal(NoticeKind.Alerts, AppNotices.Pick(null, storage: false, AlertLevel.Critical, paused: true, swapped: true));
        Assert.Equal(NoticeKind.System, AppNotices.Pick(SystemNoticeRank.NoReadings, storage: false, AlertLevel.Normal, paused: false, swapped: true));
        Assert.Equal(NoticeKind.System, AppNotices.Pick(SystemNoticeRank.Replay, storage: false, AlertLevel.Normal, paused: false, swapped: true));
        Assert.Equal(NoticeKind.Swapped, AppNotices.Pick(SystemNoticeRank.Info, storage: false, AlertLevel.Normal, paused: false, swapped: true));
        Assert.Equal("Check…", AppNotices.ForSwapped("x")?.ActionText);
        Assert.Null(AppNotices.ForSwapped(null));
    }

    /// <summary>It can wait for days: a cooler that stopped answering goes first, and warnings are said along with it.</summary>
    [Fact]
    public void ASwappedCard_HidesNoErrorAndNoWarning()
    {
        Assert.Equal(NoticeKind.System, AppNotices.Pick(SystemNoticeRank.Error, storage: false, AlertLevel.Normal, paused: false, swapped: true));
        Assert.Equal(NoticeKind.System, AppNotices.Pick(SystemNoticeRank.Error, storage: false, AlertLevel.Warning, paused: false, swapped: true));
        Assert.Equal(new AppNotice(NoticeSeverity.Warning, "Swapped. Also: SSD: warning alert.", "Check…"),
            AppNotices.WithAlerts(AppNotices.ForSwapped("Swapped.")!, AppNotices.ForAlerts([("SSD", AlertLevel.Warning)])));
    }

    /// <summary>A missing driver lasts for good: the swap is said with it, and "Check…" is there unless the error has a button.</summary>
    [Fact]
    public void AnErrorBesideASwappedCard_SaysBoth()
    {
        var swapped = AppNotices.ForSwapped("Swapped.");
        var history = new AppNotice(NoticeSeverity.Critical, "History isn't being saved.", null);
        Assert.Equal(history with { Text = "History isn't being saved. Also: Swapped.", ActionText = "Check…" }, AppNotices.WithAlerts(history, null, swapped));

        var driver = new AppNotice(NoticeSeverity.Critical, "No driver.", "Get PawnIO");
        Assert.Equal(driver with { Text = "No driver. Also: SSD: warning alert. Swapped." },
            AppNotices.WithAlerts(driver, AppNotices.ForAlerts([("SSD", AlertLevel.Warning)]), swapped));
    }

    [Fact]
    public void Pick_NothingToShow() =>
        Assert.Equal(NoticeKind.None, AppNotices.Pick(null, storage: false, AlertLevel.Normal, paused: false));

    [Fact]
    public void Pick_NewLimitsComeLast()
    {
        Assert.Equal(NoticeKind.NewLimits, AppNotices.Pick(null, storage: false, AlertLevel.Normal, paused: false, newLimits: true));
        Assert.Equal(NoticeKind.PausedAutomation, AppNotices.Pick(null, storage: false, AlertLevel.Normal, paused: true, newLimits: true));
        Assert.Equal(NoticeKind.Alerts, AppNotices.Pick(null, storage: false, AlertLevel.Warning, paused: false, newLimits: true));
        Assert.Equal((NoticeSeverity.Info, "Show limits"), (AppNotices.ForNewLimits("x")!.Severity, AppNotices.ForNewLimits("x")!.ActionText));
        Assert.Null(AppNotices.ForNewLimits(null));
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
