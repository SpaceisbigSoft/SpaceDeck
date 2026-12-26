using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>"Everything is set up" only when the processor and the motherboard are really read.</summary>
public sealed class SetupReadingsTests
{
    [Fact]
    public void ASourceThatFailed_IsNamedInTheSummary()
    {
        SourceStatusEntry cooler = new("lianli", SourceStatus.Error, "The cooler stopped answering 5 minutes ago."), history = new("history", SourceStatus.Error, "x");
        Assert.Null(SourceWords.Summary(null, [new("lhm", SourceStatus.Ok, null), new("lianli", SourceStatus.DeviceNotFound, "Not connected")]));
        Assert.Equal("SpaceDeck works, but it gets no readings from the cooler. See the marked line below.", SourceWords.Summary(null, [cooler]));
        Assert.Equal("SpaceDeck works, but it gets no readings from the cooler and isn't saving history to disk. See the marked lines below.",
            SourceWords.Summary(null, [cooler, history]));

        var board = new SetupReadings(true, false, HasBattery: false, DriverMissing: false).Summary(false);
        Assert.Equal(board, SourceWords.Summary(board, []));
        Assert.Equal(board + " It also gets no readings from the cooler. See the marked lines below.", SourceWords.Summary(board, [cooler]));
    }

    [Fact]
    public void WithBoth_NothingIsMissing()
    {
        var all = new SetupReadings(CpuTemperature: true, BoardChip: true, HasBattery: false, DriverMissing: false);
        Assert.Null(all.Summary(hasOtherWarnings: true));
        Assert.All(all.Lines(canRestart: true), l => Assert.Equal((SetupLevel.Ok, false), (l.Level, l.CanRestart)));
    }

    [Fact]
    public void WhatIsMissing_IsNamed_AndRestartingIsOffered()
    {
        var none = new SetupReadings(false, false, HasBattery: false, DriverMissing: false);
        Assert.Equal("SpaceDeck works, but it can't read the processor's temperature or the motherboard's fans and voltages.", none.Summary(false));
        Assert.All(none.Lines(canRestart: true), l => Assert.Equal((SetupLevel.Warning, true), (l.Level, l.CanRestart)));
        Assert.Equal("SpaceDeck works, but it can't read the processor's temperature. A few other things could be better too.",
            (none with { BoardChip = true }).Summary(true));
        Assert.Equal("SpaceDeck works, but it can't read the motherboard's fans and voltages.", (none with { CpuTemperature = true }).Summary(false));
    }

    [Fact]
    public void WithoutTheButton_NobodyIsToldToRestartTheSensors() =>
        Assert.All(new SetupReadings(false, false, HasBattery: false, DriverMissing: false).Lines(canRestart: false),
            l => Assert.True(!l.CanRestart && !l.Detail.Contains("Restart", StringComparison.Ordinal)));

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(double.NaN, false, false)]
    [InlineData(double.PositiveInfinity, false, false)]
    [InlineData(0.0, true, false)] // a fan that stands still
    [InlineData(45.0, true, true)]
    public void OnlyARealNumber_CountsAsRead(double? value, bool isRead, bool isProcessorTemperature) =>
        Assert.Equal((isRead, isProcessorTemperature), (RealReading.Is(value), RealReading.IsProcessorTemperature(value)));

    [Fact]
    public void ALaptopWithoutAChip_HasANote_NotAWarning()
    {
        var laptop = new SetupReadings(true, false, HasBattery: true, DriverMissing: false);
        Assert.Equal((SetupLevel.Note, false), (laptop.Lines(canRestart: true)[1].Level, laptop.Lines(canRestart: true)[1].CanRestart));
        Assert.EndsWith("That is normal for a laptop.", laptop.Summary(false), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutTheDriver_TheLinesPointToIt()
    {
        var lines = new SetupReadings(false, false, HasBattery: false, DriverMissing: true).Lines(canRestart: true);
        Assert.All(lines, l => Assert.True(l.Detail.Contains("PawnIO", StringComparison.Ordinal) && !l.CanRestart));
    }

    [Theory]
    [InlineData("2.0.1.0", true)]
    [InlineData("2.1.0.0", false)]
    [InlineData("2.2.0", false)]
    [InlineData(null, false)]
    [InlineData("?", false)]
    public void PawnIoBefore21_IsOutdated(string? version, bool expected) => Assert.Equal(expected, PawnIoVersions.IsOutdated(version));
}
