using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Stability;

/// <summary>The sensor part of a crash report: what the recorder had from before the crash, or why there is nothing.</summary>
public sealed record CrashSensorSummary(CrashSensorPeak[] Sensors, long? LastReadingUnixMs, int WindowSeconds, string? Note)
{
    public static CrashSensorSummary None(string note) => new([], null, 0, note);
}

/// <summary>Whether a memory dump was found for a crash, and where.</summary>
/// <param name="Written">True when found, false when not, null while Windows may still be writing it.</param>
public sealed record DumpInfo(bool? Written, string? Path);

/// <summary>Builds crash reports from the System log events and the crash recorder's readings. Pure, so it's tested.</summary>
public static class CrashReports
{
    /// <summary>The span before the crash a report summarizes.</summary>
    public static readonly TimeSpan SensorWindow = TimeSpan.FromMinutes(5);

    /// <summary>Most sensors a report lists.</summary>
    public const int MaxSensors = 400;

    /// <summary>
    /// The recorder's readings belong to a crash only if they end before Windows logged it, not too long before (a PC
    /// left off overnight and then crashing at boot is another story), and Windows didn't shut down cleanly in between.
    /// </summary>
    public static readonly TimeSpan MaxGapBeforeLog = TimeSpan.FromHours(24);

    /// <summary>"20261204-211602-12345": unique per Kernel-Power 41 event, and sorts by time.</summary>
    public static string Id(KernelPowerEvent kernelPower)
    {
        ArgumentNullException.ThrowIfNull(kernelPower);
        return string.Create(CultureInfo.InvariantCulture, $"{kernelPower.Time.UtcDateTime:yyyyMMdd-HHmmss}-{kernelPower.RecordId}");
    }

    /// <summary>True when the recorder's last reading can be the last sign of life before this crash.</summary>
    /// <param name="cleanStopsUnixMs">When the event log service stopped cleanly (EventLog 6006).</param>
    /// <param name="previousLoggedUnixMs">When the crash before this one was logged: earlier readings belong to that one.</param>
    public static bool RingBelongsToCrash(long lastReadingUnixMs, long loggedUnixMs, IEnumerable<long> cleanStopsUnixMs, long? previousLoggedUnixMs = null)
    {
        ArgumentNullException.ThrowIfNull(cleanStopsUnixMs);
        return lastReadingUnixMs < loggedUnixMs
            && (previousLoggedUnixMs is not { } previous || lastReadingUnixMs > previous)
            && loggedUnixMs - lastReadingUnixMs <= (long)MaxGapBeforeLog.TotalMilliseconds
            && !cleanStopsUnixMs.Any(t => t > lastReadingUnixMs && t < loggedUnixMs);
    }

    /// <summary>
    /// The 1001 and 6008 events of each Kernel-Power 41, in the order given. Every record belongs to one crash at most, so
    /// two crashes minutes apart (an unstable overclock) never share a stop code: normally the 41 logged before it, as
    /// Windows logs all three during the start after the crash and the 1001 only once the dump has been saved.
    /// </summary>
    /// <param name="kernelPower">Every Kernel-Power 41, oldest first.</param>
    public static IReadOnlyList<(BugCheckEvent? BugCheck, DirtyShutdownEvent? Dirty)> Match(
        IReadOnlyList<KernelPowerEvent> kernelPower, IEnumerable<BugCheckEvent> bugChecks, IEnumerable<DirtyShutdownEvent> dirty)
    {
        ArgumentNullException.ThrowIfNull(kernelPower);
        ArgumentNullException.ThrowIfNull(bugChecks);
        ArgumentNullException.ThrowIfNull(dirty);

        var logged = kernelPower.Select(k => k.Time.ToUnixTimeMilliseconds()).ToArray();
        var bugChecksOf = bugChecks.ToLookup(b => Owner(logged, b.Time.ToUnixTimeMilliseconds()));
        var dirtyOf = dirty.ToLookup(d => Owner(logged, d.Time.ToUnixTimeMilliseconds()));
        return [.. logged.Select((time, i) => (
            bugChecksOf[i].MinBy(b => Math.Abs(b.Time.ToUnixTimeMilliseconds() - time)),
            dirtyOf[i].MinBy(d => Math.Abs(d.Time.ToUnixTimeMilliseconds() - time))))];
    }

