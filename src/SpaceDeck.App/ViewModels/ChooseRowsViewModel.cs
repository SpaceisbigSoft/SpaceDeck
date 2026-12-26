using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>What a section tile does with one row, or with all rows of one name.</summary>
/// <param name="Fixed">Why the row has no place of its own to change; null when it can be moved.</param>
/// <param name="NoBig">Why it can never be a big number; null when it can.</param>
/// <param name="NoBar">Why it can never have a bar; null when it can.</param>
/// <param name="NoPeak">Why it can never show its peak; null when it can.</param>
internal sealed record RowFacts(string Key, bool IsShared, string? Fixed, string? NoBig, string? NoBar, string? NoPeak)
{
    /// <summary>What it is called without a rename; not always the key it is saved by.</summary>
    public string AutomaticName { get; init; } = Key;

    /// <summary>A drive's name above its rows: only shown, hidden and renamed.</summary>
    public bool IsHeading { get; init; }

    public bool IsClock { get; init; }

    public bool Big { get; init; }

    public bool Bar { get; init; }

    public bool Number { get; init; }

    public bool Peak { get; init; }

    public bool Shown { get; init; }

    public string Custom { get; init; } = "";
}

/// <summary>One line of "Choose rows…".</summary>
public sealed partial class ChooseRow : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    private string _custom;

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private bool _isBig;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private bool _isBar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private bool _showNumber;

    [ObservableProperty]
    private bool _hasPeak;

    // What can be changed now, and why not: worked out by the window's model after every change.
    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;

    [ObservableProperty]
    private bool _canBeBig;

    [ObservableProperty]
    private string? _bigHint;

    [ObservableProperty]
    private bool _canBeBar;

    [ObservableProperty]
    private string? _barHint;

    [ObservableProperty]
    private bool _canChangeNumber;

    [ObservableProperty]
    private string? _numberHint;

    [ObservableProperty]
    private bool _canShowPeak;

    [ObservableProperty]
    private string? _peakHint;

    [ObservableProperty]
    private string _help = "";

    internal ChooseRow(RowFacts facts)
    {
        Facts = facts;
        _custom = facts.Custom;
        _isShown = facts.Shown;
        _isBig = facts.Big;
        _isBar = facts.Bar;
        _showNumber = facts.Number;
        _hasPeak = facts.Peak;
    }

    internal RowFacts Facts { get; }

    /// <summary>The key its choices are saved by.</summary>
    public string Automatic => Facts.Key;

    public string AutomaticName => Facts.AutomaticName;

    public string Name => string.IsNullOrWhiteSpace(Custom) ? AutomaticName : Custom.Trim();

    public bool HasPlace => Facts.Fixed is null;

    public string? OrderHint => Facts.Fixed;

    /// <summary>A dash stands where a box could never be ticked; a box that only can't be ticked now is there, but off.</summary>
    public bool HasBigBox => Facts.NoBig is null;

    public bool HasBarBox => Facts.NoBar is null;

    public bool HasNumberBox => !Facts.IsHeading;

    public bool HasPeakBox => Facts.NoPeak is null;

    /// <summary>The number shows: always in a big number and without a bar.</summary>
    public bool HasNumber
    {
        get => IsBig || !IsBar || ShowNumber;
        set
        {
            if (IsBar && !IsBig)
            {
                ShowNumber = value;
            }
        }
    }

    partial void OnIsBarChanged(bool value)
    {
        if (value)
        {
            ShowNumber = true;
        }
    }

    internal void Take(RowFacts facts)
    {
        (Custom, IsShown, IsBar, IsBig, ShowNumber, HasPeak) = (facts.Custom, facts.Shown, facts.Bar, facts.Big, facts.Number, facts.Peak);
        ShowNumber = facts.Number; // ticking the bar ticks it too
    }
}

/// <summary>
/// "Choose rows…" of a section tile: which rows it shows, in what order, under which name and how. Works on a copy; what the
/// user didn't touch stays in the tile exactly as it was saved, also when it was never set (null = the defaults).
/// </summary>
public sealed partial class ChooseRowsViewModel : ObservableObject
{
    private const string CoresFixed = "The cores stay together: move the other rows around them.";
    private const string HeadingFixed = "The name stays above its rows.";
    private const string HiddenHint = "Check “Show” first. The choices are kept.";

    private readonly SensorStore _store;
    private readonly TileSpec _original;
    private readonly Dictionary<string, RowFacts> _loaded;
    private readonly List<string> _loadedBig;

