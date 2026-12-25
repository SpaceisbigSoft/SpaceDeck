using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// What a growing display says in words, and only past a critical limit: the mark and the reading ("CPU 97 °C") on a dark
/// plate at the bottom. A picture that burns brighter isn't enough then.
/// </summary>
public static class PixelAlarm
{
    private static readonly Rgba Plate = ((Rgba)"#0B0B0D").Alpha(0.82);

    /// <summary>The reading past its critical limit, the most important one of several; null = nothing to say.</summary>
    public static PumpDisplayValue? Of(ArtModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Main.State == PumpDisplayState.Critical ? model.Main : model.Readings.Others.FirstOrDefault(o => o.State == PumpDisplayState.Critical);
    }

    /// <summary>Over the finished picture, on 480 × 480 units; nothing without a critical reading.</summary>
    public static void Draw(IArtCanvas canvas, ArtModel model)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (Of(model) is not { } value)
        {
            return;
        }

        canvas.Rect(40, 376, 400, 80, Plate, 16);
        canvas.Mark(PumpDisplayState.Critical, 58, 390, 52, ArtPalette.Critical(Plate));
        canvas.Text($"{value.Name} {value.Number} {value.Unit}", 126, 433, new ArtText(ArtFont.InterSemiBold, 46, Rgba.White) { MaxWidth = 296, EqualDigits = true });
    }
}
