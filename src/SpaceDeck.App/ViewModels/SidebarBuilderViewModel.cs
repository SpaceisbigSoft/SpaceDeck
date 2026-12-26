using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>A row checkbox under a section in the sidebar builder (or the tile editor).</summary>
public sealed partial class SectionOptionChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public SectionOptionChoice(SectionOption option, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(option);
        Key = option.Key;
        Label = option.Label == "Voltage rails" ? Themes.LookWords.Pick(option.Label, "Voltages") : option.Label;
        IsChecked = isChecked;
    }

    public string Key { get; }

    public string Label { get; }

    /// <param name="on">The rows that are on; null = the defaults of <paramref name="layout"/>.</param>
    public static ObservableCollection<SectionOptionChoice> For(SectionKind kind, IReadOnlyCollection<string>? on, string? layout = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var chosen = on ?? kind.DefaultsFor(layout);
        return [.. kind.Options.Select(o => new SectionOptionChoice(o, chosen.Contains(o.Key)))];
    }
}

/// <summary>A section checkbox in the sidebar builder, with its row options.</summary>
public sealed partial class SectionChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    /// <param name="isMissing">The sidebar has this section, but its hardware isn't there right now.</param>
    public SectionChoice(SectionCandidate candidate, SensorStore store, TileSpec? existing = null, bool editing = false, bool isMissing = false)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        Candidate = candidate;
        Existing = existing;
        IsMissing = isMissing;
        Label = isMissing ? $"{candidate.Label} ({TileDevices.MissingNote(store, Sections.DeviceKind(candidate.Kind.Key))})" : candidate.Label;
        IsChecked = editing ? existing is not null : candidate.Recommended;
        Options = SectionOptionChoice.For(candidate.Kind, existing?.Rows, existing?.Layout);

        // The classic builder has no bar choices: there a section's bars are set in its editor.
        if (SkinManager.NewLook)
        {
            RowChoices = new SectionRowChoices(store) { StartsWithBars = existing is null };
            if (existing is not null)
            {
                RowChoices.Load(existing);
            }

            foreach (var option in Options)
            {
                option.PropertyChanged += (_, _) => ListRows();
            }

            ListRows();
        }
    }

    /// <summary>Which rows show a bar; null in the classic look.</summary>
    public SectionRowChoices? RowChoices { get; }

    private void ListRows() => RowChoices?.Show(new TileSpec
    {
        Type = WidgetType.Section,
        Section = Candidate.Kind.Key,
        Hardware = IsMissing ? null : Candidate.HardwareId, // the main one's rows stand in for a missing device's
        Rows = [.. Options.Where(o => o.IsChecked).Select(o => o.Key)],
    });

    /// <summary>The section tile this choice came from when updating a sidebar (keeps its title and row names).</summary>
    public TileSpec? Existing { get; }

    public SectionCandidate Candidate { get; }

    /// <summary>The section stays as it is until its hardware is back (or the user unticks it).</summary>
    public bool IsMissing { get; }

    public string Label { get; }

    public string Glyph => Candidate.Kind.Glyph;

    public ObservableCollection<SectionOptionChoice> Options { get; }
}

/// <summary>
/// "Build sidebar": tick the sections (CPU, GPU, RAM, drives, network…) and their rows; makes a narrow dashboard
/// with the sections stacked, each tall enough for its rows.
/// </summary>
public sealed partial class SidebarBuilderViewModel : ObservableObject
{
    private readonly SensorStore _store;
    private readonly DashboardDocument? _existing;
    private readonly Option<string> _savedFanNumbers;

    [ObservableProperty]
    private bool _includeClock = true;

    [ObservableProperty]
    private string _name = "Sidebar";

    [ObservableProperty]
    private Option<int> _width = null!;

    [ObservableProperty]
    private bool _saveAsNew;

    /// <summary>Why the sidebar can't be made as chosen, or null.</summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>
    /// For every section: fan numbers in both looks, and the bars in the new one (in the classic look those are set per
    /// section, in its editor). A section already in the sidebar gets only what was changed here.
    /// </summary>
    public BarChoicesViewModel Bars { get; } = new();

    /// <param name="columns">The sidebar's width now.</param>
    /// <param name="existing">The sidebar dashboard to update (its sections come pre-ticked), or null to make a new one.</param>
    public SidebarBuilderViewModel(SensorStore store, int columns, DashboardDocument? existing = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        IsUpdate = existing is not null;
        _existing = existing;

        // The sidebar's own sections first, in their order, then what else this PC can show.
        var candidates = Sections.Available(store.Sensors);
        var choices = new List<SectionChoice>();
        foreach (var entry in SidebarUpdate.Entries(existing?.Tiles ?? [], [.. candidates.Select(c => (c.Kind.Key, c.HardwareId))],
            tile => Sections.IsGone(tile, store.Sensors, store.Customizations.FirstHardware, out _)))
        {
            if (entry.Available is { } index)
            {
                choices.Add(new SectionChoice(candidates[index], store, entry.Tile, IsUpdate));
            }
            else if (entry.Tile is { } tile && Sections.Find(tile.Section) is { } kind)
            {
                Sections.IsGone(tile, store.Sensors, store.Customizations.FirstHardware, out var gone);
                var which = !string.IsNullOrWhiteSpace(tile.Title) ? tile.Title : gone is null ? null : DisplayNames.Short(gone);
                var label = which is null ? kind.Title : $"{kind.Title} · {which}";
                choices.Add(new SectionChoice(new SectionCandidate(kind, tile.Hardware, label, true), store, tile, IsUpdate, isMissing: true));
            }
        }

        Choices = [.. choices];
        if (existing is not null)
        {
            Name = existing.Name;
            IncludeClock = existing.Tiles.Any(t => t.Type == WidgetType.Clock);
            if (existing.Tiles.FirstOrDefault(t => t.Type == WidgetType.Section) is { } section)
            {
                Bars.Load(section);
            }

            if (existing.Tiles.FirstOrDefault(t => t.Type == WidgetType.Section && t.Section is "gpu" or "motherboard") is { } fanSection)
            {
                Bars.FanNumbers = SectionBarChoices.FanNumber(SectionBars.Of(fanSection).FanNumbers);
            }
        }

        _savedFanNumbers = Bars.FanNumbers;
        Bars.Settle();
        Width = Widths.MinBy(w => Math.Abs(w.Value - columns))!;
    }

