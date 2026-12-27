using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Tests;

/// <summary>The "Closest to limit" and "Warnings" tiles.</summary>
public sealed class LimitsTilesTests
{
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string Core = Card + "/temperature/0";
    private const string HotSpot = Card + "/temperature/1";
    private const string Vram = Card + "/load/3";
    private const string Memory = "lhm:/ram";
    private const string Ram = Memory + "/load/0";
    private const string Clock = Card + "/clock/0";

    /// <summary>A PC with an alert service and a status, on the calling thread, without the real settings.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly AlertService _alerts;

        public Pc()
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, customizations);
            ReadingStates.Attach(Store);
            var fans = new FanProfileService(settings);
            var linker = new SensorLinker(customizations, settings);
            var tray = WpfApp.SilentTray();
            _alerts = new AlertService(Store, settings, tray, linker, new NtfyService(settings));
            var dashboards = new DashboardViewModel(Store, fans, new DashboardRepository(Path.Combine(_folder, "dashboards")), new DialogService(Store, settings, fans), settings, linker);
            var recorder = new RecordingService(Store);
            Status = new StatusLineService(Store, _alerts, new AutomationService(settings, fans, Store, _alerts, recorder), recorder, dashboards);
            ActiveWarningsTile.Attach(Status, Done.Add, Edited.Add);
            Store.ApplyCatalog(new SensorCatalog(1,
                [
                    new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                    new HardwareInfo(Memory, "Generic Memory", HardwareKind.Memory, null, "lhm"),
                ],
                [
                    new SensorInfo(Core, Card, "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
                    new SensorInfo(HotSpot, Card, "GPU Hot Spot", SensorKind.Temperature, "°C", "lhm", null),
                    new SensorInfo(Vram, Card, "GPU Memory", SensorKind.Load, "%", "lhm", null),
                    new SensorInfo(Ram, Memory, "Memory", SensorKind.Load, "%", "lhm", null),
                    new SensorInfo(Clock, Card, "GPU Core", SensorKind.Clock, "MHz", "lhm", null),
                ]));
            Store.ShowSettling(false);
            Read(Core, 40);
            Read(HotSpot, 57);
            Read(Vram, 87);
            Read(Ram, 72);
            Read(Clock, 2700);
        }

        public SensorStore Store { get; }

        public StatusLineService Status { get; }

        public List<StatusAction> Done { get; } = [];

        public List<SensorItem> Edited { get; } = [];

        public void Read(string id, float? value) => Store.SensorsById[id].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

        public TileViewModel Tile(WidgetType type, int colSpan, int rowSpan) => new(new TileSpec { Type = type, ColSpan = colSpan, RowSpan = rowSpan }, Store, null!);

        public void Dispose()
        {
            _alerts.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    [Fact]
    public void AMemoryTemperatureThatIsSwitchedOff_IsNoWarning() => WpfApp.Run(true, () =>
    {
        const string stick = Memory + "/dimm/1";
        using var pc = new Pc();
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Memory, "Generic Memory", HardwareKind.Memory, null, "lhm"), new HardwareInfo(stick, "Stick", HardwareKind.Memory, null, "lhm")],
        [
            new SensorInfo(Ram, Memory, "Memory", SensorKind.Load, "%", "lhm", null),
            new SensorInfo(stick + "/temperature/0", stick, "DIMM #1", SensorKind.Temperature, "°C", "lhm", null),
        ]));
        pc.Store.ShowSettling(false);
        pc.Store.LastUpdate = DateTime.Now;
        pc.Read(stick + "/temperature/0", 40);
        for (var i = 0; i < 5; i++)
        {
            pc.Read(stick + "/temperature/0", null);
        }

        bool Warns()
        {
            pc.Status.OpenDashboardId = Guid.NewGuid().ToString(); // looks again
            WpfApp.Settle();
            return pc.Status.Line.Text.Contains("DIMM", StringComparison.Ordinal) || pc.Status.Header.Severity == StatusSeverity.Warning;
        }

        Assert.True(Warns());
        pc.Store.CollectorStatus = new(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: false, GpuEnabled: true);
        Assert.False(Warns());
        Assert.Equal("Switched off", pc.Store.SensorsById[stick + "/temperature/0"].State.Text);
        pc.Store.CollectorStatus = null; // the connection is down: the last word holds
        Assert.Equal("Switched off", pc.Store.SensorsById[stick + "/temperature/0"].State.Text);
        pc.Read(stick + "/temperature/0", 41);
        Assert.Same(ReadingState.Live, pc.Store.SensorsById[stick + "/temperature/0"].State);
    });

    [Fact]
    public void Warnings_NameLimitsThatCantWarn() => WpfApp.Run(true, () =>
    {
        const string Unwatched = "Not found: My card. Its limits don’t work.";
        using var pc = new Pc();
        ActiveWarningsTile.Attach(pc.Status, pc.Done.Add, pc.Edited.Add, () => Unwatched);
        using var tile = pc.Tile(WidgetType.ActiveWarnings, 5, 2);
        pc.Status.Alerts.Clear();
        pc.Status.Line = new(StatusSeverity.Calm, "All 5 sensors reading.");
        tile.Warnings!.Refresh();
        Assert.Equal((Unwatched, StatusSeverity.Info), (tile.Warnings.CalmText, tile.Warnings.CalmMark));

        pc.Status.Line = new(StatusSeverity.Critical, "No readings since 9:14 PM.");
        tile.Warnings.Refresh();
        Assert.Equal("No readings since 9:14 PM.", tile.Warnings.CalmText); // that goes first
    });

    [Fact]
    public void Closest_ShowsEachReadingAgainstItsOwnWarning() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(WidgetType.ClosestToLimit, 7, 2);
        var closest = tile.Closest!;
        Assert.Equal(["VRAM", "RAM", "Hot spot", "GPU core"], closest.Shown.Select(r => r.Name)); // no clock
        Assert.Equal(["past it", "90 %", "60 %", "50 %"], closest.Shown.Select(r => r.ShareText));
        var vram = closest.Shown[0];
        Assert.Equal((1d, true, BarState.Warning, "87 %", "87 % · warns at 80"), (vram.Position, vram.IsPast, vram.State, vram.ValueText, vram.DetailText));

        // The same objects, moved: a bar must not jump to another reading's place.
        var core = closest.Shown[3];
        pc.Read(Core, 80); // at its limit: ahead at once, and not only after ten seconds
        closest.Refresh();
        Assert.Same(core, closest.Shown[1]);
        pc.Read(Core, 79);
        closest.Refresh();
        Assert.Same(core, closest.Shown[1]);
        Assert.Equal((false, BarState.Warning), (core.IsPast, core.State)); // the mark stays a little, the words don't
        Assert.Same(vram, closest.Shown[0]);
        closest.Fits = 2;
        Assert.Equal(["VRAM", "GPU core"], closest.Shown.Select(r => r.Name));

        // In °F the share is still measured from 0 °C.
        pc.Store.TemperatureUnit = SpaceDeck.Core.Formatting.TemperatureUnit.Fahrenheit;
        Assert.Equal(("99 %", "174 °F"), (core.ShareText, core.ValueText));
    });

    /// <summary>Around 1 MB/s it would go to KB/s and back; the sensor's own text keeps its unit.</summary>
    [Fact]
    public void Closest_WritesATransferRateAsTheSensorDoes() => WpfApp.Run(true, () =>
    {
        const string adapter = "lhm:/nic/0";
        const string rate = adapter + "/throughput/0";
        using var pc = new Pc();
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(adapter, "Ethernet", HardwareKind.Network, null, "lhm")],
            [new SensorInfo(rate, adapter, "Download Speed", SensorKind.Throughput, "B/s", "lhm", null)]));
        pc.Store.SensorsById[rate].Rule = new AlertRule { SensorId = rate, WarningAbove = 2 * 1024 * 1024 };
        pc.Read(rate, 1.2f * 1024 * 1024);
        using var tile = pc.Tile(WidgetType.ClosestToLimit, 7, 2);
        pc.Read(rate, 0.95f * 1024 * 1024);
        tile.Closest!.Refresh();
        var row = Assert.Single(tile.Closest.Shown);
        Assert.Equal(pc.Store.SensorsById[rate].DisplayValue, row.ValueText);
        Assert.EndsWith(" MB/s", row.ValueText, StringComparison.Ordinal);

        var before = row.ValueText;
        pc.Read(rate, null); // one missed reading
        tile.Closest.Refresh();
        Assert.Equal(before, row.ValueText);
    });

    [Fact]
    public void Closest_NamesAReadingThatIsGone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(WidgetType.ClosestToLimit, 7, 2);
        for (var i = 0; i < SensorAdvisories.StaleAfterMissedReadings; i++)
        {
            pc.Read(HotSpot, null);
        }

        tile.Closest!.Refresh();
        Assert.Equal("No reading: Hot spot", tile.Closest.Caption);
        Assert.DoesNotContain("Hot spot", tile.Closest.Shown.Select(r => r.Name));
    });

    [Fact]
    public void Closest_LeavesOutWhatIsSwitchedOff() => WpfApp.Run(true, () =>
    {
        const string stick = Memory + "/dimm/1";
        const string temperature = stick + "/temperature/0";
        using var pc = new Pc();
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(stick, "Stick", HardwareKind.Memory, null, "lhm")],
            [new SensorInfo(temperature, stick, "DIMM #1", SensorKind.Temperature, "°C", "lhm", null)]));
        pc.Store.SensorsById[temperature].Rule = new AlertRule { SensorId = temperature, WarningAbove = 85 };
        using var tile = pc.Tile(WidgetType.ClosestToLimit, 7, 2);
        pc.Read(temperature, 40);
        for (var i = 0; i < SensorAdvisories.StaleAfterMissedReadings; i++)
        {
            pc.Read(temperature, null);
        }

        tile.Closest!.Refresh();
        Assert.StartsWith("No reading: ", tile.Closest.Caption, StringComparison.Ordinal);
        pc.Store.CollectorStatus = new(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: false, GpuEnabled: true);
        Assert.DoesNotContain("No reading:", tile.Closest.Caption, StringComparison.Ordinal);
    });

    [Fact]
    public void Warnings_AreTheRowsOfActiveNow_WithTheirButtons() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(WidgetType.ActiveWarnings, 5, 2);
        var warnings = tile.Warnings!;
        pc.Status.Alerts.Clear();
        pc.Status.Alerts.Add(Row(Core, AlertLevel.Critical, new(StatusActionKind.Silence, "Silence until it clears", Core)));
        pc.Status.Alerts.Add(Row(Vram, AlertLevel.Warning, new(StatusActionKind.ShowGraph, "Show graph", Vram)));
        warnings.Refresh();
        Assert.Equal((2, true, StatusSeverity.Critical, ""), (warnings.Count, warnings.HasWarnings, warnings.Mark, warnings.MoreText));
        Assert.Equal(["Show graph", "Edit limit", "Silence"], warnings.Shown[0].Actions.Select(a => a.Text));
        Assert.Equal(["Show graph"], warnings.Shown[1].Actions.Select(a => a.Text)); // its limit is the section's
        Assert.Equal("Since 9:12 PM.", warnings.Shown[0].ShortDetail);

        foreach (var action in warnings.Shown[0].Actions)
        {
            warnings.RunCommand.Execute(action);
        }

        Assert.Equal([StatusActionKind.ShowGraph, StatusActionKind.Silence], pc.Done.Select(a => a.Kind));
        Assert.Equal(Core, Assert.Single(pc.Edited).Id);

        warnings.Fits = 1;
        Assert.Equal(("and 1 more", true), (warnings.MoreText, warnings.HasMore));

        pc.Status.Alerts.Clear();
        warnings.Refresh();
        Assert.Null(warnings.First);
        Assert.False(warnings.HasWarnings);
        Assert.NotEmpty(warnings.CalmText);
    });

    private static StatusAlertItem Row(string id, AlertLevel level, StatusAction action) =>
        new(new StatusAlertRow(id, level, $"{id} is past its limit.", "Since 9:12 PM. Silencing stops reminders. The mark stays.", action, null) { Since = "Since 9:12 PM." }) { Hardware = "NVIDIA GeForce RTX 3060 Ti" };

    /// <summary>Both looks, from the smallest size to a tall one, with and without something to show.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTiles_LoadWithoutBindingErrors(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        foreach (var (type, colSpan, rowSpan) in new[]
        {
            (WidgetType.ClosestToLimit, 7, 2), (WidgetType.ClosestToLimit, 4, 5), (WidgetType.ActiveWarnings, 5, 2), (WidgetType.ActiveWarnings, 3, 2), (WidgetType.ActiveWarnings, 5, 5),
        })
        {
            using var tile = pc.Tile(type, colSpan, rowSpan);
            WpfApp.Settle();
            foreach (var isEmpty in new[] { false, true })
            {
                // Again once it is shown: the status fills its list itself every second.
                void Fill()
                {
                    pc.Status.Alerts.Clear();
                    if (!isEmpty)
                    {
                        pc.Status.Alerts.Add(Row(Core, AlertLevel.Critical, new(StatusActionKind.Silence, "Silence until it clears", Core)));
                        pc.Status.Alerts.Add(Row("problem:gpu", AlertLevel.Warning, new(StatusActionKind.ShowChecks, "Show checks")));
                        pc.Status.Alerts.Add(Row(Vram, AlertLevel.Warning, new(StatusActionKind.ShowGraph, "Show graph", Vram)));
                    }

                    tile.Warnings?.Refresh();
                }

                Fill();
                BindingErrors.AssertNone(WpfApp.Show(() => View(tile), (colSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx, (rowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx, shown =>
                {
                    Fill();
                    WpfApp.Settle();
                    var panel = Below(shown).OfType<FitPanel>().First();
                    if (type == WidgetType.ClosestToLimit)
                    {
                        Assert.Equal(tile.Closest!.Fits, panel.Fits);
                        Assert.Equal(Math.Min(4, panel.Fits), tile.Closest.Shown.Count);
                    }
                    else if (!isEmpty)
                    {
                        Assert.Equal(tile.Warnings!.Fits, panel.Fits);
                        Assert.Equal(Math.Min(3, panel.Fits), tile.Warnings.Shown.Count);
                        Assert.Equal(rowSpan == 2, tile.Warnings.HasMore); // two rows: the worst, and how many more
                        Assert.Contains(Below(shown).OfType<Button>(), b => b.ActualWidth > 0 && b.Command == tile.Warnings.RunCommand && b.CommandParameter is StatusAction);
                    }
                }));
            }
        }
    });

    /// <summary>Beside its button in the smallest tile, "No readings since 9:14 PM." goes on in a second line instead of losing its time.</summary>
    [Fact]
    public void Warnings_InASmallTile_WrapTheirSentence() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(WidgetType.ActiveWarnings, 3, 2);
        const string Sentence = "No readings since Dec 17, 9:14 PM. Nothing is checked.";
        void Fill()
        {
            pc.Status.Alerts.Clear();
            pc.Status.Alerts.Add(new(new StatusAlertRow("problem:readings", AlertLevel.Critical, Sentence, "", new(StatusActionKind.StartService, "Start service"), null)));
            tile.Warnings!.Refresh();
        }

        Fill();
        WpfApp.Show(() => View(tile), (3 * GridLayout.ColumnPitchPx) - GridLayout.GapPx, (2 * GridLayout.RowPitchPx) - GridLayout.GapPx, shown =>
        {
            Fill();
            WpfApp.Settle();
            var text = Assert.Single(Below(shown).OfType<TextBlock>(), t => t.Text == Sentence);
            Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
            Assert.True(text.ActualHeight > 1.5 * text.FontSize * text.FontFamily.LineSpacing, $"{text.ActualHeight}");
        });
    });

    /// <summary>
    /// The long one makes room for only one, and without it there seems to be room for two: that must not go on without end.
    /// </summary>
    [Fact]
    public void Warnings_AShortAndALongSentence_ComeToRest() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(WidgetType.ActiveWarnings, 4, 3);
        var warnings = tile.Warnings!;
        var changes = 0;
        warnings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveWarningsTile.Fits) && ++changes == 30)
            {
                pc.Status.Alerts.Clear(); // or the test would never end
                warnings.Refresh();
            }
        };
        void Fill()
        {
            pc.Status.Alerts.Clear();
            pc.Status.Alerts.Add(new(new StatusAlertRow(Core, AlertLevel.Critical, "GPU core is 96 °C, critical from 95.", "", new(StatusActionKind.ShowGraph, "Show graph", Core), null)));
            pc.Status.Alerts.Add(new(new StatusAlertRow("problem:coolant", AlertLevel.Warning,
                "No coolant reading since Dec 17, 9:14 PM. The motherboard’s temperature header reads a different value, so the limit on the coolant isn’t checked.",
                "", new(StatusActionKind.ShowChecks, "Show checks"), null)));
            warnings.Refresh();
        }

        Fill();
        WpfApp.Show(() => View(tile), (4 * GridLayout.ColumnPitchPx) - GridLayout.GapPx, (3 * GridLayout.RowPitchPx) - GridLayout.GapPx, shown =>
        {
            Fill();
            WpfApp.Settle();
            Assert.InRange(changes, 1, 6);
            Assert.Equal((1, "and 1 more"), (warnings.Shown.Count, warnings.MoreText));

            // The long one is over: the panel is told, although it never saw it.
            pc.Status.Alerts.RemoveAt(1);
            pc.Status.Alerts.Add(new(new StatusAlertRow(Vram, AlertLevel.Warning, "VRAM is 87 %.", "", new(StatusActionKind.ShowGraph, "Show graph", Vram), null)));
            warnings.Refresh();
            WpfApp.Settle();
            Assert.Equal((2, ""), (warnings.Shown.Count, warnings.MoreText));
        });
    });

    /// <summary>
    /// The same dashboard on the page and in a window of its own, one with less room: each wrote its own number over the other's
    /// without end, and nothing else ran any more. "Closest to limit" goes by the larger one, the warnings by the smaller, so
    /// that "2 more" counts all that are left out anywhere.
    /// </summary>
    [Theory]
    [InlineData(WidgetType.ClosestToLimit, 590, 100, 250, 100)]
    [InlineData(WidgetType.ActiveWarnings, 500, 300, 500, 120)]
    public void ATileInTwoWindows_ComesToRest(WidgetType type, double width, double height, double otherWidth, double otherHeight) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = pc.Tile(type, 5, 5);
        var changes = 0;
        var views = new List<ContentControl>();
        ContentControl Shown()
        {
            views.Add(View(tile));
            return views[^1];
        }

        ((System.ComponentModel.INotifyPropertyChanged?)tile.Closest ?? tile.Warnings!).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "Fits" && ++changes == 60)
            {
                views.ForEach(v => v.Content = null); // or the test would never end
            }
        };
        void Fill()
        {
            pc.Status.Alerts.Clear();
            foreach (var id in new[] { Core, Vram, "problem:gpu" })
            {
                pc.Status.Alerts.Add(Row(id, AlertLevel.Warning, new(StatusActionKind.ShowChecks, "Show checks")));
            }

            tile.Warnings?.Refresh();
        }

        int Listed() => tile.Closest?.Fits ?? tile.Warnings!.Fits;

        Fill();
        WpfApp.Show(Shown, width, height, first =>
        {
            Fill();
            WpfApp.Settle();
            var alone = Listed();
            WpfApp.Show(Shown, otherWidth, otherHeight, second =>
            {
                Fill();
                WpfApp.Settle();
                Assert.InRange(changes, 0, 8);
                var (large, small) = (Below(first).OfType<FitPanel>().First().Fits, Below(second).OfType<FitPanel>().First().Fits);
                Assert.True(large > small, $"{large} and {small}");
                Assert.Equal(type == WidgetType.ClosestToLimit ? large : small, Listed());
            });
            WpfApp.Settle();
            Assert.Equal(alone, Listed()); // the second one is closed
        });
    });

    [Fact]
    public void FitRoom_GoesByTheViewsThereAre()
    {
        var told = new List<int>();
        object wide = new(), narrow = new();
        var most = new FitRoom(takesMost: true, told.Add);
        most.Set(narrow, 2);
        most.Set(wide, 6);
        most.Set(narrow, 3);
        most.Set(narrow, 0); // not measured yet
        most.Forget(wide);
        most.Forget(narrow); // the last number stays
        Assert.Equal([2, 6, 3], told);

        told.Clear();
        var least = new FitRoom(takesMost: false, told.Add);
        least.Set(wide, 6);
        least.Set(narrow, 2);
        least.Set(wide, 6);
        least.Forget(narrow);
        Assert.Equal([6, 2, 6], told);
    }

    private static ContentControl View(TileViewModel tile)
    {
        var view = new ContentControl { Focusable = false, Content = tile };
        view.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/Styles/Limits.xaml", UriKind.Relative)));
        view.ContentTemplate = Assert.IsType<DataTemplate>(view.TryFindResource("New." + TileTemplateSelector.KeyOf(tile)));
        return view;
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var deeper in Below(child))
            {
                yield return deeper;
            }
        }
    }
}
