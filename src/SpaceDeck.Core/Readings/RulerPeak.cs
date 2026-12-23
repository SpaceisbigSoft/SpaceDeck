namespace SpaceDeck.Core.Readings;

/// <summary>Where a ruler's peak marker stands, in whole device pixels.</summary>
public static class RulerPeak
{
    /// <summary>
    /// The marker's middle, kept whole inside the scale. Null without a peak, and while the bar reaches the marker: the
    /// reading is then as good as at its peak, which is printed beside it.
    /// </summary>
    /// <param name="width">The scale's width.</param>
    /// <param name="reach">From the marker's middle to its left or right corner.</param>
    /// <param name="bar">The bar's pieces (<see cref="RulerGeometry.Bar"/>).</param>
    /// <param name="peak">The peak on the scale (0–1); NaN without one.</param>
    public static int? MiddleOf(int width, int reach, IReadOnlyList<RulerPiece> bar, double peak)
    {
        ArgumentNullException.ThrowIfNull(bar);
        if (!double.IsFinite(peak) || peak <= 0 || width < 2 * reach)
        {
            return null;
        }

        var middle = Math.Clamp((int)Math.Round(peak * width), reach, width - reach);
        return bar.Count > 0 && middle - reach < bar[^1].To ? null : middle;
    }
}