    /// <summary>
    /// A cooling group's fans that haven't turned yet: they have no line here, but must come with their bar and peak when
    /// the lists are written, not without them.
    /// </summary>
    private readonly List<string> _later = [];

    /// <summary>Those of them a saved list had: one that isn't in it was unchecked there, and stays so.</summary>
    private List<string> Later(List<string>? saved) => _isReset || saved is null ? _later : [.. _later.Where(saved.Contains)];

    private bool _isReset;
    private bool _busy;

    public ChooseRowsViewModel(SensorStore store, TileSpec spec, string title)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(spec);
        _store = store;
        _original = spec;
        HasBig = SectionLayouts.IsPart(spec.Layout);
        Heading = $"Rows of “{title}”";
        var facts = Read(spec);
        _loaded = facts.ToDictionary(f => f.Key, StringComparer.Ordinal);
        _loadedBig = [.. facts.Where(f => f.Big).Select(f => f.Key)];
        if (HasBig)
        {
            _later = [.. PlanOf(spec).UnusedFans.Select(f => f.Name).Where(n => !_loaded.ContainsKey(n)).Distinct(StringComparer.Ordinal)];
        }

        Rows = [.. facts.Select(f => new ChooseRow(f))];
        foreach (var row in Rows)
        {
            row.PropertyChanged += (_, e) => OnRowChanged(row, e.PropertyName);
        }

