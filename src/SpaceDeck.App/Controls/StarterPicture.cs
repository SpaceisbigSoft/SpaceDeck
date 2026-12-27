using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A small drawing of what a new dashboard starts with, in the chosen look's greys. Decoration: the words
/// beside it say the same.
/// </summary>
public sealed class StarterPicture : FrameworkElement, IPixelGridElement
{
    public static readonly DependencyProperty StarterProperty = DependencyProperty.Register(
        nameof(Starter), typeof(DashboardStarter), typeof(StarterPicture), new FrameworkPropertyMetadata(DashboardStarter.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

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
        DashboardStarter.AllDevices => new Size(112, 64),
        _ => new Size(96, 64),
    };

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var unit = DrawnUnit = PixelGrid.UnitOf(this);
        var box = SkinManager.Brush("Skin.Rule");
        var edge = SkinManager.Brush("Skin.Track");
        PixelGrid.Begin(drawingContext, unit);
        switch (Starter)
        {
            case DashboardStarter.WideScreen:
                Fill(box, (0, 0, 26, 28), (28.5, 0, 26, 28), (57, 0, 26, 28), (85.5, 0, 26, 28));
                break;
            case DashboardStarter.TallScreen:
                Fill(box, (0, 0, 20, 16), (0, 18.5, 20, 16), (0, 37, 20, 16), (0, 55.5, 20, 16));
                break;
            case DashboardStarter.SquareScreen:
                Fill(box, (0, 0, 56, 28), (0, 31, 27, 25), (29, 31, 27, 25));
                break;
            case DashboardStarter.AllDevices:
                // Three columns of cards: a line, and readings of different number below it.
                (double X, double Y, int Rows)[] cards = [(0, 0, 2), (0, 40, 1), (39, 0, 3), (78, 0, 1), (78, 26, 2)];
                foreach (var (x, y, rows) in cards)
                {
                    Fill(edge, (x, y, 34, 2));
                    for (var i = 0; i < rows * 3; i++)
                    {
                        Fill(box, (x + (i % 3 * 12), y + 6 + (i / 3 * 14), 10, 10));
                    }
                }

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
    }
}
