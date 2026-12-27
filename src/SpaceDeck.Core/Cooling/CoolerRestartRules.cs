using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Cooling;

/// <summary>What the collector knows when it decides whether the cooler's USB connection may be restarted.</summary>
/// <param name="Coolers">Coolers the connected FanControl plugin reports on; 0 without a plugin that reports.</param>
/// <param name="State">What the plugin says about the cooler.</param>
/// <param name="SilentFor">How long the cooler hasn't answered.</param>
/// <param name="IsSupported">The plugin lists it with a screen, which it does for USB products 0416:7391 and 7395 only.</param>
/// <param name="UsbDevices">Present USB devices that are exactly such a cooler.</param>
/// <param name="Pump">The motherboard's pump header (<see cref="PumpHeaders"/>).</param>
/// <param name="CpuCelsius">The hottest CPU reading; null without one.</param>
/// <param name="Running">A restart is under way, or Windows hasn't finished an earlier one.</param>
/// <param name="RestartsUnixMs">Restarts so far (<see cref="CoolerRestartRules.PerDay"/> at most count).</param>
/// <param name="NowUnixMs">Now by the same clock (<see cref="CoolerRestartTimes.NowUnixMs"/>).</param>
/// <param name="UptimeMs">Since the PC started: the only time that no clock has a say in.</param>
/// <param name="CanRecord">Restarts can be written down, so the limits also hold after the collector restarts.</param>
/// <param name="IsUnread">The restarts so far couldn't be read yet: <paramref name="RestartsUnixMs"/> says nothing.</param>
public sealed record CoolerRestartFacts(int Coolers, PluginDeviceState State, TimeSpan SilentFor, bool IsSupported, int UsbDevices,
    PumpCheck Pump, float? CpuCelsius, bool Running, IReadOnlyList<long> RestartsUnixMs, long NowUnixMs, long UptimeMs, bool CanRecord, bool IsUnread = false);

/// <param name="Block">Why not, or <see cref="CoolerRestartBlock.None"/>.</param>
/// <param name="AvailableAtUnixMs">When a time limit ends; null for the other reasons.</param>
public readonly record struct CoolerRestartDecision(CoolerRestartBlock Block, long? AvailableAtUnixMs = null);

/// <summary>
/// When the collector may ask Windows to restart the cooler's USB connection (a hung cooler stops answering; restarting its
/// USB device cleared that on 2026-12-19). Every check must hold, and a reading that is missing counts as a check that fails:
/// the pump keeps the CPU alive, so doubt means no. Who may ask is decided by the pipe (docs/PROTOCOL.md, Permissions).
/// </summary>
public static class CoolerRestartRules
{
    /// <summary>A normal wake or replug is over by then.</summary>
    public static readonly TimeSpan SilentAtLeast = TimeSpan.FromMinutes(2);

    /// <summary>The cooler's own range is 800 to 3,600 rpm: at this speed the header clearly drives it.</summary>
    public const float MinPumpRpm = 1500;

    /// <summary>How long the pump must have been at <see cref="MinPumpRpm"/> or more.</summary>
    public static readonly TimeSpan PumpSteadyFor = TimeSpan.FromSeconds(10);

    public const float MaxCpuCelsius = 70;

    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Restarts allowed in any 24 hours: a stop for a cooler that is really broken, not for one that hangs now and then. It was
    /// 3, and on 2026-12-24 a fourth hang within 18 hours left the coolant unread although each restart had helped and the pump
    /// had never dropped below 2,000 rpm.
    /// </summary>
    public const int PerDay = 10;

    public static readonly TimeSpan Day = TimeSpan.FromHours(24);

    public static CoolerRestartDecision Decide(CoolerRestartFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Running)
        {
            return new(CoolerRestartBlock.Running);
        }

        if (BlockOfCooler(facts) is var cooler and not CoolerRestartBlock.None)
        {
            return new(cooler);
        }

        if (facts.Pump.NowRpm is not { } rpm)
        {
            return new(CoolerRestartBlock.PumpNoReading);
        }

        if (!(rpm >= MinPumpRpm))
        {
            return new(CoolerRestartBlock.PumpSlow);
        }

