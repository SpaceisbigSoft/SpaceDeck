using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.ViewModels;

/// <summary>What the Quiet Ruler templates show of a tile (Views/Styles/Quiet.xaml). One per tile, made when first shown.</summary>
public sealed class QuietLook
{
    private static readonly ConditionalWeakTable<TileViewModel, QuietLook> Looks = [];

    private static readonly DashStyleOrder[] LineOrder = [new(0, false), new(1, true), new(2, false), new(3, true), new(4, false), new(5, true)];

    private QuietReading? _reading;
    private IReadOnlyList<object>? _rows;
    private QuietPart? _part;

    internal QuietLook(TileViewModel tile, QuietPart? part = null)
    {
        Tile = tile;
        _part = part;
    }

    public TileViewModel Tile { get; }

    /// <summary>The (first) reading; null when it isn't there.</summary>
    public QuietReading? Reading => _reading ??= Tile.Reading is { } first ? Of(first) : null;

    /// <summary>All readings of the tile in their order, with a <see cref="MissingRow"/> for each that isn't there.</summary>
    public IReadOnlyList<object> Rows => _rows ??= [.. Tile.ListRows.Select(r => r is TileReading reading ? Of(reading) : r)];

    /// <summary>A section's content; null for other tiles.</summary>
    public QuietPart? Part => _part ??= Tile.Section is { } section ? new QuietPart(Tile, section.Part) : null;

    /// <summary>A graph's lines in the style's own colours.</summary>
    public IReadOnlyList<TrendLine> Lines { get; private set; } = [];

    public static QuietLook Of(TileViewModel tile) => Looks.GetValue(tile, t => new QuietLook(t));

    /// <param name="brush">Finds "Quiet.Line.N".</param>
    internal void TakeColours(Func<string, System.Windows.Media.Brush> brush)
    {
        if (Lines.Count == 0 && Tile.Type is WidgetType.Chart or WidgetType.Sparkline)
        {
            Lines = [.. Tile.Readings.Select((r, i) => new TrendLine(r.History, brush($"Quiet.Line.{LineOrder[i % LineOrder.Length].Colour}"), LineOrder[i % LineOrder.Length].IsDashed, r.Name))];
        }
    }

    private QuietReading Of(TileReading reading) => new(reading.Name, reading.Name, reading.Bar, Tile.Spec);

    private readonly record struct DashStyleOrder(int Colour, bool IsDashed);
}

/// <summary>How a section is laid out in the Quiet Ruler style.</summary>
public enum QuietForm
{
    /// <summary>A group on a dashboard: boxes two across.</summary>
    Group,

    /// <summary>A narrow group: one large number, the others below it.</summary>
    Column,

    /// <summary>A sidebar's rows.</summary>
    Sidebar,
}

/// <summary>
/// A <see cref="PartLook"/> sorted into the boxes and tables of the Quiet Ruler style. By what the readings are, never by
/// their values or states: nothing changes its place while the PC runs.
/// </summary>
public sealed partial class QuietPart : ObservableObject
{
    private readonly TileViewModel _tile;
    private readonly PartLook? _source;
    private IReadOnlyList<QuietReading> _all = [];

    [ObservableProperty]
    private BarState _state;

    /// <summary>"VRAM WARNING"; empty while no limit is passed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    private string _badge = "";

    /// <summary>At the heading's right end: "24 cores (8P + 16E)", "All within limits".</summary>
    [ObservableProperty]
    private string _note = "";

    internal QuietPart(TileViewModel tile, PartLook source)
        : this(tile, source.PartName, source.DeviceName, source.ScaleNote, source.Big, source.Rows, source.CoreGroups)
    {
        _source = source;
        source.PropertyChanged += OnSourceChanged;
    }

