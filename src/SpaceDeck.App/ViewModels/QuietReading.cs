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
/// One reading as the Quiet Ruler style writes it, over a <see cref="ReadingBar"/>: a bar with its marks where the scale has
/// a real end, else a line for the range seen. Lives as long as that bar.
/// </summary>
public sealed partial class QuietReading : ObservableObject
{
    private readonly TileSpec? _tile;
    private readonly bool _showsBar;
    private readonly bool _showsNumber;
    private readonly bool _showsPeak;
    private string _since = "";
    private int _sinceTries;

    /// <summary>"87" for memory in use, whose size stands beside it; else the reading. "—" without one.</summary>
    [ObservableProperty]
    private string _number = "";

    [ObservableProperty]
    private string _unit = "";

    /// <summary>"7.1 of 8 GB"; empty for other readings.</summary>
    [ObservableProperty]
    private string _amount = "";

    /// <summary>For a column or a small screen: "45°", "858", "51 %".</summary>
    [ObservableProperty]
    private string _shortText = "";

    /// <summary>"57°", "1,933".</summary>
    [ObservableProperty]
    private string _shortPeak = "";

    /// <summary>"low 27 · peak 51"; empty while words stand there.</summary>
    [ObservableProperty]
    private string _extremes = "";

    [ObservableProperty]
    private string _peak = "";

    /// <summary>"low 6.4 · peak 7.3 GB", in the middle of a wide box's scale.</summary>
    [ObservableProperty]
    private string _wideExtremes = "";

    /// <summary>What a small screen says below the number: "peak 57°", "peak 27° · no limit set", or the words.</summary>
    [ObservableProperty]
    private string _note = "";

    /// <summary>"Warning since 1:41 AM", "No reading since 9:14 PM", "Full load", "Stopped"; empty when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWords))]
    private string _words = "";

    /// <summary>The same without the time.</summary>
    [ObservableProperty]
    private string _shortWords = "";

    /// <summary>The symbol: a limit is passed, or a fan stands still while it is driven.</summary>
    [ObservableProperty]
    private bool _hasMark;

    /// <summary>A real scale: the framed bar. Else <see cref="HasRange"/>, or neither where the user took the bar away.</summary>
    [ObservableProperty]
    private bool _hasBar;

    [ObservableProperty]
    private bool _hasRange;

    /// <summary>A place on the bar or on the range, 0–1; NaN without a reading.</summary>
    [ObservableProperty]
    private double _position = double.NaN;

    [ObservableProperty]
    private double _low = double.NaN;

    [ObservableProperty]
    private double _high = double.NaN;

    [ObservableProperty]
    private double _warningMark = double.NaN;

    [ObservableProperty]
    private double _criticalMark = double.NaN;

    [ObservableProperty]
    private string _startText = "";

    [ObservableProperty]
    private string _endText = "";

    /// <summary>"warns 85", "warns 80 %".</summary>
    [ObservableProperty]
    private string _warningText = "";

    [ObservableProperty]
    private string _shortWarningText = "";

    [ObservableProperty]
    private string _criticalText = "";

    /// <summary>"range seen, no limit" under a range; empty under a bar.</summary>
    [ObservableProperty]
    private string _rangeText = "";

    [ObservableProperty]
    private string _shortRangeText = "";

    /// <summary>"within limits", or what is wrong; for a voltage's box.</summary>
    [ObservableProperty]
    private string _railText = "";