        if (!facts.Pump.IsCovered || facts.Pump.LowestRpm is not { } lowest || !(lowest >= MinPumpRpm))
        {
            return new(CoolerRestartBlock.PumpNotSteady);
        }

        if (facts.CpuCelsius is not { } cpu)
        {
            return new(CoolerRestartBlock.CpuNoReading);
        }

        if (!(cpu < MaxCpuCelsius))
        {
            return new(CoolerRestartBlock.CpuHot);
        }

        if (facts.IsUnread)
        {
            return new(CoolerRestartBlock.CannotReadTimes);
        }

        if (Limit(facts.RestartsUnixMs, facts.NowUnixMs, facts.UptimeMs) is { Block: not CoolerRestartBlock.None } limit)
        {
            return limit;
        }

        return new(facts.CanRecord ? CoolerRestartBlock.None : CoolerRestartBlock.CannotRecord);
    }

    /// <summary>The cooler itself: is there exactly one, is it one of ours, and has it been silent long enough?</summary>
    private static CoolerRestartBlock BlockOfCooler(CoolerRestartFacts facts) =>
        facts.Coolers <= 0 ? CoolerRestartBlock.NoCooler
        : facts.State is PluginDeviceState.Ok or PluginDeviceState.Recovering ? CoolerRestartBlock.Answering
        : facts.State != PluginDeviceState.NotAnswering ? CoolerRestartBlock.NotSeenByWindows
        : facts.Coolers > 1 || facts.UsbDevices > 1 ? CoolerRestartBlock.SeveralCoolers
        : !facts.IsSupported ? CoolerRestartBlock.Unsupported
        : facts.SilentFor < SilentAtLeast ? CoolerRestartBlock.SilentTooShort
        : facts.UsbDevices < 1 ? CoolerRestartBlock.NotSeenByWindows
        : CoolerRestartBlock.None;

    private static CoolerRestartDecision Limit(IReadOnlyList<long> restarts, long now, long uptime)
    {
        if (restarts.Count == 0)
        {
            return new(CoolerRestartBlock.None);
        }

        // A time after now counts as now: it must not open the way for another one.
        var times = restarts.Select(t => Math.Min(t, now)).Order().ToList();

        // Before the PC started only the clock can say when, and it may be wrong: ten minutes must have passed since the start too.
        var started = now - uptime;
        var isOfThisRun = times[^1] > started + ClockContradicted;
        var next = Math.Max(times[^1], started) + (long)MinInterval.TotalMilliseconds;
        var day = times.Where(t => now - t < (long)Day.TotalMilliseconds).ToList();
        if (day.Count >= PerDay)
        {
            var isUnsure = day.TakeLast(PerDay).Any(t => Math.Abs(t - started) <= ClockContradicted);
            return new(isUnsure ? CoolerRestartBlock.ClockUnsure : CoolerRestartBlock.TooManyToday,
                Math.Max(next, day[^PerDay] + (long)Day.TotalMilliseconds));
        }

        return next <= now ? new(CoolerRestartBlock.None)
            : new(isOfThisRun ? CoolerRestartBlock.TooSoon : CoolerRestartBlock.PcJustStarted, next);
    }

    /// <summary><see cref="CoolerRestartTimes"/> puts a time the clock contradicts at the PC's start; no press can be that early.</summary>
    private const long ClockContradicted = 1000;
}

/// <summary>Finds the readings the decision needs in the collector's catalog.</summary>
public static class CoolerRestartSensors
{
    /// <summary>
    /// The motherboard's pump headers, as indexes into the catalog's sensors. Never the cooler's own pump speed: that one
    /// stops together with the cooler. Whether the cooler's pump is on one of them only the user can tell, so the question before a
    /// restart names the header. A board with several must have them all turning (the lowest counts).
    /// </summary>
    public static int[] PumpHeaders(SensorCatalog catalog) => Find(catalog, SensorKind.Fan, IsBoard,
        PumpNames.SaysPump); // also "System Fan #5 / Pump": the user is asked, and one that stands still keeps it from restarting

    /// <summary>All of the motherboard's fan and pump headers.</summary>
    public static int[] BoardFans(SensorCatalog catalog) => Find(catalog, SensorKind.Fan, IsBoard, _ => true);

