using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>Words that said too little, or two things for one.</summary>
public class WordsTests
{
    [Theory]
    [InlineData("Pump Fan", SensorKind.Fan, HardwareKind.SuperIo, "Board pump")]
    [InlineData("Pump", SensorKind.Fan, HardwareKind.Cooler, "Cooler pump")]
    [InlineData("CPU Package", SensorKind.Temperature, HardwareKind.Cpu, "CPU package")]
    [InlineData("CPU Package", SensorKind.Power, HardwareKind.Cpu, "CPU power")]
    [InlineData("Package", SensorKind.Power, HardwareKind.Cpu, "CPU power")] // AMD
    [InlineData("Package", SensorKind.Temperature, HardwareKind.Cpu, "Package")]
    [InlineData("GPU Core", SensorKind.Load, HardwareKind.Gpu, "GPU load")]
    [InlineData("GPU Package", SensorKind.Power, HardwareKind.Gpu, "GPU power")]
    [InlineData("GPU Power", SensorKind.Load, HardwareKind.Gpu, "GPU power load")] // NVIDIA: in percent, beside the watts
    [InlineData("Composite Temperature", SensorKind.Temperature, HardwareKind.Storage, "Composite Temperature")] // the drive stands above it
    [InlineData("System Fan #1", SensorKind.Fan, HardwareKind.SuperIo, "System Fan #1")]
    public void AListName_IsSpelledLikeTheTiles(string original, SensorKind kind, HardwareKind hardware, string expected) =>
        Assert.Equal(expected, StatusNames.InList(original, kind, hardware));

    /// <summary>Rows are saved by the classic name: a new word for the board's pump must not lose what the user chose.</summary>
    [Fact]
    public void TheBoardsPump_KeepsItsOldNameInTheClassicLook()
    {
        Assert.Equal(("Board pump", "Motherboard pump"), (StatusNames.Pump(HardwareKind.SuperIo), StatusNames.ClassicPump(HardwareKind.SuperIo)));
        Assert.Equal(("Cooler pump", "Cooler pump"), (StatusNames.Pump(HardwareKind.Cooler), StatusNames.ClassicPump(HardwareKind.Cooler)));
        Assert.Null(StatusNames.ClassicPump(HardwareKind.Gpu));
    }

    [Theory]
    [InlineData("warns below 11.4 or above 12.6", "V", "warns below 11.4 or above 12.6 V")]
    [InlineData("warns at 85, critical from 95", "°C", "warns at 85, critical from 95 °C")]
    [InlineData("warns at 80 %", "GB", "warns at 80 %")]
    [InlineData("warns at 20.0 MB/s", "", "warns at 20.0 MB/s")]
    [InlineData("if it stops", "RPM", "warns if it stops")]
    [InlineData("if it stops (200 or less)", "RPM", "warns if it stops (200 RPM or less)")]
    [InlineData("no limit set", "°C", "no limit set")]
    [InlineData("", "°C", "")]
    public void ALimitInItsColumn_IsAWholeSentenceWithItsUnit(string limit, string unit, string expected) =>
        Assert.Equal(expected, SensorWords.LimitInFull(limit, unit));

    [Fact]
    public void TheUnitOfAKind()
    {
        Assert.Equal(["°F", "V", "RPM", "", ""], new[] { SensorKind.Temperature, SensorKind.Voltage, SensorKind.Fan, SensorKind.Throughput, SensorKind.Timing }
            .Select(k => UnitFormatter.UnitOf(k, TemperatureUnit.Fahrenheit)));
    }

    [Theory]
    [InlineData(156, 0, "Sensors shown: 156")]
    [InlineData(157, 1, "Sensors shown: 156, and 1 calculated")]
    public void TheCount_SaysTheNumberOfTheStatusLine(int shown, int calculated, string expected) => Assert.Equal(expected, SensorWords.Shown(shown, calculated));

    [Fact]
    public void SwitchingByHand_SaysThatItPausesTheRules()
    {
        Assert.Null(PauseWords.BeforeSwitching(new AutomationSettings()));
        Assert.Equal("Automatic switching is on. Switching here pauses its rules for 60 minutes.", PauseWords.BeforeSwitching(new AutomationSettings { Enabled = true }));
        Assert.EndsWith("for 1 minute.", PauseWords.BeforeSwitching(new AutomationSettings { Enabled = true, HoldMinutes = 1 }), StringComparison.Ordinal);
        var settings = new AutomationSettings { Enabled = true, HoldMinutes = 0 };
        settings.Alerts.CriticalProfile = "Loud";
        Assert.Equal("Automatic switching is on. Switching here pauses its rules until you press Resume on the Automatic switching tab. An alert can still switch.",
            PauseWords.BeforeSwitching(settings));
    }

    /// <summary>What stands below the alerts moves by nothing: scrolled along, or the alerts keep their room.</summary>
    [Theory]
    [InlineData(0, 40, 120, 80, 0)] // a warning comes
    [InlineData(80, 120, 40, 0, 0)] // and goes
    [InlineData(300, 120, 40, 220, 0)]
    [InlineData(0, 120, 40, 0, 120)] // no way up: its room stays
    [InlineData(30, 120, 40, 0, 90)]
    [InlineData(0, 120, 80, 0, 120)] // while room is kept, the next row takes of it
    [InlineData(0, 120, 160, 40, 0)]
    public void APage_KeepsWhatOneTypesInPlace(double offset, double taken, double needed, double expectedOffset, double room)
    {
        var next = SteadyScroll.After(offset, taken, needed);
        Assert.Equal(new SteadyScroll(expectedOffset, room), next);
        Assert.Equal(taken - offset, Math.Max(next.Room, needed) - next.Offset);
    }

    [Fact]
    public void ASourceIsCalledByWhatItReads()
    {
        Assert.Equal("Graphics card", SourceWords.Title("gpu"));
        Assert.Equal("Sensor source “new”", SourceWords.Title("new"));
    }

    /// <summary>A display under "CPU and GPU" shows both: another reading of the card changes the picture.</summary>
    [Fact]
    public void ADisplayForTwoChips_ShowsBoth()
    {
        var chips = ArtDesigns.All.Where(d => PumpDisplayUses.Of(d.Id) is PumpDisplayUses.Pair or PumpDisplayUses.Cooling or PumpDisplayUses.Single);
        Assert.Equal(ArtDesigns.All.Where(d => PumpDisplayUses.Of(d.Id) == PumpDisplayUses.Single).Select(d => d.Id), chips.Where(d => !ShowsBoth(d)).Select(d => d.Id));

        // The main reading of the example is the processor's, so a design with one temperature shows nothing of the card.
        static bool ShowsBoth(IArtDesign design) => Draw(design, ArtModel.Example) != Draw(design, ArtModel.Example with { Readings = Card(ArtModel.Example.Readings), GpuLoad = new("12", "%", 0.12) });
    }

    private static string Draw(IArtDesign design, ArtModel model) => SvgArtCanvas.Draw(design, model);

    private static PumpDisplayModel Card(PumpDisplayModel readings) => readings with
    {
        Others = [.. readings.Others.Select(o => o.Part == PumpDisplayPart.Gpu ? o with { Number = "61", Fraction = 0.61 } : o)],
    };

    [Fact]
    public void AnOldRyzensTwoTemperatures_HaveTwoNames() =>
        Assert.Equal(["CPU temperature", "CPU temperature", "CPU control temperature"],
            new[] { "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)" }.Select(n => StatusNames.For(n, SensorKind.Temperature, HardwareKind.Cpu, "")));
}
