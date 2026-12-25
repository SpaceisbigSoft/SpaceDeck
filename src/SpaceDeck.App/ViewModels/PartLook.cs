using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A section as a dashboard group for one part of the PC (<see cref="SectionLayouts.Part"/>): up to three big numbers, then
/// rows, and for a processor its cores. Which row goes where is <see cref="PartRules"/>' business.
/// </summary>
public sealed partial class PartLook : ObservableObject, IDisposable
{
    private readonly TileSpec _spec;
    private readonly SensorStore _store;
    private readonly Dictionary<int, TileSpec> _withDecimals = [];
    private readonly List<ReadingBar> _bars = [];
    private readonly List<CoreFollower> _followers = [];
    private List<SensorItem> _sticks = [];

    /// <summary>A cooling group's headers that may still change sides: not read yet, or nothing has turned there.</summary>
    private List<(SensorItem Fan, bool? HasTurned)> _openHeaders = [];

    internal PartLook(SectionPlan plan, TileSpec spec, SensorStore store)
    {
        _spec = spec;
        _store = store;
        PartName = !string.IsNullOrWhiteSpace(spec.Title) ? spec.Title : plan.Kind.Key switch
        {
            "gpu" => "Graphics card",
            "memory" => "Memory",
            _ => plan.Kind.Title,
        };
        Build(plan);
        if (plan.Kind == Sections.Cooling)
        {
            store.ValuesApplied += OnValuesApplied;
        }
    }

    /// <summary>"CPU", "Graphics card", or the user's own heading.</summary>
    public string PartName { get; }

    /// <summary>"Core i9-14900K"; empty when unknown or already in the heading.</summary>
    public string DeviceName { get; private set; } = "";

    /// <summary>What the bars of this group have in common ("fan bars end at full speed"); empty when each says it itself.</summary>
    [ObservableProperty]
    private string _scaleNote = "";

    /// <summary>The rows shown as a big number (<see cref="TileSpec.BigRows"/>), at most three.</summary>
    public IReadOnlyList<PartRow> Big { get; private set; } = [];

    /// <summary>The other rows, in their order; without the cores.</summary>
    public IReadOnlyList<PartRow> Rows { get; private set; } = [];

    /// <summary>P-cores and E-cores, or one group for a processor with one kind; empty for other parts.</summary>
    public IReadOnlyList<PartCoreGroup> CoreGroups { get; private set; } = [];

    /// <summary>The worst state in the group, the cores included.</summary>
    [ObservableProperty]
    private BarState _state;

    public void Dispose()
    {
        _store.ValuesApplied -= OnValuesApplied;
        Clear();
    }

    private void Clear()
    {
        foreach (var bar in _bars)
        {
            bar.PropertyChanged -= OnBarChanged;
            bar.Dispose();
        }

        foreach (var follower in _followers)
        {
            follower.Dispose();
        }

        _bars.Clear();
        _followers.Clear();
    }

    private void Build(SectionPlan plan)
    {
        var device = plan.HardwareName is { } name ? DisplayNames.Short(name) : "";
        DeviceName = PartName.Contains(device, StringComparison.OrdinalIgnoreCase) ? "" : device;

        // Under headings (drives, network adapters) a row says whose it is; with only one device the heading does.
        var headings = plan.Rows.Where(r => r.IsHeading).ToList();
        if (headings is [var only] && DeviceName.Length == 0)
        {
            DeviceName = only.Label;
        }

        string? under = null;
        var rows = new List<(SectionRowPlan Plan, string Label, SensorItem Sensor)>();
        var cores = new List<SectionRowPlan>();
        foreach (var row in plan.Rows)
        {
            if (row.IsHeading)
            {
                under = row.Label;
            }
            else if (plan.Kind == Sections.Cpu && PartRules.CoreGroupOf(row.Key) is not null)
            {
                cores.Add(row);
            }
            else if (row.Values.OfType<SensorItem>().FirstOrDefault() is { } sensor)
            {
                rows.Add((row, headings.Count > 1 ? $"{under}: {row.Label}" : row.Label, sensor));
            }
        }

        var big = PartRules.Big([.. rows.Select(r => r.Plan.Key)], _spec);
        Big = [.. big.Select(i => Row(rows[i], isBig: true))];
        Rows = [.. Enumerable.Range(0, rows.Count).Except(big).Select(i => Row(rows[i], isBig: false))];
        CoreGroups = [.. cores.GroupBy(r => PartRules.CoreGroupOf(r.Key)!).Select(g => Group(g.Key, [.. g])).OfType<PartCoreGroup>()];
        _sticks = plan.Kind == Sections.Memory ? [.. rows.Select(r => r.Sensor).Where(s => s.Kind == SensorKind.Temperature)] : [];
        _openHeaders = [.. plan.Rows.SelectMany(r => r.Values).OfType<SensorItem>().Where(s => s.Kind == SensorKind.Fan).Concat(plan.UnusedFans)
            .Select(f => (f, Sections.HasTurned(f))).Where(f => f.Item2 != true)];
        State = WorstState();
        ScaleNote = FindScaleNote();
    }