    /// <summary>Which Kernel-Power 41 (index) a record logged at <paramref name="time"/> belongs to; -1 for none.</summary>
    private static int Owner(long[] logged, long time)
    {
        var before = Array.FindLastIndex(logged, l => l <= time && time - l <= (long)TimeSpan.FromMinutes(30).TotalMilliseconds);
        var after = Array.FindIndex(logged, l => l > time && l - time <= (long)TimeSpan.FromMinutes(10).TotalMilliseconds);
        if (before < 0 || after < 0)
        {
            return Math.Max(before, after);
        }

        // The records of one start can be logged seconds apart in either order.
        var untilNext = logged[after] - time;
        return untilNext <= 30_000 && untilNext < time - logged[before] ? after : before;
    }

    /// <summary>
    /// Last value, min, max and average per sensor over <paramref name="window"/> up to the newest reading across the
    /// files (the recorder keeps the previous sensor layout in a second file when the catalog changed).
    /// </summary>
    public static CrashSensorSummary Summarize(IEnumerable<CrashRingData> parts, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var list = parts.Where(p => p.Rows.Count > 0).ToList();
        if (list.Count == 0)
        {
            return CrashSensorSummary.None("The crash recorder had no readings.");
        }

        var last = list.Max(p => p.Rows[^1].TimeUnixMs);
        var from = last - (long)window.TotalMilliseconds;
        var bySensor = new Dictionary<string, Accumulator>(StringComparer.Ordinal);
        foreach (var part in list)
        {
            foreach (var (time, values) in part.Rows)
            {
                if (time < from || time > last)
                {
                    continue;
                }

                for (var i = 0; i < values.Length && i < part.Sensors.Count; i++)
                {
                    var v = values[i];
                    if (!float.IsFinite(v))
                    {
                        continue;
                    }

                    var sensor = part.Sensors[i];
                    if (!bySensor.TryGetValue(sensor.Id, out var acc))
                    {
                        acc = new Accumulator(sensor);
                        bySensor[sensor.Id] = acc;
                    }

                    acc.Add(time, v);
                }
            }
        }

        var peaks = bySensor.Values
            .OrderBy(a => KindOrder(a.Sensor.Kind))
            .ThenBy(a => a.Sensor.Hardware, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Sensor.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSensors)
            .Select(a => a.ToPeak())
            .ToArray();
        return new CrashSensorSummary(peaks, last, (int)window.TotalSeconds, peaks.Length == 0 ? "The crash recorder had no readings." : null);
    }

    /// <summary>Puts a report together. The stop code comes from Kernel-Power 41, or from 1001 when 41 has none.</summary>
    public static CrashReport Build(
        KernelPowerEvent kernelPower,
        BugCheckEvent? bugCheck,
        DirtyShutdownEvent? dirty,
        CrashSensorSummary sensors,
        DumpInfo dump,
        int wheaNearby,
        long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(kernelPower);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(dump);

        var (code, parameters) = kernelPower.BugCheckCode != 0 || bugCheck is null
            ? (kernelPower.BugCheckCode, kernelPower.Parameters)
            : (bugCheck.Code, bugCheck.Parameters);
        var fourParameters = new ulong[4];
        for (var i = 0; i < 4 && i < parameters.Length; i++)
        {
            fourParameters[i] = parameters[i];
        }

        return new CrashReport(
            Id(kernelPower),
            kernelPower.Time.ToUnixTimeMilliseconds(),
            sensors.LastReadingUnixMs,
            Cause(code, kernelPower.PowerButtonHeld, kernelPower.SleepInProgress != 0),
            code,
            code == 0 ? null : BugChecks.Name(code),
            code == 0 ? null : BugChecks.Meaning(code),
            fourParameters,
            code == 0 ? ["", "", "", ""] : BugChecks.ParameterNotes(code, fourParameters),
            kernelPower.PowerButtonHeld,
            dump.Written,
            dump.Path,
            dirty?.Text,
            wheaNearby,
            sensors.WindowSeconds,
            sensors.Sensors,
            sensors.Note,
            nowUnixMs);
    }