    internal QuietPart(TileViewModel tile, string name, string device, string scaleNote, IReadOnlyList<PartRow> big, IReadOnlyList<PartRow> rows, IReadOnlyList<PartCoreGroup> cores)
    {
        _tile = tile;
        PartName = name;
        DeviceName = device;
        ScaleNote = scaleNote;
        Take(big, rows, cores);
        tile.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TileViewModel.ColSpan))
            {
                Arrange();
                OnPropertyChanged(string.Empty);
            }
        };
    }

    public string PartName { get; private set; }

    public string DeviceName { get; private set; }

    public string ScaleNote { get; private set; }

    public bool HasBadge => Badge.Length > 0;

    public QuietForm Form => !SectionLayouts.IsPart(_tile.Spec.Layout) ? QuietForm.Sidebar : _tile.ColSpan <= 4 ? QuietForm.Column : QuietForm.Group;

    /// <summary>Memory in use, over the full width.</summary>
    public IReadOnlyList<QuietReading> Wide { get; private set; } = [];

    /// <summary>The boxes, two across.</summary>
    public IReadOnlyList<QuietReading> Boxes { get; private set; } = [];

    /// <summary>In a narrow group: the one with the large number, then the others.</summary>
    public QuietReading? Hero { get; private set; }

    public IReadOnlyList<QuietReading> Others { get; private set; } = [];

    /// <summary>What needs no ruler, as one line of text.</summary>
    public IReadOnlyList<QuietReading> Foot { get; private set; } = [];

    /// <summary>Several fans: rows with their speeds under each other.</summary>
    public IReadOnlyList<QuietReading> Fans { get; private set; } = [];

    public IReadOnlyList<QuietReading> Rails { get; private set; } = [];

    /// <summary>A sidebar's rows: everything but the memory in use and the rails.</summary>
    public IReadOnlyList<QuietReading> Lines { get; private set; } = [];

    /// <summary>The table of cores, column by column; each kind starts one of its own.</summary>
    public IReadOnlyList<IReadOnlyList<QuietCore>> CoreColumns { get; private set; } = [];

    /// <summary>The kinds one after the other, for a sidebar.</summary>
    public IReadOnlyList<IReadOnlyList<QuietCore>> CoreGroups { get; private set; } = [];

    public int CoreColumnCount => Math.Max(1, CoreColumns.Count);

    public bool HasCores => CoreGroups.Count > 0;

    public bool HasFans => Fans.Count > 0;

    public bool HasFoot => Foot.Count > 0;

    public bool HasHero => Hero is not null;

    /// <summary>"0–100 °C", over a sidebar's core bars.</summary>
    public string CoreScale { get; private set; } = "";

    public string CoreNote => CoreScale.Length > 0 ? $"bar {CoreScale} · line = peak" : "";

    /// <summary>What the fans' bars end at, for all of them.</summary>
    public string FanNote => (Fans.All(f => f.EndIsReal) ? "bars end at full speed" : "bars end at the highest seen") + " · line = peak";

    /// <summary>Six boxes and a wide one need a little less each to fit the same height.</summary>
    public double BoxHeight => Boxes.Count > 4 ? 74 : 78;

    private IReadOnlyList<PartCoreGroup> Cores { get; set; } = [];

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_source is not { } source)
        {
            return;
        }

        if (e.PropertyName == nameof(PartLook.ScaleNote))
        {
            ScaleNote = source.ScaleNote; // another unit, or the memory's size is known now
            RefreshState();
        }
        else if (e.PropertyName == nameof(PartLook.Rows)) // the last of them when a fan was found
        {
            foreach (var reading in _all)
            {
                reading.PropertyChanged -= OnReadingChanged;
            }

            DeviceName = source.DeviceName;
            Take(source.Big, source.Rows, source.CoreGroups);
            OnPropertyChanged(string.Empty);
        }
    }

    private void Take(IReadOnlyList<PartRow> big, IReadOnlyList<PartRow> rows, IReadOnlyList<PartCoreGroup> cores)
    {
        QuietReading Of(PartRow r) => new(r.Key, r.Label, r.Bar, _tile.Spec, r.ShowsBar, r.ShowsNumber, r.ShowsPeak);
        _all = [.. big.Concat(rows).Select(Of)];
        Cores = cores;

        Wide = [.. _all.Where(r => r.IsMemory)];
        Rails = [.. _all.Where(r => r.IsRail)];
        var rest = _all.Where(r => !r.IsMemory && !r.IsRail).ToList();
        Lines = [.. rest];

        // One fan (a graphics card's) is a box like the rest; the ones chosen as big numbers and the pump too.
        var fans = rest.Where(r => r.IsFan && !r.IsPump && !big.Any(b => b.Bar == r.Bar)).ToList();
        Fans = fans.Count > 1 ? fans : [];
        var boxes = rest.Where(r => !r.IsAmount && !Fans.Contains(r)).ToList();
        var foot = rest.Where(r => r.IsAmount).ToList();

        // An odd one out without a scale goes to the foot instead of leaving half a row empty.
        if (boxes.Count > 1 && boxes.Count % 2 == 1 && boxes.FindLastIndex(r => r.IsOpenEnded) is >= 0 and var last)
        {
            foot.Insert(0, boxes[last]);
            boxes.RemoveAt(last);
        }

        (Boxes, Foot) = (boxes, foot);

        // The one the user chose as a big number; else memory in use, which runs out first.
        Hero = (_tile.Spec.BigRows is { Count: > 0 } ? _all.FirstOrDefault(r => big.Any(b => b.Bar == r.Bar) && (r.IsMemory || boxes.Contains(r))) : null)
            ?? Wide.FirstOrDefault() ?? boxes.FirstOrDefault();
        Others = [.. Wide.Concat(boxes).Where(r => r != Hero).Concat(Fans)];

        CoreGroups = [.. cores.Where(g => g.Cores.Count > 0).Select(g => (IReadOnlyList<QuietCore>)[.. g.Cores.Select(c => new QuietCore(c, g.Key))])];
        var bar = cores.SelectMany(g => g.Cores).FirstOrDefault(c => c.Temperature is not null)?.Temperature;
        CoreScale = bar is { HasRuler: true } ? $"{bar.MinimumText}–{bar.MaximumText}{Unit(bar.Format(0))}" : "";
        Arrange();

        foreach (var reading in _all)
        {
            reading.PropertyChanged += OnReadingChanged;
        }

        foreach (var core in CoreGroups.SelectMany(g => g))
        {
            core.PropertyChanged += OnReadingChanged;
        }

        RefreshState();

        static string Unit(string text) => text.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var at ? text[at..] : "";
    }

    /// <summary>The cores in as many columns as the tile has room for.</summary>
    private void Arrange()
    {
        var rows = QuietRuler.CoreRows([.. CoreGroups.Select(g => g.Count)], QuietRuler.CoreColumns(_tile.ColSpan));
        CoreColumns = rows == 0 ? [] : [.. CoreGroups.SelectMany(g => g.Chunk(rows))];
    }

    private void OnReadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QuietReading.ShortWords) or nameof(QuietReading.HasMark) or nameof(QuietCore.State))
        {
            RefreshState();
        }
    }

    private void RefreshState()
    {
        var worst = _all.Where(r => r.Bar.State >= BarState.Warning).MaxBy(r => r.Bar.State);
        var core = CoreGroups.SelectMany(g => g).Where(c => c.State >= BarState.Warning).MaxBy(c => c.State);
        var isCore = core is not null && core.State > (worst?.Bar.State ?? BarState.Normal);
        State = isCore ? core!.State : worst?.Bar.State ?? BarState.Normal;
        Badge = State < BarState.Warning ? ""
            : $"{(isCore ? "Core " + core!.Name : worst!.ShortLabel)} {ReadingRules.TextOf(State, default)}".ToUpper(System.Globalization.CultureInfo.CurrentCulture);

        // "All" only while every one of them delivers.
        var silent = _all.Count(r => !r.Bar.Sensor.State.HasValue);
        Note = silent > 0 ? silent == _all.Count ? _all[0].Words : silent == 1 ? "1 reading missing" : $"{silent} readings missing"
            : CoreGroups.Count > 0 ? CoreCount()
            : Rails.Count > 0 && Rails.Count == _all.Count && Rails.All(r => r.Bar.LimitText.Length > 0) ? "All within limits"
            : ScaleNote;
    }

    /// <summary>"24 cores (8P + 16E)", or "8 cores" for a processor with one kind.</summary>
    private string CoreCount()
    {
        var count = CoreGroups.Sum(g => g.Count);
        var kinds = CoreGroups.Count > 1 ? $" ({string.Join(" + ", CoreGroups.Select(g => $"{g.Count}{g[0].Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')}"))})" : "";
        return count == 1 ? "1 core" : $"{count} cores{kinds}";
    }
}