    /// <param name="key">The row's automatic name.</param>
    /// <param name="label">The user's name for it, else the automatic one.</param>
    /// <param name="tile">The tile showing it (its limits); null = none of its own.</param>
    internal QuietReading(string key, string label, ReadingBar bar, TileSpec? tile, bool showsBar = true, bool showsNumber = true, bool showsPeak = true)
    {
        ArgumentNullException.ThrowIfNull(bar);
        Key = key;
        Label = label;
        Bar = bar;
        _tile = tile;
        _showsBar = showsBar;
        _showsNumber = showsNumber;
        _showsPeak = showsPeak;
        ShortLabel = label != key ? label : ShortOf(key);

        // Asked as if the total were known: it isn't before the first readings, and a box must not change its place then.
        IsMemory = bar.Sensor.Kind is SensorKind.Data or SensorKind.SmallData
            && ReadingRules.NearMaximumOf(ReadingStates.FactsOf(bar.Sensor, tile) with { MaximumIsReal = true }) == NearMaximum.FillingUp;
        RefreshScale();
        RefreshReading(findSince: true);
        bar.PropertyChanged += OnBarChanged;
    }

    public string Key { get; }

    public string Label { get; }

    /// <summary>For a sidebar's narrow column: "Temp", "VRAM". The user's own name stays as it is.</summary>
    public string ShortLabel { get; }

    public ReadingBar Bar { get; }

    /// <summary>Memory in use: drawn over the full width, as a percentage and an amount.</summary>
    public bool IsMemory { get; }

    /// <summary>A supply voltage or the battery: a small box without a bar.</summary>
    public bool IsRail => Kind == SensorKind.Voltage && Bar.Sensor.HasNominal;

    public bool IsFan => Kind == SensorKind.Fan;

    public bool IsPump => IsFan && (Key.Contains("pump", StringComparison.OrdinalIgnoreCase) || Bar.Sensor.OriginalName.Contains("pump", StringComparison.OrdinalIgnoreCase));

    /// <summary>A kind without a real end of its scale (clocks, Vcore, rates): never a bar. Doesn't depend on the reading.</summary>
    public bool IsOpenEnded => !HasOwnScale && Kind is not (SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level
        or SensorKind.Humidity or SensorKind.Fan or SensorKind.Power) && !IsMemory;

    /// <summary>An amount that says nothing on a line of its own ("Available 14.2 GB", "Downloaded").</summary>
    public bool IsAmount => !HasOwnScale && !IsMemory && Kind is SensorKind.Data or SensorKind.SmallData or SensorKind.TimeSpan or SensorKind.Energy;

    public bool HasWords => Words.Length > 0;

    /// <summary>The number shows: a row without a bar always has it.</summary>
    public bool ShowsNumber => _showsNumber || !HasBar;

    /// <summary>"nominal 12 V".</summary>
    public string NominalText => Bar.Sensor.Nominal is { } nominal
        ? "nominal " + nominal.ToString("0.###", CultureInfo.CurrentCulture) : "";

    /// <summary>A fan's 100 % is its real full speed, not only the highest seen.</summary>
    internal bool EndIsReal => ReadingStates.FactsOf(Bar.Sensor, _tile).MaximumIsReal;

    private SensorKind Kind => Bar.Sensor.Kind;

