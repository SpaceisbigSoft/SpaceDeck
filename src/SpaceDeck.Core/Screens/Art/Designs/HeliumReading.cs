namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// The processor or graphics card as Helium Rails, Ceramic and Chronometer show it: one big number and one gauge. The number is
/// the temperature, or the load where there is no temperature; the gauge is the load, or the temperature where there is no load.
/// </summary>
/// <param name="Slot">The palette's slot: "cpu" or "gpu".</param>
/// <param name="Unit">"°C", "°F", "%" or "RPM".</param>
/// <param name="Share">How full the gauge is; 0 without a reading.</param>
/// <param name="Percent">The load for the gauge's label, "46%"; empty when the gauge shows something else.</param>
internal sealed record HeliumReading(string Label, string Slot, string Number, string Unit, PumpDisplayState State, bool HasGauge, double Share, string Percent)
{
    public bool HasValue => State != PumpDisplayState.NoReading;

    public bool IsTrouble => State is PumpDisplayState.Warning or PumpDisplayState.Critical;

    /// <summary>The phase of what streams through the gauge: faster with the load.</summary>
    public double Flow { get; init; }

    public ArtReading? Load { get; init; }

    public ArtReading? Clock { get; init; }

    public ArtReading? Power { get; init; }

    public IReadOnlyList<ArtPast> History { get; init; } = [];

    /// <summary>The temperature behind number and gauge, if that is what they show.</summary>
    public PumpDisplayValue? Temperature { get; init; }

    /// <summary>"°" for the unit where there is little room.</summary>
    public string ShortUnit => Unit.StartsWith('°') ? "°" : Unit;

    /// <summary>The state of what the gauge shows: a load is never in trouble because of a temperature.</summary>
    public PumpDisplayState GaugeState => Percent.Length > 0 || !IsTrouble ? PumpDisplayState.Normal : State;

    /// <summary>Processor and graphics card, as far as this PC has them; the coolant or the pump if it has neither.</summary>
    public static IReadOnlyList<HeliumReading> Of(ArtModel m)
    {
        var all = new List<HeliumReading>(2);
        Add(all, "CPU", "cpu", m.Motion.CpuFlow, m.Cpu, m.CpuLoad, m.CpuClock, m.CpuPower, m.CpuHistory);
        Add(all, "GPU", "gpu", m.Motion.GpuFlow, m.Gpu, m.GpuLoad, m.GpuClock, m.GpuPower, m.GpuHistory);
        if (all.Count == 0)
        {
            Add(all, m.Main.Name.ToUpperInvariant(), "cpu", m.Motion.CpuFlow, m.Main, null, null, null, []);
        }

        return all;
    }