/// <summary>One core of the table.</summary>
public sealed partial class QuietCore : ObservableObject
{
    private readonly PartCore _core;

    [ObservableProperty]
    private string _clock = "–";

    /// <summary>"27°"; "–" without a reading.</summary>
    [ObservableProperty]
    private string _now = "–";

    [ObservableProperty]
    private string _peak = "";

    [ObservableProperty]
    private BarState _state;

    [ObservableProperty]
    private string? _toolTip;

    internal QuietCore(PartCore core, string groupKey)
    {
        _core = core;
        GroupKey = groupKey;
        Refresh();
        if (core.Clock is { } clock)
        {
            clock.PropertyChanged += OnChanged;
        }

        if (core.Temperature is { } temperature)
        {
            temperature.PropertyChanged += OnChanged;
        }
    }

    public string Name => _core.ShortName;

    /// <summary>"P-cores": they are hidden together.</summary>
    public string GroupKey { get; }

    /// <summary>Its temperature; null when the processor reports none per core.</summary>
    public ReadingBar? Temperature => _core.Temperature;

    public bool HasTemperature => Temperature is not null;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReadingBar.Text) or nameof(ReadingBar.PeakText) or nameof(ReadingBar.State) or nameof(ReadingBar.IsLive) or nameof(ReadingBar.ToolTip))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        static bool Has(ReadingBar? bar) => bar?.Sensor.Value is { } v && float.IsFinite(v);
        static string Bare(string text) => text.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var at ? text[..at] : text;
        Clock = Has(_core.Clock) ? _core.Clock!.Number : "–";
        Now = Has(Temperature) ? Temperature!.Number + "°" : "–";
        Peak = Temperature is { Sensor.Max: { } max } && float.IsFinite(max) ? Bare(Temperature.Format(max)) + "°" : "";
        State = Temperature?.State ?? BarState.Normal;
        ToolTip = Temperature?.ToolTip ?? _core.Clock?.ToolTip;
    }
}
