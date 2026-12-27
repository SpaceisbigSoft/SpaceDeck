using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>The kinds of reading that have a colour of their own on a <see cref="WidgetType.Devices"/> tile. Saved by name.</summary>
public enum ReadingColour
{
    Temperature,
    Load,
    Power,
    Voltage,
    Fan,
    Clock,
    Data,
    Other,
}

/// <summary>The colour of each kind of reading, the same for every device. Pure; colours are "#rrggbb".</summary>
public static class ReadingColours
{
    /// <summary>A thin line needs this much contrast with what is behind it (WCAG 1.4.11).</summary>
    private const double LineContrast = 3;

    /// <summary>The background of the skins that is hardest to stand out from, of the dark ones and of the light ones.</summary>
    private const byte LightestDark = 0x3A;
    private const byte DarkestLight = 0xEB;

    /// <summary>
    /// A percentage of something that is full or busy is a load, also of memory or a battery; a fan's duty belongs to its speed.
    /// </summary>
    public static ReadingColour Of(SensorKind kind) => kind switch
    {
        SensorKind.Temperature or SensorKind.TemperatureDifference => ReadingColour.Temperature,
        SensorKind.Load or SensorKind.Level => ReadingColour.Load,
        SensorKind.Power => ReadingColour.Power,
        SensorKind.Voltage => ReadingColour.Voltage,
        SensorKind.Fan or SensorKind.Control => ReadingColour.Fan,
        SensorKind.Clock or SensorKind.Frequency => ReadingColour.Clock,
        SensorKind.Data or SensorKind.SmallData or SensorKind.Throughput => ReadingColour.Data,
        _ => ReadingColour.Other,
    };

    public static string Default(ReadingColour colour) => colour switch
    {
        ReadingColour.Temperature => "#efb577",
        ReadingColour.Load => "#a8d978",
        ReadingColour.Power => "#d4a8ff",
        ReadingColour.Voltage => "#ff9ae0",
        ReadingColour.Fan => "#70baff",
        ReadingColour.Clock => "#61d6c1",
        ReadingColour.Data => "#a5b3ff",
        _ => "#e9e9e9",
    };

    /// <summary>The colour for a kind of reading on this tile: the one for everything, else the user's for the kind, else the default.</summary>
    public static string For(TileSpec spec, SensorKind kind) => For(spec, Of(kind));

    public static string For(TileSpec spec, ReadingColour colour)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return Normalize(spec.OneColour)
            ?? (spec.KindColours is { } own && own.TryGetValue(colour.ToString(), out var hex) ? Normalize(hex) : null)
            ?? Default(colour);
    }

    /// <summary>"#rrggbb" for a colour as people type it ("70BAFF", "#abc"); null when it isn't one.</summary>
    public static string? Normalize(string? text)
    {
        var digits = (text ?? "").Trim().TrimStart('#');
        if (digits.Length == 3)
        {
            digits = string.Concat(digits.Select(c => new string(c, 2)));
        }

        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? "#" + digits.ToLowerInvariant() : null;
    }

    /// <summary>
    /// The colour itself where a thin line of it stands out from the background, else the nearest darker (light skins) or lighter
    /// (dark skins) one that does. What isn't a colour counts as the one of <see cref="ReadingColour.Other"/>.
    /// </summary>
    public static string Readable(string hex, bool darkBackground)
    {
        var text = Normalize(hex) ?? Default(ReadingColour.Other);
        var rgb = new[] { 1, 3, 5 }.Select(i => byte.Parse(text.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        var (back, towards) = darkBackground ? (LightestDark, 255) : (DarkestLight, 0);
        for (var step = 0; step <= 100; step++)
        {
            var mixed = rgb.Select(c => (byte)Math.Round(c + ((towards - c) * step / 100.0))).ToArray();
            if (ColorContrast.Ratio(mixed[0], mixed[1], mixed[2], back, back, back) >= LineContrast)
            {
                return step == 0 ? text : string.Create(CultureInfo.InvariantCulture, $"#{mixed[0]:x2}{mixed[1]:x2}{mixed[2]:x2}");
            }
        }

        return darkBackground ? "#ffffff" : "#000000";
    }

    /// <summary>"Temperature", "Fan speed": the name in the dialog.</summary>
    public static string NameOf(ReadingColour colour) => colour switch
    {
        ReadingColour.Fan => "Fan speed",
        ReadingColour.Data => "Data and transfer",
        _ => colour.ToString(),
    };
}
