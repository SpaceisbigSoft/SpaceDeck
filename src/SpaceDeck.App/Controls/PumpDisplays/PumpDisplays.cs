using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Controls;

/// <summary>
/// How a ready-made cooler display looks. Everything it says is in the <see cref="PumpDisplayModel"/>: value, scale, limits,
/// peak and state of each reading, and the words for trouble.
/// </summary>
internal interface IPumpDisplayDrawing
{
    /// <summary>Fills the whole screen, also around the drawing when the screen isn't square.</summary>
    Brush Background { get; }

    /// <summary>Draws on 480 × 480 units.</summary>
    void Draw(PumpDisplayPen pen, PumpDisplayModel model);
}

/// <summary>A ready-made display for a cooler's screen (<see cref="ScreenContentMode.Display"/>).</summary>
public sealed class PumpDisplayDesign
{
    /// <summary>The heading over SpaceDeck's own first two.</summary>
    public const string OwnGroup = "SpaceDeck";

    /// <summary>The heading over the displays that are only a picture.</summary>
    public const string GrowingGroup = "Growing (no text)";

    internal PumpDisplayDesign(string id, string name, IPumpDisplayDrawing drawing) => (Id, Name, Group, Colours, Drawing) = (id, name, OwnGroup, [], drawing);

    internal PumpDisplayDesign(IArtDesign art) => (Id, Name, Group, Colours, Art) = (art.Id, art.Name, art.Group, art.Colours, art);

    internal PumpDisplayDesign(IPixelDesign pixel) => (Id, Name, Group, Colours, Pixel) = (pixel.Id, pixel.Name, GrowingGroup, pixel.Colours, pixel);

    /// <summary>Stored in settings.json: never renamed.</summary>
    public string Id { get; }

    /// <summary>As the settings show it.</summary>
    public string Name { get; }

    /// <summary>The heading it stands under.</summary>
    public string Group { get; }

    /// <summary>The colours the user can change; none for the first two.</summary>
    public IReadOnlyList<ArtColour> Colours { get; }

    /// <summary>It moves between the readings.</summary>
    public bool IsMoving => Drawing is null;

    /// <summary>It grows with a reading the user chooses (<see cref="PixelGrowth"/>) and has no text.</summary>
    public bool IsGrowing => Pixel is not null;

    /// <summary>One of the two.</summary>
    internal IPumpDisplayDrawing? Drawing { get; }

    internal IArtDesign? Art { get; }

    /// <summary>Computed pixel by pixel; <see cref="PixelBitmap"/> moves it.</summary>
    internal IPixelDesign? Pixel { get; }

    /// <summary>Draws it into the middle of an area of any shape; its background fills all of it. Any thread, one at a time.</summary>
    internal void Paint(DrawingContext dc, Size area, ArtModel model, ArtPalette palette, double pixelsPerDip)
    {
        var scale = Math.Min(area.Width, area.Height) / PumpDisplayModel.Units;
        if (scale <= 0)
        {
            return;
        }

        if (Pixel is not null)
        {
            // Half as fine again as asked: the settings show their small pictures a little larger where Windows does.
            PixelBitmap.Paint(dc, Pixel, area, model, palette, pixelsPerDip * 1.5);
            return;
        }

        var (left, top) = ((area.Width - (PumpDisplayModel.Units * scale)) / 2, (area.Height - (PumpDisplayModel.Units * scale)) / 2);
        if (Drawing is { } drawing)
        {
            dc.DrawRectangle(drawing.Background, null, new Rect(area));
        }

        var place = new MatrixTransform(scale, 0, 0, scale, left, top);
        place.Freeze();
        dc.PushTransform(place);
        if (Drawing is not null)
        {
            Drawing.Draw(new PumpDisplayPen(dc, pixelsPerDip), model.Readings);
        }
        else if (Art is { } art)
        {
            var square = new ArtBox(0, 0, PumpDisplayModel.Units, PumpDisplayModel.Units);
            dc.DrawRectangle(WpfArtCanvas.BrushOf(art.Background(palette).For(square)), null, new Rect(-left / scale, -top / scale, area.Width / scale, area.Height / scale));
            dc.PushClip(Screen); // what a glow throws beyond the square would end at its edge anyway on a square screen
            art.Draw(new WpfArtCanvas(dc, pixelsPerDip), model, palette);
            dc.Pop();
        }

        dc.Pop();
    }

    private static readonly Geometry Screen = MakeScreen();

    private static RectangleGeometry MakeScreen()
    {
        var square = new RectangleGeometry(new Rect(0, 0, PumpDisplayModel.Units, PumpDisplayModel.Units));
        square.Freeze();
        return square;
    }
}

/// <summary>
/// The ready-made displays there are: SpaceDeck's first two, then every <see cref="IArtDesign"/> by group. Another one is a
/// class in SpaceDeck.Core's Screens/Art/Designs (or an <see cref="IPixelDesign"/> in Screens/Pixels/Designs), nothing else.
/// </summary>
public static class PumpDisplays
{
    public static IReadOnlyList<PumpDisplayDesign> All { get; } =
    [
        new("colour-ring", "Colour ring", new ColourRingDrawing()),
        new("grey-ring", "Grey ring", new GreyRingDrawing()),
        .. ArtDesigns.All.Select(a => new PumpDisplayDesign(a)),
        .. PixelDesigns.All.Select(p => new PumpDisplayDesign(p)),
    ];

    /// <summary>The design with this id; the first one for none, or for one only a newer SpaceDeck knows.</summary>
    public static PumpDisplayDesign Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];
}
