using System.Globalization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class SensorNameFixesTests
{
    private const string Cpu = "lhm:/amdcpu/0";
    private const string Gpu = "lhm:/gpu-nvidia/0";

    private static SensorInfo Sensor(string hardware, string name, SensorKind kind, int index) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{hardware}/{kind}/{index}"), hardware, name, kind, "", "lhm", null);

    /// <summary>A CPU with <paramref name="cores"/> "Core #n" clocks (plus "(Effective)" ones) and the given loads.</summary>
    private static List<SensorInfo> AmdCpu(int cores, IEnumerable<string> loads)
    {
        var sensors = new List<SensorInfo>();
        var index = 0;
        for (var c = 1; c <= cores; c++)
        {
            sensors.Add(Sensor(Cpu, string.Create(CultureInfo.InvariantCulture, $"Core #{c}"), SensorKind.Clock, index++));
            sensors.Add(Sensor(Cpu, string.Create(CultureInfo.InvariantCulture, $"Core #{c} (Effective)"), SensorKind.Clock, index++));
        }

        sensors.Add(Sensor(Cpu, "CPU Total", SensorKind.Load, index++));
        sensors.AddRange(loads.Select(name => Sensor(Cpu, name, SensorKind.Load, index++)));
        return sensors;
    }

    private static IEnumerable<string> PlainLoads(int count) =>
        Enumerable.Range(1, count).Select(n => string.Create(CultureInfo.InvariantCulture, $"CPU Core #{n}"));

    private static List<string> Loads(IReadOnlyList<SensorInfo> sensors) =>
        [.. sensors.Where(s => s.Kind == SensorKind.Load && s.Name.StartsWith("CPU Core", StringComparison.Ordinal)).Select(s => s.Name)];

    [Fact]
    public void ThreadLoadsNamedAsCoresBecomeThreads()
    {
        // The tester's 7950X: 16 cores, 32 loads "CPU Core #1" … "#32".
        var fixedNames = Loads(SensorNameFixes.Apply(AmdCpu(16, PlainLoads(32))));
        Assert.Equal(32, fixedNames.Count);
        Assert.Equal("CPU Core #1 Thread #1", fixedNames[0]);
        Assert.Equal("CPU Core #1 Thread #2", fixedNames[1]);
        Assert.Equal("CPU Core #2 Thread #1", fixedNames[2]);
        Assert.Equal("CPU Core #16 Thread #2", fixedNames[31]);
    }

    [Fact]
    public void OneLoadPerCoreIsLeftAlone()
    {
        var sensors = AmdCpu(16, PlainLoads(16));
        Assert.Same(sensors, SensorNameFixes.Apply(sensors));
    }

    [Fact]
    public void LoadsThatAlreadyNameThreadsAreLeftAlone()
    {
        var loads = Enumerable.Range(1, 8).SelectMany(c => new[]
        {
            string.Create(CultureInfo.InvariantCulture, $"CPU Core #{c} Thread #1"),
            string.Create(CultureInfo.InvariantCulture, $"CPU Core #{c} Thread #2"),
        });
        var sensors = AmdCpu(8, loads);
        Assert.Same(sensors, SensorNameFixes.Apply(sensors));
    }

    [Fact]
    public void AGapInTheNumbersLeavesTheLoadsAlone()
    {
        var loads = PlainLoads(33).Where(n => n != "CPU Core #5");
        Assert.Equal(PlainLoads(33).Where(n => n != "CPU Core #5"), Loads(SensorNameFixes.Apply(AmdCpu(16, loads))));
    }

    [Fact]
    public void RepeatedNamesOfOneKindAreNumbered()
    {
        var sensors = new List<SensorInfo>
        {
            Sensor(Gpu, "D3D 3D", SensorKind.Load, 0),
            Sensor(Gpu, "D3D Copy", SensorKind.Load, 1),
            Sensor(Gpu, "D3D Copy", SensorKind.Load, 2),
            Sensor(Gpu, "D3D Video Encode", SensorKind.Load, 3),
            Sensor(Gpu, "D3D Copy", SensorKind.Load, 4),
            Sensor(Gpu, "D3D Video Encode", SensorKind.Load, 5),
        };

        var names = SensorNameFixes.Apply(sensors).Select(s => s.Name).ToList();
        string[] expected = ["D3D 3D", "D3D Copy #1", "D3D Copy #2", "D3D Video Encode #1", "D3D Copy #3", "D3D Video Encode #2"];
        Assert.Equal(expected, names);
    }

    [Fact]
    public void TheSameNameOfAnotherKindOrHardwareIsNotARepeat()
    {
        var sensors = new List<SensorInfo>
        {
            Sensor(Gpu, "GPU Core", SensorKind.Load, 0),
            Sensor(Gpu, "GPU Core", SensorKind.Clock, 1),
            Sensor(Gpu, "GPU Core", SensorKind.Temperature, 2),
            Sensor("lhm:/gpu-amd/0", "GPU Core", SensorKind.Load, 3),
        };

        Assert.Same(sensors, SensorNameFixes.Apply(sensors));
    }

    [Fact]
    public void IdsKindsAndOrderNeverChange()
    {
        var sensors = AmdCpu(4, PlainLoads(8));
        sensors.Add(Sensor(Gpu, "D3D Copy", SensorKind.Load, 99));
        sensors.Add(Sensor(Gpu, "D3D Copy", SensorKind.Load, 100));

        var fixedSensors = SensorNameFixes.Apply(sensors);
        Assert.Equal(sensors.Select(s => (s.Id, s.HardwareId, s.Kind)), fixedSensors.Select(s => (s.Id, s.HardwareId, s.Kind)));
    }
}
