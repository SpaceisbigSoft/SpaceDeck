using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>The dialogs both looks share: legible, and in the new look with its controls.</summary>
public sealed class DialogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public DialogTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCalculatedSensorsPicker_HasItsNamesInInk(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var model = new CalculatedSensorViewModel(Store(), null);
        Show(new CalculatedSensorWindow(model), window =>
        {
            var name = Assert.Single(All<TextBlock>(window), t => t.Text.Equals("CPU Package", StringComparison.OrdinalIgnoreCase)); // "CPU package" in the new look
            Assert.Same(window.FindResource("Skin.Text"), name.Foreground);
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCalculatedSensorsNames_AreAsBigAsTheirBoxes_InTheNewLook(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var model = new CalculatedSensorViewModel(Store(), null);
        Show(new CalculatedSensorWindow(model), window =>
        {
            var size = newLook ? (double)window.FindResource("Skin.Size.Body") : window.FontSize;
            Assert.Equal((size, size), (All<TextBlock>(window).Single(t => t.Text == "× factor").FontSize, All<TextBlock>(window).Single(t => t.Text == "+ offset").FontSize));
        });
    });

    [Fact]
    public void AMissingInput_IsNamed_AndComesBackOrIsReplaced() => WpfApp.Run(true, () =>
    {
        SensorInfo Info(string id, string name) => new(id, "lhm:/h", name, SensorKind.Power, "W", "lhm", null);
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        void Present(int version, params SensorInfo[] sensors) =>
            store.ApplyCatalog(new SensorCatalog(version, [new HardwareInfo("lhm:/h", "RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")], sensors));
        Present(1, Info("lhm:/a", "A"), Info("lhm:/b", "B"), Info("lhm:/c", "C"));
        Present(2, Info("lhm:/a", "A"), Info("lhm:/c", "C"));

        var sum = new SpaceDeck.Core.Calculated.CalculatedSensor { Name = "Sum", Inputs = ["lhm:/a", "lhm:/b"], Kind = SensorKind.Power };
        using var model = new CalculatedSensorViewModel(store, sum, _ => "lhm:/c");
        Assert.Equal("B (RTX 3060 Ti)", Assert.Single(model.Missing).Name);
        using (var errors = new BindingErrors())
        {
            using var shown = new CalculatedSensorViewModel(store, sum, _ => null); // its own: a window that was never a dialog can't be closed by saving
            Show(new CalculatedSensorWindow(shown), window => Assert.NotNull(Button(window, "Replace…")));
            errors.AssertNone();
        }

        // Switched off: called that, and nothing to replace.
        var off = new SpaceDeck.Core.Calculated.CalculatedSensor { Name = "Off", Inputs = ["lhm:/a", "lhm:/gpu-nvidia/0/power/0"], Kind = SensorKind.Power };
        using (var switched = new CalculatedSensorViewModel(store, off, _ => null))
        {
            Assert.Equal(("missing", true), (switched.Missing[0].Note, switched.Missing[0].CanReplace));
            store.CollectorStatus = new SpaceDeck.Core.Protocol.CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
            Assert.Equal(("switched off", false), (switched.Missing[0].Note, switched.Missing[0].CanReplace));
            store.CollectorStatus = null;
        }

        // It comes back while the window is open: still an input when it is saved.
        Present(3, Info("lhm:/a", "A"), Info("lhm:/b", "B"), Info("lhm:/c", "C"));
        Assert.Empty(model.Missing);
        Assert.Equal(["lhm:/a", "lhm:/b"], model.Chosen.Select(c => c.Id));
        Assert.Same(store.SensorsById["lhm:/a"], model.Chosen[0]);
        model.SaveCommand.Execute(null);
        Assert.Equal(["lhm:/a", "lhm:/b"], model.Result!.Inputs);

        Present(4, Info("lhm:/a", "A"), Info("lhm:/c", "C"));
        model.ReplaceMissingCommand.Execute(Assert.Single(model.Missing));
        Assert.Empty(model.Missing);
        model.SaveCommand.Execute(null);
        Assert.Equal(["lhm:/a", "lhm:/c"], model.Result!.Inputs);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MakeA_IsNotOnTheRowThatIsA_InTheNewLook(bool newLook) => WpfApp.Run(newLook, () =>
    {
        SensorInfo Info(string id, string name) => new(id, "lhm:/h", name, SensorKind.Power, "W", "lhm", null);
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("lhm:/h", "RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")], [Info("lhm:/a", "A"), Info("lhm:/b", "B")]));
        using var model = new CalculatedSensorViewModel(store,
            new SpaceDeck.Core.Calculated.CalculatedSensor { Name = "Sum", Inputs = ["lhm:/a", "lhm:/b"], Kind = SensorKind.Power });
        Show(new CalculatedSensorWindow(model), window =>
        {
            Assert.Equal(newLook ? [] : ["lhm:/a", "lhm:/b"], Offered()); // the order of a sum changes nothing
            Assert.Equal(!newLook, model.InputsLabel.Contains("the first one is A", StringComparison.Ordinal));
            model.SelectedOperation = model.Operations.First(o => o.Operation == SpaceDeck.Core.Calculated.CalcOperation.Difference);
            window.UpdateLayout();
            Assert.Contains("the first one is A", model.InputsLabel, StringComparison.Ordinal);
            string[] Offered() => [.. All<Button>(window).Where(b => b.Content is "Make A" && b.Visibility == Visibility.Visible)
                .Select(b => ((SensorItem)b.DataContext).Id).Order(StringComparer.Ordinal)];
            Assert.Equal(newLook ? ["lhm:/b"] : ["lhm:/a", "lhm:/b"], Offered());
            model.MakeFirstCommand.Execute(store.SensorsById["lhm:/b"]);
            window.UpdateLayout();
            Assert.Equal(newLook ? ["lhm:/a"] : ["lhm:/a", "lhm:/b"], Offered());
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSidebarBuilder_HasTheLooksControls(bool newLook) => WpfApp.Run(newLook, () =>
        Show(new SidebarBuilderWindow(new SidebarBuilderViewModel(Store(), 3)), window =>
        {
            Assert.Same(window.FindResource("Ui.TextBox"), All<TextBox>(window).First(t => t.TemplatedParent is null).Style);
            Assert.All(All<ComboBox>(window), c => Assert.Same(window.FindResource("Ui.ComboBox"), c.Style));
            Assert.All(All<CheckBox>(window), c => Assert.Same(window.FindResource("Ui.CheckBox"), c.Style));
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCalculatedSensorAndReplaceDialogs_HaveTheLooksControls(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var store = Store();
        using var model = new CalculatedSensorViewModel(store, null);
        Show(new CalculatedSensorWindow(model), window =>
        {
            Assert.All(All<TextBox>(window).Where(t => t.TemplatedParent is null), t => Assert.Same(window.FindResource("Ui.TextBox"), t.Style));
            Assert.Same(window.FindResource("Ui.ComboBox"), All<ComboBox>(window).First().Style);
            Assert.Same(window.FindResource("Ui.Button"), Button(window, "Cancel").Style);
            Assert.Same(window.FindResource("Ui.Button.Filled"), Button(window, "Save").Style);
        });
        Show(new RelinkWindow(new RelinkViewModel(store, "lhm:/gone/temperature/0")), window =>
        {
            Assert.Same(window.FindResource("Ui.TextBox"), All<TextBox>(window).First(t => t.TemplatedParent is null).Style);
            Assert.Same(window.FindResource("Ui.Button"), Button(window, "Cancel").Style);
        });
    });

    [Theory]
    [InlineData(false, "(Recordings page)")]
    [InlineData(true, "(History → Recordings)")]
    public void TheRuleDialog_NamesThePlaceOfRecordings_AndHasTheLooksControls(bool newLook, string place) => WpfApp.Run(newLook, () =>
    {
        using var model = new RuleEditorViewModel(Store(), ["Quiet"], [], new AutomationRule { Trigger = TriggerKind.SensorAbove });
        Show(new RuleEditorWindow(model), window =>
        {
            Assert.Contains(All<TextBlock>(window), t => t.Text.EndsWith(place, StringComparison.Ordinal));
            Assert.Same(window.FindResource("Ui.TextBox"), All<TextBox>(window).First(t => t.TemplatedParent is null).Style);
            Assert.Same(window.FindResource("Ui.ComboBox"), All<ComboBox>(window).First().Style);
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecordingsNumbers_StayInInkInTheNewLook_WithTheSymbolAtTheTime(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var summary = new RecordingSummary
        {
            Name = "Game",
            Sensors =
            [
                new RecordingSensorStats("lhm:/a", "Hot Spot", "Card", SensorKind.Temperature, "°C", 40, 80, 96, WarningSeconds: 74, CriticalSeconds: 0),
                new RecordingSensorStats("lhm:/b", "Package", "Chip", SensorKind.Temperature, "°C", 40, 60, 70, WarningSeconds: 0, CriticalSeconds: 0),
            ],
        };
        Show(new RecordingSummaryWindow(new RecordingSummaryViewModel(summary, TemperatureUnit.Celsius)), window =>
        {
            var name = Assert.Single(All<TextBlock>(window), t => t.Text == "Hot Spot");
            Assert.Equal(!newLook, ReferenceEquals(window.FindResource("Skin.Warning"), name.Foreground));
            Assert.Equal(newLook ? ["Warning"] : [], All<StateMark>(window).Where(m => m.IsVisible).Select(m => m.State));
            Assert.Contains(All<TextBlock>(window), t => t.IsVisible && t.Text == RecordingService.Format(TimeSpan.FromSeconds(74)));
        });
    });

    /// <summary>High contrast has larger text: the table too, still without a horizontal scroll bar. The classic look keeps its sizes.</summary>
    [Theory]
    [InlineData("MonochromeDark", true)]
    [InlineData("HighContrast", true)]
    [InlineData("HighContrast", false)]
    public void ARecordingsTable_HasTheSkinsTextSize_InTheNewLook(string skin, bool newLook) => WpfApp.Run(newLook, () =>
    {
        SkinManager.Apply(skin, newLook);
        var summary = new RecordingSummary
        {
            Name = "Game",
            Sensors = [new RecordingSensorStats("lhm:/a", "Hot Spot", "Card", SensorKind.Temperature, "°C", 40, 80, 96, WarningSeconds: 74, CriticalSeconds: 0)],
        };
        var table = new RecordingSummaryWindow(new RecordingSummaryViewModel(summary, TemperatureUnit.Celsius));
        var wanted = table.Width;
        Show(table, window =>
        {
            var list = Assert.Single(All<ListView>(window));
            var columns = ((GridView)list.View).Columns;
            if (!newLook)
            {
                Assert.Equal(900, window.Width);
                Assert.Equal([220, 190, 90, 90, 90, 80, 80], columns.Select(c => c.Width));
                return;
            }

            var size = (double)window.FindResource("Skin.Size.Small");
            Assert.Equal(size, Assert.Single(All<TextBlock>(list), t => t.Text == "Hot Spot").FontSize);
            Assert.Equal(size, Assert.Single(All<TextBlock>(list), t => t.Text == "Hardware").FontSize);
            if (window.ActualWidth >= wanted - 1) // Windows makes it narrower on a small screen (GitHub's has 1,024 pixels): then it scrolls
            {
                Assert.All(All<ScrollViewer>(list), s => Assert.NotEqual(Visibility.Visible, s.ComputedHorizontalScrollBarVisibility));
            }
        });
    });

    [Theory]
    [InlineData(false, "Window & tray.")]
    [InlineData(true, "Start-up and tray.")]
    public void TheCloseQuestion_HasNoAnswerUntilOneIsClicked(bool newLook, string place) => WpfApp.Run(newLook, () =>
    {
        var open = new CloseQuestionWindow(offerStart: true);
        Show(open, window =>
        {
            Assert.EndsWith(place, open.WhereToChange.Text, StringComparison.Ordinal);
            Assert.True(Button(window, "Cancel").IsCancel); // Escape
            Assert.True(Button(window, "Keep running").IsDefault);
            Assert.Same(window.FindResource("Ui.Button"), Button(window, "Close SpaceDeck").Style);
            Assert.False(open.StartBox.IsChecked);
            open.StartBox.IsChecked = true;
            Assert.Equal(((bool?)null, false), (open.KeepRunning, open.StartWithWindows));
        });

        foreach (var (button, keeps) in new[] { ("Keep running", true), ("Close SpaceDeck", false) })
        {
            var question = new CloseQuestionWindow(offerStart: false);
            Show(question, window => Button(window, button).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            Assert.Equal(((bool?)keeps, false), (question.KeepRunning, question.StartWithWindows));
        }
    });

    [Fact]
    public void ATilesLimits_HaveNoEmptyBrackets_BeforeASensorIsChosen() => WpfApp.Run(() =>
    {
        var store = Store();
        var tile = new TileSpec { Type = WidgetType.BigNumber };
        Assert.Equal("Warning / critical at or above", new TileEditorViewModel(store, tile).AtOrAboveLabel);
        tile.Sensors.Add("lhm:/cpu/temperature/0");
        Assert.Equal("Warning / critical at or above (°C)", new TileEditorViewModel(store, tile).AtOrAboveLabel);
    });

    private static SensorStore Store()
    {
        var store = new SensorStore(new CollectorClient("SpaceDeck.App.Tests.None"), new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("lhm:/cpu", "Core i9", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo("lhm:/cpu/temperature/0", "lhm:/cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null)]));
        return store;
    }

    private static void Show(Window window, Action<Window> look)
    {
        (window.Left, window.Top, window.ShowActivated, window.WindowStartupLocation) = (-10000, -10000, false, WindowStartupLocation.Manual);
        using var errors = new BindingErrors();
        window.Show();
        WpfApp.Settle();
        look(window);
        window.Close();
        BindingErrors.AssertNone(errors.Found.Where(e => !BindingErrors.IsWpfsOwn(e)));
    }

    private static Button Button(DependencyObject root, string text) => Assert.Single(All<Button>(root), b => Equals(b.Content, text));

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in All<T>(child))
            {
                yield return inner;
            }
        }
    }
}
