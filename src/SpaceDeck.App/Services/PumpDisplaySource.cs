using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.App.Services;

/// <summary>
/// Fills a ready-made cooler display (<see cref="ArtModel"/>) from the live sensors: the ones the built-in cooler
/// dashboard shows, with the limits and scales of <see cref="ReadingStates"/>, and what belongs to them. UI thread.
/// </summary>
public static class PumpDisplaySource
{
    /// <summary>What the display says now; null while there is no sensor for it.</summary>
    /// <param name="coolerHardwareId">The screen's hardware id: its own coolant and pump come first.</param>
    public static ArtModel? Of(SensorStore store, string? coolerHardwareId)
    {
        ArgumentNullException.ThrowIfNull(store);
        var picks = DefaultDashboard.PickForCooler(store.Sensors, coolerHardwareId);
        SensorItem? Find(ScreenSensor? pick) => pick is null ? null : store.SensorsById.GetValueOrDefault(pick.Id);
        var (cpu, gpu, pump) = (Find(picks.Cpu), Find(picks.Gpu), Find(picks.Pump));
        var unit = store.Display.TemperatureUnit;
        if (PumpDisplayModel.Of(Read(cpu), Read(gpu), Read(Find(picks.Coolant)), Read(pump), Stopped(store), unit) is not { } readings)
        {
            return null;
        }

        // Of the same processor and graphics card as the temperatures; without a temperature, of the first there is.
        var isStopped = store.IsStale;
        List<SensorItem> ofCpu = [.. store.Sensors.Where(s => s.HardwareKind == HardwareKind.Cpu && (cpu is null || s.HardwareId == cpu.HardwareId))];
        List<SensorItem> ofGpu = gpu is not null
            ? [.. store.Sensors.Where(s => s.HardwareId == gpu.HardwareId)]
            : DefaultDashboard.GpusByImportance(store.Sensors).FirstOrDefault() ?? [];
        double? Value(SensorItem? sensor) => isStopped ? null : sensor?.Value;
        ArtReading? Load(SensorItem? sensor) => sensor is null ? null : ArtReading.Load(Value(sensor));
        ArtReading? Power(SensorItem? sensor) => sensor is null ? null : ArtReading.Power(Value(sensor), PowerScale.MaxFor(sensor));
        ArtReading? Clock(SensorItem? sensor, bool inGigahertz) =>
            sensor is null ? null : ArtReading.Clock(Value(sensor), ReadingStates.FactsOf(sensor).Maximum, inGigahertz);

        // The fastest core is what the processor's clock means. The bus runs along at 100 MHz, and AMD's lists have the memory's clock,
        // which is higher than that of idle cores. Without numbered cores: any but the bus.
        var clocks = ofCpu.Where(s => s.Kind == SensorKind.Clock && !s.OriginalName.Contains("Bus", StringComparison.OrdinalIgnoreCase)).ToList();
        var cores = clocks.FindAll(s => ReadingRules.IsCoreName(s.OriginalName)) is { Count: > 0 } numbered ? numbered : clocks;
        var temperatures = gpu?.HardwareId == cpu?.HardwareId ? null : gpu;
        return new ArtModel
        {
            Readings = readings,
            CpuLoad = Load(DefaultDashboard.Pick(ofCpu, HardwareKind.Cpu, SensorKind.Load, ["CPU Total"], anyFallback: false)),
            CpuClock = Clock(cores.MaxBy(s => s.Value ?? 0), inGigahertz: true),
            CpuPower = Power(DefaultDashboard.Pick(ofCpu, HardwareKind.Cpu, SensorKind.Power, ["CPU Package", "Package"], anyFallback: false)),
            GpuLoad = Load(DefaultDashboard.Pick(ofGpu, HardwareKind.Gpu, SensorKind.Load, ["GPU Core", "D3D 3D"], anyFallback: false)),
            GpuClock = Clock(DefaultDashboard.Pick(ofGpu, HardwareKind.Gpu, SensorKind.Clock, ["GPU Core"], anyFallback: false), inGigahertz: false),
            GpuPower = Power(DefaultDashboard.Pick(ofGpu, HardwareKind.Gpu, SensorKind.Power, [.. GpuNames.PowerNames], anyFallback: false)),
            VideoMemory = Memory(DefaultDashboard.Pick(ofGpu, HardwareKind.Gpu, SensorKind.SmallData, ["GPU Memory Used", "D3D Dedicated Memory Used"], anyFallback: false), isStopped),
            Memory = Memory(store.Sensors.FirstOrDefault(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Data }
                && s.OriginalName.Contains("Used", StringComparison.OrdinalIgnoreCase) && !s.GroupName.Contains("Virtual", StringComparison.OrdinalIgnoreCase)), isStopped),
            Fans = Fans(store, pump, isStopped),
            CpuHistory = isStopped ? [] : History(cpu),
            GpuHistory = isStopped ? [] : History(temperatures),
            HistorySpan = SpanOf(cpu) is var a && SpanOf(temperatures) is var b && a > b ? a : b,
        }.At(DateTime.Now, CultureInfo.CurrentCulture, Appearance.ClockFormat switch { "12" => 12, "24" => 24, _ => null });

