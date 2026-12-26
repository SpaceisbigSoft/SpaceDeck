using SpaceDeck.Core.History;

namespace SpaceDeck.Core.Tests;

public sealed class HistoryLaneTests
{
    private static LanePlace Symbol(double left) => new(left, 22, CanMove: true);

    [Fact]
    public void SymbolsCloseTogether_StandSideBySide()
    {
        Assert.Equal([0, 22, 44, 300], LanePlaces.Apart([Symbol(0), Symbol(0), Symbol(10), Symbol(300)], 600));
        Assert.Equal([578, 556], LanePlaces.Apart([Symbol(578), Symbol(577)], 600));
        Assert.Empty(LanePlaces.Apart([], 600));
    }

    [Fact]
    public void Words_KeepTheirPlace_AndSymbolsMoveBesideThem()
    {
        Assert.Equal([100, 200], LanePlaces.Apart([new(100, 100, false), Symbol(190)], 600));
        Assert.Equal([0, 78, 78], LanePlaces.Apart([new(0, 78, false), Symbol(80), Symbol(90)], 100)); // no room: not on the words
        Assert.Equal([78, 100], LanePlaces.Apart([Symbol(90), new(100, 100, false)], 600));
    }

    [Fact]
    public void MoreThanFit_StayInTheLane() =>
        Assert.All(LanePlaces.Apart([.. Enumerable.Range(0, 50).Select(i => Symbol(i * 2))], 100), left => Assert.InRange(left, 0, 78));

    [Fact]
    public void ProfileSwitches_AreMarks_InAShortRangeOnly()
    {
        string[] lines = [ProfileSwitches.Line(1000, "Quiet"), "nonsense", "x\tName", "5000\t", ProfileSwitches.Line(5000, "Smooth\r\nRamps"), ProfileSwitches.Line(9000, "Later")];
        Assert.Equal(
            [new HistoryMark(HistoryMarkKind.FanProfile, 1000, null, "Fan profile “Quiet”"), new HistoryMark(HistoryMarkKind.FanProfile, 5000, null, "Fan profile “Smooth Ramps”")],
            ProfileSwitches.Marks(lines, 1000, 6000));
        Assert.Empty(ProfileSwitches.Marks(lines, 0, ProfileSwitches.LongestRangeMs + 1));
    }
}
