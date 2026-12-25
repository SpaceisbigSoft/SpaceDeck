using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// What a growing display says in words, and only past a critical limit: the mark and the reading ("CPU 97 °C") on a dark
/// plate at the bottom, which takes the place of the sign there (<see cref="PixelMark"/>).
/// </summary>
public static class PixelAlarm
{
    private static readonly Rgba Plate = "#0B0B0D";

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

        canvas.Rect(40, 372, 400, 96, Plate, 16); // covers the sign and its rim
        canvas.Mark(PumpDisplayState.Critical, 58, 394, 52, ArtPalette.Critical(Plate));
        canvas.Text($"{value.Name} {value.Number} {value.Unit}", 126, 437, new ArtText(ArtFont.InterSemiBold, 46, Rgba.White) { MaxWidth = 296, EqualDigits = true });
    }
}
