using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Readings;

/// <summary>A stretch of a section bar in whole device pixels.</summary>
/// <param name="State">Null for the unlit part (a thin line).</param>
public readonly record struct BarPiece(int X, int Width, BarState? State);

/// <summary>
/// Cuts a section bar of the new look into pieces of whole device pixels, so every step is equally wide and sharp. At full
/// load the gaps close: one solid bar. The drawing itself is the app's StepBar.
/// </summary>
public static class BarPieces
{
    /// <summary>Steps lit for a 0–1 fraction: none when stopped, at least one for any reading above zero.</summary>
    public static int Lit(double fraction, int steps)
    {
        if (double.IsNaN(fraction) || fraction <= 0 || steps <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round(fraction * steps, MidpointRounding.AwayFromZero), 1, steps);
    }

    /// <summary>
    /// The steps that fit and each one's width: a meter too narrow for its steps gets fewer (50, 20, 10); none (0) when not
    /// even ten fit, then the bar is solid.
    /// </summary>
    public static (int Steps, int StepWidth) Fit(int width, int gap, int steps)
    {
        foreach (var count in new[] { steps, 20, 10 })
        {
            var step = count <= 0 || count > steps ? 0 : (width - (gap * (count - 1))) / count;
            if (step >= 1)
            {
                return (count, step);
            }
        }

        return (0, 0);
    }

    /// <param name="width">The room, in device pixels; a stepped bar may be a few pixels shorter.</param>
    /// <param name="gap">Between steps, in device pixels.</param>
    /// <param name="steps">0 = a solid bar.</param>
    /// <param name="fraction">0–1; NaN = no reading.</param>
    /// <param name="decision">Its colour, and whether only the top end has it.</param>
    /// <param name="warnPercent">Where the top end begins, percent of the bar.</param>
    /// <param name="criticalPercent">Where its second part begins; full load begins here too.</param>
    public static IReadOnlyList<BarPiece> Of(int width, int gap, int steps, double fraction, BarDecision decision, int warnPercent, int criticalPercent)
    {
        if (width <= 0)
        {
            return [];
        }

        var (count, step) = Fit(width, Math.Max(0, gap), steps);
        return count == 0 ? Solid(width, fraction, decision, warnPercent, criticalPercent) : Stepped();

        List<BarPiece> Stepped()
        {
            var lit = Lit(fraction, count);
            var pieces = new List<BarPiece>();
            for (var i = 0; i < count; i++)
            {
                BarState? state = i >= lit ? null
                    : decision.TopOnly ? AtTop(decision.State, SectionColours.SegmentLevel(i, count, warnPercent, criticalPercent))
                    : decision.State;
                var x = i * (step + gap);
                if (state == BarState.FullLoad && pieces.Count > 0 && pieces[^1].State == BarState.FullLoad)
                {
                    pieces[^1] = pieces[^1] with { Width = x + step - pieces[^1].X };
                }
                else
                {
                    pieces.Add(new(x, step, state));
                }
            }

            return pieces;
        }
    }

    private static List<BarPiece> Solid(int width, double fraction, BarDecision decision, int warnPercent, int criticalPercent)
    {
        var filled = double.IsNaN(fraction) || fraction <= 0 ? 0
            : Math.Clamp((int)Math.Round(width * Math.Min(fraction, 1), MidpointRounding.AwayFromZero), 1, width);
        var pieces = new List<BarPiece>();
        void Add(int from, int to, BarState? state)
        {
            if (to > from)
            {
                pieces.Add(new(from, to - from, state));
            }
        }

        if (decision.TopOnly)
        {
            var (warn, critical) = SectionColours.NormalizeThresholds(warnPercent, criticalPercent);
            var warnX = Math.Min(filled, (int)Math.Round(width * warn / 100.0));
            var criticalX = Math.Min(filled, (int)Math.Round(width * critical / 100.0));
            Add(0, warnX, BarState.Normal);
            Add(warnX, criticalX, AtTop(decision.State, 1));
            Add(criticalX, filled, AtTop(decision.State, 2));
        }
        else
        {
            Add(0, filled, decision.State);
        }

        Add(filled, width, null);
        return pieces;
    }

    /// <summary>The colour of a part of the bar's top end: level 0 is below it, 1 past the first threshold, 2 past the second.</summary>
    private static BarState AtTop(BarState state, int level) => (state, level) switch
    {
        (BarState.FullLoad, 2) => BarState.FullLoad,
        (BarState.Critical, 2) => BarState.Critical,
        (BarState.Warning or BarState.Critical, >= 1) => BarState.Warning,
        _ => BarState.Normal,
    };
}