    private PartRow Row((SectionRowPlan Plan, string Label, SensorItem Sensor) row, bool isBig)
    {
        var (plan, label, sensor) = row;
        var hasTotal = plan.Total is not null;
        var showsBar = PartRules.ShowsBar(_spec, plan.Key, sensor.Kind, sensor.Nominal, hasTotal);
        if (showsBar && !sensor.HasNominal && SectionBars.KindOf(sensor.Kind, hasTotal) == SectionBars.HighestKey)
        {
            BarLearning.Watch(sensor.Id);
        }

        return new PartRow(plan.Key, label, Follow(sensor), showsBar, isBig || PartRules.ShowsNumber(_spec, plan.Key, showsBar), PartRules.ShowsPeak(_spec, plan.Key, sensor.Nominal))
        {
            Sensor = sensor,
            AutomaticName = plan.AutomaticName,
            ShortLabel = IsOwnName() ? null : StatusNames.ShortBoardPump,
        };

        // Only our own long name for the board's header has a short form, not one the user gave.
        bool IsOwnName() => !StatusNames.IsPumpHeader(sensor.Kind, sensor.HardwareKind, sensor.OriginalName) || label != StatusNames.Pump(sensor.HardwareKind)
            || _spec.Labels?.ContainsKey(plan.Key) == true || (sensor.IsRenamed && sensor.Name == label);
    }

    private PartCoreGroup? Group(string key, IReadOnlyList<SectionRowPlan> rows)
    {
        var cores = rows
            .Select(r => (Number: PartRules.CoreNumberOf(r.Key), Clock: Of(r, SensorKind.Clock), Temperature: Of(r, SensorKind.Temperature)))
            .Where(c => c.Clock is not null || c.Temperature is not null)
            .ToList();
        if (cores.Count == 0)
        {
            return null; // only the load per core is switched on
        }

        var group = new PartCoreGroup
        {
            Key = key,
            Title = _spec.Labels is { } labels && labels.TryGetValue(key, out var custom) && !string.IsNullOrWhiteSpace(custom) ? custom : key,
            Cores =
            [
                .. cores.Select(c => new PartCore
                {
                    Number = c.Number,
                    Temperature = c.Temperature is { } t ? Follow(t) : null,
                    Clock = c.Clock is { } m ? Follow(m) : null,
                }),
            ],
        };
        _followers.Add(new CoreFollower(group, [.. cores.Select(c => c.Clock)], [.. cores.Select(c => c.Temperature)], PartRules.ShowsPeak(_spec, key), _store.Display));
        return group;

        static SensorItem? Of(SectionRowPlan row, SensorKind kind) => row.Values.FirstOrDefault(v => v?.Kind == kind);
    }

    private ReadingBar Follow(SensorItem sensor)
    {
        // Whole watts, rails with three decimals, "33.5 GB"; a graphics card's memory keeps its "7.1 of 8 GB".
        int? decimals = sensor.Kind switch
        {
            SensorKind.Voltage when sensor.HasNominal => 3,
            SensorKind.Data => 1,
            var kind => SectionText.DecimalsOf(kind),
        };
        var bar = new ReadingBar(sensor, decimals is { } d ? WithDecimals(d) : _spec, _store.Display);
        bar.PropertyChanged += OnBarChanged;
        _bars.Add(bar);
        return bar;
    }

