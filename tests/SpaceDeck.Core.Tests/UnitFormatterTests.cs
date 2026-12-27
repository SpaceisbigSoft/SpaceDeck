using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class UnitFormatterTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(SensorKind.Voltage, 1.2126f, "1.213 V")]
    [InlineData(SensorKind.Temperature, 45.04f, "45.0 °C")]
    [InlineData(SensorKind.Fan, 1250f, "1,250 RPM")]
    [InlineData(SensorKind.Load, 37.26f, "37.3 %")]
    [InlineData(SensorKind.Control, 60f, "60.0 %")]
    [InlineData(SensorKind.Clock, 4875.4f, "4,875 MHz")]
    [InlineData(SensorKind.Power, 125.33f, "125.3 W")]
    [InlineData(SensorKind.Current, 1.5f, "1.50 A")]
    [InlineData(SensorKind.Flow, 98.76f, "98.8 L/h")]
    public void Format_UsesKindPrecisionAndUnit(SensorKind kind, float value, string expected)
    {
        Assert.Equal(expected, UnitFormatter.Format(kind, value, culture: Inv));
    }

    /// <summary>A laptop's time left, a power supply's running time: LibreHardwareMonitor gives seconds.</summary>
    [Theory]
    [InlineData(0f, "0 s")]
    [InlineData(45f, "45 s")]
    [InlineData(59.7f, "1 min")]
    [InlineData(1990f, "33 min")]
    [InlineData(3599f, "59 min")]
    [InlineData(3600f, "1 h 0 min")]
    [InlineData(6840f, "1 h 54 min")]
    [InlineData(86399f, "23 h 59 min")]
    [InlineData(273600f, "3 d 4 h")]
    [InlineData(-1990f, "-33 min")]
    [InlineData(null, "—")]
    public void ATime_IsInHoursAndMinutes(float? seconds, string expected)
    {
        string Plain(string text) => text.Replace('\u00A0', ' ');
        var text = UnitFormatter.Format(SensorKind.TimeSpan, seconds, culture: Inv);
        Assert.Equal(expected, Plain(text));
        Assert.Equal(text, UnitFormatter.Format(SensorKind.TimeSpan, seconds, 1, culture: Inv)); // a tile's decimals mean nothing here
        Assert.True(text.Count(c => c == ' ') <= 1); // what is before it is the number
        Assert.Equal(text, SensorWords.WithoutUnit(SensorKind.TimeSpan, text)); // "1 h 54" alone could be anything
        Assert.Equal("s", UnitFormatter.UnitOf(SensorKind.TimeSpan)); // limits are typed in seconds
    }

    [Fact]
    public void ATimesLimit_IsWrittenLikeTheTime()
    {
        var facts = new SpaceDeck.Core.Readings.ReadingFacts("t", SensorKind.TimeSpan, HardwareKind.Battery, "Remaining Time (Estimated)", "Battery")
        {
            Rule = new SpaceDeck.Core.Alerts.AlertRule { WarningBelow = 600 }, IsRuleArmed = true, Maximum = 7200,
        };
        var scale = SpaceDeck.Core.Readings.ReadingScale.Of(facts, culture: Inv);
        Assert.Equal(("warns below 10 min", "0", "2\u00A0h\u00A00 min"), (scale.LimitText, scale.MinimumText, scale.MaximumText));
    }

    [Fact]
    public void Format_ConvertsToFahrenheit()
    {
        Assert.Equal("212.0 °F", UnitFormatter.Format(SensorKind.Temperature, 100f, TemperatureUnit.Fahrenheit, Inv));
    }

    [Theory]
    [InlineData(500f, "500 B/s")]
    [InlineData(2048f, "2.0 KB/s")]
    [InlineData(5_242_880f, "5.0 MB/s")]
    public void Format_ScalesThroughput(float value, string expected)
    {
        Assert.Equal(expected, UnitFormatter.Format(SensorKind.Throughput, value, culture: Inv));
    }

    [Fact]
    public void Format_ShowsDashForMissingValues()
    {
        Assert.Equal(UnitFormatter.Missing, UnitFormatter.Format(SensorKind.Voltage, null, culture: Inv));
        Assert.Equal(UnitFormatter.Missing, UnitFormatter.Format(SensorKind.Voltage, float.NaN, culture: Inv));
    }

    [Fact]
    public void Units_CoverEveryKind()
    {
        foreach (var kind in Enum.GetValues<SensorKind>())
        {
            Assert.NotNull(Units.For(kind));
        }

        Assert.Equal("RPM", Units.For(SensorKind.Fan));
        Assert.Equal("°C", Units.For(SensorKind.Temperature));
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 45.26f, 0, "45 °C")]
    [InlineData(SensorKind.Voltage, 12.288f, 2, "12.29 V")]
    [InlineData(SensorKind.Fan, 1250f, 1, "1,250.0 RPM")]
    public void Format_WithDecimals_UsesFixedPrecision(SensorKind kind, float value, int decimals, string expected)
    {
        Assert.Equal(expected, UnitFormatter.Format(kind, value, decimals, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Format_WithNullDecimals_MatchesDefault()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(
            UnitFormatter.Format(SensorKind.Temperature, 45.26f, TemperatureUnit.Fahrenheit, culture),
            UnitFormatter.Format(SensorKind.Temperature, 45.26f, null, TemperatureUnit.Fahrenheit, culture));
    }

    /// <summary>Windows lets the user type a plain space there; the first plain space is where the unit begins.</summary>
    [Fact]
    public void APlainSpaceBetweenThousands_IsNotTheUnits()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberGroupSeparator = " ";
        Assert.Equal("1\u00A0250 RPM", UnitFormatter.Format(SensorKind.Fan, 1250, culture: culture));
        Assert.Equal("1\u00A0250.0 W", UnitFormatter.Format(SensorKind.Power, 1250, 1, culture: culture));
        Assert.Equal("1\u00A0250", SensorWords.WithoutUnit(SensorKind.Fan, UnitFormatter.Format(SensorKind.Fan, 1250, culture: culture)));
        Assert.Equal("1\u00A0250.0 of 2\u00A0000 GB", ReadingText.Memory(SensorKind.Data, 1250, 2000, culture));
    }

    /// <summary>A rate around 1 MB/s keeps its unit; one that is clearly lower gets the smaller one.</summary>
    [Fact]
    public void ALiveRate_KeepsItsUnit_AroundTheNextOne()
    {
        const float MB = 1024 * 1024;
        int? unit = null;
        string Show(float value)
        {
            unit = UnitFormatter.RateUnitOf(value, unit);
            return UnitFormatter.Rate(value, unit.Value, Inv);
        }

        Assert.Equal("1023.0 KB/s", Show(1023 * 1024));
        Assert.Equal(["1.0 MB/s", "1.0 MB/s", "1.0 MB/s", "0.8 MB/s"], new[] { MB, 1023 * 1024, 1.01f * MB, 0.76f * MB }.Select(Show));
        Assert.Equal("716.8 KB/s", Show(0.7f * MB));
        Assert.Equal("1023.0 KB/s", Show(1023 * 1024)); // and up only at the whole unit
        Assert.Equal("5.0 MB/s", Show(5 * MB));
        Assert.Equal("500 B/s", Show(500)); // more than one unit down: at once
        Assert.Equal("0 B/s", Show(0));
        Assert.Equal("2.0 GB/s", Show(2 * 1024 * MB));
    }
}
