using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>What the top says against what is marked on screen: they must never contradict each other.</summary>
public class LimitWatchTests
{
    private static readonly DateTime Start = new(2026, 12, 22, 21, 12, 0);
    private static readonly AlertRule PackageRule = new() { SensorId = "pkg", WarningAbove = 85, CriticalAbove = 95 };

    private readonly LimitWatch _watch = new();

    private static ShownReading Package(double? value) =>
        new(new("pkg", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package") { Rule = PackageRule }, "cpu", value);

    /// <summary>As the app hands it in: a core borrows the processor's rule.</summary>
    private static ShownReading Core(double? value, int number = 5) =>
        new(new($"core{number}", SensorKind.Temperature, HardwareKind.Cpu, $"P-Core #{number}") { Rule = PackageRule }, "cpu", value);

    private static ShownReading Vram(double? gigabytes, SectionColours? colours = null) =>
        new(new("vram", SensorKind.Data, HardwareKind.Gpu, "GPU Memory Used") { Maximum = 8, MaximumIsReal = true, Colours = colours ?? SectionColours.Default }, "gpu", gigabytes);

    private static ShownReading VramPercent(double value) =>
        new(new("lhm:/gpu-nvidia/0/load/3", SensorKind.Load, HardwareKind.Gpu, "GPU Memory"), "gpu", value);

    private static ShownReading Ram(double percent) => new(new("ram", SensorKind.Load, HardwareKind.Memory, "Memory", "Generic Memory"), "ram", percent);

    private static ShownReading Drive(double percent) => new(new("drive", SensorKind.Load, HardwareKind.Storage, "Used Space", "Samsung 990 PRO"), "nvme", percent);

    private StatusReport Look(int second, List<ShownReading> readings, params RaisedAlert[] alerts)
    {
        var now = Start.AddSeconds(second);
        var past = _watch.Update(readings, alerts, now, id => readings.Find(r => r.Facts.Id == id) is { } r
            ? new(StatusNames.For(r.Facts.Name, r.Facts.Kind, r.Facts.Hardware, r.Facts.HardwareName), r.Facts.Kind, r.Value)
            : new("CPU package", SensorKind.Temperature, 97, IsLost: true, LastReading: Start));
        return StatusPicker.Pick(new StatusInput
        {
            Now = now,
            Time = t => t.ToString("h:mm tt", CultureInfo.InvariantCulture),
            Culture = CultureInfo.InvariantCulture,
            HasReadings = true,
            IsConnected = true,
            Sensors = [.. readings.DistinctBy(r => r.Facts.Id).Select(r => new StatusSensor(r.Facts.Id, r.HardwareId, "", r.Facts.Hardware, r.Facts.Kind, r.Facts.Name, r.Facts.Name,
                (float?)r.Value, false, null, _watch.Limited.Contains(r.Facts.Id)))],
            Alerts = past,
        });
    }

    [Fact]
    public void MemoryAndDrives_CountLikeAnyMark_AndSayThatTheyNeverNotify()
    {
        var report = Look(0, [Package(60), Vram(6.8), Ram(40), Drive(93)]);

        Assert.Equal((StatusSeverity.Critical, "Samsung 990 PRO used space is 93 %, critical from 90. Since 9:12 PM. 1 more alert.", "Show all"),
            (report.Line.Severity, report.Line.Text, report.Line.Action?.Text));
        Assert.Equal("1 critical, 1 warning", report.Header.Text);
        Assert.Equal(new StatusBadge(AlertLevel.Critical, "1 critical"), report.Badge);
        Assert.Equal(new StatusAlertRow("vram", AlertLevel.Warning, "VRAM used is 6.8 of 8 GB, warns at 80 %.", "Since 9:12 PM. Sends no notifications.",
            new(StatusActionKind.ShowGraph, "Show graph", "vram"), null), report.Alerts[1]);
        Assert.Equal(StatusActionKind.ShowGraph, report.Alerts[0].Action?.Kind); // nothing to silence, also when critical

        Assert.Equal("All 4 sensors reading, none past a limit.", Look(1, [Package(60), Vram(5), Ram(40), Drive(70)]).Line.Text);
    }

    [Fact]
    public void TheApprovedPicture_PackageCoreHotSpotAndVram()
    {
        var hotSpot = new ShownReading(new("hot", SensorKind.Temperature, HardwareKind.Gpu, "GPU Hot Spot") { Rule = new() { SensorId = "hot", WarningAbove = 95 } }, "gpu", 96);
        var report = Look(0, [Package(97), Core(97), Core(61, 2), hotSpot, Vram(6.8)], new("pkg", AlertLevel.Critical, Start), new("hot", AlertLevel.Warning, Start));

        Assert.Equal("2 critical, 2 warnings", report.Header.Text);
        Assert.StartsWith("CPU package is 97 °C, critical from 95.", report.Line.Text, StringComparison.Ordinal); // the one with an alert leads
        Assert.Equal(["CPU package is 97 °C, critical from 95.", "P-Core 5 is 97 °C, critical from 95.", "GPU hot spot is 96 °C, warns at 95.", "VRAM used is 6.8 of 8 GB, warns at 80 %."],
            report.Alerts.Select(a => a.Text));
        Assert.Equal(["Silence until it clears", "Show graph", "Show graph", "Show graph"], report.Alerts.Select(a => a.Action?.Text));
    }

    [Fact]
    public void ASectionsOwnSettingsDecide()
    {
        var late = SectionColours.Default with { NearMaxWarn = 90, NearMaxCritical = 95 };
        Assert.Equal("All within limits", Look(0, [Vram(6.8, late)]).Header.Text);
        Assert.Equal("All sensors reading", Look(1, [Vram(7.9, SectionColours.Default with { NearMax = SectionColours.Off })]).Header.Text);

        // Shown twice with different settings: one mark is on screen, so one is counted.
        Assert.Equal("1 warning", Look(2, [Vram(6.8, late), Vram(6.8)]).Header.Text);
    }

    [Fact]
    public void ATilesOwnLimit_CountsBesideTheSensorsRule()
    {
        var tile = Package(75) with { Facts = Package(75).Facts with { TileWarning = 70 } };
        var row = Assert.Single(Look(0, [tile, Package(75)]).Alerts);
        Assert.Equal(("CPU package is 75 °C, warns at 70.", "Since 9:12 PM. Sends no notifications."), (row.Text, row.Detail));
    }

    [Fact]
    public void UsedMemoryInTwoUnits_IsOneProblem() =>
        Assert.Equal("1 warning", Look(0, [VramPercent(85), Vram(6.8)]).Header.Text);

    /// <summary>The mark comes with the first reading past the limit, the alert only with the third.</summary>
    [Fact]
    public void TheTopDoesNotWaitForTheAlert()
    {
        var report = Look(0, [Package(97)]);
        Assert.Equal("1 critical", report.Header.Text);
        Assert.Equal(("Since 9:12 PM.", "Show graph"), (report.Alerts[0].Detail, report.Alerts[0].Action?.Text)); // no alert to silence yet

        report = Look(3, [Package(97)], new RaisedAlert("pkg", AlertLevel.Critical, Start.AddSeconds(3)));
        Assert.Equal("Silence until it clears", Assert.Single(report.Alerts).Action?.Text);
    }

    /// <summary>The alert ends later than the mark: listed and named, but nothing is counted that isn't marked.</summary>
    [Fact]
    public void AnAlertWhoseReadingIsBack_IsListedNotCounted()
    {
        var alert = new RaisedAlert("pkg", AlertLevel.Critical, Start);
        Look(0, [Package(97)], alert);
        var report = Look(10, [Package(84)], alert);
        Assert.Equal((StatusSeverity.Info, "CPU package is back at 84 °C, critical from 95. Its alert ends once it is clearly back.", "Back within limits"),
            (report.Line.Severity, report.Line.Text, report.Header.Text));
        Assert.Null(report.Badge);
        var row = Assert.Single(report.Alerts);
        Assert.Equal((StatusSeverity.Info, "Silence until it clears"), (row.Mark, row.Action?.Text));

        // Critical is over, the warning isn't: the triangle's level, but its reminders can still be stopped.
        report = Look(20, [Package(94)], alert);
        Assert.Equal(("1 warning", "CPU package is 94 °C, warns at 85."), (report.Header.Text, report.Alerts[0].Text));
        Assert.Equal(StatusActionKind.Silence, report.Alerts[0].Action?.Kind);
    }

    [Fact]
    public void AReadingThatKeepsCrossingItsLimit_KeepsItsStart()
    {
        Look(0, [Ram(80)]);
        Look(10, [Ram(79)]);
        Assert.Equal("Since 9:12 PM. Sends no notifications.", Look(60, [Ram(81)]).Alerts[0].Detail);
        var report = Look(70, [Ram(79)]);
        Assert.Equal("RAM used is back at 79 %, warns at 80. It keeps coming back.", report.Line.Text);
        Assert.Equal("Back within limits", report.Header.Text);
        Assert.Empty(Look(75, [Ram(79) with { Facts = Ram(79).Facts with { Colours = SectionColours.Default with { NearMax = SectionColours.Off } } }]).Alerts); // switched off meanwhile
        Assert.Equal("All within limits", Look(140, [Ram(79)]).Header.Text);
    }

    [Fact]
    public void AnAlertThatLostItsReading_StandsAsItWas()
    {
        var alert = new RaisedAlert("pkg", AlertLevel.Critical, Start);
        Assert.Equal("1 critical", Look(0, [Package(null)], alert).Header.Text);
        Assert.Equal("1 critical", Look(1, [], alert).Header.Text);
    }

    /// <summary>Every reading at every moment: the header counts the marks, and the calm words come only without any.</summary>
    [Fact]
    public void TheTopAlwaysCountsTheMarks()
    {
        var random = new Random(7);
        var tracker = new AlertTracker("pkg");
        var since = Start;
        for (var second = 0; second < 2000; second++)
        {
            double Near(double limit) => limit + (random.NextDouble() * 6) - 3;
            List<ShownReading> readings = [Package(Near(random.Next(2) == 0 ? 85 : 95)), Core(Near(86)), Vram(Near(80) / 12.5), Ram(Near(90)), Drive(Near(77))];
            if (tracker.Update(PackageRule, readings[0].Value, second * 1000) is not null)
            {
                since = Start.AddSeconds(second);
            }

            var report = tracker.Level == AlertLevel.Normal ? Look(second, readings) : Look(second, readings, new RaisedAlert("pkg", tracker.Level, since));
            var marks = readings.Select(LimitWatch.LevelOf).ToList();
            var critical = marks.Count(m => m == AlertLevel.Critical);
            var warnings = marks.Count(m => m == AlertLevel.Warning);
            string[] parts = [.. critical > 0 ? [$"{critical} critical"] : Array.Empty<string>(), .. warnings > 0 ? [$"{warnings} warning{(warnings == 1 ? "" : "s")}"] : Array.Empty<string>()];
            if (parts.Length > 0)
            {
                Assert.Equal(string.Join(", ", parts), report.Header.Text);
            }
            else
            {
                Assert.Contains(report.Header.Text, new[] { "All within limits", "Back within limits" });
            }

            Assert.Equal(marks.Max(), report.Badge?.Level ?? AlertLevel.Normal);
            Assert.Equal(critical > 0 ? StatusSeverity.Critical : warnings > 0 ? StatusSeverity.Warning : report.Header.Severity, report.Line.Severity);
            Assert.Equal((critical, warnings), (report.Alerts.Count(a => a.Mark == StatusSeverity.Critical), report.Alerts.Count(a => a.Mark == StatusSeverity.Warning)));
        }
    }
}
