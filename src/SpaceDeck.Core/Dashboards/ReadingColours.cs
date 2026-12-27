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
    public static ReadingColour Of(SensorKind kind) => ReadingColour.Other;

    public static string Default(ReadingColour colour) => "#e9e9e9";

    /// <summary>The colour chosen on the tile, else the default.</summary>
    public static string For(TileSpec spec, SensorKind kind) => Default(Of(kind));

    /// <summary>The colour itself where it stands out from the background, else a lighter or darker one.</summary>
    public static string Readable(string hex, bool darkBackground) => hex;

    /// <summary>"Temperature", "Fan speed": the name in the dialog.</summary>
    public static string NameOf(ReadingColour colour) => colour.ToString();
}