        Refresh();
    }

    public string Heading { get; }

    /// <summary>A group with big numbers (<see cref="SectionLayouts.Part"/>); the sidebar's list has none.</summary>
    public bool HasBig { get; }

    public ObservableCollection<ChooseRow> Rows { get; }

    public bool IsEmpty => Rows.Count == 0;

    [ObservableProperty]
    private string _summary = "";

    /// <summary>Says that rows of one name go together; empty when no two rows share a name.</summary>
    public string SharedNote => Rows.FirstOrDefault(r => r.Facts.IsShared) is { } shared
        ? $"Rows with the same name share their choices, like “{shared.AutomaticName}” here."
        : "";

    /// <summary>The user changed something: the tile shows <see cref="Result"/> meanwhile.</summary>
    public event Action? Changed;

    /// <summary>The tile would be saved differently.</summary>
    public bool IsChanged => JsonSerializer.Serialize(Result()) != JsonSerializer.Serialize(_original);

    /// <summary>Moves a row one place within the big numbers or within the other rows.</summary>
    public void Move(ChooseRow row, bool up)
    {
        ArgumentNullException.ThrowIfNull(row);
        var from = Rows.IndexOf(row);
        var to = from < 0 ? -1 : SectionRowOrder.Move(Places(), from, up).ToList().IndexOf(row.Automatic);
        if (to >= 0 && to != from)
        {
            Rows.Move(from, to);
            AfterChange();
        }
    }

    [RelayCommand]
    private void Reset()
    {
        var defaults = Defaults();
        _isReset = true;
        _busy = true;
        for (var i = 0; i < defaults.Count; i++)
        {
            var at = Rows.ToList().FindIndex(r => r.Automatic == defaults[i].Key);
            if (at >= 0)
            {
                Rows[at].Take(defaults[i]);
                Rows.Move(at, Math.Min(i, Rows.Count - 1));
            }
        }

        _busy = false;
        AfterChange();
    }

    /// <summary>The tile with the choices as they are now; a new object each time, with the tile's own id.</summary>
    public TileSpec Result()
    {
        var spec = _original.Clone();
        spec.Id = _original.Id;
        var defaults = Defaults().ToDictionary(f => f.Key, StringComparer.Ordinal);
        spec.HiddenRows = Keys(r => !r.IsShown, f => !f.Shown, _original.HiddenRows);
        spec.PeakRows = Keys(r => r.HasPeak, f => f.Peak, _original.PeakRows, _later);
        spec.Labels = LabelsNow();
        if (HasBig)
        {
            var big = Rows.Where(r => r.IsBig).Select(r => r.Automatic).ToList();
            var kept = Kept(_original.BigRows);
            spec.BigRows = !_isReset && big.SequenceEqual(_loadedBig) ? spec.BigRows
                : kept.Count == 0 && big.SequenceEqual(defaults.Values.Where(f => f.Big).Select(f => f.Key)) ? null
                : [.. big.Concat(kept).Take(SectionLayouts.MaxBigRows)];
        }

        SetBars(spec, defaults);
        SetOrder(spec);
        return spec;

        // Untouched: as saved. Back to the defaults: null, so that the row list follows them again.
        List<string>? Keys(Func<ChooseRow, bool> now, Func<RowFacts, bool> on, List<string>? saved, List<string>? later = null)
        {
            var kept = Kept(saved, later);
            return !_isReset && Rows.All(r => now(r) == on(_loaded[r.Automatic])) ? saved?.ToList()
                : kept.Count == 0 && Rows.All(r => !defaults.TryGetValue(r.Automatic, out var f) || now(r) == on(f)) ? null
                : [.. Rows.Where(now).Select(r => r.Automatic).Concat(kept).Concat(later is null ? [] : Later(saved)).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>Saved choices for rows that aren't there at the moment (a sensor that is gone); a reset drops them.</summary>
    /// <param name="later">Rows that are added anyway (<see cref="_later"/>).</param>
    private List<string> Kept(List<string>? saved, List<string>? later = null) =>
        _isReset || saved is null ? [] : [.. saved.Where(k => !_loaded.ContainsKey(k) && later?.Contains(k) != true)];

    private Dictionary<string, string>? LabelsNow()
    {
        var saved = _original.Labels;
        if (!_isReset && Rows.All(r => r.Custom.Trim() == _loaded[r.Automatic].Custom.Trim()))
        {
            return saved is null ? null : new Dictionary<string, string>(saved, StringComparer.Ordinal);
        }

        var labels = Kept(saved?.Keys.ToList()).ToDictionary(k => k, k => saved![k], StringComparer.Ordinal);
        foreach (var row in Rows.Where(r => r.Name != r.AutomaticName))
        {
            labels[row.Automatic] = row.Name;
        }

        return labels.Count > 0 ? labels : null;
    }

    private void SetBars(TileSpec spec, Dictionary<string, RowFacts> defaults)
    {
        // A bar that is off has no choice about its number.
        bool Same(IReadOnlyDictionary<string, RowFacts> facts) => Rows.Where(r => r.HasBarBox)
            .All(r => !facts.TryGetValue(r.Automatic, out var f) || (r.IsBar == f.Bar && (!r.IsBar || r.ShowNumber == f.Number)));

        if (Same(_loaded) && (!_isReset || (!HasBig && _original.BarRows is not null)))
        {
            return;
        }

        var kept = Kept(_original.BarRows, _later);
        if (HasBig && kept.Count == 0 && Same(defaults))
        {
            (spec.BarRows, spec.BarNumberRows) = (null, null);
            return;
        }

        // From now on the rows decide, not the kinds of an older section.
        SectionRowChoices.DropKinds(spec);
        spec.BarRows = [.. Rows.Where(r => r.IsBar).Select(r => r.Automatic).Concat(kept).Concat(Later(_original.BarRows)).Order(StringComparer.Ordinal)];

        // Never null: in a group that means every bar has its number.
        spec.BarNumberRows = [.. Rows.Where(r => r.IsBar && r.HasNumber).Select(r => r.Automatic).Concat(Kept(_original.BarNumberRows, _later)).Concat(Later(_original.BarNumberRows)).Order(StringComparer.Ordinal)];
    }

    private void SetOrder(TileSpec spec)
    {
        // A fan that began to turn since the window opened has no line in it.
        bool IsRight() => Read(spec).Select(f => f.Key).Where(_loaded.ContainsKey).SequenceEqual(Rows.Select(r => r.Automatic));

        spec.RowOrder = _isReset ? null : _original.RowOrder?.ToList();
        if (IsRight())
        {
            return;
        }

        spec.RowOrder = null;
        if (Kept(_original.RowOrder).Count == 0 && IsRight())
        {
            return;
        }

        // The sidebar's cores are named too: a row can stand above them.
        var keys = Rows.Where(r => r.HasPlace || (!HasBig && !r.Facts.IsHeading)).Select(r => r.Automatic).ToList();
        spec.RowOrder = _isReset ? keys : KeptOrder.MergeKept(_original.RowOrder ?? [], keys, _loaded.ContainsKey);
    }

    private void OnRowChanged(ChooseRow row, string? property)
    {
        if (_busy || property is not (nameof(ChooseRow.Custom) or nameof(ChooseRow.IsShown) or nameof(ChooseRow.IsBig)
            or nameof(ChooseRow.IsBar) or nameof(ChooseRow.ShowNumber) or nameof(ChooseRow.HasPeak)))
        {
            return;
        }

        if (property == nameof(ChooseRow.IsBig))
        {
            // Big numbers come first: to the end of them, or to the start of the other rows.
            var others = Rows.Where(r => r != row).ToList();
            var to = row.IsBig ? others.Count(r => r.IsBig) : others.Count(r => GroupOf(r) < 2);
            Rows.Move(Rows.IndexOf(row), to);
        }

        AfterChange();
    }

    private void AfterChange()
    {
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>Big numbers, a processor's core groups, the rows; in a list the drives' names, then the rows they share.</summary>
    private int GroupOf(ChooseRow row) => HasBig
        ? row.IsBig ? 0 : row.HasPlace ? 2 : 1
        : row.Facts.IsHeading ? 0 : 2;

    private List<RowPlace> Places() => [.. Rows.Select(r => new RowPlace(r.Automatic, GroupOf(r), !r.HasPlace))];

    private void Refresh()
    {
        var places = Places();
        var big = Rows.Count(r => r.IsBig);
        var isFull = big >= SectionLayouts.MaxBigRows;
        _busy = true;
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            (row.CanMoveUp, row.CanMoveDown) = (SectionRowOrder.CanMove(places, i, up: true), SectionRowOrder.CanMove(places, i, up: false));

            row.BigHint = row.Facts.NoBig ?? (!row.IsShown ? HiddenHint
                : isFull && !row.IsBig ? $"{SectionLayouts.MaxBigRows} big numbers are chosen: uncheck one to pick another." : null);
            row.CanBeBig = row.BigHint is null;
            row.BarHint = row.Facts.NoBar ?? (!row.IsShown ? HiddenHint : null);
            row.CanBeBar = row.BarHint is null;
            row.NumberHint = row.Facts.IsHeading ? "A name has no number." : !row.IsShown ? HiddenHint
                : row.IsBig ? "A big number always shows." : !row.IsBar ? "A row without a bar always shows its number." : null;
            row.CanChangeNumber = row.NumberHint is null;
            row.PeakHint = row.Facts.NoPeak ?? (!row.IsShown ? HiddenHint : !HasBig && !row.IsBar ? "The peak is a mark on the bar: check “Bar” first." : null);
            row.CanShowPeak = row.PeakHint is null;

            // The dashes and the boxes that are off can't be reached with Tab: the name box, which can, says why.
            row.Help = string.Join(' ', new[]
            {
                row.Facts.IsShared ? "All rows with this name share these choices." : null,
                row.OrderHint is { } order ? $"Order: {order}" : null,
                HasBig && row.BigHint is { } bigHint ? $"Big number: {bigHint}" : null,
                row.BarHint is { } bar ? $"Bar: {bar}" : null,
                row.NumberHint is { } number ? $"Number: {number}" : null,
                row.PeakHint is { } peak ? $"Peak: {peak}" : null,
            }.OfType<string>());
        }

        _busy = false;
        Summary = string.Join(' ', new[]
        {
            !HasBig ? "The tile changes as you choose."
                : $"{big} of {SectionLayouts.MaxBigRows} big numbers chosen{(isFull ? ": uncheck one to pick another." : ".")}",
            Rows.Any(r => r.Facts is { IsClock: true, NoBar: not null }) && HasBig ? "Clocks have no bar." : null,
        }.OfType<string>());
    }

    private List<RowFacts>? _defaults;

    /// <summary>
    /// A group's own defaults; for a list every row, with a bar where it can have one, as a new section starts in this look.
    /// </summary>
    private List<RowFacts> Defaults()
    {
        if (_defaults is null)
        {
            var spec = _original.Clone();
            (spec.HiddenRows, spec.PeakRows, spec.RowOrder, spec.BigRows, spec.Labels, spec.BarRows, spec.BarNumberRows) = (null, null, null, null, null, null, null);
            if (!HasBig)
            {
                spec.BarRows = [.. _loaded.Keys];
                spec.BarNumberRows = [.. _loaded.Keys];
            }

            _defaults = Read(spec);
        }

        return _defaults;
    }

    /// <summary>Every row the section can show now, hidden ones too, in the tile's order.</summary>
    private List<RowFacts> Read(TileSpec spec)
    {
        var all = spec.Clone();
        (all.HiddenRows, all.Labels) = (null, null);
        if (Sections.IsGone(spec, _store.Sensors, _store.Customizations.FirstHardware, out _))
        {
            all.Hardware = null; // its device is gone: the main one's rows stand in, so they can still be chosen
        }

        RowFacts Own(RowFacts row) => row with
        {
            Shown = spec.HiddenRows?.Contains(row.Key) != true,
            Custom = spec.Labels?.GetValueOrDefault(row.Key) ?? "",
        };

        return [.. (HasBig ? ReadPart(all) : ReadList(all)).Select(Own)];
    }

    private SectionPlan PlanOf(TileSpec spec) =>
        Sections.Plan(spec, _store.Sensors, includeHidden: true, boardName: _store.MotherboardName, firstNames: _store.Customizations.FirstHardware);

    private IEnumerable<RowFacts> ReadList(TileSpec spec)
    {
        var plan = PlanOf(spec);
        return SectionLook.InOrder(plan.Kind, spec, [.. plan.Rows], r => r.Key, r => r.IsHeading)
            .GroupBy(r => r.Key, StringComparer.Ordinal)
            .Select(rows =>
            {
                var first = rows.First();
                var noBar = SectionRowChoices.BarHint(rows);
                var value = rows.SelectMany(r => r.Values).OfType<SensorItem>().FirstOrDefault();
                var bar = noBar is null && value is not null ? SectionBars.RowBar(spec, rows.Key, value.Kind, rows.Any(r => r.Total is not null)) : null;
                var isCore = plan.Kind == Sections.Cpu && Sections.IsCoreRow(rows.Key);
                return new RowFacts(rows.Key, rows.Count() > 1, first.IsHeading ? HeadingFixed : isCore ? CoresFixed : null,
                    NoBig: "Only a group has big numbers.", noBar, NoPeak: noBar is null ? null : "The peak is a mark on the bar, and this row can’t have one.")
                {
                    AutomaticName = first.AutomaticName,
                    IsHeading = first.IsHeading,
                    IsClock = value?.Kind == SensorKind.Clock,
                    Bar = bar is not null,
                    Number = bar?.ShowNumber == true,
                    Peak = spec.PeakRows?.Contains(rows.Key) == true,
                };
            })
            .OrderBy(r => r.IsHeading ? 0 : 1);
    }

    private IEnumerable<RowFacts> ReadPart(TileSpec spec)
    {
        using var tile = new SectionTile(spec, _store);
        var part = tile.Part;
        var rows = part.Big.Concat(part.Rows).DistinctBy(r => r.Key).ToList();
        var kinds = tile.Plan.Rows.GroupBy(r => r.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (Kind: g.SelectMany(r => r.Values).OfType<SensorItem>().FirstOrDefault()?.Kind, Count: g.Count()), StringComparer.Ordinal);
        var barred = Barred(spec, [.. rows.Where(r => !r.ShowsBar).Select(r => r.Key)]);
        var big = part.Big.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

        RowFacts Row(PartRow row)
        {
            var (kind, count) = kinds.GetValueOrDefault(row.Key);
            var isClock = kind == SensorKind.Clock;
            return new RowFacts(row.Key, count > 1, null, null, !barred.Contains(row.Key) ? null : isClock ? "Clocks have no bar." : "This reading has no bar.", null)
            {
                AutomaticName = row.AutomaticName,
                IsClock = isClock,
                Big = big.Contains(row.Key),
                Bar = row.ShowsBar,
                Number = row.ShowsBar && row.ShowsNumber,
                Peak = row.ShowsPeak,
            };
        }

        return
        [
            .. rows.Where(r => big.Contains(r.Key)).Select(Row),
            .. part.CoreGroups.Select(g => new RowFacts(g.Key, false, "The cores stand between the big numbers and the rows.",
                "The cores are shown as a grid.", "The cores are shown as a grid.", null) { Peak = spec.PeakRows?.Contains(g.Key) != false }),
            .. rows.Where(r => !big.Contains(r.Key)).Select(Row),
        ];
    }

    /// <summary>Which of these rows have no bar even when it is chosen.</summary>
    private HashSet<string> Barred(TileSpec spec, List<string> withoutBar)
    {
        if (withoutBar.Count == 0)
        {
            return [];
        }

        var chosen = spec.Clone();
        chosen.BarRows = withoutBar;
        using var tile = new SectionTile(chosen, _store);
        return [.. tile.Part.Big.Concat(tile.Part.Rows).Where(r => !r.ShowsBar && withoutBar.Contains(r.Key)).Select(r => r.Key)];
    }
}
