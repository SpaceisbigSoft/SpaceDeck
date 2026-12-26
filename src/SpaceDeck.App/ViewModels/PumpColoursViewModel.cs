using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.ViewModels;

/// <summary>A ready-made display in the picker, with the colours this screen gives it.</summary>
public sealed partial class PumpDisplayChoice(PumpDisplayDesign design, IReadOnlyDictionary<string, string>? colours) : ObservableObject
{
    public PumpDisplayDesign Design { get; } = design;

    public string Id => Design.Id;

    public string Name => Design.Name;

    public string Group => Design.Group;

    /// <summary>The changed colours; a new object at every change, so its pictures are drawn again.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<string, string>? _colours = colours is null ? null : new Dictionary<string, string>(colours);
}

/// <summary>A colour offered in the chooser.</summary>
public sealed record PumpColourPreset(string Name, string Hex)
{
    public Brush Brush { get; } = PumpColour.BrushOf(Hex);
}

/// <summary>One colour of a ready-made display. Hue, saturation and brightness keep what the sliders say, also where a grey or black forgets it.</summary>
public sealed partial class PumpColour : ObservableObject
{
    private readonly ArtColour _slot;
    private readonly Action<PumpColour, bool> _changed;
    private Hsv _hsv;

    internal PumpColour(ArtColour slot, string? own, Action<PumpColour, bool> changed)
    {
        _slot = slot;
        _changed = changed;
        Hex = own is not null && Rgba.TryParse(own, out var colour) ? colour.Hex : slot.Default.Hex;
        _hsv = Hsv.Of(Hex);
    }

    public string Id => _slot.Id;

    public string Name => _slot.Name;

    /// <summary>"#22D3EE".</summary>
    public string Hex { get; private set; }

    /// <summary>For the box: takes "#22D3EE", "22d3ee" or "#2de"; anything else leaves the colour as it is.</summary>
    public string HexText
    {
        get => Hex;
        set
        {
            if (Rgba.TryParse(value, out var colour))
            {
                Take(colour, Hsv.Of(colour));
            }
        }
    }

    public double Hue
    {
        get => _hsv.Hue;
        set => Take(_hsv with { Hue = value });
    }

    /// <summary>0–100.</summary>
    public double Saturation
    {
        get => _hsv.Saturation * 100;
        set => Take(_hsv with { Saturation = value / 100 });
    }

    /// <summary>0–100.</summary>
    public double Brightness
    {
        get => _hsv.Value * 100;
        set => Take(_hsv with { Value = value / 100 });
    }

    public Brush Brush => BrushOf(Hex);

    /// <summary>Under the saturation slider: from grey to the full colour, as bright as it is.</summary>
    public Brush SaturationTrack => Ramp((_hsv with { Saturation = 0 }).ToRgba().Hex, (_hsv with { Saturation = 1 }).ToRgba().Hex);

    public Brush BrightnessTrack => Ramp("#000000", (_hsv with { Value = 1 }).ToRgba().Hex);

    public bool IsChanged => Hex != _slot.Default.Hex;

    /// <summary>For a screen reader: "CPU color, #22D3EE".</summary>
    public string Spoken => $"{Name} color, {Hex}";

    [RelayCommand(CanExecute = nameof(IsChanged))]
    private void Back() => Take(_slot.Default, Hsv.Of(_slot.Default));

    [RelayCommand]
    private void Choose(string hex) => HexText = hex;

    /// <summary>With the hue turned, without telling the owner that the user chose this colour himself.</summary>
    internal void Turn(string from, double degrees)
    {
        var colour = degrees == 0 ? Rgba.Parse(from) : Rgba.Parse(from).TurnHue(degrees);
        Take(colour, Hsv.Of(colour), isOwn: false);
    }

    internal static SolidColorBrush BrushOf(string hex)
    {
        var brush = new SolidColorBrush(ColourOf(hex));
        brush.Freeze();
        return brush;
    }

    private static Color ColourOf(string hex) => Rgba.Parse(hex) is var c ? Color.FromRgb((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255)) : default;

