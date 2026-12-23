using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.ViewModels;

/// <summary>One reading of a Headroom panel.</summary>
public sealed class HeadroomRow
{
    public required string Label { get; init; }

    public required ReadingBar Bar { get; init; }

    /// <summary>For what the bar doesn't say: a rail's distance from its nominal value.</summary>
    public SensorItem Sensor => Bar.Sensor;

    public bool ShowsBar { get; init; } = true;

    public bool ShowsNumber { get; init; } = true;

    public bool ShowsPeak { get; init; }

    /// <summary>A line of words above the first row of a kind ("Fans"); empty for the others.</summary>
    public string Heading { get; init; } = "";

    /// <summary>The section's row: hiding and renaming are keyed on it. Null in a list.</summary>
    public SectionRow? Row { get; init; }
}

/// <summary>A processor's cores of one kind, as the chart and the cells need them.</summary>
public sealed class HeadroomCores
{
    public required PartCoreGroup Group { get; init; }

    public IReadOnlyList<PartCore> Cores => Group.Cores;

    /// <summary>The E-cores: they have a colour of their own.</summary>
    public bool IsSecond { get; init; }

    /// <summary>"P1–P8"; "1–12" for a processor with one kind.</summary>
    public string Name => Cores.Count == 0 ? "" : Cores.Count == 1 ? Cores[0].ShortName : $"{Cores[0].ShortName}–{Cores[^1].ShortName}";

    /// <summary>The most cores of any kind, so all kinds stand in the same columns.</summary>
    public int Most { get; init; }
}

/// <summary>
/// A section as a Headroom panel, over its <see cref="PartLook"/>: which reading stands where, and what the panel's badge says.
/// Made by the view; it follows the readings weakly and needs no disposal.
/// </summary>
public sealed class HeadroomSection : ObservableObject
{
    private readonly SectionTile _section;
    private List<ReadingBar> _bars = [];

    public HeadroomSection(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        Tile = tile;
        _section = tile.Section ?? throw new ArgumentException("Not a section.", nameof(tile));
        Part = _section.Part;
        IsPart = SectionLayouts.IsPart(tile.Spec.Layout);
        Build();
        PropertyChangedEventManager.AddHandler(Part, OnPartChanged, "");
        PropertyChangedEventManager.AddHandler(_section, OnSectionChanged, nameof(SectionTile.State));
    }

    public TileViewModel Tile { get; }

    public PartLook Part { get; }

    /// <summary>A dashboard panel; else the narrow form for a sidebar.</summary>
    public bool IsPart { get; }

    /// <summary>"CPU", "GPU", "RAM" in front of the name; empty where it would only repeat it.</summary>
    public string Tag { get; private set; } = "";

    /// <summary>The device's name, or the user's own heading.</summary>
    public string Title { get; private set; } = "";

    /// <summary>The narrow form's large number: the first temperature, else the first reading.</summary>
    public HeadroomRow? Lead { get; private set; }

    /// <summary>One reading as a large number; two or three in <see cref="Heroes"/>.</summary>
    public HeadroomRow? Hero { get; private set; }

    public IReadOnlyList<HeadroomRow> Heroes { get; private set; } = [];

    /// <summary>
    /// The graphics card's memory, always in a card of its own: it is what a game runs out of first, and as the card is there
    /// before it warns, nothing moves when it does.
    /// </summary>
    public HeadroomRow? Card { get; private set; }

    public IReadOnlyList<HeadroomRow> Rows { get; private set; } = [];

    /// <summary>Clocks and other readings without a bar.</summary>
    public IReadOnlyList<HeadroomRow> Numbers { get; private set; } = [];

    /// <summary>Voltages around their nominal value.</summary>
    public IReadOnlyList<HeadroomRow> Rails { get; private set; } = [];

    /// <summary>The narrow form's board fans, two beside each other.</summary>
    public IReadOnlyList<HeadroomRow> Fans { get; private set; } = [];

    public IReadOnlyList<HeadroomCores> Cores { get; private set; } = [];

