namespace SpaceDeck.Core.Screens.Art;

/// <summary>A colour of a design the user can change.</summary>
/// <param name="Id">Stored in settings.json: never renamed.</param>
/// <param name="Name">As the settings show it: "Background", "CPU", "Numbers".</param>
public sealed record ArtColour(string Id, string Name, Rgba Default);

/// <summary>
/// The colours a design draws with: its own, or what the user made of them. Every colour of a drawing comes from here, so that
/// none stays behind when the user changes one.
/// </summary>
public sealed class ArtPalette
{
    private static readonly Rgba Amber = "#F5A623";
    private static readonly Rgba Red = "#EF4444";

    private readonly Dictionary<string, (Rgba Default, Rgba Now)> _slots;

    /// <param name="changed">Slot id → "#RRGGBB"; what isn't a slot or a colour is ignored.</param>
    public ArtPalette(IReadOnlyList<ArtColour> slots, IReadOnlyDictionary<string, string>? changed = null)
    {
        ArgumentNullException.ThrowIfNull(slots);
        _slots = slots.ToDictionary(s => s.Id, s => (s.Default,
            changed is not null && changed.TryGetValue(s.Id, out var hex) && Rgba.TryParse(hex, out var own) ? own : s.Default));
        IsOriginal = _slots.Values.All(s => s.Default.Hex == s.Now.Hex);
    }

    /// <summary>Every slot changed clearly: what doesn't follow the palette then shows, in the preview tool and the tests.</summary>
    public static ArtPalette Recoloured(IReadOnlyList<ArtColour> slots) => new(slots, slots.ToDictionary(s => s.Id, s =>
    {
        var c = Oklch.Of(s.Default);
        return new Oklch(Math.Clamp(c.L < 0.5 ? c.L + 0.08 : c.L - 0.08, 0, 1), Math.Max(c.C, 0.07), c.H + 140).ToRgba().Hex;
    }));

    /// <summary>The user changed nothing.</summary>
    public bool IsOriginal { get; }

    /// <summary>The slot's colour now.</summary>
    public Rgba this[string slot] => _slots[slot].Now;

    /// <summary>
    /// A colour of the original drawing, moved the way the user moved its slot: exactly itself while the slot is unchanged.
    /// A dim track stays dim, a lighter tip stays lighter, a neighbouring hue stays a neighbour.
    /// </summary>
    public Rgba Follow(Rgba original, string slot)
    {
        var (from, to) = _slots[slot];
        if (from.Hex == to.Hex)
        {
            return original;
        }

        var (o, d, n) = (Oklch.Of(original), Oklch.Of(from), Oklch.Of(to));
        return Turned(o, d, n) with { L = Lightness(o.L, d.L, n.L) } is var moved ? moved.ToRgba() : original;
    }

    /// <summary>The same for a colour between two slots, such as the middle of a gradient; 0 = the first slot, 1 = the second.</summary>
    public Rgba Follow(Rgba original, string slot, string other, double share) =>
        Follow(original, slot) is var a && Follow(original, other) is var b ? a.Mix(b, share) : original;

    /// <summary>
    /// The colour, made lighter or darker as far as it needs to be read on a background; unchanged in the original colours.
    /// </summary>
    public Rgba Readable(Rgba colour, Rgba background, double contrast = 3) => IsOriginal ? colour : Contrasting(colour, background, contrast);

    /// <summary>Near-white or near-black, whichever is read better on this colour.</summary>
    public static Rgba InkOn(Rgba background) => background.Luminance > 0.2 ? "#14161A" : "#FFFFFF";

    /// <summary>Amber for a passed warning limit. Never a slot: it means the same in every colour scheme.</summary>
    public static Rgba Warning(Rgba background) => Contrasting(Amber, background, 3);

    /// <summary>Red for a passed critical limit.</summary>
    public static Rgba Critical(Rgba background) => Contrasting(Red, background, 3);

    /// <summary>What a reading is drawn in: amber or red past a limit, otherwise the design's own colour.</summary>
    public static Rgba ForState(PumpDisplayState state, Rgba normal, Rgba background) => state switch
    {
        PumpDisplayState.Warning => Warning(background),
        PumpDisplayState.Critical => Critical(background),
        _ => normal,
    };

    private static Oklch Turned(Oklch o, Oklch from, Oklch to)
    {
        const double grey = 0.025; // below it a hue means nothing
        if (from.C >= grey && to.C >= grey)
        {
            return o with { H = o.H + to.H - from.H, C = Math.Min(o.C * to.C / from.C, o.C + Math.Max(0, to.C - from.C)) };
        }

        // To grey: as much less colourful. From grey: the new colour's share comes on top.
        var kept = from.C >= grey ? o.C * to.C / from.C : o.C;
        var added = from.C >= grey ? 0 : to.C * (1 - Math.Min(0.6, Math.Abs(o.L - from.L)));
        static (double A, double B) Part(double c, double h) => (c * Math.Cos(h * Math.PI / 180), c * Math.Sin(h * Math.PI / 180));
        var (a, b) = (Part(kept, o.H), Part(added, to.H));
        var (x, y) = (a.A + b.A, a.B + b.B);
        return o with { C = Math.Sqrt((x * x) + (y * y)), H = Math.Atan2(y, x) * 180 / Math.PI };
    }

    /// <summary>
    /// A near lightness keeps its distance to the slot (on the other side where there is no room: a track lighter than a black
    /// ground becomes darker than a white one); a far one is scaled.
    /// </summary>
    private static double Lightness(double original, double from, double to)
    {
        var distance = original - from;
        if (Math.Abs(distance) <= 0.3)
        {
            return to + distance is >= 0.02 and <= 0.99 ? to + distance : Math.Clamp(to - distance, 0, 1);
        }

        return distance < 0
            ? original * (from > 0.01 ? Math.Min(to / from, 1.5) : 1)
            : 1 - ((1 - original) * (from < 0.99 ? Math.Min((1 - to) / (1 - from), 1.5) : 1));
    }

    private static Rgba Contrasting(Rgba colour, Rgba background, double contrast)
    {
        if (colour.ContrastTo(background) >= contrast)
        {
            return colour;
        }

        var c = Oklch.Of(colour);
        var isDarkGround = background.Luminance < 0.18;
        for (var i = 1; i <= 50; i++)
        {
            var moved = (c with { L = Math.Clamp(c.L + (isDarkGround ? 0.02 : -0.02) * i, 0, 1) }).ToRgba();
            if (moved.ContrastTo(background) >= contrast)
            {
                return moved;
            }
        }

        return isDarkGround ? Rgba.White : Rgba.Black;
    }
}