    private static LinearGradientBrush Ramp(string from, string to)
    {
        var brush = new LinearGradientBrush(ColourOf(from), ColourOf(to), 0);
        brush.Freeze();
        return brush;
    }

    private void Take(Hsv hsv) => Take(hsv.ToRgba(), hsv);

    private void Take(Rgba colour, Hsv hsv, bool isOwn = true)
    {
        if (colour.Hex == Hex && hsv == _hsv)
        {
            return;
        }

        var isOther = colour.Hex != Hex;
        (Hex, _hsv) = (colour.Hex, hsv);
        OnPropertyChanged(string.Empty); // all of them hang together
        BackCommand.NotifyCanExecuteChanged();
        if (isOther)
        {
            _changed(this, isOwn);
        }
    }
}

/// <summary>"Colors" under the ready-made display chosen: one row for each of its colours, and a slider that turns them all.</summary>
public sealed partial class PumpColoursViewModel : ObservableObject
{
    private readonly Action<string, string?> _changed;
    private string[] _unturned;
    private double _shift;

    /// <summary>The example moves only when the cooler's display does.</summary>
    [ObservableProperty]
    private bool _moves;

    [ObservableProperty]
    private PixelGrowth _growsWith;

    /// <param name="changed">Colour id and its new "#RRGGBB"; null = the design's own again.</param>
    public PumpColoursViewModel(PumpDisplayChoice choice, Action<string, string?> changed)
    {
        ArgumentNullException.ThrowIfNull(choice);
        Choice = choice;
        _changed = changed;
        Slots = [.. choice.Design.Colours.Select(c => new PumpColour(c, choice.Colours?.GetValueOrDefault(c.Id), OnSlotChanged))];
        _unturned = [.. Slots.Select(s => s.Hex)];
    }

    public PumpDisplayChoice Choice { get; }

    public IReadOnlyList<PumpColour> Slots { get; }

    public bool HasSlots => Slots.Count > 0;

    public bool IsChanged => Slots.Any(s => s.IsChanged);

    /// <summary>All colours turned round the colour circle, −180 to 180 degrees; back at 0 they are what they were.</summary>
    public double Shift
    {
        get => _shift;
        set
        {
            if (!SetProperty(ref _shift, Math.Clamp(value, -180, 180)))
            {
                return;
            }

            for (var i = 0; i < Slots.Count; i++)
            {
                Slots[i].Turn(_unturned[i], _shift);
            }
        }
    }

    /// <summary>Colours that go well on a screen behind glass.</summary>
    public static IReadOnlyList<PumpColourPreset> Presets { get; } =
    [
        new("Red", "#F43F5E"), new("Coral", "#FF6B4A"), new("Orange", "#FB923C"), new("Gold", "#FBBF24"), new("Lime", "#A3E635"), new("Green", "#34D399"),
        new("Teal", "#2DD4BF"), new("Cyan", "#22D3EE"), new("Sky blue", "#38BDF8"), new("Blue", "#3B82F6"), new("Violet", "#8B5CF6"), new("Pink", "#EC4899"),
        new("White", "#FFFFFF"), new("Cream", "#F4E9D3"), new("Silver", "#A9B6C6"), new("Navy", "#0B1730"), new("Dark plum", "#241029"), new("Black", "#000000"),
    ];

    [RelayCommand(CanExecute = nameof(IsChanged))]
    private void BackAll()
    {
        foreach (var slot in Slots)
        {
            slot.BackCommand.Execute(null);
        }
    }

    private void OnSlotChanged(PumpColour slot, bool isOwn)
    {
        if (isOwn)
        {
            // Turning starts anew from the colours as they are now.
            _unturned = [.. Slots.Select(s => s.Hex)];
            SetProperty(ref _shift, 0, nameof(Shift));
        }

        Choice.Colours = Slots.Where(s => s.IsChanged).ToDictionary(s => s.Id, s => s.Hex) is { Count: > 0 } changed ? changed : null;
        _changed(slot.Id, slot.IsChanged ? slot.Hex : null);
        OnPropertyChanged(nameof(IsChanged));
        BackAllCommand.NotifyCanExecuteChanged();
    }
}
