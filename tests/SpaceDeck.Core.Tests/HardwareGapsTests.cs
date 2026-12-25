using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class HardwareGapsTests
{
    private static readonly HardwareFound Everything = new(CpuTemperature: true, DriverStopped: false, BoardChip: true, EmbeddedController: false,
        MemoryModules: 4, MemoryModulesBefore: 4);

    [Fact]
    public void NothingMissing_SaysNothing()
    {
        Assert.Null(HardwareGaps.Describe(Everything));
        Assert.Null(HardwareGaps.Describe(Everything with { MemoryModulesBefore = 0 }));
    }

    [Fact]
    public void AMissingProcessorTemperature_NamesADriverThatDoesntRun()
    {
        Assert.Contains("can't read it on this processor", HardwareGaps.Describe(Everything with { CpuTemperature = false }), StringComparison.Ordinal);
        Assert.Contains("PawnIO driver is installed but isn't running", HardwareGaps.Describe(Everything with { CpuTemperature = false, DriverStopped = true }), StringComparison.Ordinal);
        Assert.Null(HardwareGaps.Describe(Everything with { DriverStopped = true })); // Windows starts it on demand
    }

    [Fact]
    public void AMissingBoardChip_IsSaid_AlsoBesideAnEmbeddedController()
    {
        Assert.StartsWith("The motherboard's fans", HardwareGaps.Describe(Everything with { BoardChip = false }), StringComparison.Ordinal);
        Assert.StartsWith("Some of the motherboard's fans", HardwareGaps.Describe(Everything with { BoardChip = false, EmbeddedController = true }), StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryModulesThatWereThereBefore_AreMissed()
    {
        Assert.StartsWith("The temperature of a memory module is missing", HardwareGaps.Describe(Everything with { MemoryModules = 3 }), StringComparison.Ordinal);
        Assert.StartsWith("The temperature of 4 memory modules is missing", HardwareGaps.Describe(Everything with { MemoryModules = 0 }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2.0.1", true)]
    [InlineData("2.1", false)]
    [InlineData("2.1.0", false)]
    [InlineData("2.2.0.0", false)]
    public void AnOutdatedDriver_IsNamed(string version, bool outdated) =>
        Assert.Equal(outdated, HardwareGaps.DescribeDriver(Version.Parse(version)) is not null);

    [Fact]
    public void AnUnknownDriverVersion_IsNotOutdated() => Assert.Null(HardwareGaps.DescribeDriver(null));

    [Fact]
    public void AClockSetBack_IsNoticedOnce_NotOneSetForwardOrASleep()
    {
        var watch = new ClockStepWatch();
        var at = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        bool Look(double utcSeconds, double running) => watch.WentBack(at.AddSeconds(utcSeconds), TimeSpan.FromSeconds(running));

        Assert.False(Look(0, 0));
        Assert.False(Look(1, 1));
        Assert.False(Look(3600, 2)); // set forward
        Assert.False(Look(3600, 3)); // a second behind: a correction by Windows' time service
        Assert.False(Look(10_000, 6403)); // asleep: both went on
        Assert.True(Look(6400, 6404)); // set back an hour
        Assert.False(Look(6401, 6405));
    }
}
