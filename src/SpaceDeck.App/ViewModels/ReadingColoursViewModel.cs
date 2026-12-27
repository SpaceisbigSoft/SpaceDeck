using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.App.ViewModels;

/// <summary>One of the ready-made colours beside a kind of reading.</summary>
public sealed class ReadingSwatch(ReadingColourRow row, string name, string hex) : ObservableObject
{
    public string Name { get; } = name;

    public string Hex { get; } = hex;

    /// <summary>As the dashboard draws it on this skin.</summary>
    public Brush Brush { get; } = DeviceReadings.BrushOf(ReadingColours.Readable(hex, DeviceReadings.IsOnDark));

    /// <summary>For a screen reader: "Temperature, blue".</summary>
    public string Spoken { get; } = $"{row.Name}, {name.ToLowerInvariant()}";

    public string Group => row.Name;

    public bool IsChosen
    {
        get => string.Equals(row.Hex, Hex, StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value) // the others follow the row
            {
                row.Hex = Hex;
            }
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsChosen));
}

/// <summary>A kind of reading (or all of them) with its colour.</summary>
public sealed class ReadingColourRow : ObservableObject
{
    /// <summary>The defaults of the kinds, so that each can be picked for any other.</summary>
    private static readonly (string Name, ReadingColour Of)[] Palette =
    [
        ("White", ReadingColour.Other), ("Blue", ReadingColour.Fan), ("Teal", ReadingColour.Clock), ("Green", ReadingColour.Load),
        ("Lilac", ReadingColour.Power), ("Pink", ReadingColour.Voltage), ("Orange", ReadingColour.Temperature), ("Periwinkle", ReadingColour.Data),
    ];

    internal ReadingColourRow(ReadingColour? kind, string name, string original, string hex, Action changed)
    {
        Kind = kind;
        Name = name;
        Original = original;
        Own = new PumpColour(new ArtColour(name, name, Rgba.Parse(original)), hex, (_, _) =>
        {
            Refresh();
            changed();
        });
        Swatches = [.. Palette.Select(p => new ReadingSwatch(this, p.Name, ReadingColours.Default(p.Of)))];
    }

    /// <summary>Null = one colour for all.</summary>
    public ReadingColour? Kind { get; }

    public string Name { get; }

    public string Original { get; }

    /// <summary>For the chooser with sliders and a hex box; also keeps the colour.</summary>
    public PumpColour Own { get; }

    public IReadOnlyList<ReadingSwatch> Swatches { get; }

    public string Hex
    {
        get => Own.Hex.ToLowerInvariant();
        set => Own.HexText = value;
    }

    /// <summary>It is none of the ready-made ones.</summary>
    public bool IsOwn => !Swatches.Any(s => s.IsChosen);

    public Brush Brush => DeviceReadings.BrushOf(ReadingColours.Readable(Hex, DeviceReadings.IsOnDark));

    public string OwnSpoken => $"{Name}, custom color, now {Hex}";

    private void Refresh()
    {
        foreach (var swatch in Swatches)
        {
            swatch.Refresh();
        }

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>"Colors…" of a Devices tile: a colour for each kind of reading, or one for all. Every change is in the tile at once.</summary>
public sealed partial class ReadingColoursViewModel : ObservableObject
{
    private readonly TileSpec _spec;
    private readonly Action _preview;
    private readonly (Dictionary<string, string>? Kinds, string? One) _before;
    private readonly ReadingColourRow _one;
    private readonly IReadOnlyList<ReadingColourRow> _kinds;
    private bool _isOne;
    private bool _isBusy;

    public ReadingColoursViewModel(TileSpec spec, Action preview)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(preview);
        _spec = spec;
        _preview = preview;
        _before = (spec.KindColours, spec.OneColour);
        _isOne = spec.OneColour is { } one && Rgba.TryParse(one, out _);
        var plain = ReadingColours.Default(ReadingColour.Other);
        _one = new ReadingColourRow(null, "All readings", plain, spec.OneColour ?? plain, Write);
        _kinds = [.. Enum.GetValues<ReadingColour>().Select(k => new ReadingColourRow(
            k, ReadingColours.NameOf(k), ReadingColours.Default(k), spec.KindColours?.GetValueOrDefault(k.ToString()) ?? ReadingColours.Default(k), Write))];
    }

    public IReadOnlyList<ReadingColourRow> Rows => IsOne ? [_one] : _kinds;

    public bool IsOne
    {
        get => _isOne;
        set
        {
            if (SetProperty(ref _isOne, value))
            {
                OnPropertyChanged(nameof(PicksOne));
                OnPropertyChanged(nameof(PicksByKind));
                OnPropertyChanged(nameof(Rows));
                Write();
            }
        }
    }

    // For the two radio buttons: one that is unchecked says nothing, the other one does.
    public bool PicksOne
    {
        get => IsOne;
        set => IsOne |= value;
    }

    public bool PicksByKind
    {
        get => !IsOne;
        set => IsOne &= !value;
    }

    /// <summary>Why a line isn't exactly in the colour of the hex box; empty when each is.</summary>
    public string Note => Rows.All(r => string.Equals(ReadingColours.Readable(r.Hex, DeviceReadings.IsOnDark), r.Hex, StringComparison.OrdinalIgnoreCase)) ? ""
        : DeviceReadings.IsOnDark ? "Dark colors are drawn a little lighter, so that the lines stay visible."
        : "Light colors are drawn darker on this skin, so that the lines stay visible.";

    /// <summary>Puts the tile back as it was before the window opened.</summary>
    public void Cancel()
    {
        if (!ReferenceEquals(_spec.KindColours, _before.Kinds) || _spec.OneColour != _before.One)
        {
            (_spec.KindColours, _spec.OneColour) = _before;
            _preview();
        }
    }

    [RelayCommand]
    private void Reset()
    {
        _isBusy = true;
        foreach (var row in _kinds.Append(_one))
        {
            row.Hex = row.Original;
        }

        IsOne = false;
        _isBusy = false;
        Write();
    }

    /// <summary>Only colours that aren't the default are saved; a kind that this version doesn't know keeps its own.</summary>
    private void Write()
    {
        if (_isBusy)
        {
            return;
        }

        var kinds = (_before.Kinds ?? []).Where(k => !Enum.TryParse<ReadingColour>(k.Key, out _)).ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
        foreach (var row in _kinds.Where(r => !string.Equals(r.Hex, r.Original, StringComparison.OrdinalIgnoreCase)))
        {
            kinds[row.Kind!.Value.ToString()] = row.Hex;
        }

        _spec.KindColours = kinds.Count > 0 ? kinds : null;
        _spec.OneColour = IsOne ? _one.Hex : null;
        OnPropertyChanged(nameof(Note));
        _preview();
    }
}
