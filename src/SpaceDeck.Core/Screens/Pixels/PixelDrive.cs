using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>What makes a growing display grow. Stored in settings.json by name.</summary>
public enum PixelGrowth
{
    /// <summary>The higher of both loads; the higher temperature colours it.</summary>
    LoadAndTemperature,
    CpuLoad,
    GpuLoad,
    CpuTemperature,
    GpuTemperature,
}

/// <summary>Where a growing display is heading: the readings as they are now, not smoothed.</summary>
/// <param name="Load">0–1: how large it should get.</param>
/// <param name="Heat">0–1 = 30–95 °C.</param>
/// <param name="Alarm">0 normal, 0.5 past a warning limit, 1 past a critical one.</param>
/// <param name="Pump">The pump's speed, 0–1.</param>
/// <param name="HasReadings">False: it shrinks, goes dim and comes to rest.</param>
public readonly record struct PixelTarget(double Load, double Heat, double Alarm, double Pump, bool HasReadings = true)
{
    /// <summary>
    /// What the picture alone can't say for certain gets a sign on it (<see cref="PixelMark"/>): a passed limit, or that readings
    /// stopped, all of them or the coolant's or pump's (<see cref="PumpDisplayState.NoReading"/>). Normal = no sign.
    /// </summary>
    public PumpDisplayState Mark { get; init; } = PumpDisplayState.Normal;

    /// <summary>No readings at all.</summary>
    public static PixelTarget None { get; } = new(0, 0, 0, 0, false);

    /// <param name="model">Null = no sensors yet.</param>
    public static PixelTarget Of(ArtModel? model, PixelGrowth growth)
    {
        if (model is null)
        {
            return None;
        }

        // The temperature scale is 0 to 100 °C.
        static double? Warmth(PumpDisplayValue? value) => value is { HasValue: true } ? Math.Clamp(((value.Fraction * 100) - 30) / 65, 0, 1) : null;
        static double? Higher(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
        var (cpu, gpu) = (Warmth(model.Cpu), Warmth(model.Gpu));
        var (cpuLoad, gpuLoad) = (model.CpuLoad?.Share, model.GpuLoad?.Share);
        var hottest = Higher(cpu, gpu);
        var (load, heat) = growth switch
        {
            PixelGrowth.CpuLoad => (cpuLoad, cpu ?? hottest),
            PixelGrowth.GpuLoad => (gpuLoad, gpu ?? hottest),
            PixelGrowth.CpuTemperature => (cpu, cpu),
            PixelGrowth.GpuTemperature => (gpu, gpu),
            _ => (Higher(cpuLoad, gpuLoad) ?? hottest, hottest),
        };
        PumpDisplayValue?[] all = [model.Cpu, model.Gpu, model.Coolant, model.Pump];

        // Stopped readings (the notice) only make it small and dim, like a PC with nothing to do: the sign tells them apart. And
        // without a processor reading the model has no words for a lost coolant or pump; the sign says it all the same.
        var isLost = model.Notice.Length > 0
            || (all.Any(v => v is { HasValue: true }) && (model.Coolant is { HasValue: false } || model.Pump is { HasValue: false }));
        var mark = model.Alert?.State ?? (isLost ? PumpDisplayState.NoReading : PumpDisplayState.Normal);
        var alarm = all.Any(v => v?.State == PumpDisplayState.Critical) ? 1 : all.Any(v => v?.State == PumpDisplayState.Warning) ? 0.5 : 0;
        if (load is null)
        {
            // What it grows with is missing; a passed limit elsewhere must be seen all the same, so it
            // grows with the heat meanwhile, or with the alarm itself where only the coolant or the pump is left.
            if (alarm == 0)
            {
                return None with { Mark = mark };
            }

            var instead = hottest ?? alarm;
            (load, heat) = (instead, instead);
        }

        // Without a pump sensor it flows gently; a pump that stopped reporting stands still.
        var pump = model.Pump is not { } p ? 0.6 : !p.HasValue ? 0 : p.HasScale ? p.Fraction : 0.6;
        return new(Math.Clamp(load.Value, 0, 1), heat ?? load.Value, alarm, pump) { Mark = mark };
    }
}

/// <summary>
/// Turns readings, which come about once a second, into the smooth inputs of <see cref="PixelInputs"/>: rises in about 1.5 s,
/// falls in about 3 s, with phases that never jump. After an hour the time starts anew under a slow cross-fade, so that
/// movement stays exact for days.
/// </summary>
public sealed class PixelDrive
{
    /// <summary>Where <see cref="PixelInputs.Time"/> and <see cref="PixelInputs.Flow"/> begin: the designs were judged there.</summary>
    internal const double FirstTime = 50;

    internal const double FirstFlow = 20;

    /// <summary>The time or flow after which they start anew.</summary>
    internal const double LongestPhase = 3600;

    internal const double FadeSeconds = 4;

    private Spring _load;
    private Spring _heat;
    private Spring _alarm;
    private Spring _pump;
    private Spring _presence;
    private (double Time, double Flow) _now = (FirstTime, FirstFlow);
    private (double Time, double Flow) _old;
    private double _fade;
    private bool _hasStarted;

    /// <summary>0–1: how bright the picture is; falls to 0 without readings.</summary>
    public double Presence => _presence.Value;

    /// <summary>For <see cref="PixelRenderer"/>: without readings it is dim, never black.</summary>
    public float Brightness => (float)(0.35 + (0.65 * Presence));

    /// <summary>Nothing moves any more: no further frame is needed until the readings are back.</summary>
    public bool IsAtRest => Presence < 0.002 && _load.Value < 0.002;

    /// <summary>How much of <see cref="Other"/> still shines through, 0–1.</summary>
    public float OtherShare => (float)(_fade <= 0 ? 0 : _fade / FadeSeconds is var s ? s * s * (3 - (2 * s)) : 0);

    /// <summary>Goes on by so many seconds (at most one at a time).</summary>
    public void Advance(double seconds, PixelTarget target)
    {
        var dt = double.IsFinite(seconds) ? Math.Clamp(seconds, 0, 1) : 0;
        if (!target.HasReadings)
        {
            target = PixelTarget.None with { Heat = _heat.Value };
        }

        static double Safe(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
        if (!_hasStarted)
        {
            _hasStarted = true;
            _heat.Value = Safe(target.Heat); // the load grows in from nothing, the colour is right at once
            _pump.Value = Safe(target.Pump);
        }

        _load.Towards(Safe(target.Load), dt, 1.5, 3);
        _heat.Towards(Safe(target.Heat), dt, 4, 6);
        _alarm.Towards(Safe(target.Alarm), dt, 0.8, 2);
        _pump.Towards(Safe(target.Pump), dt, 2, 2);
        _presence.Towards(target.HasReadings ? 1 : 0, dt, 1.5, 4);
        var time = dt * Presence;
        var flow = time * (0.15 + (1.05 * _load.Value));
        _now = (_now.Time + time, _now.Flow + flow);
        _old = (_old.Time + time, _old.Flow + flow);
        _fade = Math.Max(0, _fade - dt);
        if (Math.Max(_now.Time, _now.Flow) > LongestPhase)
        {
            (_old, _now, _fade) = (_now, (FirstTime, FirstFlow), FadeSeconds);
        }
    }

    /// <summary>Goes straight to where the readings are, for a single still picture.</summary>
    public void Settle(PixelTarget target)
    {
        _hasStarted = true;
        (_load.Value, _heat.Value, _alarm.Value, _pump.Value) = (target.Load, target.Heat, target.Alarm, target.Pump);
        _presence.Value = target.HasReadings ? 1 : 0;
        (_load.Speed, _heat.Speed, _alarm.Speed, _pump.Speed, _presence.Speed) = (0, 0, 0, 0, 0);
    }

    public PixelInputs Inputs(PixelPalette palette) => At(palette, _now);

    /// <summary>The inputs before the time started anew, while they fade out; null otherwise.</summary>
    public PixelInputs? Other(PixelPalette palette) => _fade > 0 ? At(palette, _old) : null;

    private PixelInputs At(PixelPalette palette, (double Time, double Flow) phase) => new(palette)
    {
        Time = (float)phase.Time,
        Flow = (float)phase.Flow,
        Load = (float)_load.Value,
        Heat = (float)_heat.Value,
        Alarm = (float)_alarm.Value,
        Pump = (float)_pump.Value,
    };

    /// <summary>A critically damped spring: starts and ends softly and doesn't swing past.</summary>
    private struct Spring
    {
        public double Value;
        public double Speed;

        /// <summary>95 % of the way takes <paramref name="rise"/> seconds up and <paramref name="fall"/> seconds down.</summary>
        public void Towards(double target, double dt, double rise, double fall)
        {
            var w = 4.74 / (target > Value ? rise : fall);
            var x = Value - target;
            var c = Speed + (w * x);
            var e = Math.Exp(-w * dt);
            Value = target + ((x + (c * dt)) * e);
            Speed = (c - (w * (x + (c * dt)))) * e;
            if (Value is < 0 or > 1)
            {
                (Value, Speed) = (Math.Clamp(Value, 0, 1), 0);
            }
        }
    }
}
