namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Ink on warm paper: two temperatures with their course, and enamel columns for the loads and the memory.</summary>
internal sealed class HeliumCeramicDesign : IArtDesign
{
    /// <summary>The paper's dots; as tiny squares they look the same and cost a fraction, which counts in every frame.</summary>
    private static readonly ArtPath Grain = Grains();

    public string Id => "helium-ceramic";

    public string Name => "Helium Ceramic";

    public string Group => "Helium";

    public int Order => 26;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#EAE5DC"),
        new("cpu", "CPU", "#223D5E"),
        new("gpu", "GPU", "#C84C2B"),
        new("vram", "Video memory", "#9E680D"),
        new("ram", "Memory", "#1F6B60"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var ink = Ink(p);
        var label = p.Readable(p.Follow("#4A443C", "background"), ground, 5);
        var rule = p.Follow("#CDC4B5", "background");
        c.Fill(Grain, p.Follow("#BEB4A3", "background").Alpha(0.55));

        c.Line(28, 58, 452, 58, p.Follow("#C8BEB0", "background"), 1.2);
        if (!HeliumReading.DrawTrouble(c, m, ink, ground, 28, 45, ArtAnchor.Start, 290))
        {
            c.Text(m.Date.ToUpperInvariant(), 28, 45, new(ArtFont.InterSemiBold, 18, label) { Spacing = 0.4, MaxWidth = 250 });
        }

        c.Text(m.FullTime, 452, 46, new(ArtFont.InterBold, 24, ink) { Anchor = ArtAnchor.End, Spacing = -0.3, EqualDigits = true, MaxWidth = 125 });

        var hasFooter = DrawFooter(c, m, p, ink, label);
        var bottom = hasFooter ? 386 : 446d;
        var readings = HeliumReading.Of(m);
        var columns = Columns(m, p, readings);
        var room = columns.Count > 0 ? 188 : 424d;
        if (columns.Count > 0)
        {
            c.Line(228, 70, 228, bottom, rule, 1.2);
            DrawColumns(c, m, p, columns, bottom);
        }

        if (readings.Count > 1)
        {
            var step = hasFooter ? 168 : 196;
            DrawReading(c, m, p, readings[0], 0, room, ink);
            c.Line(28, 56 + step, 28 + room, 56 + step, rule, 1.2);
            DrawReading(c, m, p, readings[1], step, room, ink);
        }
        else if (readings[0].History.Count > 0)
        {
            // One reading: its course takes the place of the second.
            var only = readings[0];
            DrawReading(c, m, p, only with { History = [] }, 0, room, ink);
            c.Line(28, 224, 28 + room, 224, rule, 1.2);
            c.Text(m.HistoryText.ToUpperInvariant(), 28, 254, new(ArtFont.InterSemiBold, 18, label) { Spacing = 0.4 });
            DrawCourse(c, m, p, only, 28, 28 + room, 272, bottom - 6);
        }
        else
        {
            DrawReading(c, m, p, readings[0], (bottom - 230) / 2, room, ink);
        }
    }

    private static ArtPath Grains()
    {
        var all = new ArtPath();
        for (var i = 0; i < 900; i++)
        {
            all.Append(ArtPath.Rect((i % 30 * 16) + 7.4, (i / 30 * 16) + 7.4, 1.2, 1.2));
        }

        return all;
    }

    private static Rgba Ink(ArtPalette p) => p.Readable(p.Follow("#1B1A18", "background"), p["background"], 9);

    private static void DrawReading(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading r, double down, double room, Rgba ink)
    {
        var ground = p["background"];
        var own = ArtPalette.ForState(r.State, p[r.Slot], ground);
        if (r.IsTrouble)
        {
            // The patch behind it comes and goes.
            c.Rect(14, down + 65, 206, 149, own.Alpha((r.State == PumpDisplayState.Critical ? 0.24 : 0.17) * m.Motion.Pulse(r.State)), 12);
            c.Mark(r.State, 21, down + 74.5, 21, own);
        }
        else
        {
            c.Rect(28, down + 79, 12, 12, own.Alpha(r.HasValue ? 1 : 0.4), 2.5);
        }

        HeliumReading.DrawLabel(c, r.Label, 46 + (r.State == PumpDisplayState.Critical ? 4 : 0), down + 94, new(ArtFont.InterBold, 24, p.Readable(p[r.Slot], ground)) { Spacing = 0.6 }, r.State, ground);
        DrawCourse(c, m, p, r, 114, 28 + room - 4, down + 70, down + 95);

        var number = new ArtText(ArtFont.InterBold, 84, r.IsTrouble ? own : r.HasValue ? ink : ink.Alpha(0.45)) { Spacing = -2, EqualDigits = true };
        var isDegree = r.ShortUnit == "°";
        ArtRun[] runs = r.HasValue ? [new(r.Number, number), new(r.Unit, new(ArtFont.InterSemiBold, isDegree ? 32 : 26, own), isDegree ? 3 : 8, isDegree ? -37 : 0)] : [new(r.Number, number)];
        c.Runs(26, down + 172, ArtAnchor.Start, 194, runs);
        HeliumReading.DrawFacts(c, 28, down + 204, ArtAnchor.Start, 188, new(ArtFont.MonoBold, 18, p.Readable(p.Follow("#433D36", "background"), ground, 5)),
            p.Follow("#9E9486", "background"), r.Load, r.Power);
    }

