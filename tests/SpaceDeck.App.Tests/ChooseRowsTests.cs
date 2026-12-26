using System.IO;
using System.Windows;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using Pc = SpaceDeck.App.Tests.SectionLookTests.Pc;

namespace SpaceDeck.App.Tests;

/// <summary>"Choose rows…": what it changes in a section, and what it leaves alone.</summary>
public sealed class ChooseRowsTests
{
    private static TileSpec List(string kind, params string[] bars) =>
        new() { Type = WidgetType.Section, Section = kind, BarRows = [.. bars], BarNumberRows = [.. bars] };

    private static TileSpec Part(string kind) => new() { Type = WidgetType.Section, Section = kind, Layout = SectionLayouts.Part };

    private static ChooseRow Row(ChooseRowsViewModel model, string key) => model.Rows.First(r => r.Automatic == key);

    private static string[] Keys(ChooseRowsViewModel model) => [.. model.Rows.Select(r => r.Automatic)];

    [Fact]
    public void Untouched_NothingIsChanged() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var old = new TileSpec { Type = WidgetType.Section, Section = "gpu", Bars = [SectionBars.LoadKey], HiddenRows = ["Fan", "Gone"], Labels = new() { ["Load"] = "Work" } };
        foreach (var spec in new[] { old, List("cpu", "Load"), List("motherboard"), Part("gpu"), Part("cpu") })
        {
            Assert.False(new ChooseRowsViewModel(pc.Store, spec, "x").IsChanged);
        }
    });

    [Fact]
    public void ARow_MovesPastTheCores_AndTheTileFollows() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new ChooseRowsViewModel(pc.Store, List("cpu", "Temperature"), "CPU");
        Assert.Equal(["P-Core 1", "E-Core 1", "Temperature", "Coolant", "Load", "Power"], Keys(model));
        Assert.False(Row(model, "P-Core 1").HasPlace);

        model.Move(Row(model, "Temperature"), up: true);

        var spec = model.Result();
        Assert.Equal(["Temperature", "P-Core 1", "E-Core 1", "Coolant", "Load", "Power"], spec.RowOrder!);
        Assert.Equal(["Temperature"], spec.BarRows!);
        using var tile = new TileViewModel(spec, pc.Store, null!);
        Assert.Equal(spec.RowOrder, tile.Section!.Look.Rows.Select(r => r.Row.Key));
        Assert.False(Row(model, "Temperature").CanMoveUp);

        model.Move(Row(model, "Temperature"), up: false);
        Assert.False(model.IsChanged);
    });

    [Fact]
    public void InAList_ThePeakIsAMarkOnTheBar() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new ChooseRowsViewModel(pc.Store, List("cpu", "Temperature"), "CPU");
        Assert.True(Row(model, "Temperature").CanShowPeak);
        Assert.False(Row(model, "Load").CanShowPeak); // no bar yet
        Assert.False(Row(model, "P-Core 1").HasPeakBox); // never
        Row(model, "Load").IsBar = true;
        Assert.True(Row(model, "Load").CanShowPeak);
        Assert.True(Row(model, "Load").HasNumber);
        Row(model, "Temperature").HasPeak = true;

        var spec = model.Result();
        Assert.Equal(["Temperature"], spec.PeakRows!);
        Assert.Equal(["Load", "Temperature"], spec.BarRows!);
        using var tile = new TileViewModel(spec, pc.Store, null!);
        var rows = tile.Section!.Look.Rows;
        Assert.True(double.IsFinite(rows.First(r => r.Row.Key == "Temperature").Bar!.PeakFraction));
        Assert.True(double.IsNaN(rows.First(r => r.Row.Key == "Load").Bar!.PeakFraction));
    });

    [Fact]
    public void AHiddenRow_KeepsItsChoices_AndChoicesOfMissingRowsStay() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = List("gpu", "Load", "Gone");
        spec.HiddenRows = ["Gone"];
        var model = new ChooseRowsViewModel(pc.Store, spec, "GPU");
        var load = Row(model, "Load");
        load.Custom = " Work ";
        load.IsShown = false;
        Assert.Equal((false, false, false), (load.CanBeBar, load.CanChangeNumber, load.CanShowPeak));

        var saved = model.Result();
        Assert.Equal(["Gone", "Load"], saved.HiddenRows!);
        Assert.Equal(spec.BarRows, saved.BarRows!);
        Assert.Equal("Work", saved.Labels!["Load"]);

        load.Custom = "Load"; // the automatic name is no name of the user's
        load.IsShown = true;
        Assert.False(model.IsChanged);
    });

    /// <summary>A fan that hasn't turned has no line here; the bar it lost earlier must not come back with another one's.</summary>
    [Fact]
    public void ChangingOneFansBar_LeavesAWaitingFanAsItWasSaved() => WpfApp.Run(true, () =>
    {
        const string Board = "lhm:/lpc/nct6687d/0";
        using var pc = new Pc();
        string Id(string name) => $"{Board}/fan/{name}";
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm")],
            [.. new[] { "Fan A", "Fan B", "Fan C" }.Select(n => new SensorInfo(Id(n), Board, n, SensorKind.Fan, "", "lhm", null))]));
        foreach (var (name, rpm) in new[] { ("Fan A", 900f), ("Fan B", 800f), ("Fan C", 0f) })
        {
            pc.Store.SensorsById[Id(name)].Update(rpm, rpm, rpm, DateTimeOffset.Now.ToUnixTimeMilliseconds());
        }

        var spec = Part("cooling");
        spec.BarRows = ["Fan A", "Fan B"]; // not Fan C's
        var model = new ChooseRowsViewModel(pc.Store, spec, "Cooling");
        Assert.Equal(["Fan A", "Fan B"], Keys(model));
        Row(model, "Fan A").IsBar = false;
        Assert.Equal(["Fan B"], model.Result().BarRows!);

        var fresh = new ChooseRowsViewModel(pc.Store, Part("cooling"), "Cooling"); // never chosen: it comes with its bar
        Row(fresh, "Fan A").IsBar = false;
        Assert.Equal(["Fan B", "Fan C"], fresh.Result().BarRows!);
    });

    [Fact]
    public void AGroup_HasThreeBigNumbersAtMost_FirstInTheList() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new ChooseRowsViewModel(pc.Store, Part("gpu"), "Graphics card"); // this card has no hot spot: two are big
        Assert.Equal(["Temperature", "Load", "VRAM used", "Fan"], Keys(model));
        Row(model, "Fan").IsBig = true;

        Assert.Equal(["Temperature", "Load", "Fan", "VRAM used"], Keys(model));
        Assert.StartsWith("3 of 3 big numbers chosen: uncheck one", model.Summary, StringComparison.Ordinal);
        var other = Row(model, "VRAM used");
        Assert.Equal((true, false), (other.HasBigBox, other.CanBeBig));
        Assert.Contains("uncheck one", other.Help, StringComparison.Ordinal);
        Assert.False(Row(model, "Fan").CanMoveDown); // only among the big ones
        Assert.Equal(["Temperature", "Load", "Fan"], model.Result().BigRows!);

        model.ResetCommand.Execute(null);
        Assert.False(model.IsChanged);
        Assert.Null(model.Result().BigRows);
    });

    [Fact]
    public void ThePreviewSavesNothing_AndDoneIsOneStep() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        try
        {
            var spec = List("gpu", "Load");
            spec.RowSpan = 6;
            var below = new TileSpec { Type = WidgetType.Label, Text = "Below", Row = 6, RowSpan = 1 };
            var document = new DashboardDocument { Tiles = [spec, below] };
            using var dashboard = new DashboardDocumentViewModel(document, new DashboardServices(pc.Store, null!, new DashboardRepository(folder), null!, null!));
            var steps = new List<string?>();
            dashboard.Saved += (step, _) => steps.Add(step);
            var model = new ChooseRowsViewModel(pc.Store, spec, "GPU");
            Row(model, "Fan").IsShown = false;

            dashboard.PreviewRows(spec, model.Result());
            Assert.DoesNotContain(dashboard.Tiles[0].Section!.Rows, r => r.Key == "Fan");
            dashboard.Rebuild(); // new sensors meanwhile
            Assert.DoesNotContain(dashboard.Tiles[0].Section!.Rows, r => r.Key == "Fan");
            Assert.Null(document.Tiles[0].HiddenRows);

            dashboard.PreviewRows(spec, null);
            Assert.Contains(dashboard.Tiles[0].Section!.Rows, r => r.Key == "Fan");
            Assert.Equal((6, 6), (dashboard.Tiles[0].RowSpan, dashboard.Tiles[1].Row));
            Assert.Empty(steps);

            dashboard.SaveRows(spec, model.Result(), "choose rows of GPU");
            Assert.Equal(["choose rows of GPU"], steps);
            Assert.Equal(["Fan"], document.Tiles[0].HiddenRows!);
            Assert.Equal(spec.Id, document.Tiles[0].Id);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheWindow_LoadsInBothLooks(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        foreach (var spec in new[] { List("cpu", "Load"), Part("gpu") })
        {
            var window = new ChooseRowsWindow(new ChooseRowsViewModel(pc.Store, spec, "CPU"));
            var content = (FrameworkElement)window.Content!;
            window.Content = null; // only what is in it: nothing appears on the screen
            var errors = WpfApp.Show(() =>
            {
                content.DataContext = window.DataContext;
                return content;
            }, 720, 600);
            BindingErrors.AssertNone(errors);
            window.Close();
        }
    });

    [Fact]
    public void TheEditor_KeepsAGroupsRows_AndCanMakeItAList() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = Part("gpu");
        (spec.BigRows, spec.PeakRows, spec.RowOrder, spec.HiddenRows) = (["Fan"], ["Fan"], ["Fan", "Load"], ["VRAM used"]);
        var editor = new TileEditorViewModel(pc.Store, spec);
        Assert.True(editor.IsPart);
        editor.SaveCommand.Execute(null);
        var saved = editor.Result!;
        Assert.Equal((spec.Layout, null, null), (saved.Layout, saved.Rows, saved.BarRows));
        Assert.Equal(spec.BigRows, saved.BigRows);
        Assert.Equal(spec.PeakRows, saved.PeakRows);
        Assert.Equal(spec.RowOrder, saved.RowOrder);
        Assert.Equal(spec.HiddenRows, saved.HiddenRows);

        editor.SectionLayout = editor.Layouts[0];
        editor.SaveCommand.Execute(null);
        saved = editor.Result!;
        Assert.Null(saved.Layout);
        Assert.Null(saved.BigRows);
        Assert.Contains("Load", saved.BarRows!);
        Assert.Equal(["VRAM used"], saved.HiddenRows!);
    });
}
