using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>What the top says against what is marked on screen: they must never contradict each other, though the top waits for what lasts.</summary>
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
            HasUncountedMarks = _watch.HasUncounted,
            HasFreshMarks = _watch.HasUncountedNow,
        });
    }

    /// <summary>The same readings for a few seconds: then they count.</summary>
    private StatusReport Settled(int second, List<ShownReading> readings, params RaisedAlert[] alerts)
    {
        Look(second, readings, alerts);
        return Look(second + 3, readings, alerts);
    }

    [Fact]
    public void MemoryAndDrives_CountLikeAnyMark_AndSayThatTheyNeverNotify()
    {
        var report = Look(0, [Package(60), Vram(6.8), Ram(40), Drive(93)]);

        Assert.Equal((StatusSeverity.Critical, "Samsung 990 PRO used space is 93 %, critical from 90 %. 1 more alert.", "Show all"),
            (report.Line.Severity, report.Line.Text, report.Line.Action?.Text));
        Assert.Equal("1 critical, 1 warning", report.Header.Text);
        Assert.Equal(new StatusBadge(AlertLevel.Critical, "1 critical"), report.Badge);
        Assert.Equal(new StatusAlertRow("vram", AlertLevel.Warning, "VRAM used is 85 % (6.8 of 8 GB), warns at 80 %.", "Sends no notifications.",
            new(StatusActionKind.ShowGraph, "Show graph", "vram"), null), report.Alerts[1]);
        Assert.Equal(StatusActionKind.ShowGraph, report.Alerts[0].Action?.Kind); // nothing to silence, also when critical

        Assert.Equal("All 4 sensors reading, none past a limit.", Settled(1, [Package(60), Vram(5), Ram(40), Drive(70)]).Line.Text);
    }

    /// <summary>While a hardware read is late the same numbers come again: they count like an alert does, but end nothing.</summary>
    [Fact]
    public void ARepeatedReading_StartsWhatIsCounted_ButDoesntEndIt()
    {
        static ShownReading Again(double value) => Package(value) with { IsRepeated = true };
        Look(0, [Package(60)]);
        Look(1, [Package(90)]);
        Look(2, [Again(90)]);
        Assert.True(_watch.HasUncounted); // marked on screen, not counted yet
        Assert.Equal("1 warning", Look(4, [Again(90)]).Header.Text);
        Assert.Equal("1 warning", Look(9, [Package(90)]).Header.Text);
        Look(10, [Package(60)]);
        Assert.Equal("1 warning", Look(16, [Again(60)]).Header.Text);

        var other = new LimitWatchTests(); // with the alert a repeat raised, at once
        other.Look(0, [Package(60)]);
        Assert.Equal("1 critical", other.Look(2, [Again(97)], new RaisedAlert("pkg", AlertLevel.Critical, Start)).Header.Text);
    }

    [Fact]
    public void TheApprovedPicture_PackageCoreHotSpotAndVram()
    {
        var hotSpot = new ShownReading(new("hot", SensorKind.Temperature, HardwareKind.Gpu, "GPU Hot Spot") { Rule = new() { SensorId = "hot", WarningAbove = 95 } }, "gpu", 96);
        var report = Look(0, [Package(97), Core(97), Core(61, 2), hotSpot, Vram(6.8)], new("pkg", AlertLevel.Critical, Start), new("hot", AlertLevel.Warning, Start));

        Assert.Equal("2 critical, 2 warnings", report.Header.Text);
        Assert.StartsWith("CPU package is 97 °C, critical from 95 °C.", report.Line.Text, StringComparison.Ordinal); // the one with an alert leads
        Assert.Equal(["CPU package is 97 °C, critical from 95 °C.", "P-Core 5 is 97 °C, critical from 95 °C.", "GPU hot spot is 96 °C, warns at 95 °C.", "VRAM used is 85 % (6.8 of 8 GB), warns at 80 %."],
            report.Alerts.Select(a => a.Text));
        Assert.Equal(["Silence until it clears", "Show graph", "Show graph", "Show graph"], report.Alerts.Select(a => a.Action?.Text));
    }

    [Fact]
    public void ASectionsOwnSettingsDecide()
    {
        var late = SectionColours.Default with { NearMaxWarn = 90, NearMaxCritical = 95 };
        Assert.Equal("All within limits", Look(0, [Vram(6.8, late)]).Header.Text);
        Assert.Equal("All sensors reading", Settled(1, [Vram(7.9, SectionColours.Default with { NearMax = SectionColours.Off })]).Header.Text);

        // Shown twice with different settings: one mark is on screen, so one is counted.
        Assert.Equal("1 warning", Settled(10, [Vram(6.8, late), Vram(6.8)]).Header.Text);
    }

    [Fact]
    public void ATilesOwnLimit_CountsBesideTheSensorsRule()
    {
        var tile = Package(75) with { Facts = Package(75).Facts with { TileWarning = 70 } };
        var row = Assert.Single(Look(0, [tile, Package(75)]).Alerts);
        Assert.Equal(("CPU package is 75 °C, warns at 70 °C.", "Since 9:12 PM. Sends no notifications."), (row.Text, row.Detail));
    }

    [Fact]
    public void UsedMemoryInTwoUnits_IsOneProblem() =>
        Assert.Equal("1 warning", Look(0, [VramPercent(85), Vram(6.8)]).Header.Text);

    /// <summary>Also when the app starts with it: the mark is there, and the alert comes only with the third reading.</summary>
    [Fact]
    public void TheFirstLook_DoesNotWaitForTheAlert()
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
        var report = Settled(7, [Package(84)], alert);
        Assert.Equal((StatusSeverity.Info, "CPU package is back at 84 °C, critical from 95 °C. Its alert ends once it is clearly back.", "Back within limits"),
            (report.Line.Severity, report.Line.Text, report.Header.Text));
        Assert.Null(report.Badge);
        var row = Assert.Single(report.Alerts);
        Assert.Equal((StatusSeverity.Info, "Silence until it clears"), (row.Mark, row.Action?.Text));

        // Critical is over, the warning isn't: the triangle's level, but its reminders can still be stopped.
        report = Settled(20, [Package(94)], alert);
        Assert.Equal(("1 warning", "CPU package is 94 °C, warns at 85 °C."), (report.Header.Text, report.Alerts[0].Text));
        Assert.Equal(StatusActionKind.Silence, report.Alerts[0].Action?.Kind);
    }

    [Fact]
    public void AReadingThatKeepsCrossingItsLimit_KeepsItsStart()
    {
        Look(0, [Ram(80)]);
        Assert.Empty(Settled(10, [Ram(79)]).Alerts);
        Assert.Equal("RAM used is 81 %, warns at 80 %.", Settled(55, [Ram(81)]).Alerts[0].Text);
        var report = Settled(67, [Ram(79)]);
        Assert.Equal("RAM used is back at 79 %, warns at 80 %. It keeps coming back.", report.Line.Text);
        Assert.Equal("Back within limits", report.Header.Text);
        Assert.Empty(Look(75, [Ram(79) with { Facts = Ram(79).Facts with { Colours = SectionColours.Default with { NearMax = SectionColours.Off } } }]).Alerts); // switched off meanwhile
        Assert.Equal("All within limits", Look(140, [Ram(79)]).Header.Text);
        Look(140, [Package(60)]);
        Settled(141, [Package(90)]);
        Settled(150, [Package(60)]);
        Assert.StartsWith("Since 9:14 PM.", Settled(160, [Package(90)]).Alerts[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAlertThatLostItsReading_StandsAsItWas()
    {
        var alert = new RaisedAlert("pkg", AlertLevel.Critical, Start);
        Assert.Equal("1 critical", Look(0, [Package(null)], alert).Header.Text);
        Assert.Equal("1 critical", Look(1, [], alert).Header.Text);
    }

    // ---- Lasting against short -----------------------------------------------------------------------------------------

    [Fact]
    public void ManyHotCores_CountAsOne_NamedAfterTheHottest()
    {
        var hot = Look(0, [Package(97), Core(95.5, 1), Core(97, 5), Core(96, 8), Core(90, 2)], new RaisedAlert("pkg", AlertLevel.Critical, Start));
        Assert.Equal("2 critical", hot.Header.Text);
        Assert.Equal("CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. 1 more alert.", hot.Line.Text);
        Assert.Equal(("core5", "P-Core 5 is 97 °C, critical from 95 °C.", "Since 9:12 PM. Stands for all cores. Sends no notifications."),
            (hot.Alerts[1].SensorId, hot.Alerts[1].Text, hot.Alerts[1].Detail));

        // Another one gets hotter: the row stays with its core while that is as bad.
        Assert.Equal("core5", Look(1, [Package(97), Core(98, 1), Core(95.2, 5)]).Alerts[1].SensorId);
        Assert.Equal("core1", Look(2, [Package(97), Core(98, 1), Core(80, 5)]).Alerts[1].SensorId);

        // Two processors are two.
        Assert.Equal("2 warnings", new LimitWatchTests().Look(0, [Core(90, 1), Core(90, 2) with { HardwareId = "cpu2" }]).Header.Text);
    }

    [Fact]
    public void ACoreWithItsOwnAlert_IsAnAlertLikeAnyOther()
    {
        var own = Core(97) with { Facts = Core(97).Facts with { Rule = new() { SensorId = "core5", WarningAbove = 85, CriticalAbove = 95 } } };
        var report = Look(0, [Core(96, 1), Core(96, 2), own], new RaisedAlert("core5", AlertLevel.Critical, Start));
        Assert.Equal("2 critical", report.Header.Text);
        Assert.Equal("Silence until it clears", report.Alerts.Single(a => a.SensorId == "core5").Action?.Text);
    }

    /// <summary>A game: every second another core, and sometimes the package, is past its limit for one reading.</summary>
    [Fact]
    public void ShortSpikes_ChangeNothingAtTheTop_ButItClaimsNothingWrong()
    {
        Assert.Equal(("All 5 sensors reading, none past a limit.", "All within limits"), Words(Look(0, Spike(-1))));
        for (var second = 2; second <= 300; second++)
        {
            var report = Look(second, Spike(second));
            Assert.Equal(("All 5 sensors reading.", "All sensors reading"), Words(report));
            Assert.Equal((StatusSeverity.Calm, StatusSeverity.Calm), (report.Line.Severity, report.Header.Severity));
            Assert.Empty(report.Alerts);
            Assert.Null(report.Badge);
        }

        Assert.Equal("All sensors reading", Look(359, Spike(-1)).Header.Text);
        Assert.Equal("All within limits", Look(360, Spike(-1)).Header.Text);

        List<ShownReading> Spike(int second) =>
            [Package(second > 0 && second % 2 == 0 ? 97 : 80), .. Enumerable.Range(1, 4).Select(i => Core(second > 0 && second % 2 == 0 && second / 2 % 4 == i - 1 ? 96 : 78, i))];
        static (string, string) Words(StatusReport report) => (report.Line.Text, report.Header.Text);
    }

    [Fact]
    public void ShortDips_ChangeNothingEither()
    {
        for (var second = 0; second < 100; second++)
        {
            var report = Look(second, [Core(second % 5 == 4 ? 80 : 90)]);
            Assert.Equal(("1 warning", 1), (report.Header.Text, report.Alerts.Count));
            Assert.Equal(StatusSeverity.Warning, report.Line.Severity);
        }
    }

    /// <summary>Different cores in turn, but always one: the processor is hot, and that is one item.</summary>
    [Fact]
    public void CoresTakingTurns_CountAsLasting()
    {
        Look(0, [Core(70, 1), Core(70, 2)]);
        Look(1, [Core(90, 1), Core(70, 2)]);
        Look(2, [Core(70, 1), Core(90, 2)]);
        Look(3, [Core(90, 1), Core(70, 2)]);
        Assert.Equal("1 warning", Look(4, [Core(70, 1), Core(90, 2)]).Header.Text);
    }

    [Fact]
    public void ASlowPoll_NeedsASecondReading()
    {
        _watch.Stays = TimeSpan.FromSeconds(7.5);
        Look(0, [Package(60)]);
        Assert.Equal("All sensors reading", Look(5, [Package(97)]).Header.Text);
        Assert.Equal("All sensors reading", Look(9, [Package(97)]).Header.Text); // the same reading, looked at again
        Assert.Equal("1 critical", Look(13, [Package(97)]).Header.Text);
    }

    // ---- Full memory and drives ------------------------------------------------------------------------------------------

    [Fact]
    public void AFullDrive_LeavesTheLineToEverythingElse_ButIsCounted()
    {
        List<ShownReading> full = [Package(60), Drive(93)];
        Assert.Equal("Samsung 990 PRO used space is 93 %, critical from 90 %.", Look(0, full).Line.Text);

        var report = Look(3, [Package(90), Drive(93)], new RaisedAlert("pkg", AlertLevel.Warning, Start));
        Assert.Equal((StatusSeverity.Warning, "CPU package is 90 °C, warns at 85 °C. Since 9:12 PM. 1 more alert."), (report.Line.Severity, report.Line.Text));
        Assert.Equal("1 critical, 1 warning", report.Header.Text);
        Assert.Equal(new StatusBadge(AlertLevel.Critical, "1 critical"), report.Badge);
        Assert.Equal(["drive", "pkg"], report.Alerts.Select(a => a.SensorId)); // the list: worst first
    }

    /// <summary>
    /// Every reading at every moment: what lasts is counted, one per processor's cores; nothing is counted that wasn't marked
    /// just now; and the words "within limits" never stand beside a mark.
    /// </summary>
    [Fact]
    public void TheTopNeverContradictsTheMarks()
    {
        var random = new Random(7);
        var tracker = new AlertTracker("pkg");
        var since = Start;
        var past = new List<(int Critical, int Warnings)>();
        double[] level = [70, 70, 70, 70, 70, 70];
        for (var second = 0; second < 4000; second++)
        {
            double Near(int i, double limit) => level[i] = random.Next(8) == 0 ? limit + (random.NextDouble() * 6) - 3 : level[i];
            var cores = new[] { Core(Near(1, 86)), Core(Near(5, 95), 6) };
            List<ShownReading> readings = [Package(Near(0, random.Next(2) == 0 ? 85 : 95)), .. cores, Vram(Near(2, 80) / 12.5), Ram(Near(3, 90)), Drive(Near(4, 77))];
            if (tracker.Update(PackageRule, readings[0].Value, second * 1000) is not null)
            {
                since = Start.AddSeconds(second);
            }

            var report = tracker.Level == AlertLevel.Normal ? Look(second, readings) : Look(second, readings, new RaisedAlert("pkg", tracker.Level, since));
            var marks = readings.Except(cores).Select(LimitWatch.LevelOf).Append(cores.Max(LimitWatch.LevelOf)).ToList();
            past.Add((marks.Count(m => m == AlertLevel.Critical), marks.Count(m => m == AlertLevel.Warning)));
            var counted = (Critical: report.Alerts.Count(a => a.Mark == StatusSeverity.Critical), Warnings: report.Alerts.Count(a => a.Mark == StatusSeverity.Warning));

            string[] parts = [.. counted.Critical > 0 ? [$"{counted.Critical} critical"] : Array.Empty<string>(), .. counted.Warnings > 0 ? [$"{counted.Warnings} warning{(counted.Warnings == 1 ? "" : "s")}"] : Array.Empty<string>()];
            if (parts.Length > 0)
            {
                Assert.Equal(string.Join(", ", parts), report.Header.Text);
            }

            if (marks.Exists(m => m != AlertLevel.Normal))
            {
                Assert.NotEqual("All within limits", report.Header.Text);
                Assert.DoesNotContain(", none ", report.Line.Text, StringComparison.Ordinal);
            }

            if (past.Count >= 4 && past.TakeLast(4).Distinct().Count() == 1 && readings.All(r => LimitWatch.LevelOf(r) == _lastLevels.GetValueOrDefault(r.Facts.Id).Level && second - _lastLevels[r.Facts.Id].Since >= 3))
            {
                Assert.Equal((past[^1].Critical, past[^1].Warnings), counted);
            }

            foreach (var reading in readings.Where(r => !_lastLevels.TryGetValue(r.Facts.Id, out var last) || last.Level != LimitWatch.LevelOf(r)))
            {
                _lastLevels[reading.Facts.Id] = (LimitWatch.LevelOf(reading), second);
            }

            Assert.Equal(counted.Critical > 0 ? AlertLevel.Critical : counted.Warnings > 0 ? AlertLevel.Warning : AlertLevel.Normal, report.Badge?.Level ?? AlertLevel.Normal);
        }
    }

    private readonly Dictionary<string, (AlertLevel Level, int Since)> _lastLevels = new(StringComparer.Ordinal);
}
