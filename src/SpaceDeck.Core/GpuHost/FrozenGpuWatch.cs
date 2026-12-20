using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// Finds GPUs whose values stopped changing: a GPU driver that stops answering mostly leaves LibreHardwareMonitor's last
/// values in place, and the reader keeps sending them as if they were new. A GPU counts as frozen when every one of its
/// temperature, clock, power and load values stayed bit-identical for <see cref="DefaultFrozenAfter"/>. All of them, and at
/// least one power value among them: a live card's power changes by milliwatts from one read to the next, while an idle
/// card can hold one temperature, clock and load for minutes. And only a busy GPU (some load above 0 % and some power above
/// 0 W): an unused iGPU reads 0 W and 0 % for minutes, and an AMD card's whole-number values can sit still while idle.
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

    /// <param name="frozenAfter">How long the values must stay the same; null for <see cref="DefaultFrozenAfter"/>.</param>
    public FrozenGpuWatch(TimeSpan? frozenAfter = null)
    {
        _frozenAfter = frozenAfter ?? DefaultFrozenAfter;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_frozenAfter, TimeSpan.Zero, nameof(frozenAfter));
    }

    private sealed class Gpu(int[] sensors, SensorKind[] kinds)
    {
        public int[] Sensors { get; } = sensors;

        public SensorKind[] Kinds { get; } = kinds;

        public float[]? Last { get; set; }

        public TimeSpan Since { get; set; }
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

        List<string>? frozen = null;
        foreach (var (id, gpu) in _gpus)
        {
            var values = new float[gpu.Sensors.Length];
            var complete = true;
            for (var i = 0; i < values.Length; i++)
            {
                if (readings[gpu.Sensors[i]].Value is { } v && !float.IsNaN(v))
                {
                    values[i] = v;
                }
                else
                {
                    complete = false; // blank already (reader down, or a value it lost): nothing to flag
                    break;
                }
            }

            if (!complete || gpu.Last is not { } last || !last.AsSpan().SequenceEqual(values))
            {
                gpu.Last = complete ? values : null;
                gpu.Since = now;
                continue;
            }

            if (now - gpu.Since >= _frozenAfter && IsBusy(gpu, values))
            {
                (frozen ??= []).Add(id);
            }
        }

        return frozen ?? (IReadOnlyList<string>)[];
    }

    /// <summary>Starts over (the reader was restarted): values must stay the same a full period again.</summary>
    public void Forget()
    {
        foreach (var gpu in _gpus.Values)
        {
            gpu.Last = null;
        }
    }

    /// <summary>Some load above 0 and some power above 0: an idle or parked GPU is never "frozen".</summary>
    private static bool IsBusy(Gpu gpu, float[] values)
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
                _gpus[id] = new Gpu([.. list], [.. list.Select(i => catalog.Sensors[i].Kind)]);
            }
        }
    }
}