    /// <summary>Updating the sidebar's current dashboard (rather than making a new one).</summary>
    public bool IsUpdate { get; }

    public string Heading => IsUpdate ? "Update the sidebar" : "Build a sidebar";

    public string ActionText => IsUpdate ? "Update" : "Create";

    /// <summary>Set by Create: replace the existing dashboard's layout instead of adding a new dashboard.</summary>
    public bool ReplaceExisting => IsUpdate && !SaveAsNew;

    public ObservableCollection<SectionChoice> Choices { get; }

    public bool HasNoSensors => _store.Sensors.Count == 0;

    public IReadOnlyList<Option<int>> Widths { get; } =
        [new("Narrow (2 columns)", 2), new("Normal (3 columns)", 3), new("Wide (4 columns)", 4), new("Extra wide (6 columns)", 6)];

    /// <summary>Where the sidebar stands, for one that isn't on screen yet; empty = not asked here.</summary>
    public IReadOnlyList<MonitorInfo> MonitorList { get; init; } = [];

    public MonitorInfo? Monitor { get; set; }

    /// <summary>With one monitor there is nothing to choose; the classic window stays as it was.</summary>
    public bool HasMonitorChoice => SkinManager.NewLook && MonitorList.Count > 1;

    /// <summary>Set when Create was pressed.</summary>
    public DashboardDocument? Result { get; private set; }

    public event Action? RequestClose;

    [RelayCommand]
    private void Create()
    {
        if (SkinManager.NewLook && !Bars.Check(out var problem))
        {
            Error = problem;
            return;
        }

        var doc = new DashboardDocument { Name = string.IsNullOrWhiteSpace(Name) ? "Sidebar" : Name.Trim() };
        var tiles = new List<TileSpec>();
        if (IncludeClock && _existing?.Tiles.Any(t => t.Type == WidgetType.Clock) != true)
        {
            tiles.Add(new TileSpec { Type = WidgetType.Clock, RowSpan = 2 });
        }

        // What the sidebar has, in its order: clocks and sections stay where they are unless unticked.
        foreach (var tile in SidebarUpdate.InOrder(_existing?.Tiles ?? []))
        {
            if (Choices.FirstOrDefault(c => ReferenceEquals(c.Existing, tile)) is { } choice)
            {
                if (choice.IsChecked)
                {
                    tiles.Add(SectionOf(choice));
                }
            }
            else if (tile.Type != WidgetType.Clock || IncludeClock)
            {
                tiles.Add(tile.Clone()); // also a section kind from a newer version, which isn't listed
            }
        }

        tiles.AddRange(Choices.Where(c => c.Existing is null && c.IsChecked).Select(SectionOf));
        doc.Tiles = SidebarUpdate.Stack(tiles, Width.Value);
        Result = doc;
        RequestClose?.Invoke();
    }

    /// <summary>The tile for a ticked section: the sidebar's own with all its settings, or a new one.</summary>
    private TileSpec SectionOf(SectionChoice choice)
    {
        var spec = choice.Existing?.Clone()
            ?? new TileSpec { Type = WidgetType.Section, Section = choice.Candidate.Kind.Key, Hardware = choice.Candidate.HardwareId, HardwareName = Sections.DeviceName(choice.Candidate.HardwareId, _store.Sensors) };
        var known = choice.Options.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        List<string> on = [.. choice.Options.Where(o => o.IsChecked).Select(o => o.Key)];
        if (choice.Existing is null || spec.Rows is not null || !choice.Candidate.Kind.DefaultsFor(spec.Layout).ToHashSet(StringComparer.Ordinal).SetEquals(on))
        {
            spec.Rows = KeptOrder.MergeKept(spec.Rows ?? [], on, known.Contains);
        } // else untouched: it goes on following the defaults

        // An updated section keeps its bars (its bar rows and style, or an older section's kind settings, set in its
        // editor); the fan numbers are the builder's choice when the user made one.
        var bars = choice.Existing is { } existing ? SectionBars.Of(existing) : SectionBars.Default;
        if (choice.Existing is null || Bars.FanNumbers != _savedFanNumbers)
        {
            bars = bars with { FanNumbers = Bars.FanNumbers.Value };
        }

        bars.ApplyTo(spec);
        if (choice.RowChoices is { } rows)
        {
            if (choice.Existing is null)
            {
                Bars.ApplyTo(spec);
            }
            else if (Bars.IsChanged)
            {
                Bars.ApplyChangesTo(spec);
            }

            if (choice.Existing is null || rows.IsChanged)
            {
                rows.ApplyTo(spec);
            }
        }

        if (!choice.IsMissing) // without its sensors the rows can't be counted: it keeps the height it had
        {
            var plan = Sections.Plan(spec, _store.Sensors, firstNames: _store.Customizations.FirstHardware);
            spec.RowSpan = SectionLayouts.IsPart(spec.Layout) ? Sections.FitRowSpan(plan, spec) : Sections.FitRowSpan(plan, showTitle: true);
        }

        return spec;
    }
}