    private TileSpec WithDecimals(int decimals)
    {
        if (!_withDecimals.TryGetValue(decimals, out var spec))
        {
            _withDecimals[decimals] = spec = _spec.Clone();
            spec.Decimals = decimals;
        }

        return spec;
    }

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReadingBar.State):
                State = WorstState();
                break;
            case nameof(ReadingBar.ShortLimitText) or nameof(ReadingBar.Maximum) or nameof(ReadingBar.IsDeviation) or nameof(ReadingBar.IsLive): // also after a new unit
                ScaleNote = FindScaleNote();
                break;
        }
    }

    /// <summary>
    /// Before the first readings nobody can tell an empty header from a fan, and a fan that stands still at the start is known
    /// only once it turns: then the rows are made again.
    /// </summary>
    internal void CheckHeaders()
    {
        if (!_openHeaders.Any(h => Sections.HasTurned(h.Fan) != h.HasTurned))
        {
            return;
        }

        Clear();
        Build(Sections.Plan(_spec, _store.Sensors, boardName: _store.MotherboardName, firstNames: _store.Customizations.FirstHardware));
        OnPropertyChanged(nameof(DeviceName));
        OnPropertyChanged(nameof(Big));
        OnPropertyChanged(nameof(Rows));
    }

    private void OnValuesApplied(long timestamp) => CheckHeaders();

    private BarState WorstState() => _bars.Select(b => b.State).DefaultIfEmpty(BarState.Normal).Max();

    private string FindScaleNote()
    {
        var bars = Big.Concat(Rows).Where(r => r.ShowsBar).ToList();
        return _spec.Section switch
        {
            "cooling" when bars.Any(r => r.Sensor?.Kind == SensorKind.Fan) => "fan bars end at full speed",
            "voltages" when bars.FirstOrDefault(r => r.Bar.IsDeviation) is { } rail => $"bars run from {rail.Bar.MinimumText} to {rail.Bar.MaximumText}".Replace(" % to", " to", StringComparison.Ordinal),
            "memory" => MemoryNote(),
            _ => "",
        };
    }

    /// <summary>
    /// "48 GB, warns at 80 % and 55 °C": what there is of it, and the limits all sticks share. Only "48 GB" while nothing has
    /// been read yet: whether there is a limit isn't known then. Used memory brings its limit along, so with that row the note is
    /// there from the start, and the group is laid out in its narrow rows.
    /// </summary>
    private string MemoryNote()
    {
        var used = Big.Concat(Rows).FirstOrDefault(r => r.Key == "Used")?.Sensor;
        var facts = used is null ? null : ReadingStates.FactsOf(used, _spec);

        // Windows counts a little less than what is installed (47.7 of 48 GB).
        double? total = facts is { MaximumIsReal: true, Maximum: { } counted } ? counted
            : MemoryModules.All.Sum(m => m.CapacityBytes) is > 0 and var bytes ? bytes / (1024.0 * 1024 * 1024) : null;
        var size = total is >= 1 ? string.Create(CultureInfo.CurrentCulture, $"{total:N0} GB") : null;
        var share = facts is { Rule: null, Colours: { NearMax: not SectionColours.Off } colours }
            ? $"{SectionColours.NormalizeThresholds(colours.NearMaxWarn, colours.NearMaxCritical).Warn} %" : null;
        var limits = _sticks.Select(s => ReadingRules.LimitsOf(ReadingStates.FactsOf(s, _spec))?.Rule.WarningAbove).Distinct().ToList();

        // Sticks that don't share one: "no limit set" would be wrong, and there is no single number to give.
        var ownLimits = limits.Count > 1 ? "own limits per stick" : null;
        var heat = limits is [{ } limit] ? UnitFormatter.Format(SensorKind.Temperature, (float)limit, 0, _store.Display.TemperatureUnit) : null;
        var warns = string.Join(" and ", new[] { share, heat }.OfType<string>());
        var isWaiting = !Big.Concat(Rows).Any(r => r.Sensor is { HasDelivered: true });
        return string.Join(", ", new[] { size, warns.Length > 0 ? "warns at " + warns : isWaiting || ownLimits is not null ? null : "no limit set", isWaiting ? null : ownLimits }.OfType<string>());
    }

    /// <summary>Keeps the texts of a group of cores and its hottest ones up to date.</summary>
    private sealed class CoreFollower : IDisposable
    {
        private readonly PartCoreGroup _group;
        private readonly IReadOnlyList<SensorItem?> _clocks;
        private readonly IReadOnlyList<SensorItem?> _temperatures;
        private readonly bool _showsPeak;
        private readonly DisplayOptions _display;

        public CoreFollower(PartCoreGroup group, IReadOnlyList<SensorItem?> clocks, IReadOnlyList<SensorItem?> temperatures, bool showsPeak, DisplayOptions display)
        {
            _group = group;
            _clocks = clocks;
            _temperatures = temperatures;
            _showsPeak = showsPeak;
            _display = display;
            foreach (var sensor in clocks.Concat(temperatures).OfType<SensorItem>())
            {
                sensor.PropertyChanged += OnSensorChanged;
            }

            UpdateClock();
            UpdateHottest();
            UpdatePeak();
        }

        public void Dispose()
        {
            foreach (var sensor in _clocks.Concat(_temperatures).OfType<SensorItem>())
            {
                sensor.PropertyChanged -= OnSensorChanged;
            }
        }

        private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
        {
            var isClock = ((SensorItem)sender!).Kind == SensorKind.Clock;
            switch (e.PropertyName)
            {
                case nameof(SensorItem.Value) when isClock:
                    UpdateClock();
                    break;
                case nameof(SensorItem.Value):
                    UpdateHottest();
                    break;
                case nameof(SensorItem.DisplayMax) when !isClock:
                    UpdatePeak();
                    break;
                case nameof(SensorItem.Level) when !isClock: // also raised for a new unit
                    UpdateHottest();
                    UpdatePeak();
                    break;
            }
        }

        private void UpdateClock() => _group.ClockText = PartRules.ClockText([.. _clocks.OfType<SensorItem>().Select(s => s.Value)]);

        private void UpdateHottest()
        {
            var hottest = PartRules.Hottest([.. _temperatures.Select(s => s?.Value)], _display.TemperatureUnit);
            for (var i = 0; i < hottest.Count; i++)
            {
                _group.Cores[i].IsHottest = hottest[i];
            }
        }

        private void UpdatePeak()
        {
            var peak = _temperatures.Select(s => s?.Max).Where(m => m is { } v && float.IsFinite(v)).Max();
            _group.PeakText = _showsPeak && peak is not null ? "Peak " + UnitFormatter.Format(SensorKind.Temperature, peak, 0, _display.TemperatureUnit) : "";
        }
    }
}

