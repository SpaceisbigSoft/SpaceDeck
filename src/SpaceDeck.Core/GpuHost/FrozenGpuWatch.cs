using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// Finds GPUs whose values stopped changing: a GPU driver that stops answering mostly leaves LibreHardwareMonitor's last
/// values in place, and the reader keeps sending them as if they were new. A GPU counts as frozen when every one of its
/// temperature, clock, power and load values stayed bit-identical for <see cref="DefaultFrozenAfter"/>. All of them, and at
/// least one power value among them: a live card's power changes by milliwatts from one read to the next, while an idle
/// card can hold one temperature, clock and load for minutes. And only a busy GPU (some load above 0 % and some power above
/// 0 W): an unused iGPU reads 0 W and 0 % for minutes, and an AMD card's whole-number values can sit still while idle.
/// Blank values are left out: a reader that was started again may no longer list a sensor the catalog keeps.
/// Pure: the caller passes the time.
/// </summary>
/// <remarks>Not thread-safe: used from the poll thread.</remarks>
public sealed class FrozenGpuWatch
{
    /// <summary>A minute without a single change.</summary>
    public static readonly TimeSpan DefaultFrozenAfter = TimeSpan.FromSeconds(60);

    private readonly TimeSpan _frozenAfter;
    private readonly Dictionary<string, Gpu> _gpus = new(StringComparer.Ordinal);
    private int _catalogVersion = -1;
    private int _catalogCount = -1;

    /// <summary>At the last look, a GPU that was frozen before its reader was restarted had no values yet: nothing says it works again.</summary>
    public bool IsWaiting { get; private set; }

    /// <param name="frozenAfter">How long the values must stay the same; null for <see cref="DefaultFrozenAfter"/>.</param>
    public FrozenGpuWatch(TimeSpan? frozenAfter = null)
    {
        _frozenAfter = frozenAfter ?? DefaultFrozenAfter;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_frozenAfter, TimeSpan.Zero, nameof(frozenAfter));
    }

    private sealed class Gpu(int[] sensors, string[] ids, SensorKind[] kinds)
    {
        public string[] Ids { get; } = ids;

        public int[] Sensors { get; } = sensors;

        public SensorKind[] Kinds { get; } = kinds;

        public float?[]? Last { get; set; }

        public TimeSpan Since { get; set; }

        /// <summary>Frozen at the last look.</summary>
        public bool IsFrozen { get; set; }

        /// <summary>The reader was restarted, or its catalog changed, while this GPU was frozen: <see cref="Last"/> stays frozen until a value differs.</summary>
        public bool IsHeld { get; set; }
    }

    /// <summary>
    /// One poll's readings (in <paramref name="catalog"/>'s order) at <paramref name="now"/>. Returns the hardware ids of the
    /// GPUs frozen now; empty when none.
    /// </summary>
    public IReadOnlyList<string> Look(SensorCatalog catalog, ReadOnlySpan<SensorReading> readings, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.Version != _catalogVersion || catalog.Sensors.Count != _catalogCount)
        {
            Index(catalog);
        }

        if (readings.Length != _catalogCount)
        {
            return [];
        }

        IsWaiting = false;
        List<string>? frozen = null;
        foreach (var (id, gpu) in _gpus)
        {
            var values = new float?[gpu.Sensors.Length];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = readings[gpu.Sensors[i]].Value is { } v && !float.IsNaN(v) ? v : null;
            }

            if (gpu.IsHeld && gpu.Last is { } held)
            {
                if (Array.TrueForAll(values, v => v is null))
                {
                    IsWaiting = true; // the new reader hasn't answered yet
                    continue;
                }

                if (!Differs(held, values))
                {
                    (frozen ??= []).Add(id);
                    continue;
                }

                gpu.IsHeld = false;
            }

            gpu.IsFrozen = false;
            if (gpu.Last is not { } last || !last.AsSpan().SequenceEqual(values))
            {
                gpu.Last = values;
                gpu.Since = now;
                continue;
            }

            if (now - gpu.Since >= _frozenAfter && IsBusy(gpu, values))
            {
                gpu.IsFrozen = true;
                (frozen ??= []).Add(id);
            }
        }

        return frozen ?? (IReadOnlyList<string>)[];
    }

    /// <summary>
    /// The reader was restarted: values must stay the same a full period again. Not for a GPU that was frozen: a new reader that
    /// gets the same values from a driver that stopped answering has nothing new, so it stays frozen until one of them changes.
    /// </summary>
    public void Forget()
    {
        foreach (var gpu in _gpus.Values)
        {
            if (gpu.IsFrozen)
            {
                gpu.IsHeld = true;
            }
            else
            {
                gpu.Last = null;
            }
        }
    }

    /// <summary>
    /// Some value is another one than before, or none can be compared. One that is blank now or was then says nothing: a new
    /// reader may not list every sensor, or list more.
    /// </summary>
    private static bool Differs(float?[] before, float?[] values)
    {
        var compared = false;
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } now || before[i] is not { } then)
            {
                continue;
            }

            if (now != then)
            {
                return true;
            }

            compared = true;
        }

        return !compared;
    }

    /// <summary>Some load above 0 and some power above 0: an idle or parked GPU is never "frozen".</summary>
    private static bool IsBusy(Gpu gpu, float?[] values)
    {
        bool load = false, power = false;
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] > 0)
            {
                load |= gpu.Kinds[i] == SensorKind.Load;
                power |= gpu.Kinds[i] == SensorKind.Power;
            }
        }

        return load && power;
    }

    private void Index(SensorCatalog catalog)
    {
        _catalogVersion = catalog.Version;
        _catalogCount = catalog.Sensors.Count;
        var frozen = _gpus.Where(g => g.Value.IsFrozen).ToDictionary(StringComparer.Ordinal);
        _gpus.Clear();
        var byHardware = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var withPower = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < catalog.Sensors.Count; i++)
        {
            var sensor = catalog.Sensors[i];
            if (sensor is null || sensor.Kind is not (SensorKind.Temperature or SensorKind.Clock or SensorKind.Power or SensorKind.Load))
            {
                continue;
            }

            if (!byHardware.TryGetValue(sensor.HardwareId, out var list))
            {
                byHardware[sensor.HardwareId] = list = [];
            }

            list.Add(i);
            if (sensor.Kind == SensorKind.Power)
            {
                withPower.Add(sensor.HardwareId);
            }
        }

        foreach (var (id, list) in byHardware)
        {
            if (withPower.Contains(id))
            {
                var gpu = _gpus[id] = new Gpu([.. list], [.. list.Select(i => catalog.Sensors[i].Id)], [.. list.Select(i => catalog.Sensors[i].Kind)]);
                if (frozen.TryGetValue(id, out var old) && old.Last is { } last)
                {
                    // A sensor more or less doesn't make its old values new.
                    gpu.Last = [.. gpu.Ids.Select(s => Array.IndexOf(old.Ids, s) is >= 0 and var at ? last[at] : null)];
                    gpu.IsFrozen = gpu.IsHeld = true;
                }
            }
        }
    }
}
