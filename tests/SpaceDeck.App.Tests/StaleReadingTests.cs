using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>Readings that stop and come back: blank while gone, history and min/max kept.</summary>
public class StaleReadingTests
{
    private static SensorItem Item(SensorKind kind = SensorKind.Temperature, string unit = "°C") =>
        new(new SensorInfo("lhm:/cpu/t", "lhm:/cpu", "CPU Package", kind, unit, "lhm", null), "CPU", HardwareKind.Cpu, new DisplayOptions());

    private static List<(long Time, float Value)> Samples(TimeSeries series)
    {
        var list = new List<(long, float)>();
        series.ForEach((t, v) => list.Add((t, v)));
        return list;
    }

    [Fact]
    public void Blank_ClearsTheValueOnly()
    {
        var item = Item();
        item.Update(95, 30, 96, 1000);
        Assert.Equal(ValueLevel.Critical, item.Level);

        item.Blank();
        item.Blank();

        Assert.Null(item.Value);
        Assert.True(item.IsStale);
        Assert.Equal(ValueLevel.Normal, item.Level);
        Assert.Equal(30, item.Min);
        Assert.Equal(96, item.Max);
        Assert.Equal([(1000L, 95f), (1001L, float.NaN)], Samples(item.History));

        item.Update(50, 30, 96, 9000);
        Assert.Equal(50, item.Value);
        Assert.False(item.IsStale);
        Assert.Equal(3, item.History.Count);
    }

    [Fact]
    public void IsLost_AlsoForASensorGoneBeforeTheAppStarted()
    {
        var never = Item();
        var gone = Item();
        for (var i = 1; i <= 3; i++)
        {
            Assert.False(gone.IsLost);
            never.Update(null, null, null, i * 1000);
            gone.Update(null, 22, 31, i * 1000); // only the collector has seen readings
        }

        Assert.True(gone.IsLost);
        Assert.False(gone.IsStale);
        Assert.False(never.IsLost);
        Assert.Null(gone.History.LastReading());

        gone.History.Backfill([100, 200], [28, null]);
        Assert.Equal((100L, 28f), gone.History.LastReading());

        gone.FindTimes();
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(100).LocalDateTime, gone.LastReading);
        Assert.Equal(ReadingStateKind.NoReading, gone.State.Kind);
        Assert.DoesNotContain("SpaceDeck started", gone.State.Text, StringComparison.Ordinal);

        gone.Update(28, 22, 31, 4000);
        Assert.False(gone.IsLost);
    }

    [Fact]
    public void ContinueFrom_KeepsWhatTheSensorShowed()
    {
        var old = Item();
        old.Update(50, 30, 60, 1000);
        var item = Item();

        item.ContinueFrom(old, keepValue: true);

        Assert.Equal(50, item.Value);
        Assert.Equal(30, item.Min);
        Assert.Equal(60, item.Max);
        Assert.Single(Samples(item.History));

        var later = Item();
        later.ContinueFrom(old, keepValue: false);
        Assert.Null(later.Value);
        Assert.Equal(60, later.Max);
        Assert.Equal(2, later.History.Count); // the reading and a gap
    }

    [Fact]
    public void ContinueFrom_IgnoresAnotherKindOfSensor()
    {
        var old = Item();
        old.Update(50, 30, 60, 1000);
        var item = Item(SensorKind.Load, "%");

        item.ContinueFrom(old, keepValue: true);

        Assert.Null(item.Value);
        Assert.Equal(0, item.History.Count);
    }

    [Fact]
    public void StoppedFanTurnsCriticalWhenItsMaximumArrives()
    {
        var fan = Item(SensorKind.Fan, "RPM");
        fan.Rule = new AlertRule { SensorId = fan.Id, CriticalBelow = 200 };
        fan.Update(0, 0, 0, 1000);
        Assert.Equal(ValueLevel.Normal, fan.Level);

        fan.Update(0, 0, 1200, 2000);

        Assert.Equal(ValueLevel.Critical, fan.Level);
    }

    [Fact]
    public void ReadingsFasterThanTheRing_StillCoverTheHour_WithTheirPeaks()
    {
        var series = new TimeSeries(3600, 58 * 60 * 1000);
        for (var i = 0; i < 4 * 3600; i++) // four a second
        {
            series.Add(1000 + (i * 250L), i == 4000 ? 99 : i == 5000 ? -99 : i % 7);
        }

        var samples = Samples(series);
        Assert.InRange(samples.Count, 2500, 3600);
        Assert.True(series.LastTime - series.FirstTime >= 57 * 60 * 1000);
        Assert.Equal(samples.OrderBy(s => s.Time), samples);
        Assert.Equal((-99f, 99f), series.Range(0));
        var steps = samples.Zip(samples.Skip(1), (a, b) => b.Time - a.Time).ToList();
        Assert.All(steps.TakeLast(1100), s => Assert.Equal(250, s)); // the last minutes stay whole
        Assert.InRange(steps.Max(), 250, 4000); // and the rest is even

        // Once a second: a plain ring, also when a reading comes a little early.
        series = new TimeSeries(3600, 58 * 60 * 1000);
        for (var i = 0; i < 4000; i++)
        {
            series.Add(1000 + (i * 995L), i);
        }

        Assert.Equal((3600, 400f), (series.Count, Samples(series)[0].Value));
    }

    [Fact]
    public void Backfill_KeepsSamplesOlderAndNewerThanTheCollectors()
    {
        var series = new TimeSeries(10);
        series.Add(1000, 1);
        series.AddGap();
        series.Add(5000, 5);
        series.Add(7000, 7);

        series.Backfill([4000, 5000, 6000], [40, 50, 60]);

        Assert.Equal([(1000L, 1f), (1001L, float.NaN), (4000L, 40f), (5000L, 50f), (6000L, 60f), (7000L, 7f)], Samples(series));
    }
}
