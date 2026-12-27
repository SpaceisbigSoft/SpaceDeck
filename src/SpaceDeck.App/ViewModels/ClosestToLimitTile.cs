using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.ViewModels;

/// <summary>One entry of the "Closest to limit" tile. It stays the same object while its readings change.</summary>
public sealed partial class ClosestReading(string key) : ObservableObject
{
    internal string Key { get; } = key;

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string _hardware = "";

    /// <summary>The bar, 0 to 1; 1 is the warning limit, not the end of the reading's scale.</summary>
    [ObservableProperty]
    private double _position;

    /// <summary>The peak on the same bar; NaN without one.</summary>
    [ObservableProperty]
    private double _peakPosition = double.NaN;

    [ObservableProperty]
    private bool _isPast;

    [ObservableProperty]
    private BarState _state;

    /// <summary>"88 %" or "past it".</summary>
    [ObservableProperty]
    private string _shareText = "";

    [ObservableProperty]
    private string _valueText = "";

    /// <summary>"warns at 80".</summary>
    [ObservableProperty]
    private string _limitText = "";

    /// <summary>"70 % · warns at 80", "11.28 V · min 11.4".</summary>
    [ObservableProperty]
    private string _detailText = "";

    /// <summary>"Peak 92 %" of the way, "Peak past it", or empty.</summary>
    [ObservableProperty]
    private string _peakText = "";

    [ObservableProperty]
    private string _toolTip = "";
}

/// <summary>
/// The "Closest to limit" tile: every visible reading with a limit, by how much of the way to its own warning it has gone
/// (<see cref="ClosestToLimit"/>). Limits, states and texts are those of the rest of the app (<see cref="ReadingStates"/>).
/// </summary>
public sealed partial class ClosestToLimitTile : ObservableObject, IDisposable
{
    private const string Explanation = "share of the way to each warning";

    private readonly SensorStore _store;
    private readonly ClosestToLimit _list = new();
    private readonly ObservableCollection<ClosestReading> _shown = [];
    private IReadOnlyList<ClosestEntry> _entries = [];
    private int _fits = 5;

    [ObservableProperty]
    private bool _hasReadings;

    [ObservableProperty]
    private string _emptyText = "";

    /// <summary>What the numbers mean; while a reading with a limit is gone, that instead: it could be the nearest one.</summary>
    [ObservableProperty]
    private string _caption = Explanation;

    [ObservableProperty]
    private BarState _state;

    public ClosestToLimitTile(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        Shown = new(_shown);
        Room = new FitRoom(takesMost: true, fits => Fits = fits);
        store.ValuesApplied += OnValues;
        store.CatalogApplied += Refresh;
        store.PropertyChanged += OnStoreChanged;
        Refresh();
    }

    /// <summary>As many as fit, nearest first.</summary>
    public ReadOnlyObservableCollection<ClosestReading> Shown { get; }

    /// <summary>Where the views say how many they have room for.</summary>
    public FitRoom Room { get; }

    /// <summary>How many are listed at most (<see cref="Room"/>).</summary>
    public int Fits
    {
        get => _fits;
        set
        {
            if (value > 0 && value != _fits)
            {
                _fits = value;
                Show();
                OnPropertyChanged();
            }
        }
    }

    public void Dispose()
    {
        _store.ValuesApplied -= OnValues;
        _store.CatalogApplied -= Refresh;
        _store.PropertyChanged -= OnStoreChanged;
    }