    /// <summary>One line on what happened.</summary>
    public static string Cause(uint code, bool powerButtonHeld, bool enteringSleep)
    {
        var sleep = enteringSleep ? " while going to sleep" : "";
        if (code != 0)
        {
            return $"Blue screen {BugChecks.Title(code)}{sleep}";
        }

        return powerButtonHeld
            ? $"The power button was held to force the PC off{sleep} (Windows recorded no blue screen)"
            : $"Sudden loss of power or a hard reset{sleep}: Windows recorded no blue screen (a power cut, the PSU, the reset button, or a freeze too hard to report)";
    }

    /// <summary>
    /// "CPU Package max 83.0 °C · GPU Power max 412.0 W": the hottest temperature and the highest power before the
    /// crash, or null when the report has no readings.
    /// </summary>
    public static string? Highlights(CrashReport report, TemperatureUnit unit, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var tops = new[] { SensorKind.Temperature, SensorKind.Power }
            .Select(kind =>
            {
                var measured = MeasuredSensors(report).Where(s => s.Kind == kind && s.Max is not null).ToList();
                return (kind == SensorKind.Temperature ? CpuTemperatures.WithoutMisleading(measured, s => s.Name, s => s.Hardware) : measured).MaxBy(s => s.Max);
            })
            .OfType<CrashSensorPeak>().ToList();
        var names = SensorNames.Distinct(tops.Select(s => (s.Name, s.Kind)));
        return tops.Count == 0 ? null : string.Join(" · ", tops.Zip(names, (top, name) => $"{name} max {UnitFormatter.Format(top.Kind, top.Max, unit, culture)}"));
    }

    /// <summary>
    /// The report's sensors without the fixed limits and headroom that only look like temperatures. Left out when shown
    /// rather than when recorded, so reports saved earlier (or by an older collector) read right too.
    /// </summary>
    public static IEnumerable<CrashSensorPeak> MeasuredSensors(CrashReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Sensors.Where(s => s.Kind != SensorKind.Temperature || TemperatureNames.IsRealTemperature(s.Name));
    }

    /// <summary>
    /// True when a recording that was never finished, and whose last sign of life was at <paramref name="lastUnixMs"/>
    /// (refreshed every 30 s), was cut off by one of these crashes.
    /// </summary>
    public static bool EndedInCrash(IEnumerable<CrashReport> reports, long lastUnixMs)
    {
        ArgumentNullException.ThrowIfNull(reports);
        return reports.Any(r => r.LastReadingUnixMs is { } last
            && last >= lastUnixMs - 10_000 && last <= lastUnixMs + 60_000);
    }

    private static int KindOrder(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => 0,
        SensorKind.Power => 1,
        SensorKind.Load => 2,
        SensorKind.Clock => 3,
        SensorKind.Voltage => 4,
        SensorKind.Current => 5,
        SensorKind.Fan => 6,
        SensorKind.Flow => 7,
        SensorKind.Control => 8,
        _ => 9,
    };

    private sealed class Accumulator(CrashRingSensor sensor)
    {
        private long _lastTime = long.MinValue;
        private float _last;
        private float _min = float.MaxValue;
        private float _max = float.MinValue;
        private long _maxAt;
        private double _sum;
        private int _count;

        public CrashRingSensor Sensor { get; } = sensor;

        public void Add(long time, float value)
        {
            if (time >= _lastTime)
            {
                _lastTime = time;
                _last = value;
            }

            _min = Math.Min(_min, value);
            if (value > _max)
            {
                _max = value;
                _maxAt = time;
            }

            _sum += value;
            _count++;
        }

        public CrashSensorPeak ToPeak() => new(
            Sensor.Id, Sensor.Name, Sensor.Hardware, Sensor.Kind, _last, _min, _max, (float)(_sum / _count), _maxAt);
    }
}
