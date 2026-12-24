namespace SpaceDeck.Core.Formatting;

/// <summary>Plain names for a skin's colours ("Light blue"), for lists where they can be picked.</summary>
public static class ColorNames
{
    public static string For(byte r, byte g, byte b)
    {
        double high = Math.Max(r, Math.Max(g, b)) / 255.0, low = Math.Min(r, Math.Min(g, b)) / 255.0;
        var chroma = high - low;
        var light = (high + low) / 2;
        if (chroma < 0.1)
        {
            return light switch
            {
                > 0.88 => "White",
                > 0.65 => "Light gray",
                > 0.35 => "Gray",
                > 0.14 => "Dark gray",
                _ => "Black",
            };
        }

        double red = r / 255.0, green = g / 255.0, blue = b / 255.0;
        var hue = 60 * (high == red ? (green - blue) / chroma : high == green ? 2 + ((blue - red) / chroma) : 4 + ((red - green) / chroma));
        var name = (hue < 0 ? hue + 360 : hue) switch
        {
            < 16 => "red",
            < 45 => light < 0.35 ? "brown" : "orange",
            < 70 => "yellow",
            < 160 => "green",
            < 185 => "teal",
            < 200 => "cyan",
            < 250 => "blue",
            < 290 => "purple",
            < 345 => "pink",
            _ => "red",
        };
        return light > 0.62 ? "Light " + name
            : light < 0.32 && name != "brown" ? "Dark " + name
            : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>The names of several colours; a second one of the same name gets a number.</summary>
    public static IReadOnlyList<string> Distinct(IEnumerable<(byte R, byte G, byte B)> colours)
    {
        ArgumentNullException.ThrowIfNull(colours);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var (r, g, b) in colours)
        {
            var name = For(r, g, b);
            var count = seen[name] = seen.GetValueOrDefault(name) + 1;
            names.Add(count == 1 ? name : $"{name} {count}");
        }

        return names;
    }
}
