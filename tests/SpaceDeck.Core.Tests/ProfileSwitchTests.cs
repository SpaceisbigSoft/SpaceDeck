using SpaceDeck.Core.Automation;

namespace SpaceDeck.Core.Tests;

/// <summary>Switching a fan profile in the background, and telling SpaceDeck's own switches from the user's.</summary>
public class ProfileSwitchTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Work_RunsInOrder_OneAtATime()
    {
        var queue = new OneAtATime(Long);
        var order = new List<string>();
        using var go = new ManualResetEventSlim();
        var first = queue.RunAsync(() => { go.Wait(); lock (order) { order.Add("first"); } return 1; }, 0, -1, _ => { });
        var second = queue.RunAsync(() => { lock (order) { order.Add("second"); } return 2; }, 0, -1, _ => { });
        Assert.False(first.IsCompleted); // nobody was made to wait

        go.Set();
        var results = await Task.WhenAll(first, second);
        Assert.Equal([1, 2], results);
        Assert.Equal(["first", "second"], order);
    }

    [Fact]
    public async Task WorkThatHangs_IsAnswered_NothingElseStartsMeanwhile_AndItsResultStillArrives()
    {
        var queue = new OneAtATime(TimeSpan.FromMilliseconds(50));
        using var go = new ManualResetEventSlim();
        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.Equal(0, await queue.RunAsync(() => { go.Wait(); return 1; }, 0, -1, late.SetResult));

        var wasStarted = false;
        Assert.Equal(-1, await queue.RunAsync(() => { wasStarted = true; return 2; }, 0, -1, _ => { }));

        go.Set();
        Assert.Equal(1, await late.Task.WaitAsync(Long));
        for (var i = 0; await queue.RunAsync(() => 3, 0, -1, _ => { }) != 3; i++)
        {
            Assert.True(i < 100);
        }

        Assert.False(wasStarted);
    }

    [Fact]
    public async Task WorkNoLongerWantedWhenItsTurnComes_IsNotStarted_AndBlocksNothing()
    {
        var queue = new OneAtATime(Long);
        using var go = new ManualResetEventSlim();
        var isWanted = true;
        var first = queue.RunAsync(() => { go.Wait(); isWanted = false; return 1; }, 0, -1, _ => { });
        var second = queue.RunAsync(() => 2, 0, -1, _ => { }, () => isWanted);
        var third = queue.RunAsync(() => 3, 0, -1, _ => { }, () => true);
        go.Set();
        var results = await Task.WhenAll(first, second, third);
        Assert.Equal([1, -1, 3], results);
    }

    [Fact]
    public async Task WorkThatThrows_DoesNotBlockTheNext()
    {
        var queue = new OneAtATime(Long);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RunAsync<int>(() => throw new InvalidOperationException(), 0, -1, _ => { }));
        Assert.Equal(2, await queue.RunAsync(() => 2, 0, -1, _ => { }));
    }

    private static LoadedProfile From(string profile)
    {
        var loaded = new LoadedProfile();
        loaded.Took(profile);
        return loaded;
    }

    [Fact]
    public void OwnSwitch_IsNoChoiceOfTheUser_AlsoWhenTheRecordIsReadTooEarly()
    {
        var loaded = From("Quiet");
        loaded.Landed(loaded.Expect("Max"), 0);
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Quiet", "Max", true, 500)); // the menu was opened: not written yet
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("max", "Max", true, 1_000));
        Assert.Equal(LoadedVerdict.UserChoice, loaded.Judge("Quiet", "Max", true, 2_000)); // now it is one
    }

    /// <summary>An administrator prompt answered after minutes: the record can change before SpaceDeck hears that it worked.</summary>
    [Fact]
    public void OwnSwitch_IsExpectedAsLongAsItRuns()
    {
        var loaded = From("Quiet");
        var own = loaded.Expect("Max");
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Max", "Quiet", true, 10 * LoadedProfile.WaitMs));
        loaded.Landed(own, 10 * LoadedProfile.WaitMs);
        Assert.Equal(LoadedVerdict.UserChoice, loaded.Judge("Quiet", "Max", true, (10 * LoadedProfile.WaitMs) + 1));

        // The user's own way back to it is a choice again.
        loaded.Took("Quiet");
        Assert.Equal(LoadedVerdict.UserChoice, loaded.Judge("Max", "Quiet", true, (10 * LoadedProfile.WaitMs) + 2));
    }

    [Fact]
    public void ForgettingOneSwitch_KeepsAnotherToTheSameProfile()
    {
        var loaded = From("Quiet");
        var first = loaded.Expect("Max");
        loaded.Expect("Max");
        loaded.Forget(first);
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Max", "Quiet", true, 0));
    }

    [Fact]
    public void AnotherProfileDuringASwitch_IsTheUsersChoice()
    {
        var loaded = From("Quiet");
        loaded.Expect("Max");
        Assert.Equal(LoadedVerdict.UserChoice, loaded.Judge("Silent", "Max", true, 500));
        Assert.Equal(LoadedVerdict.UserChoice, loaded.Judge("Silent", "Max", true, 600)); // asked again before it was taken
    }

    [Fact]
    public void TwoSwitchesInARow_AreBothOwn()
    {
        var loaded = From("Quiet");
        loaded.Expect("Max");
        loaded.Expect("Silent");
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Max", "Silent", true, 500));
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Max", "Silent", true, 600));
        Assert.Equal(LoadedVerdict.Ignore, loaded.Judge("Silent", "Silent", true, 700));
    }

    [Fact]
    public void ASwitchThatNeverShowsUp_IsGivenUp_WithoutCallingItAChoice()
    {
        var loaded = From("Quiet");
        loaded.Landed(loaded.Expect("Max"), 0);
        Assert.Equal(LoadedVerdict.Adopt, loaded.Judge("Quiet", "Max", true, LoadedProfile.WaitMs));

        loaded.Forget(loaded.Expect("Max")); // it failed
        Assert.Equal(LoadedVerdict.Adopt, loaded.Judge("Quiet", "Quiet", true, 50_001));
    }

    [Fact]
    public void WithoutAWatchedRecord_ANewNameIsTakenOverQuietly()
    {
        var loaded = new LoadedProfile();
        Assert.Equal(LoadedVerdict.Adopt, loaded.Judge("Quiet", "Max", false, 0)); // first look
        loaded.Took("Quiet");
        Assert.Equal(LoadedVerdict.Adopt, loaded.Judge("Max", "Quiet", false, 0));
    }
}