    private bool HasOwnScale => _tile is { ScaleMax: not null } or { ScaleMin: not null } && _tile.Type != WidgetType.Section;

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReadingBar.Mark) or nameof(ReadingBar.CriticalMark) or nameof(ReadingBar.Maximum) or nameof(ReadingBar.MaximumText)
                or nameof(ReadingBar.MinimumText) or nameof(ReadingBar.HasRuler) or nameof(ReadingBar.IsDeviation) or nameof(ReadingBar.ShortLimitText) or nameof(ReadingBar.LimitText):
                RefreshScale();
                RefreshReading(findSince: false);
                break;
            case nameof(ReadingBar.State):
                RefreshReading(findSince: true);
                break;
            case nameof(ReadingBar.Text) or nameof(ReadingBar.Position) or nameof(ReadingBar.LowText) or nameof(ReadingBar.PeakText) or nameof(ReadingBar.LowPosition)
                or nameof(ReadingBar.PeakPosition) or nameof(ReadingBar.RowText) or nameof(ReadingBar.StateText) or nameof(ReadingBar.IsLive) or nameof(ReadingBar.HasNotice):
                RefreshReading(findSince: false);
                break;
        }
    }

    /// <summary>The scale, its ends and limits: only when one of them changes.</summary>
    private void RefreshScale()
    {
        var facts = ReadingStates.FactsOf(Bar.Sensor, _tile);
        var limits = ReadingRules.LimitsOf(facts);
        var hasEnd = Bar.HasRuler && (HasOwnScale || (Kind == SensorKind.Temperature ? limits is not null : IsMemory ? facts.MaximumIsReal : !IsOpenEnded));
        HasBar = hasEnd && _showsBar;
        HasRange = !hasEnd;
        OnPropertyChanged(nameof(ShowsNumber));

        // ReadingBar.Mark is the first limit there is, which may be the critical one.
        var onlyCritical = limits?.Rule is { WarningAbove: null, CriticalAbove: not null };
        WarningMark = hasEnd && !onlyCritical ? Bar.Mark : double.NaN;
        CriticalMark = !hasEnd ? double.NaN : onlyCritical ? Bar.Mark : Bar.CriticalMark;
        ShortWarningText = Limit(WarningMark, limits?.Rule.WarningAbove);
        WarningText = ShortWarningText.Length > 0 ? "warns " + ShortWarningText : "";
        CriticalText = Limit(CriticalMark, limits?.Rule.CriticalAbove);

        var deviates = Bar.IsDeviation;
        RangeText = hasEnd ? "" : deviates ? NominalText : limits is null ? "range seen, no limit" : "range seen";
        ShortRangeText = hasEnd ? "" : deviates ? "" : "range seen";
        if (hasEnd)
        {
            StartText = Bar.MinimumText;
            EndText = IsMemory ? AfterOf(ReadingText.Memory(Kind, Bar.Maximum, Bar.Maximum))
                : Kind == SensorKind.Power ? Bar.MaximumText + " W"
                : Bar.MaximumText;
        }
    }

    private string Limit(double mark, double? limit) => !double.IsFinite(mark) || limit is not { } value ? ""
        : IsMemory ? (mark * 100).ToString("0", CultureInfo.CurrentCulture) + " %"
        : Kind is SensorKind.Load or SensorKind.Level ? Bar.Format((float)value)
        : Bare(Bar.Format((float)value));

    private void RefreshReading(bool findSince)
    {
        var sensor = Bar.Sensor;
        var hasValue = sensor.Value is { } v && float.IsFinite(v);
        var asPercent = IsMemory && hasValue && HasReal(Bar.Position);
        Number = asPercent ? (Bar.Position * 100).ToString("0", CultureInfo.CurrentCulture) : Bar.Number;
        Unit = asPercent ? " %" : Bar.Unit;
        Amount = asPercent ? Bar.RowText : "";
        ShortText = !hasValue ? "–" : asPercent ? Number + " %" : Short(Bar.Text);

        var low = Extreme(sensor.Min);
        var high = Extreme(sensor.Max);
        ShortPeak = _showsPeak && high.Length > 0 ? IsMemory ? Bare(high) : Short(high) : "";
        RefreshPlaces(sensor, low, high);
        RefreshWords(findSince);

        // The words take the place of the extremes: nothing beside them moves.
        var shows = _showsPeak && !HasWords && !HasRange && high.Length > 0;
        Peak = shows ? "peak " + Bare(high) : "";
        Extremes = shows ? low.Length > 0 ? $"low {Bare(low)} · {Peak}" : Peak : "";
        WideExtremes = _showsPeak && high.Length > 0 && low.Length > 0 ? $"low {(UnitOf(low) == UnitOf(high) ? Bare(low) : low)} · peak {high}" : "";

        var peak = _showsPeak && high.Length > 0 ? "peak " + Short(high) : "";
        var limit = HasRange && Kind == SensorKind.Temperature && RangeText.EndsWith("no limit", StringComparison.Ordinal) ? "no limit set" : "";
        Note = HasWords ? Words : peak.Length > 0 && limit.Length > 0 ? $"{peak} · {limit}" : peak + limit;
        RailText = Bar.State >= BarState.Warning || !hasValue ? ShortWords : Bar.LimitText.Length > 0 ? "within limits" : "no limit set";
    }

    private void RefreshPlaces(SensorItem sensor, string low, string high)
    {
        if (!HasRange || Bar.IsDeviation)
        {
            (Position, Low, High) = (Bar.Position, _showsPeak ? Bar.LowPosition : double.NaN, _showsPeak ? Bar.PeakPosition : double.NaN);
            if (HasRange)
            {
                (StartText, EndText) = (Bar.MinimumText, Bar.MaximumText);
            }

            return;
        }

        // From the lowest to the highest seen: no end is made up.
        StartText = Bare(low);
        EndText = UnitOf(low) == UnitOf(high) ? Bare(high) : high;
        Position = sensor.Value is not { } value || !float.IsFinite(value) || sensor.Min is not { } min || sensor.Max is not { } max ? double.NaN
            : max > min ? Math.Clamp((value - (double)min) / ((double)max - min), 0, 1)
            : 0.5;
        (Low, High) = (double.NaN, double.NaN);
    }

    private void RefreshWords(bool findSince)
    {
        var isPast = Bar.State >= BarState.Warning;
        if (findSince || !isPast)
        {
            (_since, _sinceTries) = ("", 0);
        }

        if (isPast && _since.Length == 0 && _sinceTries < 3)
        {
            _sinceTries++; // the history may still be loading
            _since = FindSince();
        }

        var state = Bar.Sensor.State;
        HasMark = isPast || Bar.HasNotice;
        ShortWords = isPast ? Bar.StateText
            : Bar.HasNotice ? "Not turning"
            : !state.HasValue ? state.ShortText
            : Bar.StateText;
        Words = isPast && _since.Length > 0 ? $"{Bar.StateText} since {_since}"
            : !isPast && !state.HasValue ? state.Text
            : ShortWords;
    }

    /// <summary>"1:41 AM", from the last hour's readings; empty when it began before them.</summary>
    private string FindSince()
    {
        var rule = ReadingRules.LimitsOf(ReadingStates.FactsOf(Bar.Sensor, _tile))?.Rule;
        if ((Bar.State == BarState.Critical ? rule?.CriticalAbove : rule?.WarningAbove ?? rule?.CriticalAbove) is not { } limit)
        {
            return "";
        }

        var since = new QuietSince(limit, (long)LimitWatch.Quiet.TotalMilliseconds);
        Bar.Sensor.History.ForEach(since.Add);
        return since.Since is { } at ? Appearance.Time(DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime) : "";
    }

    private string Extreme(float? value) => value is not { } v || !float.IsFinite(v) ? ""
        : IsMemory ? ReadingText.Memory(Kind, v, null)
        : Bar.Format(v);

    /// <summary>Degrees keep their sign, speeds need none in their column; the rest keep the unit.</summary>
    private string Short(string text) => Kind switch
    {
        SensorKind.Temperature or SensorKind.TemperatureDifference => Bare(text) + "°",
        SensorKind.Fan => Bare(text),
        _ => text,
    };

    private static string ShortOf(string key) => key switch
    {
        "Temperature" => "Temp",
        "Hot spot" => "Hot",
        "VRAM used" => "VRAM",
        _ => key.StartsWith("System ", StringComparison.Ordinal) && key.Length > 10 ? key[7..] : key,
    };

    private static bool HasReal(double value) => double.IsFinite(value);

    private static string AfterOf(string text) => text.IndexOf(" of ", StringComparison.Ordinal) is >= 0 and var at ? text[(at + 4)..] : text;

    private static string Bare(string text) => text.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var at ? text[..at] : text;

    private static string UnitOf(string text) => text.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var at ? text[at..] : "";
}