/// <summary>One reading of a <see cref="PartLook"/>.</summary>
/// <param name="Key">The automatic name, which the tile's choices go by.</param>
/// <param name="Label">The user's name for it, else the automatic one.</param>
/// <param name="Bar">The reading; follows its sensor.</param>
/// <param name="ShowsBar">Off for clocks and Vcore, and where the user took the bar away.</param>
/// <param name="ShowsNumber">A row without a bar always has its number.</param>
/// <param name="ShowsPeak">The peak is ticked for this row.</param>
public sealed record PartRow(string Key, string Label, ReadingBar Bar, bool ShowsBar, bool ShowsNumber, bool ShowsPeak)
{
    /// <summary>The sensor itself, for what the bar doesn't say (a rail's <see cref="SensorItem.DeviationText"/>); null in a sample.</summary>
    public SensorItem? Sensor { get; init; }

    /// <summary>What it is called without a rename (<see cref="SectionRowPlan.AutomaticName"/>).</summary>
    public string AutomaticName { get; init; } = Key;

    /// <summary>"Board pump" for "Motherboard pump", where that would shrink the bars; null for names without a short form.</summary>
    public string? ShortLabel { get; init; }

    public bool HasShortLabel => ShortLabel is not null;
}

/// <summary>The cores of one kind.</summary>
public sealed partial class PartCoreGroup : ObservableObject
{
    /// <summary>The automatic name ("P-cores", "E-cores" or "Cores"), which the tile's choices go by.</summary>
    public string Key { get; init; } = "";

    /// <summary>The user's name for them, else the automatic one.</summary>
    public string Title { get; init; } = "";

    public IReadOnlyList<PartCore> Cores { get; init; } = [];

    /// <summary>"5,677 MHz" when all run alike, else "up to 4,382 MHz".</summary>
    [ObservableProperty]
    private string _clockText = "";

    /// <summary>"Peak 50 °C": the highest of any of them.</summary>
    [ObservableProperty]
    private string _peakText = "";
}

/// <summary>One core.</summary>
public sealed partial class PartCore : ObservableObject
{
    /// <summary>"1" to "16" within its kind.</summary>
    public string Number { get; init; } = "";

    /// <summary>Its temperature; null when the processor reports none per core.</summary>
    public ReadingBar? Temperature { get; init; }

    /// <summary>Its clock; null when unknown.</summary>
    public ReadingBar? Clock { get; init; }

    /// <summary>Among the hottest of its kind.</summary>
    [ObservableProperty]
    private bool _isHottest;
}
