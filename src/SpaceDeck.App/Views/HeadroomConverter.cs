using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>What the Headroom templates need in another form; the parameter says which (see <see cref="Convert"/>).</summary>
public sealed class HeadroomConverter : IValueConverter
{
    /// <summary>The colours of a chart's lines, in their order.</summary>
    public IReadOnlyList<Brush> Lines { get; set; } = [];

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (parameter as string, value) switch
    {
        ("section", TileViewModel { Section: not null } tile) => new HeadroomSection(tile),
        ("rows", IEnumerable<object> rows) => rows.Select(r => r is TileReading reading ? Row(reading) : r).ToList(),
        ("lines", IReadOnlyList<TrendLine> lines) when Lines.Count > 0 => lines.Select((l, i) => l with { Brush = Lines[i % Lines.Count] }).ToList(),
        ("short", string text) => Short(text),
        ("number", string text) => text[(text.IndexOf(' ', StringComparison.Ordinal) + 1)..], // "Peak 51"
        ("peak", string { Length: > 0 } text) => "pk " + text[(text.IndexOf(' ', StringComparison.Ordinal) + 1)..], // "pk 51", in a core's cell
        ("share", double share) => double.IsFinite(share) ? string.Create(culture, $"{share * 100:0} %") : "",
        ("number" or "short" or "share" or "peak", _) => "",
        _ => value,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;

    /// <summary>"30 °C" → "30°" where the scale beside it says the rest; other readings stay as they are.</summary>
    internal static string Short(string text) => text.IndexOf(" °", StringComparison.Ordinal) is >= 0 and var at ? text[..at] + "°" : text;

    /// <summary>A battery's voltage has no scale; a fan without one yet gets it, so its track is there from the start.</summary>
    private static HeadroomRow Row(TileReading reading) =>
        new() { Label = reading.Name, Bar = reading.Bar, ShowsBar = reading.Bar.IsDeviation || !reading.Sensor.HasNominal };
}
