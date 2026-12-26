using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Layout;

/// <summary>Whether a remembered window position still shows on the monitors there are now.</summary>
public static class WindowPlacementRules
{
    /// <summary>How much of a window, across and down, must show on one monitor to be found and dragged back.</summary>
    public const double MinVisible = 80;

    /// <summary>A window's smallest width or height, but never more than its monitor has room for (all in the same units).</summary>
    public static double MinimumThatFits(double minimum, double room) => room > 0 && double.IsFinite(room) ? Math.Min(minimum, room) : minimum;

    /// <summary>
    /// Whether at least <see cref="MinVisible"/> × <see cref="MinVisible"/> of <paramref name="window"/> lies on one of
    /// the monitors' <paramref name="workAreas"/> (all in the same units). Tested per monitor, not against the box
    /// around them all: in an L-shaped or uneven layout that box has corners no monitor shows.
    /// </summary>
    public static bool IsOnAMonitor(PixelRect window, IEnumerable<PixelRect> workAreas)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        foreach (var area in workAreas)
        {
            var across = Math.Min(window.Right, area.Right) - Math.Max(window.X, area.X);
            var down = Math.Min(window.Bottom, area.Bottom) - Math.Max(window.Y, area.Y);
            if (across >= MinVisible && down >= MinVisible)
            {
                return true;
            }
        }

        return false;
    }
}
