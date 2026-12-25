using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Accessibility;

/// <summary>
/// Decides when a line that changes by itself is worth telling a screen reader: when its words change, not when only a
/// reading, a time or a progress in it does, not many times in a row, and not again and again while it goes back and forth.
/// </summary>
public sealed partial class SpokenChanges
{
    /// <summary>At least this long between two announcements of one line; what is there then is said.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The same words are said at most twice within this time, unless the line was empty in between: a warning that comes back
    /// is told at once, one that flickers is not told each time.
    /// </summary>
    public static readonly TimeSpan Repeat = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, (TimeSpan? Before, TimeSpan Last)> _saidAt = new(StringComparer.Ordinal);
    private string _known = "";
    private TimeSpan? _lastSaid;

    /// <summary>The line is only now on screen: what it says already is no news.</summary>
    public void Start(string? text) => _known = WordsOf(text);

    /// <summary>
    /// What to do about the line's present text: null = nothing, zero = say it now (it counts as said), otherwise ask again
    /// after this time.
    /// </summary>
    /// <param name="now">Any clock that only goes forward.</param>
    /// <param name="isUrgent">For the answer to something the user just did: no gap, and as often as it is the answer.</param>
    public TimeSpan? Next(string? text, TimeSpan now, bool isUrgent = false)
    {
        var words = WordsOf(text);
        if (words.Length == 0)
        {
            _known = "";
            _saidAt.Clear();
            return null;
        }

        if (words == _known)
        {
            return null;
        }

        foreach (var old in _saidAt.Where(s => now - s.Value.Last >= Repeat).Select(s => s.Key).ToList())
        {
            _saidAt.Remove(old);
        }

        var isKnown = _saidAt.TryGetValue(words, out var said);
        var due = now;
        if (!isUrgent)
        {
            due = isKnown && said.Before is { } before && before + Repeat > due ? before + Repeat : due;
            due = _lastSaid is { } last && last + Gap > due ? last + Gap : due;
        }

        if (due > now)
        {
            return due - now;
        }

        _known = words;
        _saidAt[words] = (isKnown ? said.Last : null, now);
        _lastSaid = now;
        return TimeSpan.Zero;
    }

    /// <summary>
    /// The text without what ticks: readings with their unit, percentages, times. Other numbers stay, because they are part of
    /// a name ("System Fan #1", "+12V") or a count ("2 more alerts"); only the number of all sensors, which grows while they are found, goes.
    /// </summary>
    internal static string WordsOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "" : SpacePattern().Replace(TickingPattern().Replace(text, " "), " ").Trim();

    [GeneratedRegex(
        """
        (?<![\w#.,])
        (?: \d{1,2}:\d{2}(?::\d{2})? (?:\s?[AP]M\b)?
          | (?:\d[\d.,]*\s(?:of|/)\s)? [-+−]?\d(?:[\d.,\u00A0\u202F’']*\d)? \s?
            (?: °F | °C? | % | RPM\b | [GMkK]?i?B(?:/s)?\b | [GMk]?Hz\b | (?<=\s)m?[WVA]\b | m?s\b | frames\b | fps\b )
          | (?<=\bAll\s)\d[\d.,]*(?=\ssensors\b) )
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex TickingPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacePattern();
}
