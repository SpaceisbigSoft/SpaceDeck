using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A section row in the tile editor: shown or hidden, the automatic name and the user's (blank = automatic), and
/// whether it shows as a bar with or without its number after it.
/// </summary>
public sealed partial class RowNameChoice : ObservableObject
{
    [ObservableProperty]
    private string _custom = "";

    [ObservableProperty]
    private bool _isShown = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private bool _isBar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private bool _showNumber;

    /// <param name="barHint">Why the row can't be a bar (the tooltip of its disabled Bar tick); null when it can.</param>
    public RowNameChoice(string automatic, string custom, bool isShown, string? barHint = null, bool isBar = false, bool showNumber = false)
    {
        Automatic = automatic;
        BarHint = barHint;
        Custom = custom;
        IsShown = isShown;
        IsBar = barHint is null && isBar;
        ShowNumber = showNumber; // after IsBar, whose tick also ticks the number
    }

    /// <summary>The key its choices are saved by.</summary>
    public string Automatic { get; }

    /// <summary>What it is called without a rename; not always the key.</summary>
    public string AutomaticName { get => field ?? Automatic; init; }

    /// <summary>The user's name for it, else the automatic one (where names can't be changed).</summary>
    public string Name => string.IsNullOrWhiteSpace(Custom) ? AutomaticName : Custom.Trim();

    /// <summary>Why the row can't be a bar (more than one value, or a heading); null when it can.</summary>
    public string? BarHint { get; }

    public bool CanBeBar => BarHint is null;

    /// <summary>The number shows: always without a bar, so its tick can only be taken off a bar.</summary>
    public bool HasNumber
    {
        get => !IsBar || ShowNumber;
        set
        {
            if (IsBar)
            {
                ShowNumber = value;
            }
        }
    }

    // A row whose bar is newly ticked starts with its number after the bar.
    partial void OnIsBarChanged(bool value)
    {
        if (value)
        {
            ShowNumber = true;
        }
    }
}