    private void OnValues(long timestampUnixMs) => Refresh();

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.TemperatureUnit) or nameof(SensorStore.IsStale) or nameof(SensorStore.StaleText) or nameof(SensorStore.SwitchedOff))
        {
            Refresh();
        }
    }

    internal void Refresh()
    {
        // When everything stopped, the last numbers say nothing about now.
        var candidates = _store.IsStale ? [] : _store.Sensors.Where(s => CanHaveALimit(s) && !IsSwitchedOff(s)).Select(s => (Sensor: s, Facts: ReadingStates.FactsOf(s))).ToList();
        _entries = _list.Update(candidates.Where(c => !c.Sensor.IsLost)
            .Select(c => new LimitReading(c.Facts, c.Sensor.HardwareId, ValueOf(c.Sensor), c.Sensor.Min, c.Sensor.Max)), Environment.TickCount64);

        HasReadings = _entries.Count > 0;
        State = _entries.Select(e => e.State).DefaultIfEmpty().Max();
        var lost = candidates.Where(c => c.Sensor.IsLost && ClosestToLimit.ShareOf(c.Facts, c.Sensor.History.LastReading()?.Value) is not null)
            .Select(c => NameOf(c.Sensor, c.Facts)).Distinct(StringComparer.Ordinal).ToList();
        Caption = lost.Count switch
        {
            0 => Explanation,
            1 => $"No reading: {lost[0]}",
            _ => $"No reading: {lost.Count} sensors",
        };
        EmptyText = _store.IsStale ? $"{_store.StaleText ?? "No readings"}."
            : _store.LastUpdate is null ? ReadingState.WaitingForSensors.Text
            : lost.Count > 0 ? Caption + "."
            : "No reading has a limit.";
        Show();
    }

    private void Show() => KeyedRows.Sync(_shown, [.. _entries.Take(_fits)], row => row.Key, entry => entry.Key, entry => new ClosestReading(entry.Key), Update);

    private void Update(ClosestReading row, ClosestEntry entry)
    {
        if (!_store.SensorsById.TryGetValue(entry.Facts.Id, out var sensor))
        {
            return;
        }

        var facts = entry.Facts;
        var limits = ReadingStates.ScaleOf(facts, _store.Display);
        row.Name = NameOf(sensor, facts, isShort: true);
        row.Hardware = DisplayNames.Short(sensor.GroupName);
        row.Position = Math.Clamp(entry.Share, 0, 1);
        row.PeakPosition = entry.PeakShare is { } peak ? Math.Clamp(peak, 0, 1) : double.NaN;
        row.IsPast = entry.IsPast;
        row.State = entry.State;
        row.ShareText = entry.ShareText();
        row.ValueText = facts.Kind == SensorKind.Throughput && sensor.Value is not null ? sensor.DisplayValue // it keeps its unit
            : facts.Kind == SensorKind.Throughput && row.ValueText.Length > 0 ? row.ValueText // a missed reading: the last one stands in
            : facts.Kind is SensorKind.Data or SensorKind.SmallData && facts.MaximumIsReal
            ? ReadingText.Memory(facts.Kind, entry.Value, facts.Maximum)
            : ReadingText.Tile(facts.Kind, (float)entry.Value, null, sensor.HasNominal, _store.TemperatureUnit);
        row.LimitText = limits.LimitTextFor(entry.State);
        row.DetailText = $"{row.ValueText} · {ShortLimitOf(facts, entry.Value, entry.State) ?? limits.ShortLimitTextFor(entry.State).Replace("critical from ", "critical ", StringComparison.Ordinal)}"; // no room for "from"
        row.PeakText = entry.PeakText() is { Length: > 0 } reached ? $"Peak {reached}" : "";
        row.ToolTip = string.Join(Environment.NewLine, new[]
        {
            $"{row.Name} · {row.Hardware}",
            $"{row.ValueText}, {limits.FullLimitText}",
            entry.IsPast ? "Past its limit" : $"{row.ShareText} of the way to its limit",
            row.PeakText.Length == 0 ? "" : entry.PeakShare >= 1 ? "Peak was past the limit" : $"{row.PeakText} of the way",
        }.Where(line => line.Length > 0));
    }

    /// <summary>The user's name; a memory stick by its slot, as everywhere else; else the list's own words.</summary>
    /// <param name="isShort">For the narrow list (<see cref="ClosestToLimit.ShortNameOf"/>).</param>
    internal static string NameOf(SensorItem sensor, ReadingFacts facts, bool isShort = false) =>
        sensor.IsRenamed || sensor.AutomaticName != sensor.OriginalName ? sensor.Name
        : isShort ? ClosestToLimit.ShortNameOf(facts) : ClosestToLimit.NameOf(facts);

    /// <summary>
    /// "min 11.4" for a rail: of "warns below 11.4 or above 12.6" a narrow entry has no room for even the first number. The side
    /// it is on now, and once it is critical that limit; null for other readings, whose limits are short.
    /// </summary>
    private static string? ShortLimitOf(ReadingFacts facts, double value, BarState state)
    {
        if (facts.Nominal is not { } nominal || ReadingRules.LimitsOf(facts)?.Rule is not { } rule)
        {
            return null;
        }

        var (word, warning, critical) = value < nominal ? ("min", rule.WarningBelow, rule.CriticalBelow) : ("max", rule.WarningAbove, rule.CriticalAbove);
        var limit = state == BarState.Critical ? critical ?? warning : warning ?? critical;
        return limit is { } at ? string.Create(CultureInfo.CurrentCulture, $"{word} {at:0.###}") : null;
    }

    /// <summary>The user did it: left out, not "No reading".</summary>
    private bool IsSwitchedOff(SensorItem sensor) => sensor.Value is null && _store.IsSwitchedOff(sensor.HardwareKind, sensor.Kind);

    /// <summary>One or two missed readings change nothing on screen: the last one stands in.</summary>
    private static double? ValueOf(SensorItem sensor) => sensor.Value ?? sensor.History.LastReading()?.Value;

    /// <summary>
    /// The sensors the user can see, without asking the rules about hundreds that never have a limit: one without an alert
    /// rule has only what a core, memory, a drive or a rail brings along.
    /// </summary>
    private static bool CanHaveALimit(SensorItem sensor) => sensor is { IsHidden: false, IsAdvanced: false, HasDelivered: true }
        && (sensor.Rule is not null || sensor.HasNominal || sensor.Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Data or SensorKind.SmallData);
}
