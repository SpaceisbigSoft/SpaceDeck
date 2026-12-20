using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

public class CoreMapTests
{
    private static SensorItem Load(string name) =>
        new(new SensorInfo("lhm:/" + name, "cpu", name, SensorKind.Load, "%", "lhm", null), "CPU", HardwareKind.Cpu, new DisplayOptions());

    [Fact]
    public void Describe_LeavesHiddenSensorsOut_AndKeepsTheCoreTypes()
    {
        SensorItem[] sensors = [Load("CPU Core #1 Thread #1"), Load("CPU Core #1 Thread #2"), Load("CPU Core #2")];
        sensors[1].ApplyOverride(new SensorOverride { Hidden = true });

        var groups = CoreMap.Describe(sensors, "load").Groups;

        Assert.Equal(["P-cores", "E-cores"], groups.Select(g => g.Item1));
        Assert.Equal([sensors[0], sensors[2]], groups.SelectMany(g => g.Item2).Select(c => c.Item1));
    }
}
