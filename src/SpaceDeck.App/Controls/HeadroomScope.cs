using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Around every tile of a Headroom dashboard: what stands inside gets the style's colours in place of the skin's
/// (<see cref="Look"/>), also the look's own templates, and the colour of the part it shows (<see cref="HueProperty"/>).
/// </summary>
public sealed class HeadroomScope : Decorator
{
    /// <summary>The bar's colour in its normal state: the processor's, the graphics card's or the rest's.</summary>
    public static readonly DependencyProperty HueProperty = DependencyProperty.RegisterAttached(
        "Hue", typeof(Brush), typeof(HeadroomScope),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private ResourceDictionary? _look;

    public HeadroomScope()
    {
        DataContextChanged += (_, _) => SetResourceReference(HueProperty, HueKeyOf(DataContext as TileViewModel));
        SetResourceReference(HueProperty, "Headroom.Cooling");
    }

    /// <summary>"Skin.*" values for everything inside. Set it before the content, once.</summary>
    public ResourceDictionary? Look
    {
        get => _look;
        set
        {
            _look = value;
            Resources.MergedDictionaries.Clear();
            if (value is not null)
            {
                Resources.MergedDictionaries.Add(value);
            }
        }
    }

    public static Brush? GetHue(DependencyObject element) => (Brush?)element.GetValue(HueProperty);

    public static void SetHue(DependencyObject element, Brush? value) => element.SetValue(HueProperty, value);

    internal static string HueKeyOf(TileViewModel? tile)
    {
        var kind = tile switch
        {
            null => null,
            { Type: WidgetType.Section } => Sections.DeviceKind(tile.Spec.Section),
            { Type: WidgetType.CoreMap } => HardwareKind.Cpu,
            _ => tile.Reading?.Sensor.HardwareKind,
        };
        return kind switch
        {
            HardwareKind.Cpu => "Headroom.Cpu",
            HardwareKind.Gpu => "Headroom.Gpu",
            _ => "Headroom.Cooling",
        };
    }
}
