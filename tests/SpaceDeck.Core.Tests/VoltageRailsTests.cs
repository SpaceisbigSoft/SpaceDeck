using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class VoltageRailsTests
{
    [Theory]
    [InlineData("+12V", 12.0)]
    [InlineData("12V", 12.0)]
    [InlineData("+5V", 5.0)]
    [InlineData("+3.3V", 3.3)]
    [InlineData("+3.3V Standby", 3.3)]
    [InlineData("+3.3VSB", 3.3)]
    [InlineData("-12 V", -12.0)]
    [InlineData("3VSB", 3.3)]
    [InlineData("5VSB", 5.0)]
    [InlineData("AVCC", 3.3)]
    [InlineData("AVCC3", 3.3)]
    [InlineData("AVSB", 3.3)]
    [InlineData("VSB", 3.3)]
    [InlineData("3VCC", 3.3)]
    [InlineData("VBAT", 3.0)]
    [InlineData("CMOS Battery", 3.0)]
    public void InferNominal_RecognizesStandardRails(string name, double expected)
    {
        Assert.Equal((double?)expected, VoltageRails.InferNominal(name));
    }

    [Theory]
    [InlineData("Vcore")]
    [InlineData("CPU Core")]
    [InlineData("Voltage #3")]
    [InlineData("VDDSOC")]
    [InlineData("1.35V")]
    [InlineData("DRAM")]
    [InlineData("")]
    [InlineData(null)]
    public void InferNominal_IgnoresNonRails(string? name)
    {
        Assert.Null(VoltageRails.InferNominal(name));
    }

    [Theory]
    [InlineData(12.10f, 12.0, RailStatus.Ok)]
    [InlineData(11.45f, 12.0, RailStatus.Ok)]        // -4.6%, inside ATX ±5%
    [InlineData(11.30f, 12.0, RailStatus.Warning)]   // -5.8%
    [InlineData(10.90f, 12.0, RailStatus.Critical)]  // -9.2%
    [InlineData(5.20f, 5.0, RailStatus.Ok)]          // +4%
    [InlineData(3.45f, 3.3, RailStatus.Ok)]          // +4.5%
    [InlineData(3.10f, 3.3, RailStatus.Warning)]     // -6.1%
    [InlineData(-11.0f, -12.0, RailStatus.Ok)]       // -12V allows ±10%
    [InlineData(11.4f, 12.0, RailStatus.Warning)]    // at the limit counts, as for alerts
    [InlineData(12.6f, 12.0, RailStatus.Warning)]
    [InlineData(4.75f, 5.0, RailStatus.Warning)]
    [InlineData(3.05f, 3.0, RailStatus.Ok)]          // battery
    [InlineData(2.70f, 3.0, RailStatus.Warning)]
    [InlineData(2.40f, 3.0, RailStatus.Critical)]
    public void Evaluate_AppliesTolerances(float value, double nominal, RailStatus expected)
    {
        Assert.Equal(expected, VoltageRails.Evaluate(value, nominal));
    }

    [Fact]
    public void Evaluate_UnknownWithoutValueOrNominal()
    {
        Assert.Equal(RailStatus.Unknown, VoltageRails.Evaluate(null, 12.0));
        Assert.Equal(RailStatus.Unknown, VoltageRails.Evaluate(12.0f, null));
    }

    [Fact]
    public void Summarize_NeedsAReadingFromEveryRailToCallThemGood()
    {
        (RailStatus, string) ok = (RailStatus.Ok, "+12V"), none = (RailStatus.Unknown, "+5V"), bad = (RailStatus.Critical, "+3.3V 3.000 V (-9.1%)");

        Assert.Equal((RailStatus.Ok, "All 2 standard rails are within tolerance."), VoltageRails.Summarize([ok, ok]));
        Assert.Equal((RailStatus.Unknown, "No voltage readings right now."), VoltageRails.Summarize([none, none]));
        Assert.Equal((RailStatus.Unknown, "1 of 2 standard rails are within tolerance; 1 has no reading."), VoltageRails.Summarize([ok, none]));
        Assert.Equal(RailStatus.Unknown, VoltageRails.Summarize([]).Status);

        var (status, text) = VoltageRails.Summarize([ok, none, none, bad]);
        Assert.Equal(RailStatus.Critical, status);
        Assert.StartsWith("1 of 4 rails out of tolerance: +3.3V 3.000 V (-9.1%). 2 have no reading.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Summarize_CountsNoBatteryAmongTheRails_AndNamesALowOne()
    {
        (RailStatus, string) ok = (RailStatus.Ok, "+12V"), good = (RailStatus.Ok, "3.100 V"), low = (RailStatus.Warning, "2.700 V");

        Assert.Equal((RailStatus.Ok, "All 2 standard rails are within tolerance."), VoltageRails.Summarize([ok, ok], [good]));
        Assert.Equal((RailStatus.Warning, "All 2 standard rails are within tolerance. The CMOS battery is low: 2.700 V."), VoltageRails.Summarize([ok, ok], [low]));
        Assert.Equal((RailStatus.Unknown, "No standard rails (+12V, +5V, +3.3V, standby) were recognized on this board."), VoltageRails.Summarize([], [good]));
    }
}
