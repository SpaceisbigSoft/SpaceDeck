using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A small drawing of what a new dashboard starts with, in the chosen look's greys. Only Headroom has colours: it brings
/// them along, whatever the look. Decoration: the words beside it say the same.
/// </summary>
public sealed class StarterPicture : FrameworkElement, IPixelGridElement
{
    public static readonly DependencyProperty StarterProperty = DependencyProperty.Register(
        nameof(Starter), typeof(DashboardStarter), typeof(StarterPicture), new FrameworkPropertyMetadata(DashboardStarter.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush HeadroomBox = Frozen(0x24, 0x30, 0x3F);
    private static readonly Brush HeadroomWarning = Frozen(0xFB, 0xBF, 0x24);
    private static readonly Brush HeadroomCpu = Frozen(0x38, 0xBD, 0xF8);
    private static readonly Brush HeadroomOther = Frozen(0x2D, 0xD4, 0xBF);

    public StarterPicture()
    {
        PixelGrid.Follow(this);
    }

    public DashboardStarter Starter
    {
        get => (DashboardStarter)GetValue(StarterProperty);
        set => SetValue(StarterProperty, value);
    }

    public double DrawnUnit { get; private set; }

    protected override Size MeasureOverride(Size availableSize) => Starter switch
    {
        DashboardStarter.WideScreen => new Size(112, 28),
        DashboardStarter.TallScreen => new Size(20, 72),
        DashboardStarter.SquareScreen => new Size(56, 56),
        _ => new Size(96, 64),
    };

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var unit = DrawnUnit = PixelGrid.UnitOf(this);
        var box = SkinManager.Brush("Skin.Rule");
        var edge = SkinManager.Brush("Skin.Track");
        var mark = SkinManager.Brush("Skin.TextMuted");
        PixelGrid.Begin(drawingContext, unit);
        switch (Starter)
        {
            case DashboardStarter.ByPart:
                Fill(box, (0, 0, 46, 26), (50, 0, 46, 26), (0, 30, 30, 18), (33, 30, 30, 18), (66, 30, 30, 18), (0, 52, 96, 12));
                break;
            case DashboardStarter.Headroom:
                Fill(HeadroomWarning, (0, 0, 30, 10));
                Fill(HeadroomBox, (33, 0, 63, 10), (0, 13, 30, 34), (33, 13, 30, 34), (66, 13, 30, 34), (0, 50, 96, 14));
                foreach (var x in new[] { 3, 36, 69 })
                {
                    Fill(x == 3 ? HeadroomCpu : HeadroomOther, (x, 18, 16, 3), (x, 26, 10, 3), (x, 34, 20, 3));
                }

                break;
            case DashboardStarter.QuietRuler:
                var lengths = new[] { 14, 32, 8, 20, 24, 12, 18, 26 };
                for (var i = 0; i < lengths.Length; i++)
                {
                    var (x, y) = (i % 2 * 49, i / 2 * 17);
                    Frame(x, y, 46, 13);
                    Fill(mark, (x + 5, y + 5, lengths[i], 3));
                }

                break;
            case DashboardStarter.WideScreen:
                Fill(box, (0, 0, 26, 28), (28.5, 0, 26, 28), (57, 0, 26, 28), (85.5, 0, 26, 28));
                break;
            case DashboardStarter.TallScreen:
                Fill(box, (0, 0, 20, 16), (0, 18.5, 20, 16), (0, 37, 20, 16), (0, 55.5, 20, 16));
                break;
            case DashboardStarter.SquareScreen:
                Fill(box, (0, 0, 56, 28), (0, 31, 27, 25), (29, 31, 27, 25));
                break;
            default:
                // A dashed frame, from short lines so that they are whole pixels too.
                for (var x = 0; x < 96; x += 8)
                {
                    Fill(edge, (x, 0, 4, 1), (x, 63, 4, 1));
                }

                for (var y = 0; y < 64; y += 8)
                {
                    Fill(edge, (0, y, 1, 4), (95, y, 1, 4));
                }

                break;
        }

        PixelGrid.End(drawingContext);

        void Fill(Brush brush, params (double X, double Y, double Width, double Height)[] boxes)
        {
            foreach (var (x, y, width, height) in boxes)
            {
                drawingContext.DrawRectangle(brush, null, new Rect(Math.Round(x * unit), Math.Round(y * unit), PixelGrid.Whole(width, unit), PixelGrid.Whole(height, unit)));
            }
        }

        void Frame(double x, double y, double width, double height) =>
            Fill(edge, (x, y, width, 1), (x, y + height - 1, width, 1), (x, y, 1, height), (x + width - 1, y, 1, height));
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
