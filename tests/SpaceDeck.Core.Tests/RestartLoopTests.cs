using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

public class RestartLoopTests
{
    private const long Now = 1_800_000_000_000;
    private static readonly long Minute = (long)TimeSpan.FromMinutes(1).TotalMilliseconds;

    [Fact]
    public void FourEndsInTenMinutes_AreALoop_ThreeAreNot()
    {
        Assert.True(RestartLoop.IsLooping(RestartLoop.Recent([Now - 9 * Minute, Now - 6 * Minute, Now - 3 * Minute, Now], Now)));
        Assert.False(RestartLoop.IsLooping(RestartLoop.Recent([Now - 6 * Minute, Now - 3 * Minute, Now], Now)));
    }

    [Fact]
    public void OldEnds_AndEndsAfterNow_DontCount()
    {
        Assert.Equal([Now - Minute, Now], RestartLoop.Recent([Now + Minute, Now - 11 * Minute, Now, Now - Minute], Now));
    }

    [Fact]
    public void TheList_StaysShort()
    {
        var many = Enumerable.Range(0, 100).Select(i => Now - i * 1000L);
        Assert.Equal(RestartLoop.Limit * 4, RestartLoop.Recent(many, Now).Length);
    }

    [Fact]
    public void Parse_SkipsDamagedLines()
    {
        Assert.Equal([1L, 3L], RestartLoop.Parse(["1", "x", "", " 3 ", "-4"]));
    }

    [Fact]
    public void Message_SaysWhatHappens()
    {
        Assert.Equal(
            "The collector stopped unexpectedly 5 times in 10 minutes. So it doesn't restart without end, it now stays on and tries to read the hardware again every 2 minutes. Restarting the PC may help; the collector's log says what failed.",
            RestartLoop.Message(5, TimeSpan.FromMinutes(2)));
    }
}
