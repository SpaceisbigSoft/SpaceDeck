using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

/// <summary>Sections, the sidebar's rows and the cooler screen in the new look.</summary>
public sealed class SectionLookTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string Cooler = "lianli:/LianLi/0";

    /// <summary>A store with a processor of two cores, a graphics card and a cooler, on the stage's thread.</summary>
    internal sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc()
        {
            AppSettings.UseDirectory(_folder); // names of hardware seen by other tests don't belong here
            Store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
            ReadingStates.Attach(Store); // the cores' limits
            Store.ApplyCatalog(new SensorCatalog(1,
                [
                    new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                    new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                    new HardwareInfo(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli"),
                ],
                [
                    S(Cpu, "P-Core #1", SensorKind.Clock), S(Cpu, "P-Core #1", SensorKind.Temperature), S(Cpu, "E-Core #1", SensorKind.Clock), S(Cpu, "E-Core #1", SensorKind.Temperature),
                    S(Cpu, "CPU Package", SensorKind.Temperature), S(Cpu, "CPU Total", SensorKind.Load), S(Cpu, "CPU Package", SensorKind.Power),
                    S(Card, "GPU Core", SensorKind.Temperature), S(Card, "GPU Core", SensorKind.Load), S(Card, "GPU Memory Used", SensorKind.SmallData), S(Card, "GPU Memory Total", SensorKind.SmallData),
                    S(Card, "GPU Fan", SensorKind.Fan),
                    S(Cooler, "Coolant", SensorKind.Temperature), S(Cooler, "Pump", SensorKind.Fan),
                ]));
            Store.ShowSettling(false);
            foreach (var (hardware, name, kind, value) in new[]
            {
                (Cpu, "P-Core #1", SensorKind.Clock, 5400f), (Cpu, "P-Core #1", SensorKind.Temperature, 56), (Cpu, "E-Core #1", SensorKind.Clock, 4300), (Cpu, "E-Core #1", SensorKind.Temperature, 52),
                (Cpu, "CPU Package", SensorKind.Temperature, 69), (Cpu, "CPU Total", SensorKind.Load, 34), (Cpu, "CPU Package", SensorKind.Power, 95),
                (Card, "GPU Core", SensorKind.Temperature, 78), (Card, "GPU Core", SensorKind.Load, 50), (Card, "GPU Memory Used", SensorKind.SmallData, 5222), (Card, "GPU Memory Total", SensorKind.SmallData, 8192),
                (Card, "GPU Fan", SensorKind.Fan, 1620),
                (Cooler, "Pump", SensorKind.Fan, 2910),
            })
            {
                Set(hardware, name, kind, value);
            }

            this[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = Id(Cpu, "CPU Package", SensorKind.Temperature), WarningAbove = 85, CriticalAbove = 95 };
        }

        public SensorStore Store { get; }

        public SensorItem this[string hardware, string name, SensorKind kind] => Store.SensorsById[Id(hardware, name, kind)];

        public void Set(string hardware, string name, SensorKind kind, float value) =>
            this[hardware, name, kind].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

        public static string Id(string hardware, string name, SensorKind kind) => $"{hardware}/{kind}/{name}";

        public void Dispose()
        {
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }

        private static SensorInfo S(string hardware, string name, SensorKind kind) => new(Id(hardware, name, kind), hardware, name, kind, "", "lhm", null);
    }

    private static TileSpec Section(string kind, params string[] bars) => new()
    {
        Type = WidgetType.Section,
        Section = kind,
        Accent = 3,
        BarRows = [.. bars],
        BarNumberRows = [.. bars],
    };

    private static SectionLookRow Row(SectionLook look, string key) => look.Rows.First(r => r.Row.Key == key);

    [Fact]
    public void ACore_TakesThePackagesLimits_ForItsMarkOnly() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = new TileViewModel(Section("cpu", "Temperature"), pc.Store, null!);
        var look = tile.Section!.Look;
        Assert.Equal(("CPU", "Core i9-14900K"), (look.PartName, look.DeviceName));
        var core = Row(look, "P-Core 1");
        Assert.Equal(("5,400 MHz", "56 °C"), (core.Second!.Text.Replace('.', ','), core.Last!.Text));
        Assert.Equal((BarState.Normal, false, null), (core.Mark, core.Last.IsStrong, core.Last.Line));

        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 97);

        Assert.Equal((BarState.Critical, true), (core.Mark, core.Last.IsStrong));
        Assert.NotNull(core.Last.Line);
        Assert.Same(SkinManager.Brush("Skin.Text"), core.Last.TextBrush); // ink, not red
        Assert.Null(pc[Cpu, "P-Core #1", SensorKind.Temperature].Rule);

        pc[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", Enabled = false };
        Assert.Equal(BarState.Normal, core.Mark); // the user's alert is off: no limit
    });

    [Theory]
    [InlineData(SectionColours.Ink)]
    [InlineData(SectionColours.SameAsBar)]
    [InlineData(SectionColours.Own)]
    public void PastALimit_TheNumberIsInk_InEveryNumberColour(string colour) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = Section("cpu", "Temperature");
        spec.TextColor = colour;
        spec.TextAccent = 1;
        using var tile = new TileViewModel(spec, pc.Store, null!);
        var cell = Row(tile.Section!.Look, "Temperature").Bar!;
        var normal = colour switch { SectionColours.Ink => "Skin.Text", SectionColours.Own => "Skin.Series.1", _ => "Skin.Series.3" };
        Assert.Same(SkinManager.Brush(normal), cell.TextBrush);

        pc.Set(Cpu, "CPU Package", SensorKind.Temperature, 97);
        Assert.Equal(BarState.Critical, cell.State.State);
        Assert.Same(SkinManager.Brush("Skin.Text"), cell.TextBrush);
        Assert.Null(cell.Line); // the bar shows it
    });

    [Fact]
    public void TheCard_HasItsMemoryBeforeTheLoad_AndRenamedAndHiddenRowsStay() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = Section("gpu");
        spec.Labels = new Dictionary<string, string> { ["Fan"] = "Card fan" };
        using var tile = new TileViewModel(spec, pc.Store, null!);
        Assert.Equal(["Temperature", "VRAM used", "Load", "Card fan"], tile.Section!.Look.Rows.Select(r => r.Label));
        Assert.Equal(["Temperature", "Load", "VRAM used", "Card fan"], tile.Section.Rows.Select(r => r.Label)); // classic as before
        Assert.Matches("^5[.,]1 of 8 GB$", Row(tile.Section.Look, "VRAM used").Last!.Text);

        spec.HiddenRows = ["Load"];
        using var without = new TileViewModel(spec, pc.Store, null!);
        Assert.Equal(["Temperature", "VRAM used", "Card fan"], without.Section!.Look.Rows.Select(r => r.Label));
    });

    [Fact]
    public void AMissingReading_SaysSoInWords_AndAllOfThemShowDashes() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        using var tile = new TileViewModel(Section("cpu", "Coolant"), pc.Store, null!);
        var coolant = Row(tile.Section!.Look, "Coolant").Bar!;
        Assert.Equal(("No reading", true, true), (coolant.Text, coolant.IsInWords, coolant.HasBar));
        Assert.True(double.IsNaN(coolant.Fraction));
    });

    /// <summary>A wrong binding path or a mistake in a template only shows when the view is used.</summary>
    [Theory]
    [InlineData(true, 246)]
    [InlineData(true, 160)]
    [InlineData(false, 246)]
    public void SectionTiles_LoadWithoutBindingErrors(bool newLook, double width) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 97);
        using var cpu = new TileViewModel(Section("cpu", "Temperature", "Coolant", "Load", "Power"), pc.Store, null!);
        using var gpu = new TileViewModel(Section("gpu", "Temperature", "Load", "VRAM used"), pc.Store, null!);
        var gone = Section("gpu");
        (gone.Hardware, gone.HardwareName) = ("lhm:/gpu-nvidia/7", "NVIDIA GeForce GT 1030");
        using var missing = new TileViewModel(gone, pc.Store, null!);
        var canvas = new DashboardCanvas();
        StackPanel Make()
        {
            var panel = new StackPanel();
            foreach (var tile in new[] { cpu, gpu, missing })
            {
                panel.Children.Add(newLook
                    ? new SectionView { DataContext = tile, IsPlain = true }
                    : new ContentControl { Content = tile, ContentTemplate = (DataTemplate)canvas.Resources["Tile.Section.Classic"] });
            }

            return panel;
        }

        var errors = WpfApp.Show(Make, width, 1200, shown =>
        {
            if (!newLook)
            {
                return;
            }

            var panel = (StackPanel)shown;
            var view = (SectionView)panel.Children[0];
            Assert.Equal(width < 200, view.IsNarrow);
            var bars = Descendants<StepBar>(view).Count(b => b.IsVisible || b.ActualWidth > 0);
            Assert.Equal(width < 200 ? 0 : 4, bars);
            Assert.InRange(view.ActualHeight, 22 + (20 * 6) + 6, 22 + (20 * 6) + 8); // heading, six rows of 20 px, the gap before the E-core
            Assert.Contains(Descendants<TextBlock>((SectionView)panel.Children[2]), t => t.Text == "Not found: GT 1030");
        });

        // The classic template asks its canvas whether it may offer a button; without one that is the only complaint.
        BindingErrors.AssertNone(newLook ? errors : errors.Where(e => !BindingErrors.IsMissingCanvas(e)));
    });

    [Theory]
    [InlineData(6, 5, CoolerTileLayout.Main)]
    [InlineData(3, 3, CoolerTileLayout.Small)]
    [InlineData(6, 3, CoolerTileLayout.Line)]
    public void CoolerNumbers_LoadWithoutBindingErrors(int columns, int rows, CoolerTileLayout layout) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.BigNumber, ColSpan = columns, RowSpan = rows, ShowMinMax = false, Title = "CPU package", Sensors = [Pc.Id(Cpu, "CPU Package", SensorKind.Temperature)] };
        using var tile = new TileViewModel(spec, pc.Store, null!, fillNumbers: true);
        Assert.Equal((layout, "69", "°C"), (tile.Screen.Sizes.Layout, tile.Screen.Number, tile.Screen.Unit));
        Assert.Equal(layout == CoolerTileLayout.Main ? 0.85 : double.NaN, tile.Screen.Mark, 3);
        pc.Set(Cpu, "CPU Package", SensorKind.Temperature, 97);
        Assert.Equal((BarState.Critical, layout == CoolerTileLayout.Line), (tile.Screen.State, tile.Screen.Line is not null));

        BindingErrors.AssertNone(WpfApp.Show(() => new ScreenNumberView { DataContext = tile }, (columns * GridLayout.ColumnPitchPx) - GridLayout.GapPx, (rows * GridLayout.RowPitchPx) - GridLayout.GapPx));
        spec.Sensors = ["gone"];
        using var missing = new TileViewModel(spec, pc.Store, null!, fillNumbers: true);
        Assert.False(missing.Screen.HasNumber);
        Assert.StartsWith("Not found", missing.Screen.Message, StringComparison.Ordinal);
        BindingErrors.AssertNone(WpfApp.Show(() => new ScreenNumberView { DataContext = missing }, 400, 200));
    });

    /// <summary>Its symbol stood beside the title only.</summary>
    [Fact]
    public void ACoolerNumberWithoutATitle_StillHasItsSymbol() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.BigNumber, ColSpan = 6, RowSpan = 5, ShowMinMax = false, Title = "", Sensors = [Pc.Id(Cpu, "CPU Package", SensorKind.Temperature)] };
        using var tile = new TileViewModel(spec, pc.Store, null!, fillNumbers: true);
        pc.Set(Cpu, "CPU Package", SensorKind.Temperature, 97);
        Assert.False(tile.HasTitle);
        BindingErrors.AssertNone(WpfApp.Show(() => new ScreenNumberView { DataContext = tile }, 400, 300, view =>
        {
            var mark = Assert.Single(Marks(view), m => m.IsVisible && m.ActualWidth > 0);
            Assert.Equal(BarState.Critical, mark.State);
        }));

        static IEnumerable<StateMark> Marks(DependencyObject top) => Enumerable.Range(0, System.Windows.Media.VisualTreeHelper.GetChildrenCount(top))
            .Select(i => System.Windows.Media.VisualTreeHelper.GetChild(top, i))
            .SelectMany(c => c is StateMark mark ? [mark] : Marks(c));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheEditorAndTheBuilder_LoadInBothLooks(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        var editor = new TileEditorWindow(new TileEditorViewModel(pc.Store, Section("gpu", "Load")));
        var builder = new SidebarBuilderWindow(new SidebarBuilderViewModel(pc.Store, 3));
        foreach (var window in new Window[] { editor, builder })
        {
            var content = (FrameworkElement)window.Content!;
            window.Content = null; // only what is in it: nothing appears on the screen
            NameScope.SetNameScope(content, NameScope.GetNameScope(window)); // its buttons look for the window by name
            var errors = WpfApp.Show(() =>
            {
                content.DataContext = window.DataContext;
                return content;
            }, 940, 1400, shown => Assert.Equal(newLook, Descendants<BarChoicesView>(shown).Any(v => v.ActualHeight > 0)));
            BindingErrors.AssertNone(newLook ? errors : errors.Where(e => !BindingErrors.IsWpfsOwn(e)));
            window.Close();
        }
    });

    /// <summary>Every kind of tile in the new editor: no wrong binding, the look's own words, and what was saved stays.</summary>
    [Fact]
    public void TheNewEditor_ShowsAndKeepsEveryKindOfTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var sensors = pc.Store.Sensors.Where(s => s.HardwareId == Card).Take(2).Select(s => s.Id).ToList();
        foreach (var type in Enum.GetValues<WidgetType>())
        {
            var spec = new TileSpec
            {
                Type = type, Title = "Mine", Text = type is WidgetType.Label or WidgetType.Text ? "{1}" : null, Accent = 3, Decimals = 1, WindowSeconds = 900, ShowMinMax = false,
                Section = type == WidgetType.Section ? "gpu" : null, Sensors = TileSpec.NeedsNoSensor(type) ? [] : TileSpec.IsMultiSensor(type) ? sensors : [sensors[0]],
                Warning = 80, Critical = 90,
            };
            var model = new TileEditorViewModel(pc.Store, spec);
            var errors = WpfApp.Show(() => new TileEditorView { DataContext = model }, 980, 680, shown =>
            {
                Assert.DoesNotContain(Descendants<TextBlock>(shown), t => t.Text is "Widget" or "Fans & pump" or "Voltage rails" or "Ink (default)" or "Color 1");
                Assert.Equal(3, model.Bars.Accent.Value); // the list of named colours changed nothing by showing
            });
            BindingErrors.AssertNone(errors);
            model.SaveCommand.Execute(null);
            var saved = model.Result!;
            Assert.Equal((spec.Type, spec.Title, spec.Text, spec.Accent, spec.Decimals, spec.WindowSeconds, spec.ShowMinMax, spec.Warning, spec.Critical),
                (saved.Type, saved.Title, saved.Text, saved.Accent, saved.Decimals, saved.WindowSeconds, saved.ShowMinMax, saved.Warning, saved.Critical));
            Assert.Equal(spec.Sensors, saved.Sensors);
        }
    });

    /// <summary>A group's bars are always solid, so it isn't asked for their style; the style it was saved with stays.</summary>
    [Fact]
    public void AGroup_HasNoBarStyles_InTheEditor() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part, BarStyle = SectionBars.Steps10 };
        var model = new TileEditorViewModel(pc.Store, spec);
        BindingErrors.AssertNone(WpfApp.Show(() => new TileEditorView { DataContext = model }, 980, 680, shown =>
        {
            bool HasStyles() => Descendants<RadioButton>(shown).Any(r => r.Content is "Large steps" && r.ActualWidth > 0);
            Assert.False(HasStyles());
            model.SectionLayout = model.Layouts[0];
            WpfApp.Settle();
            shown.UpdateLayout();
            Assert.True(HasStyles());
            model.SectionLayout = model.Layouts[1];
        }));
        model.SaveCommand.Execute(null);
        Assert.Equal(SectionBars.Steps10, model.Result!.BarStyle);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRenameWindow_LoadsInBothLooks(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        using var model = new SensorEditViewModel(pc.Store.Sensors[0], pc.Store.Customizations, pc.Store.TemperatureUnit);
        var window = new SensorEditWindow(model);
        Assert.Equal(newLook ? "Rename or correct a sensor" : "Customize sensor", window.Title);
        var content = (FrameworkElement)window.Content!;
        window.Content = null;
        var errors = WpfApp.Show(() =>
        {
            content.DataContext = model;
            return content;
        }, 460, 600, shown => Assert.Equal(newLook, Descendants<SensorEditView>(shown).Any()));
        BindingErrors.AssertNone(errors);
        window.Close();
    });

    [Fact]
    public void SavingAnUntouchedSection_ChangesNothing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = Section("gpu", "Load", "VRAM used");
        (spec.BarStyle, spec.NearMax, spec.NearMaxWarn, spec.TextColor, spec.TextAccent) = (SectionBars.Steps2, SectionColours.Top, 70, SectionColours.Own, 2);
        spec.HiddenRows = ["Fan"];
        var editor = new TileEditorViewModel(pc.Store, spec);
        Assert.True(new SectionChoiceConverter().Convert(editor.Bars.BarStyle, typeof(bool), "steps5 steps2", System.Globalization.CultureInfo.InvariantCulture) is true);
        Assert.Equal("70 %", editor.Bars.FirstStart);
        editor.SaveCommand.Execute(null);

        var saved = editor.Result!;
        Assert.Equal((spec.BarStyle, spec.NearMax, spec.NearMaxWarn, spec.NearMaxCritical, spec.TextColor, spec.TextAccent, spec.Accent),
            (saved.BarStyle, saved.NearMax, saved.NearMaxWarn, saved.NearMaxCritical, saved.TextColor, saved.TextAccent, saved.Accent));
        Assert.Equal(spec.BarRows!.Order(), saved.BarRows!);
        Assert.Equal(spec.HiddenRows, saved.HiddenRows);
    });

    /// <summary>85 °C stays 85 °C, also when the tile's first sensor is another kind than the one it was made with.</summary>
    [Fact]
    public void ATilesLimits_KeepTheirTemperature_WhenAnotherSensorComesFirst() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Store.TemperatureUnit = SpaceDeck.Core.Formatting.TemperatureUnit.Fahrenheit;
        var temperature = Pc.Id(Card, "GPU Core", SensorKind.Temperature);
        var load = Pc.Id(Card, "GPU Core", SensorKind.Load);
        SensorItem Sensor(string id) => pc.Store.SensorsById[id];

        var list = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.List, Sensors = [temperature, load], Warning = 85 });
        Assert.Equal("185", list.WarningText);
        list.RemoveCommand.Execute(Sensor(temperature)); // the load comes first now
        Assert.Equal("85", list.WarningText);
        list.SaveCommand.Execute(null);
        Assert.Equal(85, list.Result!.Warning);

        // A box that wasn't touched gives back exactly what it had, and a number that only °F makes too large is none.
        var exact = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.BigNumber, Sensors = [temperature], Warning = 29.4567891, Critical = 95 });
        exact.SaveCommand.Execute(null);
        Assert.Equal((29.4567891, 95), (exact.Result!.Warning, exact.Result.Critical));
        var huge = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.BigNumber, Sensors = [temperature] }) { CriticalText = 1.7e308.ToString(System.Globalization.CultureInfo.CurrentCulture) };
        huge.SaveCommand.Execute(null);
        Assert.Null(huge.Result);

        // Made for a sensor that is gone.
        var gone = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.BigNumber, Sensors = ["gone"], Warning = 85 });
        gone.PickCommand.Execute(gone.Rows.First(r => r.Sensor.Id == temperature));
        Assert.Equal("185", gone.WarningText);
        gone.SaveCommand.Execute(null);
        Assert.Equal(85, gone.Result!.Warning!.Value, 6);
    });

    [Fact]
    public void ANumberInABoxThatIsGone_DoesNotStopSaving() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var editor = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.BigNumber, Sensors = [Pc.Id(Card, "GPU Core", SensorKind.Load)] }) { ScaleMaxText = "much" };
        editor.SaveCommand.Execute(null);
        Assert.Null(editor.Result);
        editor.Widget = editor.Widgets.First(w => w.Type == WidgetType.Chart); // has no scale boxes
        editor.SaveCommand.Execute(null);
        Assert.Null(editor.Result!.ScaleMax);
    });

    [Fact]
    public void TheBuilder_LeavesAnUntouchedSectionOnItsDefaults() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var group = new TileSpec { Type = WidgetType.Section, Section = "cpu", Hardware = Cpu, Layout = SectionLayouts.Part };
        var builder = new SidebarBuilderViewModel(pc.Store, 3, new DashboardDocument { Tiles = [group] });
        var choice = builder.Choices.First(c => c.Candidate.Kind == Sections.Cpu);
        Assert.Equal((true, false), (choice.Options.First(o => o.Key == "vcore").IsChecked, choice.Options.First(o => o.Key == "coolant").IsChecked));
        builder.CreateCommand.Execute(null);
        Assert.Null(builder.Result!.Tiles.First(t => t.Section == "cpu").Rows);
        choice.Options.First(o => o.Key == "vcore").IsChecked = false;
        builder.CreateCommand.Execute(null);
        Assert.DoesNotContain("vcore", builder.Result!.Tiles.First(t => t.Section == "cpu").Rows!);
    });

    /// <summary>A silent cooler is a problem in the sidebar too; a graphics card may be switched off to save power.</summary>
    [Fact]
    public void ALostCoolantReading_HasTheTriangle_AndACardsHasNot() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Set(Cooler, "Coolant", SensorKind.Temperature, 28);
        using var cpu = new TileViewModel(Section("cpu", "Coolant"), pc.Store, null!);
        using var gpu = new TileViewModel(Section("gpu", "Temperature"), pc.Store, null!);
        TileSpec Number(string hardware, string name) => new() { Type = WidgetType.BigNumber, ColSpan = 6, RowSpan = 3, Title = name, Sensors = [Pc.Id(hardware, name, SensorKind.Temperature)] };
        using var onCooler = new TileViewModel(Number(Cooler, "Coolant"), pc.Store, null!, fillNumbers: true);
        using var cardOnCooler = new TileViewModel(Number(Card, "GPU Core"), pc.Store, null!, fillNumbers: true);
        var coolant = Row(cpu.Section!.Look, "Coolant");
        Assert.Equal(BarState.Normal, coolant.Mark);
        for (var i = 0; i < SpaceDeck.Core.Alerts.SensorAdvisories.StaleAfterMissedReadings; i++)
        {
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            pc[Cooler, "Coolant", SensorKind.Temperature].Update(null, 28, 28, now);
            pc[Card, "GPU Core", SensorKind.Temperature].Update(null, 78, 78, now);
        }

        Assert.Equal((BarState.Warning, true), (coolant.Mark, coolant.Bar!.IsInWords));
        Assert.Equal(BarState.Normal, Row(gpu.Section!.Look, "Temperature").Mark);
        Assert.Equal((BarState.Warning, "No reading", true), (onCooler.Screen.Sign, onCooler.Screen.Message, onCooler.Screen.Line is null)); // the same on the cooler's dashboard
        Assert.Equal(BarState.Normal, cardOnCooler.Screen.Sign);

        // FanControl was closed: no mark, as in the status line, but the row still says that there is no reading.
        pc.Store.SourceStatuses = [new("lianli", SourceStatus.DeviceNotFound, "FanControl isn't running.")];
        Assert.Equal((BarState.Normal, true), (coolant.Mark, coolant.Bar!.IsInWords));
        Assert.Equal(BarState.Normal, onCooler.Screen.Sign);
        pc.Store.SourceStatuses = [];
        Assert.Equal((BarState.Warning, BarState.Warning), (coolant.Mark, onCooler.Screen.Sign));
        pc.Set(Cooler, "Coolant", SensorKind.Temperature, 29);
        Assert.Equal((BarState.Normal, BarState.Normal), (coolant.Mark, onCooler.Screen.Sign));
    });

    [Fact]
    public void Thresholds_MustBeInOrder() => WpfApp.Run(true, () =>
    {
        var bars = new BarChoicesViewModel { FirstStart = "95 %" };
        Assert.False(bars.Check(out var problem));
        Assert.Contains("above the first", problem, StringComparison.Ordinal);
        bars.NearMax = SectionBarChoices.NearMax(SectionColours.Off);
        Assert.True(bars.Check(out _));
    });

    [Fact]
    public void TheBuilder_GivesNewSectionsBars_AndLeavesTheOthersAlone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var old = Section("cpu");
        old.Hardware = Cpu;
        (old.BarRows, old.BarNumberRows, old.Bars, old.BarStyle) = (null, null, [SectionBars.LoadKey], SectionBars.Solid);
        var builder = new SidebarBuilderViewModel(pc.Store, 3, new DashboardDocument { Tiles = [old] });
        builder.Choices.First(c => c.Candidate.Kind == Sections.Gpu).IsChecked = true;
        builder.CreateCommand.Execute(null);
        var tiles = builder.Result!.Tiles.Where(t => t.Type == WidgetType.Section).ToList();
        Assert.Null(tiles[0].BarRows);
        Assert.Equal([SectionBars.LoadKey], tiles[0].Bars);
        Assert.Equal(SectionBars.Solid, tiles[0].BarStyle);
        Assert.Contains("Load", tiles[1].BarRows!);
        Assert.Equal(tiles[1].BarRows, tiles[1].BarNumberRows);

        builder.Bars.BarStyle = SectionBarChoices.Style(SectionBars.Accent); // chosen for every section
        builder.CreateCommand.Execute(null);
        tiles = [.. builder.Result!.Tiles.Where(t => t.Type == WidgetType.Section)];
        Assert.All(tiles, t => Assert.Equal(SectionBars.Accent, t.BarStyle));
        Assert.Equal([SectionBars.LoadKey], tiles[0].Bars);
        Assert.Equal(3, tiles[0].Accent);
    });

    [Fact]
    public void FittingToTheHeight_StopsAt12Pixels()
    {
        Assert.Equal(12, 13 * ContentSize.SidebarFloor(13), 6);
        Assert.Equal(1, ContentSize.SidebarFloor(12));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var below in Descendants<T>(child))
            {
                yield return below;
            }
        }
    }
}
