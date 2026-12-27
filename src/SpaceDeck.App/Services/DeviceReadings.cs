using System.Windows.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>What the Devices dashboard and its windows share: the live sensors as <see cref="DeviceCards"/> takes them, and the colours of the kinds.</summary>
internal static class DeviceReadings
{
    public static IReadOnlyList<CardSensor> Of(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return
        [
            // Name, not ListName: only the user's own and a stick's slot differ from the hardware's, and only those take the place of "Temperature".
            .. store.Sensors.Select(s => new CardSensor(
                s.Id, s.HardwareId, s.GroupName, s.HardwareKind, s.Kind, s.OriginalName, s.Name, s.IsHidden, s.IsAdvanced, s.HasDelivered,
                s.Kind == SensorKind.Fan ? Sections.HasTurned(s) : null, s.Nominal, store.MotherboardName)),
        ];
    }

    /// <summary>The skin's background is dark. Works on any skin, also the high contrast ones.</summary>
    public static bool IsOnDark =>
        SkinManager.Brush("Skin.Background") is not SolidColorBrush { Color: var c } || (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B) < 128;

    /// <summary>The colour a kind of reading is drawn in on this tile and this skin.</summary>
    public static Brush InkOf(TileSpec spec, SensorKind kind) => BrushOf(ReadingColours.Readable(ReadingColours.For(spec, kind), IsOnDark));

    public static Brush BrushOf(string hex) => PumpColour.BrushOf(hex);
}
