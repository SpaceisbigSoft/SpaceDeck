using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class MissingGpuWatchTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void AMissingCard_IsLookedForThreeTimes_ThenLeftAlone()
    {
        var watch = new MissingGpuWatch();
        var looks = Enumerable.Range(100, 600).Where(t => watch.Look(["RTX 4090"], false, S(5), S(t))).Select(t => t - 100);
        Assert.Equal([10, 30, 120], looks);
        Assert.Contains("RTX 4090", watch.Message, StringComparison.Ordinal);
        Assert.Contains("Restart sensors", watch.Message, StringComparison.Ordinal);

        Assert.False(watch.Look([], false, S(5), S(701)));
        Assert.Null(watch.Message);
        Assert.False(watch.Look(["RTX 4090"], false, S(5), S(702))); // gone again: from the start
        Assert.Contains("looking again", watch.Message, StringComparison.Ordinal);
        Assert.True(watch.Look(["RTX 4090"], false, S(5), S(712)));
    }

    [Fact]
    public void WithOnlyBuiltInGraphics_ThereIsOneMoreLook()
    {
        var watch = new MissingGpuWatch();
        Assert.Equal([30], Enumerable.Range(0, 600).Where(t => watch.Look([], true, S(t), S(t))));
        Assert.Null(watch.Message);
        Assert.DoesNotContain(Enumerable.Range(0, 600), t => new MissingGpuWatch().Look([], false, S(t), S(t)));
    }

    [Theory]
    [InlineData("lhm:/gpu-intel-integrated/8086_a780", "Intel UHD Graphics 770", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon(TM) Graphics", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon 780M Graphics", true)]
    [InlineData("lhm:/gpu-amd/0", "AMD Radeon RX 7900 XT", false)]
    [InlineData("lhm:/gpu-intel/56a0", "Intel Arc A770 Graphics", false)]
    [InlineData("lhm:/gpu-nvidia/0", "NVIDIA GeForce RTX 3060 Ti", false)]
    public void BuiltInGraphics_AreTold(string id, string name, bool expected)
    {
        Assert.Equal(expected, MissingGpuWatch.IsBuiltIn(new HardwareInfo(id, name, HardwareKind.Gpu, null, "lhm")));
    }
}