    /// <summary>The last minutes: the lowest and highest of them give the scale, which spans 23 °C at least, so that a calm line stays calm.</summary>
    private static void DrawCourse(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading r, double left, double right, double top, double bottom)
    {
        if (r.History.Count == 0)
        {
            return;
        }

        var past = m.Trace(r.History, 18);
        var (from, span) = HeliumReading.ScaleOf(m, r.History, 0.23);
        var points = past.Select((h, i) => new ArtPoint(left + (i * (right - left) / 17), bottom - (Math.Clamp((h.Share - from) / span, 0, 1) * (bottom - top)))).ToList();
        var own = ArtPalette.ForState(r.State, p[r.Slot], p["background"]);
        c.Fill(ArtPath.Polyline([new(left, bottom), .. points, new(right, bottom)], isClosed: true),
            ArtPaint.Linear(0, points.Min(q => q.Y), 0, bottom, new(0, own.Alpha(0.28)), new(1, own.Alpha(0.02))));
        c.Stroke(ArtPath.Polyline(points), own, ArtStroke.Round(2.6));
        var ring = m.Motion.Seconds / 3 % 1; // a drop's ring around the reading now
        c.Stroke(ArtPath.Circle(points[^1].X, points[^1].Y, 3.8 + (6 * ring)), own.Alpha(0.5 * Math.Sin(Math.PI * ring)), 1.4);
        c.Circle(points[^1].X, points[^1].Y, 3.8, own);
    }

    /// <summary>What a column shows.</summary>
    /// <param name="Text">Above it.</param>
    /// <param name="Of">The reading whose limits stand beside it: only for a temperature.</param>
    private sealed record Column(string Name, string Text, Rgba TextColour, double Share, double Flow, Rgba Edge, Rgba Light, Rgba Far, PumpDisplayValue? Of = null)
    {
        public Rgba Shine => Light.Lighter(0.32);
    }

    private static List<Column> Columns(ArtModel m, ArtPalette p, IReadOnlyList<HeliumReading> readings)
    {
        var ground = p["background"];
        var columns = new List<Column>(4);
        foreach (var r in readings.Where(r => r.HasGauge))
        {
            var isCpu = r.Slot == "cpu";
            var state = ArtPalette.ForState(r.GaugeState, p[r.Slot], ground);
            var isNormal = r.GaugeState == PumpDisplayState.Normal;
            var scaled = r.Percent.Length == 0 && r.HasValue ? r.Temperature : null;
            columns.Add(new(r.Label, scaled is null ? r.Percent.Length > 0 ? r.Percent : r.Number : scaled.MaximumText + (r.ShortUnit == "°" ? "°" : ""),
                p.Readable(p[r.Slot], ground), r.Share, r.Flow,
                isNormal ? p.Follow(isCpu ? "#1A304A" : "#B04022", r.Slot) : state.Darker(0.05),
                isNormal ? p.Follow(isCpu ? "#284A72" : "#DC5B38", r.Slot) : state.Lighter(0.04),
                isNormal ? p.Follow(isCpu ? "#1E3755" : "#BF4726", r.Slot) : state, scaled));
        }

        void Memory(string name, string slot, ArtReading? memory, string text, string edge, string light)
        {
            if (memory is { HasValue: false } or { Share: not null })
            {
                columns.Add(new(name, memory.Share is null ? memory.Number : memory.Percent + "%", p.Readable(p.Follow(text, slot), ground),
                    Math.Clamp(memory.Share ?? 0, 0, 1), m.Motion.Seconds * (slot == "vram" ? 0.11 : 0.09), p.Follow(edge, slot), p.Follow(light, slot), p[slot]));
            }
        }

        Memory("VRAM", "vram", m.VideoMemory, "#855306", "#8F5D0A", "#BF8214");
        Memory("RAM", "ram", m.Memory, "#1F6B60", "#195950", "#297F72");
        return columns;
    }

