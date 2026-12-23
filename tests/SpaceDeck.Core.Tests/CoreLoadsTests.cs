using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class CoreLoadsTests
{
    private static SensorInfo Load(string hardware, string name, SensorKind kind = SensorKind.Load) => new($"{hardware}/{kind}/{name}", hardware, name, kind, "%", "lhm", null);

    [Fact]
    public void ThreadsAreGroupedByCore_WithinOneProcessor()
    {
        var groups = CoreLoads.Group(
        [
            Load("cpu", "CPU Total"),
            Load("cpu", "CPU Core #1 Thread #1"), Load("cpu", "CPU Core #1 Thread #2"),
            Load("cpu", "CPU Core #2"),
            Load("cpu", "Core #1", SensorKind.Clock),
            Load("cpu2", "CPU Core #1 Thread #1"),
        ]);
        var (name, threads) = Assert.Single(groups);
        Assert.Equal("CPU Core #1", name);
        Assert.Equal([1, 2], threads);
    }

    [Fact]
    public void TheBusiestThreadCounts()
    {
        Assert.Equal(100, CoreLoads.Busiest([0, 100]));
        Assert.Equal(7, CoreLoads.Busiest([null, 7, float.NaN]));
        Assert.Null(CoreLoads.Busiest([null, float.NaN]));
    }
}