    /// <summary>The CPU's temperatures, without the ones that count down to its limit.</summary>
    public static int[] CpuTemperatures(SensorCatalog catalog) => Find(catalog, SensorKind.Temperature,
        kind => kind == HardwareKind.Cpu,
        name => !name.Contains("Distance", StringComparison.OrdinalIgnoreCase));

    /// <summary>The lowest of these readings; null when there are none or one is missing.</summary>
    public static float? Lowest(IReadOnlyList<float?> values, int[] indexes)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(indexes);
        float? lowest = null;
        foreach (var i in indexes)
        {
            if (i >= values.Count || values[i] is not { } v || !float.IsFinite(v))
            {
                return null;
            }

            lowest = lowest is { } l ? Math.Min(l, v) : v;
        }

        return lowest;
    }

    /// <summary>
    /// The CPU's temperatures that aren't how hot it is (<see cref="Model.CpuTemperatures"/>), each with the real one of the same processor.
    /// </summary>
    public static (int Misleading, int Real)[] MisleadingCpuTemperatures(SensorCatalog catalog)
    {
        var all = CpuTemperatures(catalog);
        return [.. all.SelectMany(i => all.Where(r => catalog.Sensors[r].HardwareId == catalog.Sensors[i].HardwareId
                && catalog.Sensors[r].Name.Equals(Model.CpuTemperatures.RealNameFor(catalog.Sensors[i].Name), StringComparison.OrdinalIgnoreCase))
            .Select(r => (i, r)))];
    }

    /// <summary>
    /// The hottest CPU reading for the restart rule. A misleading one is left out only while the real one has a reading at that very
    /// moment: whenever that is missing, everything counts, so nothing gets through that didn't before.
    /// </summary>
    public static float? HottestCpu(IReadOnlyList<float?> values, int[] indexes, (int Misleading, int Real)[] misleading)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(misleading);
        return Highest(values, [.. indexes.Where(i => !misleading.Any(m => m.Misleading == i && m.Real < values.Count
            && Status.RealReading.IsProcessorTemperature(values[m.Real])))]);
    }

    /// <summary>The highest of these readings that are there; null when none is.</summary>
    public static float? Highest(IReadOnlyList<float?> values, int[] indexes)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(indexes);
        float? highest = null;
        foreach (var i in indexes)
        {
            if (i < values.Count && values[i] is { } v && float.IsFinite(v))
            {
                highest = highest is { } h ? Math.Max(h, v) : v;
            }
        }

        return highest;
    }

    private static bool IsBoard(HardwareKind kind) => kind is HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController;

    private static int[] Find(SensorCatalog catalog, SensorKind kind, Func<HardwareKind, bool> hardware, Func<string, bool> name)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var ids = catalog.Hardware.Where(h => hardware(h.Kind)).Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        return [.. catalog.Sensors.Index().Where(s => s.Item.Kind == kind && ids.Contains(s.Item.HardwareId) && name(s.Item.Name)).Select(s => s.Index)];
    }
}

/// <summary>Recognizes the cooler among Windows' USB device instance ids.</summary>
public static class CoolerUsbDevice
{
    private static readonly string[] Prefixes = [@"USB\VID_0416&PID_7395\", @"USB\VID_0416&PID_7391\"];

    /// <summary>
    /// True for the cooler's whole USB device: exactly one of the two products, nothing else in front of the last part (so not
    /// one interface of it, <c>&amp;MI_00</c>), and only characters such an id can have (no wildcard, quote or space).
    /// </summary>
    public static bool IsCooler(string? instanceId)
    {
        if (instanceId is null || instanceId.Length > 200
            || Prefixes.FirstOrDefault(p => instanceId.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is not { } prefix)
        {
            return false;
        }

        var unit = instanceId.AsSpan(prefix.Length);
        foreach (var c in unit)
        {
            if (c is <= ' ' or > '~' or '\\' or '/' or '"' or '*' or '?' or ',')
            {
                return false;
            }
        }

        return unit.Length > 0;
    }

    /// <summary>"USB\VID_0416&amp;PID_7395", without the serial number or port behind it: for the log.</summary>
    public static string Product(string instanceId)
    {
        ArgumentNullException.ThrowIfNull(instanceId);
        return instanceId[..Math.Max(0, instanceId.LastIndexOf('\\'))];
    }
}
