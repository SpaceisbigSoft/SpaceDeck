using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class FanMisreadsTests
{
    [Fact]
    public void WithoutMisreads_ThereIsNoLine()
    {
        Assert.Null(FanMisreads.Describe([], 3600));
        Assert.Null(FanMisreads.Describe([("Fan", 3)], 0));
    }

    [Fact]
    public void AFew_AreOnlyCounted()
    {
        Assert.Equal("Odd fan speed readings left out in the last hour: System Fan #5 88, CPU Fan 1.",
            FanMisreads.Describe([("CPU Fan", 1), ("System Fan #5", 88)], 3600));
    }

    [Fact]
    public void OneInTen_IsASignalThatComesAndGoes()
    {
        var line = FanMisreads.Describe([("Pump", 360), ("CPU Fan", 1)], 3600);
        Assert.Contains("The signal of Pump comes and goes", line, StringComparison.Ordinal);
        Assert.DoesNotContain("CPU Fan comes", line, StringComparison.Ordinal);
        Assert.True(FanMisreads.IsProblem(line));
        Assert.False(FanMisreads.IsProblem(FanMisreads.Describe([("CPU Fan", 1)], 3600)));
    }

    [Fact]
    public void ManyFans_AreCounted()
    {
        Assert.EndsWith("a 1, b 1, c 1, d 1, 2 more.", FanMisreads.Describe([.. "abcdef".Select(c => (c.ToString(), 1))], 3600), StringComparison.Ordinal);
    }
}
