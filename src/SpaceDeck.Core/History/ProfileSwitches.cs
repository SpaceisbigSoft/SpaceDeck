using System.Globalization;

namespace SpaceDeck.Core.History;

/// <summary>Which fan profile was switched to when, one line per switch, for the marks on the History page.</summary>
public static class ProfileSwitches
{
    /// <summary>In a longer range the marks of a profile that changes with every game would hide the readings.</summary>
    public const long LongestRangeMs = 50 * HourRollup.HourMs;

    /// <summary>One line of the file: the time, a tab, the profile's name.</summary>
    public static string Line(long atUnixMs, string profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.Create(CultureInfo.InvariantCulture, $"{atUnixMs}\t{profile.ReplaceLineEndings(" ")}");
    }

    /// <summary>The switches in a range as marks; lines that aren't one are passed over.</summary>
    public static IReadOnlyList<HistoryMark> Marks(IEnumerable<string> lines, long fromUnixMs, long toUnixMs)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var marks = new List<HistoryMark>();
        if (toUnixMs - fromUnixMs > LongestRangeMs)
        {
            return marks;
        }

        foreach (var line in lines)
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0 && long.TryParse(line.AsSpan(0, tab), NumberStyles.None, CultureInfo.InvariantCulture, out var at)
                && at >= fromUnixMs && at <= toUnixMs && line[(tab + 1)..].Trim() is { Length: > 0 } name)
            {
                marks.Add(new HistoryMark(HistoryMarkKind.FanProfile, at, null, $"Fan profile “{name}”"));
            }
        }

        return marks;
    }
}
