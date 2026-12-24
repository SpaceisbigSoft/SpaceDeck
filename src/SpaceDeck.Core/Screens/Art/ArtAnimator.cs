namespace SpaceDeck.Core.Screens.Art;

/// <summary>
/// Turns readings that come every second or so into a picture that moves all the time: give it the newest readings and the time
/// for every frame. Bars glide to a new reading in about 0.8 s, the histories scroll, <see cref="ArtMotion"/> grows. Without
/// readings everything comes to rest. One per screen; not for two threads at once.
/// </summary>
public sealed class ArtAnimator
{
    /// <summary>After a longer pause (hidden, asleep) it starts from the newest readings instead of racing after them.</summary>
    public const double LongestGap = 1.5;

    private const int Points = 90;
    private const double Period = 300d / Points;

    private readonly Dictionary<string, Spring> _springs = [];
    private readonly HashSet<string> _used = [];
    private readonly Trail _cpu = new();
    private readonly Trail _gpu = new();
    private double? _last;
    private double _step;
    private double _sincePoint;
    private ArtMotion _motion;

    /// <summary>Nothing moved in the last frame: until the readings change there is nothing new to draw.</summary>
    public bool IsAtRest { get; private set; }

    /// <param name="latest">The newest readings; the same ones again until there are newer.</param>
    /// <param name="seconds">The time of this frame, from any start.</param>
    public ArtModel Next(ArtModel latest, double seconds)
    {
        ArgumentNullException.ThrowIfNull(latest);
        var isNew = _last is not { } last || seconds - last is < 0 or > LongestGap;
        _step = isNew ? 0 : seconds - _last!.Value;
        _last = seconds;
        IsAtRest = !isNew;
        _used.Clear();
        if (isNew)
        {
            _springs.Clear();
        }

        var readings = latest.Readings with { Main = Glide(latest.Main), Others = [.. latest.Readings.Others.Select(Glide)] };
        var moving = latest with
        {
            Readings = readings,
            CpuLoad = Glide(latest.CpuLoad, "cpu-load"),
            CpuClock = Glide(latest.CpuClock, "cpu-clock"),
            CpuPower = Glide(latest.CpuPower, "cpu-power"),
            GpuLoad = Glide(latest.GpuLoad, "gpu-load"),
            GpuClock = Glide(latest.GpuClock, "gpu-clock"),
            GpuPower = Glide(latest.GpuPower, "gpu-power"),
            VideoMemory = Glide(latest.VideoMemory, "video-memory"),
            Memory = Glide(latest.Memory, "memory"),
            Fans = Glide(latest.Fans, "fans"),
        };

        var isLive = readings.Main.HasValue || readings.Others.Any(o => o.HasValue);
        _motion = new ArtMotion(
            _motion.Seconds + (_step * Rate("time", isLive ? 1 : 0)),
            _motion.PumpTurns + (_step * Rate("pump-turns", !isLive ? 0 : TurnsOf(latest.Pump is { } p ? (p.HasValue, p.HasScale ? p.Fraction : 0.6) : null))),
            _motion.FanTurns + (_step * Rate("fan-turns", !isLive ? 0 : TurnsOf(latest.Fans is { } f ? (f.HasValue, f.Share ?? 0.6) : null))),
            _motion.CpuFlow + (_step * Rate("cpu-flow", !isLive ? 0 : FlowOf(latest.CpuLoad))),
            _motion.GpuFlow + (_step * Rate("gpu-flow", !isLive ? 0 : FlowOf(latest.GpuLoad))));

        Scroll(latest, isNew, isLive);
        foreach (var gone in _springs.Keys.Where(k => !_used.Contains(k)).ToList())
        {
            _springs.Remove(gone); // a reading that comes back sweeps up from 0
        }

        return moving with
        {
            Motion = _motion with { Slide = _sincePoint / Period },
            CpuHistory = _cpu.Shown,
            GpuHistory = _gpu.Shown,
            HistorySpan = TimeSpan.FromSeconds(Math.Min(300, (Math.Max(0, Math.Max(_cpu.Shown.Count, _gpu.Shown.Count) - 1) * Period) + _sincePoint)),
        };
    }

    private static double TurnsOf((bool HasValue, double Share)? part) => part is not { } p ? 0.12 : p.HasValue ? 0.25 * p.Share : 0;