    /// <summary>The cores as a chart, in a panel with other readings.</summary>
    public bool HasChart { get; private set; }

    /// <summary>The cores as cells with their clocks: in a panel of only cores, or when the processor has no temperature per core.</summary>
    public bool HasCells { get; private set; }

    /// <summary>"24-core temperature and peak".</summary>
    public string ChartTitle { get; private set; } = "";

    public bool HasRails => Rails.Count > 0;

    /// <summary>Nothing to show: the words stand in place of the rows (<see cref="SectionTile.EmptyText"/>).</summary>
    public bool IsEmpty => _bars.Count == 0;

    /// <summary>The worst state in the panel.</summary>
    public BarState State { get; private set; }

    /// <summary>Every reading is there and none is past a limit.</summary>
    public bool IsOk { get; private set; }

    /// <summary>None of its readings comes in: the rows show dashes, and the badge says it once.</summary>
    public bool IsStopped { get; private set; }

    /// <summary>"2 cores past the limit" beside the chart, whose columns say it with a symbol; empty otherwise.</summary>
    public string CoresPast { get; private set; } = "";

    /// <summary>The narrow form's second word: the device, or since when there is no reading.</summary>
    public string Subtitle => IsStopped ? Badge : Part.DeviceName;

    /// <summary>"OK", "Warning", "Critical", "Full load", or what is missing.</summary>
    public string Badge { get; private set; } = "";

    /// <summary>The tag for a kind of section; the words of the picture where they are plain.</summary>
    internal static string TagOf(string? section) => section switch
    {
        "cpu" => "CPU",
        "gpu" => "GPU",
        "memory" => "RAM",
        "storage" => "Drives",
        "network" => "Network",
        "motherboard" => "Board",
        "battery" => "Battery",
        "cooling" => "Cooling",
        "voltages" => "Power supply",
        _ => "",
    };

    private void Build()
    {
        Title = !string.IsNullOrWhiteSpace(Tile.Spec.Title) ? Tile.Spec.Title : Part.DeviceName.Length > 0 ? Part.DeviceName : Part.PartName;
        var tag = TagOf(Tile.Spec.Section);
        Tag = Title.StartsWith(tag, StringComparison.CurrentCultureIgnoreCase) ? "" : tag;

        var keys = _section.Rows.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        HeadroomRow Of(PartRow row, string heading = "") => new()
        {
            Label = row.Label,
            Bar = row.Bar,
            ShowsBar = row.ShowsBar,
            ShowsNumber = row.ShowsNumber || !row.ShowsBar,
            ShowsPeak = row.ShowsPeak,
            Heading = heading,
            Row = keys.GetValueOrDefault(row.Key),
        };

        List<PartRow> all = [.. Part.Big, .. Part.Rows];
        var card = all.FirstOrDefault(r => r.Key == "VRAM used" && r.ShowsBar);
        Card = card is null ? null : Of(card);
        var rest = all.Where(r => r != card).ToList();
        var rails = rest.Where(r => r.Bar.IsDeviation).ToList();
        Rails = [.. rails.Select(r => Of(r))];
        rest = [.. rest.Except(rails)];
        Numbers = [.. rest.Where(r => !r.ShowsBar).Select(r => Of(r))];
        rest = [.. rest.Where(r => r.ShowsBar)];

        Lead = null;
        Hero = null;
        Heroes = [];
        Fans = [];
        if (IsPart)
        {
            // One large number has its bar with the other rows; more of them each have it below.
            var big = Part.Big.Where(r => r != card && !r.Bar.IsDeviation).ToList();
            if (big is [var one])
            {
                Hero = Of(one);
                Numbers = [.. Numbers.Where(n => n.Bar != one.Bar)];
            }
            else if (big.Count > 1)
            {
                Heroes = [.. big.Select(r => Of(r))];
                rest = [.. rest.Except(big)];
                Numbers = [.. Numbers.Where(n => big.TrueForAll(b => b.Bar != n.Bar))];
            }

            var fans = rest.Where(IsBoardFan).ToList();
            Rows = [.. rest.Select(r => Of(r, fans.Count > 1 && fans.Count < rest.Count && r == fans[0] ? "Fans" : ""))];
        }
        else
        {
            var lead = rest.FirstOrDefault(r => r.Bar.Sensor.Kind == SensorKind.Temperature) ?? (rest.Count > 0 ? rest[0] : null);
            Lead = lead is null ? null : Of(lead);
            rest = [.. rest.Where(r => r != lead)];
            var fans = rest.Where(IsBoardFan).ToList();
            if (fans.Count > 1)
            {
                Fans = [.. fans.Select(r => Of(r))];
                rest = [.. rest.Except(fans)];
            }

            Rows = [.. rest.Select(r => Of(r))];
        }

        var most = Part.CoreGroups.Select(g => g.Cores.Count).DefaultIfEmpty(0).Max();
        Cores = [.. Part.CoreGroups.Where(g => g.Cores.Count > 0).Select((g, i) => new HeadroomCores { Group = g, IsSecond = i > 0, Most = most })];
        var hasTemperatures = Cores.Any(g => g.Cores.Any(c => c.Temperature is not null));
        HasChart = hasTemperatures && all.Count > 0;
        HasCells = Cores.Count > 0 && !HasChart;
        ChartTitle = $"{Cores.Sum(g => g.Cores.Count)}-core temperature and peak";

        foreach (var bar in _bars)
        {
            PropertyChangedEventManager.RemoveHandler(bar, OnBarChanged, "");
        }

        _bars = [.. all.Select(r => r.Bar), .. Cores.SelectMany(g => g.Cores).SelectMany(c => new[] { c.Temperature, c.Clock }).OfType<ReadingBar>()];
        foreach (var bar in _bars)
        {
            PropertyChangedEventManager.AddHandler(bar, OnBarChanged, "");
        }

        Judge();
    }

