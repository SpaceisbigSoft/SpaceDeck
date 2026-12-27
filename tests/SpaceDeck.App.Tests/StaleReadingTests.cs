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

    /// <summary>The classic look's mark went on and off with every reading at a limit.</summary>
    [Fact]
    public void AReadingAtItsLimit_KeepsItsLevel_AlsoByATilesOwnLimit()
    {
        var item = new SensorItem(new SensorInfo("cpu", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null), "CPU", HardwareKind.Cpu, new DisplayOptions());
        using var tile = new TileReading(item, new Core.Dashboards.TileSpec { Warning = 70 }, new DisplayOptions());
        Assert.Equal([(false, true), (true, true), (true, true), (false, true), (false, false), (false, false)], new[] { 79f, 80, 79, 78, 68, 69 }.Select(Read));
        Read(80);
        item.Rule = new Core.Alerts.AlertRule { WarningAbove = 81 }; // another limit starts over
        Assert.Equal(ValueLevel.Normal, item.Level);
        Read(81);
        item.Blank();
        Assert.Equal((false, false), Read(69));

        (bool Sensor, bool Tile) Read(float value)
        {
            item.Update(value, 20, 90, 1000);
            return (item.Level == ValueLevel.Warning, tile.Level == ValueLevel.Warning);
        }
    }

    /// <summary>The value stays the same, so nothing but the time says that the mark is over.</summary>
    [Fact]
    public void ATouchOfALimit_IsToldToEnd_AlsoForATilesOwnLimit()
    {
        var item = new SensorItem(new SensorInfo("cpu", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null), "CPU", HardwareKind.Cpu, new DisplayOptions());
        using var tile = new TileReading(item, new Core.Dashboards.TileSpec { Critical = 80 }, new DisplayOptions());
        item.Update(80, 20, 90, 1000);
        var told = new List<string>();
        item.PropertyChanged += (_, e) => told.Add("sensor " + e.PropertyName);
        tile.PropertyChanged += (_, e) => told.Add("tile " + e.PropertyName);
        for (var i = 2; i <= 10; i++)
        {
            item.Update(79, 20, 90, i * 1000);
            Assert.Equal((ValueLevel.Warning, ValueLevel.Critical), (item.Level, tile.Level));
        }

        told.Clear();
        item.Update(79, 20, 90, 11_000);
        Assert.Equal((ValueLevel.Normal, ValueLevel.Normal), (item.Level, tile.Level));
        Assert.Contains("sensor Level", told);
        Assert.Contains("tile Level", told);
        Assert.Contains("tile Brush", told);
    }

    [Fact]
    public void ARepeatedValue_StaysOnScreen_ButIsNoReading()
    {
        var item = Item();
        item.Update(95, 30, 96, 1000);
        for (var i = 2; i <= 8; i++)
        {
            item.Update(95, 30, 96, i * 1000, isRepeated: true);
            Assert.Equal((95f, null, ValueLevel.Critical), (item.Value, item.ValueNow, item.Level));
            Assert.False(item.IsStale);
        }

        Assert.Single(Samples(item.History));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1000).LocalDateTime, item.LastReading);

        item.Update(50, 30, 96, 9000);
        Assert.Equal((50f, 50f), (item.Value, item.ValueNow));
        Assert.Equal(2, item.History.Count);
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

    /// <summary>A transfer rate around 1 MB/s keeps its unit wherever the reading stands.</summary>
    [Fact]
    public void ARate_KeepsItsUnit() => WpfApp.Run(() => // for the numbers of en-US
    {
        var item = Item(SensorKind.Throughput, "B/s");
        var texts = new[] { 1_048_576f, 1_047_000, 1_060_000, 700_000 }.Select((value, i) =>
        {
            item.Update(value, 0, 1_060_000, (i + 1) * 1000);
            return item.DisplayValue;
        }).ToArray();
        Assert.Equal(["1.0 MB/s", "1.0 MB/s", "1.0 MB/s", "683.6 KB/s"], texts);
    });
}
