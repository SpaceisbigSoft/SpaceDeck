using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Controls;

/// <summary>A growing display (<see cref="IPixelDesign"/>) as frozen WPF pictures. Any thread, one at a time.</summary>
internal sealed class PixelBitmap(IPixelDesign design, int width, int height) : IDisposable
{
    private readonly PixelPicture _picture = new(design, width, height);

    /// <summary>What it manages within its budget: 30, or fewer on a slow or busy PC.</summary>
    public int FramesPerSecond => _picture.FramesPerSecond;

    /// <summary>Without readings it stands still by now.</summary>
    public bool IsAtRest => _picture.IsAtRest;

    /// <summary>"320 px, 4.1 ms" for the log.</summary>
    public string Cost => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{_picture.Size} px, {_picture.Milliseconds:0.0} ms, at most {FramesPerSecond} a second");

    /// <summary>The next frame.</summary>
    /// <param name="now">Seconds on a clock that runs evenly.</param>
    /// <param name="rotation">Turned clockwise, for the cooler.</param>
    public BitmapSource Next(ArtModel model, PixelGrowth growth, ArtPalette palette, double now, int rotation = 0) =>
        Make(_picture.Next(PixelTarget.Of(model, growth), palette, now, rotation), rotation);

    /// <summary>The next frame's pixels, upright, for <see cref="Picture"/>: a pool thread makes no WPF object, which would leave a dispatcher there.</summary>
    public byte[] NextPixels(ArtModel model, PixelGrowth growth, ArtPalette palette, double now) => _picture.Next(PixelTarget.Of(model, growth), palette, now);

    public BitmapSource Picture(byte[] upright) => Make(upright, 0);

    /// <summary>One picture of what the readings say, standing still.</summary>
    public BitmapSource Still(ArtModel model, PixelGrowth growth, ArtPalette palette, int rotation = 0) =>
        Make(_picture.Still(PixelTarget.Of(model, growth), palette, rotation: rotation), rotation);

    /// <summary>One picture, drawn into any area.</summary>
    /// <param name="pixels">How many pixels of the picture for each unit of the area.</param>
    public static void Paint(DrawingContext dc, IPixelDesign design, System.Windows.Size area, ArtModel model, ArtPalette palette, double pixels, PixelGrowth growth = PixelGrowth.LoadAndTemperature)
    {
        var shorter = Math.Min(area.Width, area.Height);
        var scale = Math.Clamp(shorter * pixels, 16, PumpDisplayModel.Units) / shorter;
        using var bitmap = new PixelBitmap(design, Math.Max(16, (int)Math.Round(area.Width * scale)), Math.Max(16, (int)Math.Round(area.Height * scale)));
        dc.DrawImage(bitmap.Still(model, growth, palette), new System.Windows.Rect(area));
    }

    public void Dispose() => _picture.Dispose();

    private BitmapSource Make(byte[] pixels, int rotation)
    {
        var (w, h) = rotation is 90 or 270 ? (height, width) : (width, height);
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
