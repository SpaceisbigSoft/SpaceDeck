using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Controls;

/// <summary>A ready-made display for a cooler's screen (<see cref="ScreenContentMode.Display"/>).</summary>
public sealed class PumpDisplayDesign
{
    /// <summary>The heading over the displays that are only a picture.</summary>
    public const string GrowingGroup = PumpDisplayUses.Growing;

    /// <summary>How many pixels a small still picture of a growing one has for each on the screen: Windows may show it a little larger.</summary>
    internal const double StillFineness = 1.5;

    internal PumpDisplayDesign(IArtDesign art) => (Id, Name, Group, Colours, Art) = (art.Id, art.Name, PumpDisplayUses.Of(art.Id), art.Colours, art);

    internal PumpDisplayDesign(IPixelDesign pixel) => (Id, Name, Group, Colours, Pixel) = (pixel.Id, pixel.Name, GrowingGroup, pixel.Colours, pixel);

    /// <summary>Stored in settings.json: never renamed.</summary>
    public string Id { get; }

    /// <summary>As the settings show it.</summary>
    public string Name { get; }

    /// <summary>The heading it stands under.</summary>
    public string Group { get; }

    /// <summary>The colours the user can change.</summary>
    public IReadOnlyList<ArtColour> Colours { get; }

    /// <summary>It moves between the readings.</summary>
    public bool IsMoving { get; } = true;

    /// <summary>It grows with a reading the user chooses (<see cref="PixelGrowth"/>) and has no text.</summary>
    public bool IsGrowing => Pixel is not null;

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
            PixelBitmap.Paint(dc, Pixel, area, model, palette, pixelsPerDip * StillFineness);
            PaintAlarm(dc, area, model);
            return;
        }

        var (left, top) = ((area.Width - (PumpDisplayModel.Units * scale)) / 2, (area.Height - (PumpDisplayModel.Units * scale)) / 2);
        var place = new MatrixTransform(scale, 0, 0, scale, left, top);
        place.Freeze();
        dc.PushTransform(place);
        if (Art is { } art)
        {
            var square = new ArtBox(0, 0, PumpDisplayModel.Units, PumpDisplayModel.Units);
            dc.DrawRectangle(WpfArtCanvas.BrushOf(art.Background(palette).For(square)), null, new Rect(-left / scale, -top / scale, area.Width / scale, area.Height / scale));
            dc.PushClip(Screen); // what a glow throws beyond the square would end at its edge anyway on a square screen
            art.Draw(new WpfArtCanvas(dc, pixelsPerDip), model, palette);
            dc.Pop();
        }

        dc.Pop();
    }

    /// <summary>Over a growing display's picture: the reading past its critical limit, in words. Nothing at other times.</summary>
    internal static void PaintAlarm(DrawingContext dc, Size area, ArtModel model)
    {
        var scale = Math.Min(area.Width, area.Height) / PumpDisplayModel.Units;
        if (scale <= 0 || PixelAlarm.Of(model) is null)
        {
            return;
        }

        var place = new MatrixTransform(scale, 0, 0, scale, (area.Width - (PumpDisplayModel.Units * scale)) / 2, (area.Height - (PumpDisplayModel.Units * scale)) / 2);
        place.Freeze();
        dc.PushTransform(place);
        PixelAlarm.Draw(new WpfArtCanvas(dc, 1), model);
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
/// The ready-made displays there are: by what they show (<see cref="PumpDisplayUses"/>), SpaceDeck's own two first, the growing ones last.
/// Another one is a class in SpaceDeck.Core's Screens/Art/Designs (or an <see cref="IPixelDesign"/> in Screens/Pixels/Designs), nothing else.
/// </summary>
public static class PumpDisplays
{
    public static IReadOnlyList<PumpDisplayDesign> All { get; } =
    [
        .. ArtDesigns.All.Select(a => new PumpDisplayDesign(a)).OrderBy(d => PumpDisplayUses.PlaceOf(d.Group)),
        .. PixelDesigns.All.Select(p => new PumpDisplayDesign(p)),
    ];

    /// <summary>The design with this id; the first one for none, or for one only a newer SpaceDeck knows.</summary>
    public static PumpDisplayDesign Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];
}
