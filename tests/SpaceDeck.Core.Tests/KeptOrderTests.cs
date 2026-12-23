using SpaceDeck.Core.Customization;

namespace SpaceDeck.Core.Tests;

public sealed class KeptOrderTests
{
    /// <summary>Lists as letters; the ones in <paramref name="missing"/> aren't present.</summary>
    private static string Merge(string saved, string chosen, string missing, bool first = false)
    {
        string[] savedIds = [.. saved.Select(c => c.ToString())];
        string[] chosenIds = [.. chosen.Select(c => c.ToString())];
        bool Present(string id) => !missing.Contains(id, StringComparison.Ordinal);
        return string.Concat(first ? KeptOrder.MergeKeptFirst(savedIds, chosenIds, Present) : KeptOrder.MergeKept(savedIds, chosenIds, Present));
    }

    [Theory]
    [InlineData("ABC", "BC", "A", "ABC")] // nothing changed: the missing one keeps its place
    [InlineData("ABC", "AC", "B", "ABC")]
    [InlineData("ABC", "BCD", "A", "ABCD")] // one added
    [InlineData("ABC", "C", "A", "AC")] // B removed
    [InlineData("ABC", "CA", "B", "CBA")] // reordered around the missing one
    [InlineData("ABC", "CA", "", "CA")]
    [InlineData("ABC", "", "B", "B")]
    [InlineData("", "AB", "", "AB")]
    [InlineData("AAB", "B", "A", "AB")] // a repeated id counts once
    public void MergeKept_KeepsMissingIdsInPlace(string saved, string chosen, string missing, string expected) =>
        Assert.Equal(expected, Merge(saved, chosen, missing));

    [Theory]
    [InlineData("ABC", "BC", "A", "ABC")] // A − B − C stays that while A is missing
    [InlineData("ABC", "CB", "A", "CAB")] // "Make A" on C: it is first, also before the missing one
    [InlineData("ABC", "C", "B", "CB")] // the old first one was removed: the next visible one is A
    [InlineData("AB", "C", "AB", "ABC")]
    public void MergeKeptFirst_RespectsTheUsersFirst(string saved, string chosen, string missing, string expected) =>
        Assert.Equal(expected, Merge(saved, chosen, missing, first: true));

    [Theory]
    [InlineData("AB", "C", "ABC")]
    [InlineData("ABC", "D", "ABD")] // full: the last one makes room
    [InlineData("ABC", "B", "ABC")] // one of them already
    [InlineData("", "A", "A")]
    [InlineData("AB", null, "AB")]
    public void WithGuest_LeavesTheChoiceAsItIs(string own, string? guest, string expected)
    {
        List<string> chosen = [.. own.Select(c => c.ToString())];
        Assert.Equal(expected, string.Concat(KeptOrder.WithGuest(chosen, guest, 3)));
        Assert.Equal(own, string.Concat(chosen));
    }
}
