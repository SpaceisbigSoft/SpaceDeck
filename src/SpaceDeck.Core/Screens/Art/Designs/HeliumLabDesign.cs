using System.Globalization;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>A page from a lab book: the coolant in large, both chips beside it, and their temperatures over the last minutes.</summary>
internal sealed class HeliumLabDesign : IArtDesign
{
    private const double PlotLeft = 72;
    private const double PlotRight = 396;
    private const double PlotTop = 248;

    /// <summary>The line's points from one dot to the next.</summary>
    private const int Fine = 4;

    private static readonly ArtPath Whole = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath Grid = ArtPath.Hatch(new(11.4, 12, 480, 456), 24, 0); // dashed: far cheaper than 400 circles
    private static readonly ArtPath Arrow = ArtPath.Parse("M-8 0H7M1.5 -5.5 7 0 1.5 5.5");

    public string Id => "helium-lab";

    public string Name => "Helium Lab";

    public string Group => "Helium";

    public int Order => 30;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Paper", "#F6F3EC"),
        new("numbers", "Ink", "#14181D"),
        new("coolant", "Coolant", "#0D9488"),
        new("cpu", "CPU", "#2563EB"),
        new("gpu", "GPU", "#A21CAF"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(240, 153.6, 374.4,
        new(0, p.Follow("#FAF8F3", "background")), new(0.68, p["background"]), new(1, p.Follow("#E8E2D6", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ink = new Inks(p);
        c.Fill(Whole, Background(p));
        c.Stroke(Grid, p["numbers"].Alpha(0.065), new ArtStroke(1.25) { Dashes = [1.25, 22.75] });

        var hero = m.Coolant ?? m.Main;
        var hasFooter = m.Pump is not null || m.Fans is not null || m.VideoMemory is not null || m.Memory is not null;
        DrawHeader(c, m, p, ink, hero);
        DrawHero(c, m, p, ink, hero);
        DrawRows(c, m, p, ink, hero);
        c.Line(28, 206, 452, 206, ink.Rule, 1.2);
        DrawPlot(c, m, p, ink, hasFooter ? 373 : 418);
        DrawFooter(c, m, p, ink, hero);
    }

    private static void DrawHeader(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, PumpDisplayValue hero)
    {
        var clock = new ArtText(ArtFont.InterSemiBold, 18, ink.Slate) { Anchor = ArtAnchor.End, EqualDigits = true };
        c.Line(28, 58, 452, 58, ink.Rule, 1.2);
        if (m.Notice.Length > 0 || m.Alert is not null)
        {
            // Words for what is wrong; only the time keeps its place.
            var room = 452 - 46 - 18 - c.Text(m.FullTime, 452, 44, clock with { MaxWidth = 100 });
            var state = m.Alert?.State ?? PumpDisplayState.NoReading;
            var isMissing = state == PumpDisplayState.NoReading;
            var own = ArtPalette.ForState(state, ink.Black, ink.Paper);
            c.Mark(state, 26, 26, 23, own);
            if (isMissing)
            {
                c.Stroke(ArtPath.Circle(33, 38, 4.5), ink.Slate, 2);
            }

            c.Text(m.Alert?.Text ?? m.Notice, isMissing ? 46 : 55, 44, new(ArtFont.InterBold, 19, own) { MaxWidth = room - 9 });
            return;
        }

        var beat = m.Motion.Wave(3.2);
        c.Circle(33, 38, 4.5 + (4 * beat), p[SlotOf(hero)].Alpha(0.25 * beat));
        c.Circle(33, 38, 4.5, p[SlotOf(hero)]);
        var title = c.Text(m.Coolant is null ? "SYSTEM STATUS" : "LOOP STATUS", 46, 44, new(ArtFont.InterBold, 18, ink.Slate) { Spacing = 0.6 });
        c.Text($"{m.FullTime} · {m.Date.ToUpperInvariant()}", 452, 44, clock with { MaxWidth = 388 - title });
    }

    private static void DrawHero(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, PumpDisplayValue hero)
    {
        var colour = p.Readable(p[SlotOf(hero)], ink.Paper);
        var own = ArtPalette.ForState(hero.State, colour, ink.Paper);
        c.Text(hero.Name.ToUpperInvariant(), 28, 86, new(ArtFont.InterBold, 18, colour) { Spacing = 0.8 });
        c.Runs(25, 156, ArtAnchor.Start, 188,
            new(hero.Number, new(ArtFont.InterRegular, 82, !hero.HasValue ? ink.Black.Alpha(0.4) : hero.IsTrouble ? own : ink.Black) { Spacing = -2, EqualDigits = true }),
            new(hero.Unit, new(ArtFont.InterSemiBold, 25, hero.HasValue ? own : own.Alpha(0.5)), Dx: 4, Dy: -39));

        // "IN RANGE" only when that is known: the large reading and every other one have a value, at least the large one has a
        // limit, and none is past its own. Otherwise what has passed one, or that there is none.
        if (!hero.HasValue)
        {
            return;
        }

        PumpDisplayValue[] all = [m.Main, .. m.Readings.Others];
        var worst = m.Alert is { State: not PumpDisplayState.NoReading } alert ? all.FirstOrDefault(v => v.State == alert.State) : null;
        if (worst is null)
        {
            if (hero.Warning is null && hero.Critical is null)
            {
                c.Stroke(ArtPath.RoundRect(28, 166, 104, 28, 14), ink.Slate, 1.2);
                c.Text("NO LIMIT", 80, 186, new(ArtFont.InterBold, 18, ink.Slate) { Anchor = ArtAnchor.Middle, MaxWidth = 84 });
                return;
            }

            if (all.Any(v => !v.HasValue))
            {
                return;
            }

            var soft = p.Follow("#CCFBF1", "coolant");
            c.Rect(28, 166, 128, 28, soft, 14);
            c.Stroke(ArtPath.RoundRect(28, 166, 128, 28, 14), p["coolant"], 1.2);
            c.Circle(43, 180, 4, p["coolant"]);
            c.Text("IN RANGE", 53, 186, new(ArtFont.InterBold, 18, p.Readable(p.Follow("#0F766E", "coolant"), soft, 4.5)) { Spacing = 0.2, MaxWidth = 94 });
            return;
        }

        var isCritical = worst.State == PumpDisplayState.Critical;
        var signal = ArtPalette.ForState(worst.State, ink.Black, ink.Paper);
        var fill = isCritical ? signal : signal.Mix(ink.Paper, 0.82).Alpha(1);
        var words = $"{(worst == hero ? "" : worst.Name.ToUpperInvariant() + " ")}{(isCritical ? "CRITICAL" : "WARNING")}"; // the name stands above it
        var style = new ArtText(ArtFont.InterBold, 18, isCritical ? ArtPalette.InkOn(fill) : p.Readable(ink.Black, fill, 4.5)) { MaxWidth = 146 };
        var width = ArtFonts.Measure(words, style) + 44;
        c.Rect(28, 166, width, 28, fill, 14);
        c.Stroke(ArtPath.RoundRect(28, 166, width, 28, 14), signal, isCritical ? 0.5 : 1.6);
        if (isCritical)
        {
            c.Circle(45, 180, 12, ink.Paper);
        }

        var pulse = m.Motion.Pulse(worst.State);
        c.Stroke(ArtPath.RoundRect(28 - (2 * pulse), 166 - (2 * pulse), width + (4 * pulse), 28 + (4 * pulse), 14 + (2 * pulse)), signal.Alpha(0.5 * pulse), 3);
        c.Mark(worst.State, isCritical ? 36 : 35, isCritical ? 171 : 170, isCritical ? 18 : 19, signal);
        c.Text(words, 61, 186.4, style);
    }

    /// <summary>The two chips; a free row takes the highest reading so far, the next one the limit.</summary>
    private static void DrawRows(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, PumpDisplayValue hero)
    {
        c.Line(222, 68, 222, 196, ink.Rule, 1.2);
        c.Line(236, 134, 452, 134, p.Follow("#DAD3C5", "background"), 1.2);
        var row = 0;
        foreach (var (value, load, power, history) in new[] { (m.Cpu, m.CpuLoad, m.CpuPower, m.CpuHistory), (m.Gpu, m.GpuLoad, m.GpuPower, m.GpuHistory) })
        {
            if (value is null || value == hero)
            {
                continue;
            }

            var y = 88 + (68 * row++);
            var colour = p.Readable(p[SlotOf(value)], ink.Paper);
            var own = ArtPalette.ForState(value.State, colour, ink.Paper);
            if (value.IsTrouble)
            {
                c.Circle(242, y, 15, own.Alpha(0.3 * m.Motion.Pulse(value.State)));
                c.Mark(value.State, 231, y - 12, 22, own);
            }
            else
            {
                c.Circle(242, y, 5, value.HasValue ? own : own.Alpha(0.45));
            }

            c.Text(value.Name.ToUpperInvariant(), value.IsTrouble ? 259 : 254, y + 6, new(ArtFont.InterBold, 18, colour) { Spacing = 0.6 });
            c.Text(value.HasValue ? value.Number + "°" : value.Number, 426, y + 16,
                new(ArtFont.InterBold, 42, !value.HasValue ? ink.Black.Alpha(0.4) : value.IsTrouble ? own : ink.Black) { Anchor = ArtAnchor.End, Spacing = -1, EqualDigits = true });
            var more = string.Join(" · ", new[] { load, power }.Where(r => r is not null).Select(r => r!.HasValue ? r.Text : $"— {r.Unit}"));
            c.Text(more, 236, y + 36, new(ArtFont.InterSemiBold, 18, ink.Slate) { Spacing = -0.2, EqualDigits = true, MaxWidth = 128 });
            if (value.HasValue && Trend(m, value, history) is { } trend)
            {
                using (c.Transform(ArtMatrix.Translate(442, y + 4).Around(ArtMatrix.Rotate(-45 * trend))))
                {
                    c.Stroke(Arrow, own, new ArtStroke(2.4, ArtCap.Butt, ArtJoin.Miter));
                }
            }
        }

        var shown = m.Cpu ?? m.Gpu;
        if (shown is null || row == 2)
        {
            return;
        }

        void Extra(string name, string text)
        {
            var y = 88 + (68 * row++);
            c.Text(name, 236, y + 12, new(ArtFont.InterBold, 18, ink.Slate) { Spacing = 0.6, MaxWidth = 120 });
            c.Text(text, 426, y + 21, new(ArtFont.InterBold, 42, ink.Black) { Anchor = ArtAnchor.End, Spacing = -1, EqualDigits = true });
        }

        var prefix = shown == hero ? "" : shown.Name.ToUpperInvariant() + " ";
        if (shown.PeakText.Length > 0)
        {
            Extra(prefix + "PEAK", shown.PeakText);
        }

        if (row < 2 && shown.Warning is { } limit)
        {
            Extra(prefix + "LIMIT", Degrees(new TemperatureScale(shown).Shown(limit)));
        }
    }

    /// <summary>1 rising, 0 steady, -1 falling, against about a minute ago; null without a history.</summary>
    private static int? Trend(ArtModel m, PumpDisplayValue value, IReadOnlyList<ArtPast> history)
    {
        if (history.Count < 3 || m.HistorySpan.TotalSeconds < 10)
        {
            return null;
        }

        var back = Math.Min(1, 60 / m.HistorySpan.TotalSeconds) * (history.Count - 1);
        var before = history[history.Count - 1 - (int)Math.Round(back)].Share * 100;
        var change = new TemperatureScale(value).Celsius(value.Fraction) - before;
        return change >= 1.4 ? 1 : change <= -1.4 ? -1 : 0;
    }

    private static void DrawPlot(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, double bottom)
    {
        var traces = new List<Trace>();
        foreach (var (value, history) in new[] { (m.Cpu, m.CpuHistory), (m.Gpu, m.GpuHistory) })
        {
            if (value is { HasScale: true })
            {
                var scale = new TemperatureScale(value);
                var count = history.Count < 2 ? 0 : ((Math.Min(18, history.Count) - 1) * Fine) + 1;
                double[] points = value.HasValue ? [.. m.Trace(history, count).Select(h => scale.IsFahrenheit ? 32 + (180 * h.Share) : 100 * h.Share)] : [];
                traces.Add(new(value, scale, points, scale.Shown(value.Fraction), value.Warning is { } w ? scale.Shown(w) : null));
            }
        }

        if (traces.Count == 0)
        {
            return;
        }

        // From a round number below all of it to one above, and always up to the limit: how far that is, is the point.
        var isFahrenheit = traces[0].Scale.IsFahrenheit;
        var step = isFahrenheit ? 10d : 5d;
        var isStopped = !traces.Exists(t => t.Value.HasValue); // then only the empty paper: neither "normal" nor "now"
        var limit = isStopped ? null : traces.Min(t => t.Limit);
        var all = traces.Where(t => t.Value.HasValue).SelectMany(t => t.Points.Append(t.Now)).ToArray();
        if (all.Length > 0 && limit is { } mark)
        {
            all = [.. all, mark]; // when everything is above it, the limit still stands at its own place
        }

        var fallback = isFahrenheit ? 100d : 40d;
        var low = Floor((all.Length > 0 ? all.Min() : fallback) - (step * 0.4), step);
        var highest = Math.Max(all.Length > 0 ? all.Max() : fallback + (6 * step), limit ?? 0);
        var high = -Floor(-highest - (step * 0.4), step);
        if (high - low < 5 * step)
        {
            low = high - (5 * step);
        }

        double Y(double shown) => bottom - ((Math.Clamp(shown, low, high) - low) / (high - low) * (bottom - PlotTop));

        c.Text(m.Coolant is null && traces.Count == 1 ? $"{traces[0].Value.Name.ToUpperInvariant()} TRACE" : "TEMP TRACE", 28, 232, new(ArtFont.InterBold, 18, ink.Slate) { Spacing = 0.4 });
        c.Rect(PlotLeft, PlotTop, PlotRight - PlotLeft, bottom - PlotTop, p.Follow("#FDFCF9", "background").Alpha(0.65));
        c.Line(PlotLeft, PlotTop, PlotRight, PlotTop, p.Follow("#D9D2C4", "background"), 1.1);

        // The green band: below every chip's warning limit. Where they differ it says whose limit that is.
        var axis = new ArtText(ArtFont.InterSemiBold, 18, ink.Grey) { Anchor = ArtAnchor.End };
        var labels = new List<double>();
        if (limit is { } top)
        {
            var (green, dark) = (p.Follow("#16A34A", "coolant"), p.Readable(p.Follow("#15803D", "coolant"), ink.Paper, 4.5));
            c.Rect(PlotLeft, Y(top), PlotRight - PlotLeft, bottom - Y(top), green.Alpha(0.13));
            c.Line(PlotLeft, Y(top), PlotRight, Y(top), dark.Alpha(0.72), new ArtStroke(1.2) { Dashes = [5, 4] });
            c.Text(Degrees(top), 64, Y(top) + 6, axis with { Font = ArtFont.InterBold, Fill = dark });
            labels.Add(Y(top));
            var whose = traces.TrueForAll(t => t.Limit == limit) ? "" : traces.Find(t => t.Limit == limit)!.Value.Name.ToUpperInvariant() + " ";
            var width = c.Text($"{whose}NORMAL BELOW {Degrees(top)}{(isFahrenheit ? "F" : "C")}", 452, 232, new(ArtFont.InterBold, 18, dark) { Anchor = ArtAnchor.End, MaxWidth = 270 });
            var x = 452 - width - 22;
            c.Rect(x, 219, 13, 13, green.Alpha(0.22), 2);
            c.Stroke(ArtPath.RoundRect(x, 219, 13, 13, 2), dark, 1.4);
        }

        c.Line(PlotLeft, bottom, PlotRight, bottom, p.Follow("#BAB19F", "background"), 1.4);
        var between = Math.Round((low + ((limit ?? high) - low) / 2) / step) * step;
        foreach (var at in new[] { Math.Ceiling((low / step) - 0.01) * step, Math.Floor((high / step) + 0.01) * step, between })
        {
            if (labels.TrueForAll(l => Math.Abs(l - Y(at)) >= 19))
            {
                labels.Add(Y(at));
                c.Text(Degrees(at), 64, Y(at) + 6, axis);
                if (at == between)
                {
                    c.Line(PlotLeft, Y(at), PlotRight, Y(at), p.Follow("#D9D2C4", "background").Alpha(0.8), 1);
                }
            }
        }

        foreach (var trace in traces)
        {
            DrawTrace(c, m, p, ink, trace, Y);
        }

        DrawEnds(c, m, p, ink, traces, Y, bottom);
        if (!isStopped)
        {
            DrawTime(c, m, ink, bottom, traces.Exists(t => t.Points.Length > 1));
        }
    }

    private static void DrawTrace(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, Trace trace, Func<double, double> y)
    {
        if (trace.Points.Length < 2)
        {
            return;
        }

        var colour = p[SlotOf(trace.Value)];
        var gap = (PlotRight - PlotLeft) / (trace.Points.Length - 1);
        ArtPoint[] points = [.. trace.Points.Select((v, i) => new ArtPoint(PlotLeft + (gap * i), y(i == trace.Points.Length - 1 ? trace.Now : v)))];
        var line = ArtPath.Polyline(points);

        // A soft light runs along the line towards now, faster with the chip's load.
        var run = (trace.Value.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow) * 0.6 % 1;
        if (run > 0)
        {
            var glint = line.Part(run - 0.07, run);
            c.Stroke(glint, colour.Alpha(0.16 * Math.Sin(Math.PI * run)), ArtStroke.Round(13));
            c.Stroke(glint, colour.Alpha(0.22 * Math.Sin(Math.PI * run)), ArtStroke.Round(8));
        }

        c.Stroke(line, colour, ArtStroke.Round(2.4));
        var (inside, outside, rims) = (new ArtPath(), new ArtPath(), new ArtPath());
        for (var i = 0; i < points.Length - 1; i += Fine)
        {
            // Past its own limit a point is larger and in the warning's colour.
            var isOver = trace.Points[i] >= trace.Limit;
            rims.Append(ArtPath.Circle(points[i].X, points[i].Y, isOver ? 4.6 : 3.6));
            (isOver ? outside : inside).Append(ArtPath.Circle(points[i].X, points[i].Y, isOver ? 3.6 : 2.5));
        }

        c.Fill(rims, ink.Paper);
        c.Fill(inside, colour);
        c.Fill(outside, ArtPalette.Warning(ink.Paper));
    }

    /// <summary>The points of now, each with its number beside it; two close numbers make room for each other.</summary>
    private static void DrawEnds(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, List<Trace> traces, Func<double, double> y, double bottom)
    {
        Trace[] now = [.. traces.Where(t => t.Value.HasValue).OrderByDescending(t => t.Value.Number.Length).ThenByDescending(t => t.Value.Number, StringComparer.Ordinal).ThenBy(t => t.Value.Part == PumpDisplayPart.Cpu)];
        double[] places = [.. now.Select(t => y(t.Now))];
        if (places.Length == 2 && places[1] - places[0] < 22) // the higher number above, equal ones always in the same order
        {
            var middle = Math.Clamp((places[0] + places[1]) / 2, PlotTop + 11, bottom - 11);
            (places[0], places[1]) = (middle - 11, middle + 11);
        }

        for (var i = now.Length - 1; i >= 0; i--)
        {
            var (trace, at) = (now[i], y(now[i].Now));
            var colour = ArtPalette.ForState(trace.Value.State, p[SlotOf(trace.Value)], ink.Paper);
            var beat = m.Motion.Wave(2.4) + (1.5 * m.Motion.Pulse(trace.Value.State));
            c.Circle(PlotRight, at, (trace.Value.IsTrouble ? 12 : 9) + (3 * beat), colour.Alpha(trace.Value.IsTrouble ? 0.3 : 0.2));
            c.Circle(PlotRight, at, 5.9, p.Follow("#FAF8F3", "background"));
            c.Circle(PlotRight, at, 4.1, colour);
            c.Line(401, at + (Math.Sign(places[i] - at) * 3), 407, places[i], colour, 1.4);
            c.Text(trace.Value.Number + "°", 410, places[i] + 6.5, new(ArtFont.InterBold, 18, p.Readable(colour, ink.Paper)) { EqualDigits = true, MaxWidth = 44 });
        }
    }

    /// <summary>Two or three round times at their true places on the history's real length.</summary>
    private static void DrawTime(IArtCanvas c, ArtModel m, Inks ink, double bottom, bool hasHistory)
    {
        var style = new ArtText(ArtFont.InterSemiBold, 18, ink.Grey) { Anchor = ArtAnchor.Middle };
        c.Text("NOW", PlotRight, bottom + 23, style with { Font = ArtFont.InterBold, Fill = ink.Black, Anchor = ArtAnchor.End });
        var span = m.HistorySpan.TotalSeconds;
        if (!hasHistory || span < 4)
        {
            return;
        }

        int[] steps = [1, 2, 5, 10, 20, 30, 60, 120, 300, 600, 1200, 3600];
        var step = Array.Find(steps, s => span / s < 3.2) is var found and > 0 ? found : 3600;
        for (var back = step; back <= span + 0.5; back += step)
        {
            var x = PlotRight - ((PlotRight - PlotLeft) * Math.Min(1, back / span));
            c.Line(x, bottom, x, bottom + 5, ink.Grey, 1.4);
            var text = back % 60 == 0 ? $"-{back / 60}m" : $"-{back}s";
            c.Text(text, Math.Max(x, PlotLeft + 14), bottom + 23, style);
        }
    }

    private static void DrawFooter(IArtCanvas c, ArtModel m, ArtPalette p, Inks ink, PumpDisplayValue hero)
    {
        var cells = new List<(string Name, string Number, string Unit, PumpDisplayState State)>();
        if (m.Pump is { } pump && pump != hero)
        {
            cells.Add(("PUMP", pump.Number, pump.Unit, pump.State));
        }

        if (m.Fans is { } fans)
        {
            cells.Add(("FANS", fans.Number, fans.Unit, PumpDisplayState.Normal));
        }

        foreach (var (name, memory) in new[] { ("VRAM", m.VideoMemory), ("RAM", m.Memory) })
        {
            if (memory is not null)
            {
                cells.Add((name, memory.HasValue && memory.Total.Length > 0 ? $"{memory.Number}/{memory.Total}" : memory.Number, memory.Unit, PumpDisplayState.Normal));
            }
        }

        if (cells.Count == 0)
        {
            return;
        }

        double[] starts = cells.Count == 4 ? [28, 146, 264, 362, 466] : [.. Enumerable.Range(0, cells.Count + 1).Select(i => 28 + (i * 437d / cells.Count))];
        c.Line(28, 408, 452, 408, ink.Rule, 1.2);
        for (var i = 0; i < cells.Count; i++)
        {
            var (name, number, unit, state) = cells[i];
            var (x, own) = (starts[i], ArtPalette.ForState(state, ink.Black, ink.Paper));
            if (i > 0)
            {
                c.Line(x - 7, 416, x - 7, 450, ink.Rule, 1.2);
            }

            var width = c.Text(name, x, 429, new(ArtFont.InterSemiBold, 18, ink.Grey));
            c.Mark(state, x + width + 5, 413, 18, own);
            c.Runs(x, 451, ArtAnchor.Start, starts[i + 1] - x - 13,
                new(number, new(ArtFont.InterBold, 20, own) { EqualDigits = true }), new(" " + unit, new(ArtFont.InterMedium, 18, ink.Grey)));
        }
    }

    private static string SlotOf(PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => "cpu",
        PumpDisplayPart.Gpu => "gpu",
        _ => "coolant",
    };

    /// <summary>
    /// The round number below; just before the next one it slides over instead of hopping, so the scale of a moving picture
    /// never jumps.
    /// </summary>
    private static double Floor(double value, double step)
    {
        var whole = Math.Floor(value / step);
        var over = Math.Max(0, (value / step) - whole - 0.8) / 0.2;
        return (whole + (over * over * (3 - (2 * over)))) * step;
    }

    private static string Degrees(double shown) => Math.Round(shown).ToString("0", CultureInfo.InvariantCulture) + "°";

    /// <summary>One chip in the plot; everything in the unit the user sees.</summary>
    private sealed record Trace(PumpDisplayValue Value, TemperatureScale Scale, double[] Points, double Now, double? Limit);

    private sealed class Inks(ArtPalette p)
    {
        public Rgba Paper { get; } = p["background"];

        public Rgba Black { get; } = p.Readable(p["numbers"], p["background"], 4.5);

        public Rgba Slate { get; } = p.Readable(p.Follow("#475569", "numbers"), p["background"], 4.5);

        public Rgba Grey { get; } = p.Readable(p.Follow("#525A63", "numbers"), p["background"], 4.5);

        public Rgba Rule { get; } = p.Follow("#CFC8BA", "background");
    }
}
