using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

public class SensorItemTests
{
    private static SensorItem Pump()
    {
        var pump = new SensorItem(new SensorInfo("pump", "board", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null), "Board", HardwareKind.SuperIo, new DisplayOptions())
        {
            Rule = new AlertRule { SensorId = "pump", CriticalBelow = 200 },
        };
        pump.Update(0, 0, 0, 1_000);
        return pump;
    }

    [Theory]
    [InlineData(true, "+0.8 %")]
    [InlineData(false, "+0.8%")] // the classic look stays as it was
    public void ADeviation_IsWrittenAsOtherPercentages(bool newLook, string expected) => WpfApp.Run(newLook, () =>
    {
        var rail = new SensorItem(new SensorInfo("rail", "board", "+12V", SensorKind.Voltage, "V", "lhm", 12), "Board", HardwareKind.SuperIo, new DisplayOptions());
        rail.Update(12.096f, 12, 12.2f, 1_000);
        Assert.Equal(expected, rail.DeviationText);
    });

    [Fact]
    public void ASpaceBetweenThousands_IsPartOfTheNumber() => WpfApp.Run(() =>
    {
        var culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.NumberGroupSeparator = " ";
        System.Globalization.CultureInfo.CurrentCulture = culture; // WpfApp.Run sets it back
        var pump = Pump();
        pump.Update(1250, 0, 1250, 2_000);
        Assert.Equal(("1\u00A0250", "RPM"), (pump.DisplayNumber, pump.DisplayUnit));
    });

    [Fact]
    public void AnotherModelWithTheOldId_StartsAfresh()
    {
        SensorItem Card(string name) => new(new SensorInfo("lhm:/gpu-nvidia/0/temperature/0", "lhm:/gpu-nvidia/0", "GPU Core", SensorKind.Temperature, "°C", "lhm", null), name, HardwareKind.Gpu, new DisplayOptions());
        var old = Card("NVIDIA GeForce RTX 3060 Ti");
        old.Update(70, 30, 80, 1_000);

        var same = Card("NVIDIA GeForce RTX 3060 Ti");
        same.ContinueFrom(old, keepValue: true);
        Assert.Equal((70f, 1), (same.Value, same.History.Count));

        var other = Card("NVIDIA GeForce RTX 5070");
        other.ContinueFrom(old, keepValue: true);
        Assert.Equal((null, null, 0), (other.Value, other.Max, other.History.Count));
    }

    [Fact]
    public void AnEmptyHeader_IsNotArmed()
    {
        var pump = Pump();
        Assert.False(pump.IsRuleArmed);
        Assert.Equal(ValueLevel.Normal, pump.Level);
    }

    [Fact]
    public void APumpThatSpunBefore_IsArmedAtZero()
    {
        var pump = Pump();
        pump.RememberedRpm = 2800;
        Assert.True(pump.IsRuleArmed);
        Assert.Equal(ValueLevel.Critical, pump.Level);
    }

    [Fact]
    public void AFanRememberedBelowItsLimit_StaysUnarmed()
    {
        var pump = Pump();
        pump.RememberedRpm = 150;
        Assert.False(pump.IsRuleArmed);
    }

    [Theory]
    [InlineData("CCD1 (Tdie)", "AMD Ryzen 9 7950X", 95f, ValueLevel.Normal)] // works there on purpose
    [InlineData("CCD1 (Tdie)", "AMD Ryzen 7 7800X3D", 89f, ValueLevel.Warning)]
    [InlineData("Package", "AMD Ryzen 9 7950X", 111f, ValueLevel.Normal)] // a wrong value
    [InlineData("P-Core #1", "Intel Core i9-14900K", 91f, ValueLevel.Critical)]
    public void PartsOfARyzen_AreColouredByItsLimits(string name, string processor, float value, ValueLevel expected)
    {
        var item = new SensorItem(new SensorInfo("t", "cpu", name, SensorKind.Temperature, "°C", "lhm", null), processor, HardwareKind.Cpu, new DisplayOptions());
        item.Update(value, value, value, 1000);
        Assert.Equal((expected, expected), (item.Level, item.LevelRule()(value)));
    }
}