    /// <summary>
    /// What is wrong, in words: why there are no readings, or the passed limit. A warning has the triangle in front, a critical
    /// limit is a filled patch.
    /// </summary>
    /// <returns>False when all is well: then nothing was drawn.</returns>
    public static bool DrawTrouble(IArtCanvas c, ArtModel m, Rgba ink, Rgba ground, double x, double y, ArtAnchor anchor, double room)
    {
        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, x, y, new(ArtFont.InterSemiBold, 18, ink) { Anchor = anchor, MaxWidth = room });
            return true;
        }

        if (m.Alert is not { } alert)
        {
            return false;
        }

        const double gap = 7, pad = 9;
        var mark = alert.State == PumpDisplayState.NoReading ? -gap : 20; // it has no sign
        var colour = ArtPalette.ForState(alert.State, ink, ground);
        var isCritical = alert.State == PumpDisplayState.Critical;
        var extra = isCritical ? 2 * pad : mark + gap;
        var style = new ArtText(ArtFont.InterBold, 18, isCritical ? ArtPalette.InkOn(colour) : colour) { MaxWidth = room - extra };
        var words = AlertWords.Fitting(alert.Text, style);
        var width = ArtFonts.Measure(words, style) + extra;
        var left = anchor switch { ArtAnchor.Middle => x - (width / 2), ArtAnchor.End => x - width, _ => x };
        var pulse = m.Motion.Pulse(alert.State);
        if (isCritical)
        {
            c.Rect(left - 3, y - 22.5, width + 6, 32, colour.Alpha(0.5 * pulse), 9.5);
            c.Rect(left, y - 19.5, width, 26, colour, 7);
            c.Text(words, left + pad, y, style);
        }
        else
        {
            c.Circle(left + 10, y - 6, 13, colour.Alpha(0.3 * pulse));
            c.Mark(alert.State, left, y - 16.5, mark, colour);
            c.Text(words, left + mark + gap, y, style);
        }

        return true;
    }

    /// <summary>
    /// Lights that run through a gauge one after the other: where each is, 0-1, and how strong. They come out of nothing and end
    /// in nothing, and there are none in a still picture.
    /// </summary>
    public static IEnumerable<(double At, double Strength)> Lights(double flow, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var at = (flow + (i / (double)count)) % 1;
            yield return (at, Math.Sin(Math.PI * at) * Math.Min(1, 4 * flow));
        }
    }

    /// <summary>
    /// The scale of a history's line: from its lowest to its highest value, and at least so much. Values about to leave on the
    /// left count less and less, so that the scale never jumps.
    /// </summary>
    /// <returns>The value at the bottom, and the span up to the top.</returns>
    public static (double From, double Span) ScaleOf(ArtModel m, IReadOnlyList<ArtPast> history, double least)
    {
        var slide = history.Count >= 90 ? m.Motion.Slide : 0; // a shorter one still grows and loses nothing
        var now = history[^1].Share;
        var (low, high) = (now, now);
        for (var i = 0; i < history.Count; i++)
        {
            var counted = now + ((history[i].Share - now) * Math.Clamp((i - slide) / 8, 0, 1));
            (low, high) = (Math.Min(low, counted), Math.Max(high, counted));
        }

        var span = Math.Max(least, (high - low) * 1.15);
        return (((low + high) / 2) - (span / 2), span);
    }

    /// <summary>The label in the state's colour; past a critical limit on a filled patch.</summary>
    public static void DrawLabel(IArtCanvas c, string text, double x, double y, ArtText style, PumpDisplayState state, Rgba ground)
    {
        if (state == PumpDisplayState.Critical)
        {
            var red = ArtPalette.Critical(ground);
            var width = ArtFonts.Measure(text, style) - style.Spacing;
            var left = style.Anchor switch { ArtAnchor.Middle => x - (width / 2), ArtAnchor.End => x - width - style.Spacing, _ => x };
            c.Rect(left - 6, y - (style.Size * 0.97), width + 12, style.Size * 1.2, red, 6);
            style = style with { Fill = ArtPalette.InkOn(red) };
        }
        else if (state == PumpDisplayState.Warning)
        {
            style = style with { Fill = ArtPalette.Warning(ground) };
        }

        c.Text(text, x, y, style);
    }

    /// <summary>"5.5 GHz · 142 W" from what there is; nothing when no part has a reading.</summary>
    public static void DrawFacts(IArtCanvas c, double x, double y, ArtAnchor anchor, double room, ArtText style, Rgba dot, params ArtReading?[] facts)
    {
        var runs = new List<ArtRun>();
        foreach (var fact in facts)
        {
            if (fact is { HasValue: true })
            {
                if (runs.Count > 0)
                {
                    runs.Add(new(" · ", style with { Fill = dot }));
                }

                runs.Add(new(fact.Text, style));
            }
        }

        if (runs.Count > 0)
        {
            c.Runs(x, y, anchor, room, [.. runs]);
        }
    }

    private static void Add(List<HeliumReading> all, string label, string slot, double flow, PumpDisplayValue? temperature, ArtReading? load,
        ArtReading? clock, ArtReading? power, IReadOnlyList<ArtPast> history)
    {
        if (temperature is null && load is null)
        {
            return;
        }

        all.Add(new(label, slot, temperature?.Number ?? load!.Number, temperature?.Unit ?? "%",
            temperature?.State ?? (load!.HasValue ? PumpDisplayState.Normal : PumpDisplayState.NoReading),
            HasGauge: load is not null || temperature!.HasScale,
            Math.Clamp(load is not null ? load.Share ?? 0 : temperature!.Fraction, 0, 1),
            load is { HasValue: true } ? load.Text : "")
        {
            Flow = flow, Load = temperature is null ? null : load, Clock = clock, Power = power, History = history, Temperature = temperature,
        });
    }
}
