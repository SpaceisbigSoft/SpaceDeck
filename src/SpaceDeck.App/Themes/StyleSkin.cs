using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Themes;

/// <summary>
/// The colours of a dashboard with a style of its own (<see cref="DashboardStyles"/>), laid over the skin's "Skin.*" brushes
/// for one element and what is in it: tiles the style doesn't draw itself stay readable on its background. The skin of the
/// app isn't touched. The style's four main colours are "Headroom.Background", ".Text", ".TextMuted" and ".Edge" (or
/// "Quiet.…") in Views/Styles; the others are mixed from them.
/// </summary>
public static class StyleSkin
{
    /// <summary>The style's key; null = the skin as it is.</summary>
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(StyleSkin), new PropertyMetadata(null, OnKeyChanged));

    private static readonly Dictionary<string, ResourceDictionary> Overlays = new(StringComparer.Ordinal);

    public static string? GetKey(DependencyObject element) => (string?)element.GetValue(KeyProperty);

    public static void SetKey(DependencyObject element, string? value) => element.SetValue(KeyProperty, value);

    /// <summary>The element takes the style of the dashboard it shows (its DataContext). Call after InitializeComponent, which sets the resources.</summary>
    public static void Follow(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(KeyProperty, new Binding(nameof(ViewModels.DashboardDocumentViewModel.ShownStyle)));
    }

    /// <summary>A "Skin.*" brush as a dashboard with this style shows it; for view models, which can't look in an element's resources.</summary>
    public static Brush Brush(string? style, string key) =>
        Overlay(style)?[key] as Brush ?? SkinManager.Brush(key);

    /// <summary>The style's brushes under the skin's keys; null without a style.</summary>
    internal static ResourceDictionary? Overlay(string? style)
    {
        if (DashboardStyles.Normalize(style) is not { } known)
        {
            return null;
        }

        if (!Overlays.TryGetValue(known, out var overlay))
        {
            overlay = known == DashboardStyles.Headroom
                ? Make("Headroom", Color.FromRgb(0x0B, 0x0F, 0x14), Color.FromRgb(0xF8, 0xFA, 0xFC), Color.FromRgb(0xB8, 0xC5, 0xD6), Color.FromRgb(0x2A, 0x36, 0x47))
                : Make("Quiet", Color.FromRgb(0x0D, 0x0F, 0x12), Color.FromRgb(0xF2, 0xF4, 0xF7), Color.FromRgb(0xB8, 0xC0, 0xCC), Color.FromRgb(0x2A, 0x2F, 0x38));
            Overlays[known] = overlay;
        }

        return overlay;
    }

    private static ResourceDictionary Make(string name, Color background, Color text, Color muted, Color edge)
    {
        var own = (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/Views/Styles/{name}.xaml", UriKind.Relative));
        Color Own(string part, Color otherwise) => own[$"{name}.{part}"] is SolidColorBrush { Color: var color } ? color : otherwise;
        (background, text, muted, edge) = (Own("Background", background), Own("Text", text), Own("TextMuted", muted), Own("Edge", edge));
        var faint = Mix(muted, background, 0.2);
        var track = Mix(text, background, 0.6);
        var raised = Mix(background, text, 0.08);

        // States and lines as in the dark skins; both styles are dark.
        var warning = Color.FromRgb(0xFA, 0xCC, 0x15);
        var critical = Color.FromRgb(0xF8, 0x71, 0x71);
        var overlay = new ResourceDictionary();
        void Add(Color color, params string[] keys)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            foreach (var key in keys)
            {
                overlay["Skin." + key] = brush;
            }
        }

        Add(background, "Background", "Surface", "Overlay.Background", "OnAccent");
        Add(text, "Text", "RuleStrong", "Fill", "Line", "Ok", "Connected", "Accent", "Series.0");
        Add(muted, "TextMuted", "Line.Second");
        Add(faint, "TextFaint", "Control.Edge");
        Add(edge, "Rule", "Grid", "BandOk", "Card.Border");
        Add(track, "Track", "Unknown", "Connecting");
        Add(raised, "Hover", "Notice");
        Add(Colors.Transparent, "Card.Background");
        Add(warning, "Warning");
        Add(critical, "Critical", "Disconnected");
        Add(Color.FromRgb(0x25, 0x63, 0xEB), "FullLoad");
        Add(Color.FromRgb(0x60, 0xA5, 0xFA), "Accent.Blue", "Series.3");
        Add(Color.FromRgb(0xB4, 0xA7, 0xFF), "Accent.Indigo");
        Add(Color.FromRgb(0x6F, 0xB7, 0xAE), "Series.1");
        Add(Color.FromRgb(0xA8, 0xA2, 0x9E), "Series.2");
        Add(Color.FromRgb(0x84, 0x7E, 0x78), "Series.4");
        Add(Color.FromRgb(0xC4, 0xA1, 0xD8), "Series.5");
        return overlay;
    }

    /// <summary><paramref name="share"/> of the way from one colour to the other.</summary>
    private static Color Mix(Color from, Color to, double share)
    {
        byte Of(byte a, byte b) => (byte)Math.Round(a + ((b - a) * share));
        return Color.FromRgb(Of(from.R, to.R), Of(from.G, to.G), Of(from.B, to.B));
    }

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        var merged = element.Resources.MergedDictionaries;
        if (Overlay((string?)e.OldValue) is { } old)
        {
            merged.Remove(old);
        }

        if (Overlay((string?)e.NewValue) is { } overlay)
        {
            merged.Add(overlay); // the last one wins
        }
    }
}