    private static void DrawColumns(IArtCanvas c, ArtModel m, ArtPalette p, List<Column> columns, double bottom)
    {
        const double top = 104;
        var ground = p["background"];
        var (pitch, width) = columns.Count switch { 4 => (57d, 34d), 3 => (68, 38), 2 => (90, 46), _ => (0, 58) };
        var height = bottom - 32 - top;
        var centre = columns.Count == 4 ? 346.5 : 345;
        for (var i = 1; i <= 3; i++)
        {
            c.Line(240, top + (height * i / 4), 452, top + (height * i / 4), p.Follow("#C6BDB0", "background"), new ArtStroke(1) { Dashes = [2, 4] });
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var x = centre + ((i - ((columns.Count - 1) / 2d)) * pitch);
            var left = x - (width / 2);
            var capsule = ArtPath.RoundRect(left, top, width, height, width / 2);
            c.Text(column.Text, x, 92, new(ArtFont.InterBold, 18, column.TextColour) { Anchor = ArtAnchor.Middle, EqualDigits = true, MaxWidth = columns.Count == 4 ? 45 : 60 });
            c.Fill(capsule, ArtPaint.LinearInBox(0, 0, 1, 0, new(0, p.Follow("#D4CCBE", "background")), new(0.35, p.Follow("#DFD8CA", "background")), new(1, p.Follow("#D6CEBF", "background"))));
            c.Stroke(capsule, p.Follow("#C2B8A8", "background"), 1);
            var filled = height * column.Share;
            if (filled >= 0.5)
            {
                // Enamel lower than the column is wide rises from the bottom, round as ever.
                using (c.Clip(capsule))
                {
                    c.Rect(left, top + height - filled, width, Math.Max(filled, width), ArtPaint.LinearInBox(0, 0, 1, 0, new(0, column.Edge), new(0.34, column.Light), new(1, column.Far)), width / 2);

                    // A sheen climbs through the enamel, up to its round top and no further.
                    var (at, strength) = HeliumReading.Lights(column.Flow, 1).First();
                    var (reach, y) = (Math.Min(60, filled / 2), top + height - (filled * at));
                    using (c.Clip(ArtPath.RoundRect(left, top + height - filled, width, Math.Max(filled, width), width / 2)))
                    {
                        c.Rect(left, y - reach, width, 2 * reach, ArtPaint.Linear(0, y - reach, 0, y + reach,
                            new(0, column.Shine.Alpha(0)), new(0.4, column.Shine.Alpha(0.34 * strength)), new(1, column.Shine.Alpha(0))));
                    }
                }
            }

            if (column.Of is { } limits)
            {
                Limit(limits.Warning, PumpDisplayState.Warning);
                Limit(limits.Critical, PumpDisplayState.Critical);
            }

            c.Text(column.Name, x, bottom - 6, new(ArtFont.InterBold, 17, p.Readable(p.Follow("#3A352F", "background"), ground, 5)) { Anchor = ArtAnchor.Middle });

            void Limit(double? place, PumpDisplayState state)
            {
                if (place is { } at)
                {
                    var y = top + (height * (1 - at));
                    c.Line(left + width + 6, y, left + width + 22, y, ArtPalette.ForState(state, ground, ground), ArtStroke.Round(3));
                }
            }
        }
    }

    /// <summary>Coolant, pump and fans, evenly over the width.</summary>
    /// <returns>False when there are none: then the rest gets the room.</returns>
    private static bool DrawFooter(IArtCanvas c, ArtModel m, ArtPalette p, Rgba ink, Rgba label)
    {
        var ground = p["background"];
        var cells = new List<(string Name, string Number, string Unit, PumpDisplayState State)>(3);
        if (m.Coolant is { } coolant && m.Main != coolant)
        {
            cells.Add(("COOLANT", coolant.Number, coolant.HasValue ? coolant.Unit : "", coolant.State));
        }

        if (m.Pump is { } pump && m.Main != pump)
        {
            cells.Add(("PUMP", pump.Number, pump.HasValue ? " RPM" : "", pump.State));
        }

        if (m.Fans is { } fans)
        {
            cells.Add(("FANS", fans.Number, fans.HasValue ? " RPM" : "", fans.HasValue ? PumpDisplayState.Normal : PumpDisplayState.NoReading));
        }

        if (cells.Count == 0)
        {
            return false;
        }

        c.Line(28, 398, 452, 398, p.Follow("#C0B5A6", "background"), 1.2);
        for (var i = 0; i < cells.Count; i++)
        {
            var (name, number, unit, state) = cells[i];
            var (x, anchor) = i == 0 ? (28, ArtAnchor.Start) : i == cells.Count - 1 ? (452, ArtAnchor.End) : (240d, ArtAnchor.Middle);
            var colour = ArtPalette.ForState(state, state == PumpDisplayState.NoReading ? ink.Alpha(0.5) : ink, ground);
            var isWarm = unit.StartsWith('°');
            var value = new ArtText(ArtFont.InterBold, 24, colour) { EqualDigits = true };
            var width = c.Text(name, x, 424, new(ArtFont.InterSemiBold, 18, label) { Anchor = anchor });
            c.Runs(x, 452, anchor, 134, new(number, value), new(unit, isWarm ? value : new(ArtFont.InterSemiBold, 18, label)));
            var end = anchor switch { ArtAnchor.Start => x + width + 6, ArtAnchor.Middle => x + (width / 2) + 6, _ => x - width - 25 };
            c.Mark(state, end, 408.5, 19, colour);
        }

        return true;
    }
}