/// <summary>
/// The rows of one section and what the user chose for each, in the tile editor and the sidebar builder. Choices are kept
/// while the section's options change, also for rows that aren't there at the moment.
/// </summary>
public sealed partial class SectionRowChoices : ObservableObject
{
    private readonly SensorStore _store;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarRows))]
    private IReadOnlyList<RowNameChoice> _rows = [];

    /// <summary>Row renames typed so far, kept while options change (automatic name → custom name).</summary>
    private readonly Dictionary<string, string> _labelEdits = new(StringComparer.Ordinal);

    /// <summary>What the rows listed so far are called without a rename, by key: only a name that differs from it is a rename.</summary>
    private readonly Dictionary<string, string> _automaticNames = new(StringComparer.Ordinal);

    /// <summary>Rows switched off (hidden), kept while options change.</summary>
    private readonly HashSet<string> _hiddenEdits = new(StringComparer.Ordinal);

    /// <summary>Rows shown as a bar, kept while options change.</summary>
    private readonly HashSet<string> _barEdits = new(StringComparer.Ordinal);

    /// <summary>Bar rows with their number after the bar, kept while options change.</summary>
    private readonly HashSet<string> _barNumberEdits = new(StringComparer.Ordinal);

    public SectionRowChoices(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>The rows that can show a bar.</summary>
    public IReadOnlyList<RowNameChoice> BarRows => [.. Rows.Where(r => r.CanBeBar)];

    /// <summary>The user ticked or unticked something since <see cref="Load"/>.</summary>
    public bool IsChanged { get; private set; }

    /// <summary>For a section made in the new look: every row that can have a bar starts with one, as in its picture.</summary>
    public bool StartsWithBars { get; set; }

    /// <summary>Lists the rows <paramref name="preview"/> would show now; null = none.</summary>
    public void Show(TileSpec? preview)
    {
        Remember();
        if (preview is null)
        {
            Rows = [];
            return;
        }

        // Rows that share an automatic name (each drive's "Temperature") share their choices.
        Rows = [.. Sections.Plan(preview, _store.Sensors, includeHidden: true).Rows
            .GroupBy(r => r.Key, StringComparer.Ordinal)
            .Select(rows => Choice(rows.Key, rows.First().AutomaticName, BarHint(rows)))];
    }

    /// <summary>
    /// Takes over a saved section's choices, before its rows are listed. A section saved before rows chose for themselves has
    /// the bars its kind settings gave it, so it looks the same in the editor as on screen.
    /// </summary>
    public void Load(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        Rows = []; // rows listed so far belong to another section: their edits must not overwrite the saved ones
        _hiddenEdits.UnionWith(spec.HiddenRows ?? []);
        foreach (var (automatic, custom) in spec.Labels ?? [])
        {
            _labelEdits[automatic] = custom;
        }

        LoadBarRows(spec);
        IsChanged = false;
    }

    /// <summary>Writes the choices into a section; from then on its rows decide about their bars, not the old kind settings.</summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        Remember();
        var labels = _labelEdits
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && kv.Value.Trim() != _automaticNames.GetValueOrDefault(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Trim(), StringComparer.Ordinal);
        spec.Labels = labels.Count > 0 ? labels : null;
        spec.HiddenRows = _hiddenEdits.Count > 0 ? _hiddenEdits.Order(StringComparer.Ordinal).ToList() : null;

        DropKinds(spec);

        // An empty list rather than null, so the rows decide and not the old kind settings.
        spec.BarRows = [.. _barEdits.Order(StringComparer.Ordinal)];
        var numbers = _barNumberEdits.Where(_barEdits.Contains).Order(StringComparer.Ordinal).ToList();
        spec.BarNumberRows = numbers.Count > 0 ? numbers : null;
    }

    /// <summary>Clears an older section's kind settings, once its rows decide about their bars; its style and fan numbers stay.</summary>
    internal static void DropKinds(TileSpec spec)
    {
        var now = SectionBars.Of(spec);
        (SectionBars.Default with { Style = now.Style, FanNumbers = now.FanNumbers }).ApplyTo(spec);
    }

    private RowNameChoice Choice(string key, string automaticName, string? barHint)
    {
        _automaticNames[key] = automaticName;

        // A row listed for the first time in a new section.
        if (StartsWithBars && barHint is null && _seen.Add(key))
        {
            _barEdits.Add(key);
            _barNumberEdits.Add(key);
        }

        var choice = new RowNameChoice(key, _labelEdits.GetValueOrDefault(key, ""), !_hiddenEdits.Contains(key),
            barHint, _barEdits.Contains(key), _barNumberEdits.Contains(key)) { AutomaticName = automaticName };
        choice.PropertyChanged += (_, _) => IsChanged = true;
        return choice;
    }

    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>Why rows can't be a bar (only a row with one value can); null when they can.</summary>
    internal static string? BarHint(IEnumerable<SectionRowPlan> rows) =>
        rows.Any(r => r.IsHeading) ? "Headings have no value to show as a bar"
        : rows.All(r => r.Values.Count(v => v is not null) == 1) ? null
        : "Rows with more than one value show numbers";

    private void Remember()
    {
        foreach (var row in Rows)
        {
            _labelEdits[row.Automatic] = row.Custom;
            Set(_hiddenEdits, row.Automatic, !row.IsShown);

            // A row that can't be a bar right now (another column switched on) keeps its earlier choice.
            if (row.CanBeBar)
            {
                Set(_barEdits, row.Automatic, row.IsBar);
                Set(_barNumberEdits, row.Automatic, row.IsBar && row.ShowNumber);
            }
        }
    }

    private static void Set(HashSet<string> set, string key, bool on)
    {
        if (on)
        {
            set.Add(key);
        }
        else
        {
            set.Remove(key);
        }
    }

    private void LoadBarRows(TileSpec spec)
    {
        if (spec.BarRows is { } barRows)
        {
            _barEdits.UnionWith(barRows);
            _barNumberEdits.UnionWith(spec.BarNumberRows ?? []);
            return;
        }

        var shown = spec;
        if (Sections.IsGone(spec, _store.Sensors, _store.Customizations.FirstHardware, out _))
        {
            shown = spec.Clone(); // its device is gone: go by the main one's rows, or saving would lose the bars
            shown.Hardware = null;
        }

        foreach (var row in Sections.Plan(shown, _store.Sensors, includeHidden: true).Rows)
        {
            if (!row.IsHeading && row.Values.OfType<SensorItem>().ToList() is [var value]
                && SectionBars.RowBar(spec, row.Key, value.Kind, row.Total is not null) is { } bar)
            {
                _barEdits.Add(row.Key);
                if (bar.ShowNumber)
                {
                    _barNumberEdits.Add(row.Key);
                }
            }
        }
    }
}
