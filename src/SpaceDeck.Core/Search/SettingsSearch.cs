namespace SpaceDeck.Core.Search;

/// <summary>Something the search on the Settings page can find: a setting there, or a page that things moved to.</summary>
/// <param name="Key">The setting's row on the Settings page; empty for another page.</param>
/// <param name="Title">As it stands in the app.</param>
/// <param name="Place">Where it is, in words: the group, or the page and tab.</param>
/// <param name="Words">Other words people may type, separated by spaces.</param>
/// <param name="Page">Which page: <see cref="SettingsIndex.SettingsPage"/> or another one.</param>
/// <param name="Tab">The group on the Settings page, or the tab on the other page (null: just the page).</param>
public sealed record SettingEntry(string Key, string Title, string Place, string Words, string Page, string? Tab)
{
    public bool IsElsewhere => Page != SettingsIndex.SettingsPage;

    /// <summary>"In Look", or "Open Screens, Sidebar" for something that has its own page.</summary>
    public string PlaceText => IsElsewhere ? $"Open {Place}" : $"In {Place}";
}

/// <summary>Finds settings by title and by the words people use for them.</summary>
public static class SettingsSearch
{
    /// <summary>The entries that fit every word typed, best first. If none does, those that fit any word of three letters or more.</summary>
    public static IReadOnlyList<SettingEntry> Find(string? query, IReadOnlyList<SettingEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var typed = Split(query);
        if (typed.Count == 0)
        {
            return [];
        }

        var all = Rank(entries, e => typed.Select(word => Score(word, e)).ToList() is var scores && scores.All(s => s > 0) ? scores.Sum() : 0);
        return all.Count > 0 ? all : Rank(entries, e => typed.Where(word => word.Length >= 3).Sum(word => Score(word, e)));
    }

    private static List<SettingEntry> Rank(IReadOnlyList<SettingEntry> entries, Func<SettingEntry, int> score) =>
        [.. entries.Select(e => (Entry: e, Score: score(e))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).Select(x => x.Entry)];

    /// <summary>A word of the title counts most, then the other words, then the place.</summary>
    private static int Score(string typed, SettingEntry entry) =>
        Fits(typed, entry.Title) ? 4 : Fits(typed, entry.Words) ? 2 : Fits(typed, entry.Place) ? 1 : 0;

    // The start of a word; longer pieces also inside one ("control" in "FanControl").
    private static bool Fits(string typed, string text) =>
        Split(text).Any(word => word.StartsWith(typed, StringComparison.Ordinal) || (typed.Length >= 4 && word.Contains(typed, StringComparison.Ordinal)));

    private static List<string> Split(string? text)
    {
        var words = new List<string>();
        var start = -1;
        text = (text ?? "").ToLowerInvariant();
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                start = start < 0 ? i : start;
            }
            else if (start >= 0)
            {
                words.Add(text[start..i]);
                start = -1;
            }
        }

        return words;
    }
}
