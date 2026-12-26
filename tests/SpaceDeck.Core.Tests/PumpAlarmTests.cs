using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

/// <summary>The pump alarm after a cooler restart, for a pump that stays slow: no good reading in between.</summary>
public class PumpAlarmTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(0)]
    [InlineData(940)]
    [InlineData(999)]
    public void APumpThatStaysSlow_IsAnAlarmAtItsSecondReading(float rpm)
    {
        var watch = new PumpWatch(S(0));
        watch.Add(S(1), rpm);
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm); // one could be a misread
        watch.Add(S(2), rpm);
        Assert.Equal((CoolerPumpAlarm.Slow, rpm), (watch.Alarm, watch.LowestRpm));
    }

    [Fact]
    public void ANormalPump_OrOneMisread_IsNoAlarm()
    {
        var watch = new PumpWatch(S(0));
        for (var i = 1; i <= 60; i++)
        {
            watch.Add(S(i), i == 30 ? 0 : 1000 + i);
        }

        Assert.Equal((CoolerPumpAlarm.None, 0f), (watch.Alarm, watch.LowestRpm));
    }
}
