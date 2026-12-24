namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>What Mirror, Furnace and Orbits have in common.</summary>
internal static class HeliumTrio
{
    /// <summary>
    /// The alert with the name of what it is about. The model leaves the main reading's name out ("Above 85 °C limit"), but
    /// these designs show several readings of the same rank.
    /// </summary>
    /// <param name="style">Where it would get much too small, "Critical: " gives way: the colour and the octagon say that too.</param>
    public static string AlertText(ArtModel m, ArtText style)
    {
        const string critical = "Critical: ";
        var text = Named(m);
        return text.StartsWith(critical, StringComparison.Ordinal) && ArtFonts.Measure(text, style with { MaxWidth = null }) > style.MaxWidth * 1.25
            ? char.ToUpperInvariant(text[critical.Length]) + text[(critical.Length + 1)..]
            : text;
    }

    private static string Named(ArtModel m)
    {
        if (m.Alert is not { } alert || m.Main.State != alert.State || m.Readings.Others.Count == 0)
        {
            return m.Alert?.Text ?? "";
        }

        const string critical = "Critical: ";
        var isCritical = alert.Text.StartsWith(critical, StringComparison.Ordinal);
        var words = isCritical ? alert.Text[critical.Length..] : alert.Text;
        return words.Length == 0 ? alert.Text : $"{(isCritical ? critical : "")}{m.Main.Name} {char.ToLowerInvariant(words[0])}{words[1..]}";
    }

    /// <summary>0 in a still picture, soon 1 in a moving one: for things that are only there while it moves.</summary>
    public static double Presence(ArtMotion motion) => Math.Min(1, motion.Seconds / 1.5);

    /// <summary>Where a light is on its way from 0 to 1, and how bright: it comes up out of nothing and goes out before the end.</summary>
    public static (double At, double Strength) Run(double flow)
    {
        var at = (flow * 0.5) % 1;
        return (at, Math.Pow(Math.Sin(Math.PI * at), 1.5));
    }

    /// <summary>A light that runs along the filled part of a ring and never beyond it.</summary>
    public static void RunAlong(IArtCanvas c, double x, double y, double radius, double from, double to, double flow, Rgba colour, double width)
    {
        var (at, strength) = Run(flow);
        if (strength < 0.02 || to - from < 8)
        {
            return;
        }

        var middle = from + ((to - from) * at);
        var reach = Math.Min(26, (to - from) * 0.3);
        for (var i = 1; i <= 8; i++)
        {
            var half = reach * i / 8;
            c.Arc(x, y, radius, Math.Max(from, middle - half), Math.Min(to, middle + half), colour.Alpha(0.09 * strength), ArtStroke.Round(width));
        }
    }

    /// <summary>A soft patch of light, wider than high or the other way round.</summary>
    public static void Patch(IArtCanvas c, double x, double y, double rx, double ry, Rgba colour)
    {
        if (colour.A < 0.004)
        {
            return;
        }

        c.Fill(ArtPath.Ellipse(x, y, rx, ry), ArtPaint.RadialInBox(0.5, 0.5, 0.5,
            new(0, colour), new(0.45, colour.Alpha(colour.A * 0.5)), new(1, colour.Alpha(0))));
    }
}