    private static double FlowOf(ArtReading? load) => load is null ? 0.15 : load.HasValue ? 0.05 + (0.45 * (load.Share ?? 0)) : 0;

    private PumpDisplayValue Glide(PumpDisplayValue value) => !value.HasValue ? value : value with
    {
        Fraction = To(value.Part.ToString(), value.Fraction),
        Peak = value.Peak is { } peak ? To(value.Part + "-peak", peak) : null,
    };

    private ArtReading? Glide(ArtReading? reading, string key) => reading?.Share is { } share ? reading with { Share = To(key, share) } : reading;

    private double To(string key, double target) => Math.Clamp(Move(key, target), 0, 1);

    private double Rate(string key, double target) => Math.Max(0, Move(key, target));

    /// <summary>A spring that never swings: it starts softly, arrives softly and takes a new target on the way without a jolt.</summary>
    /// <param name="start">Where it is when it first appears; null = 0, or in the first frame the target.</param>
    private double Move(string key, double target, double? start = null)
    {
        _used.Add(key);
        if (!_springs.TryGetValue(key, out var spring))
        {
            // The first frame stands where the readings are; a reading that comes later rises from 0.
            _springs[key] = spring = new Spring { At = start ?? (_step == 0 ? target : 0) };
        }

        const double pace = 7;
        var far = spring.At - target;
        var pull = (spring.Speed + (pace * far)) * _step;
        var fade = Math.Exp(-pace * _step);
        spring.At = target + ((far + pull) * fade);
        spring.Speed = (spring.Speed - (pace * pull)) * fade;
        if (Math.Abs(spring.At - target) < 1e-5 && Math.Abs(spring.Speed) < 1e-4)
        {
            (spring.At, spring.Speed) = (target, 0);
        }

        IsAtRest &= spring.Speed == 0 && (target == 0 || key is not ("time" or "pump-turns" or "fan-turns" or "cpu-flow" or "gpu-flow"));
        return spring.At;
    }

    /// <summary>
    /// The histories are kept here: the last point is the gliding value now, and becomes a fixed one when its time is over. So
    /// nothing hops, however the readings come.
    /// </summary>
    private void Scroll(ArtModel latest, bool isNew, bool isLive)
    {
        var isOver = false;
        if (isNew)
        {
            _sincePoint = 0;
        }
        else if (isLive)
        {
            _sincePoint += _step;
            if (_sincePoint >= Period)
            {
                _sincePoint %= Period;
                isOver = true;
            }
        }

        Keep(_cpu, latest.Cpu, latest.CpuHistory, latest.HistorySpan, isNew, isOver, "cpu");
        Keep(_gpu, latest.Gpu, latest.GpuHistory, latest.HistorySpan, isNew, isOver, "gpu");
    }

    private void Keep(Trail trail, PumpDisplayValue? part, IReadOnlyList<ArtPast> history, TimeSpan span, bool isNew, bool isOver, string key)
    {
        if (part is not { HasValue: true } || history.Count == 0)
        {
            trail.Clear();
            return;
        }

        if (isNew || trail.Fixed.Count == 0)
        {
            // As many points as belong to its time.
            var count = Math.Clamp((int)Math.Round(span.TotalSeconds / Period) + 1, 2, Points);
            trail.Fixed.Clear();
            trail.Fixed.AddRange(ArtModel.Resample(history, count).Take(count - 1));
            _springs.Remove(key + "-tip");
            _springs.Remove(key + "-tip-value");
        }

        var target = history[^1];
        if (isOver && trail.Tip is { } done)
        {
            trail.Fixed.Add(done);
            if (trail.Fixed.Count >= Points)
            {
                trail.Fixed.RemoveAt(0);
            }
        }

        trail.Tip = new(Move(key + "-tip", target.Share, target.Share), Move(key + "-tip-value", target.Value, target.Value));
    }

    private sealed class Spring
    {
        public double At { get; set; }

        public double Speed { get; set; }
    }

    private sealed class Trail
    {
        public List<ArtPast> Fixed { get; } = new(Points);

        public ArtPast? Tip { get; set; }

        public IReadOnlyList<ArtPast> Shown => Tip is { } tip ? [.. Fixed, tip] : [];

        public void Clear()
        {
            Fixed.Clear();
            Tip = null;
        }
    }
}
