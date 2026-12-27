using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class MissingGpuWatchTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>The seconds at which the reader is started again in ten minutes; each start begins its running time anew.</summary>
    private static List<int> Restarts(MissingGpuWatch watch, string[] missing, bool onlyBuiltIn)
    {
        var restarts = new List<int>();
        for (var t = 0; t < 600; t++)
        {
            if (watch.Look(missing, onlyBuiltIn, S(t - restarts.LastOrDefault()), S(t)))
            {
                restarts.Add(t);
            }
        }

        return restarts;
    }

    [Fact]
    public void AMissingCard_IsLookedForThreeTimes_ThenLeftAlone()
    {
        var watch = new MissingGpuWatch();
        Assert.Equal([10, 30, 120], Restarts(watch, ["RTX 4090"], onlyBuiltIn: false));
        Assert.Contains("RTX 4090", watch.Message, StringComparison.Ordinal);
        Assert.Contains("Restart sensors", watch.Message, StringComparison.Ordinal);

        Assert.False(watch.Look([], false, S(5), S(700)));
        Assert.Null(watch.Message);
        Assert.False(watch.Look(["RTX 4090"], false, S(5), S(702))); // gone again: from the start
        Assert.Contains("looking again", watch.Message, StringComparison.Ordinal);
        Assert.True(watch.Look(["RTX 4090"], false, S(5), S(712)));
    }

    [Fact]
    public void WithOnlyBuiltInGraphics_ThereIsOneMoreLook()
    {
        var watch = new MissingGpuWatch();
        Assert.Equal([30], Restarts(watch, [], onlyBuiltIn: true));
        Assert.Null(watch.Message);
        Assert.DoesNotContain(Enumerable.Range(0, 600), t => new MissingGpuWatch().Look([], false, S(t), S(t)));
    }

    [Theory]
    [InlineData("lhm:/gpu-intel-integrated/8086_a780", "Intel UHD Graphics 770", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon(TM) Graphics", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon 780M Graphics", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon(TM) 680M", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon RX 7900 XT", false)]
    [InlineData("lhm:/gpu-amd/0", "Radeon (TM) RX 480 Graphics", false)]
    [InlineData("lhm:/gpu-intel/56a0", "Intel Arc A770 Graphics", false)]
    [InlineData("lhm:/gpu-nvidia/0", "NVIDIA GeForce RTX 3060 Ti", false)]
    public void BuiltInGraphics_AreTold(string id, string name, bool expected)
    {
        Assert.Equal(expected, MissingGpuWatch.IsBuiltIn(new HardwareInfo(id, name, HardwareKind.Gpu, null, "lhm")));
    }
}