        IReadOnlyList<ArtPast> History(SensorItem? sensor)
        {
            if (sensor is not { History.Count: > 0 })
            {
                return [];
            }

            var points = new List<(long, double)>();
            var since = sensor.History.LastTime - 310_000;
            sensor.History.ForEach((time, value) =>
            {
                if (time > since)
                {
                    points.Add((time, value));
                }
            });
            return ArtModel.Past(points, sensor.History.LastTime, unit);
        }
    }

    /// <summary>"No readings since 9:14 PM" while every reading is stopped, in the same words in both looks; else null.</summary>
    public static string? Stopped(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return !store.IsStale ? null
            : store.StaleSince?.LocalDateTime is { } since ? ReadingState.NoReadingsSince(since, DateTime.Now, t => Appearance.Time(t))
            : "No readings";
    }

    /// <summary>A fan or pump at 100 % duty has a full bar here too (<see cref="FanScale.ShownShare"/>).</summary>
    private static PumpDisplayReading? Read(SensorItem? sensor)
    {
        if (sensor is null)
        {
            return null;
        }

        var facts = ReadingStates.FactsOf(sensor);
        return new PumpDisplayReading(facts, sensor.Value, sensor.Max, sensor.State.HasValue ? "" : sensor.State.Text)
        {
            IsFull = sensor.Kind == SensorKind.Fan && sensor.Value is { } rpm && facts.Maximum is > 0 and var most && FanScale.ShownShare(sensor, rpm / most) >= 1,
        };
    }

    private static ArtReading? Memory(SensorItem? used, bool isStopped)
    {
        if (used is null)
        {
            return null;
        }

        var facts = ReadingStates.FactsOf(used);
        var perGigabyte = used.Kind == SensorKind.SmallData ? 1024d : 1;
        return ArtReading.Memory(isStopped ? null : used.Value / perGigabyte, facts.MaximumIsReal ? facts.Maximum / perGigabyte : null);
    }

    /// <summary>The case and radiator fans together: the average of those that run. Not the graphics card's, not the pump.</summary>
    private static ArtReading? Fans(SensorStore store, SensorItem? pump, bool isStopped)
    {
        var fans = store.Sensors.Where(s => s.Kind == SensorKind.Fan && s != pump && s.HardwareKind != HardwareKind.Gpu
            && !s.OriginalName.Contains("Pump", StringComparison.OrdinalIgnoreCase) && !s.Name.Contains("Pump", StringComparison.OrdinalIgnoreCase)).ToList();
        if (fans.Count == 0)
        {
            return null;
        }

        var running = fans.Where(f => f.Value > 0).ToList();
        if (isStopped || running.Count == 0)
        {
            return isStopped || fans.All(f => f.Value is null) ? ArtReading.None("RPM") : ArtReading.Fan(0, 0);
        }

        var shares = running.Select(f => FanScale.MaxFor(f).MaxRpm is > 0 and var most ? FanScale.ShownShare(f, Math.Min(1, f.Value!.Value / most)) : (double?)null)
            .Where(s => s is not null).ToList();
        return ArtReading.Fan(Math.Round(running.Average(f => f.Value!.Value) / 10) * 10, shares.Count > 0 ? shares.Average() : null);
    }

    private static TimeSpan SpanOf(SensorItem? sensor) => sensor is { History.Count: > 0 }
        ? TimeSpan.FromMilliseconds(Math.Min(300_000, sensor.History.LastTime - sensor.History.FirstTime)) : TimeSpan.Zero;
}
