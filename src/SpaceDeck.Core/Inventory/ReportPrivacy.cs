using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Inventory;

/// <summary>Takes out of a hardware report what a stranger has no use for.</summary>
public static partial class ReportPrivacy
{
    /// <summary>
    /// The report without the radio addresses of wireless devices. The Lian Li plugin puts them in the ids ("…/wf8b9ef6232e1/…")
    /// and their ends in the names ("… Wireless 6232e1"), to tell two devices apart. They become "w1", "w2" and "#1", "#2":
    /// the same everywhere in one report, so it still replays.
    /// </summary>
    public static string HideAddresses(string report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var addresses = Address().Matches(report).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < addresses.Count; i++)
        {
            var number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            report = report.Replace("/w" + addresses[i], "/w" + number, StringComparison.OrdinalIgnoreCase);
            report = Regex.Replace(report, $@"\bWireless {addresses[i][6..]}\b", "Wireless #" + number, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return report;
    }

    [GeneratedRegex(@"/w([0-9a-f]{12})(?=[/""])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