    private static bool IsBoardFan(PartRow row) => row.Bar.Sensor is { Kind: SensorKind.Fan, HardwareKind: HardwareKind.SuperIo };

    private void Judge()
    {
        State = _bars.Select(b => b.State).DefaultIfEmpty(BarState.Normal).Max();
        var missing = _bars.Count(b => !b.Sensor.State.HasValue);
        IsStopped = _bars.Count > 0 && missing == _bars.Count;
        var past = Cores.SelectMany(g => g.Cores).Count(c => c.Temperature?.State is BarState.Warning or BarState.Critical);
        CoresPast = past switch { 0 => "", 1 => "1 core past the limit", _ => $"{past} cores past the limit" };
        IsOk = _bars.Count > 0 && missing == 0 && State == BarState.Normal;
        Badge = _bars.Count == 0 ? ""
            : State is BarState.Warning or BarState.Critical ? ReadingWord(State)
            : IsStopped ? _section.State is { HasValue: false } state ? state.Text : "No reading"
            : missing > 0 ? $"{missing} of {_bars.Count} missing"
            : ReadingWord(State);
    }

    private static string ReadingWord(BarState state) => state switch
    {
        BarState.Critical => "Critical",
        BarState.Warning => "Warning",
        BarState.FullLoad => "Full load",
        _ => "OK",
    };

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReadingBar.State) or nameof(ReadingBar.IsLive))
        {
            JudgeAgain();
        }
    }

    /// <summary>It finds out a moment after its sensors did, and knows since when.</summary>
    private void OnSectionChanged(object? sender, PropertyChangedEventArgs e) => JudgeAgain();

    private void JudgeAgain()
    {
        var before = (State, IsOk, Badge, IsStopped, CoresPast);
        Judge();
        if (before != (State, IsOk, Badge, IsStopped, CoresPast))
        {
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(IsOk));
            OnPropertyChanged(nameof(Badge));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(CoresPast));
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    private void OnPartChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PartLook.Rows))
        {
            Build(); // an empty fan header began to turn
            OnPropertyChanged("");
        }
    }
}
