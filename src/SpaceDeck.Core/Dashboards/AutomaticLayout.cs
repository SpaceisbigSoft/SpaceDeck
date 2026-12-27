using System.Security.Cryptography;
using System.Text;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The dashboard SpaceDeck makes at its first start is built from the sensors there are at that moment. Without the PawnIO
/// driver that is only part of the PC, so it is completed when the rest arrives, as long as nobody has changed it.
/// </summary>
/// <remarks>
/// <see cref="DashboardDocument.MadeAs"/> holds a fingerprint of the layout rather than a yes or no: whatever changes the
/// dashboard, an older SpaceDeck that doesn't know the key included, makes it the user's.
/// </remarks>
public static class AutomaticLayout
{
    /// <summary>Notes that this dashboard is as SpaceDeck made it. Call when everything but its place among the tabs is set.</summary>
    public static void Mark(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        doc.MadeAs = FingerprintOf(doc);
    }

    /// <summary>SpaceDeck made it, and it looks as it did then.</summary>
    public static bool IsUntouched(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.MadeAs is { } made && made == FingerprintOf(doc);
    }

    /// <summary>
    /// Whether <paramref name="made"/>, built from the sensors there are now, should take the place of the tiles of
    /// <paramref name="shown"/>: only when that one is untouched and the new one shows more sensors. Fewer means that
    /// something is missing at the moment, and its tiles wait for it.
    /// </summary>
    public static bool ShouldComplete(DashboardDocument shown, DashboardDocument made)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(made);
        return IsUntouched(shown) && SensorCount(made) > SensorCount(shown);
    }

    private static int SensorCount(DashboardDocument doc) => doc.Tiles.SelectMany(t => t.Sensors).Distinct(StringComparer.Ordinal).Count();

    /// <summary>Everything in the file but the place among the tabs, which changes when another dashboard is moved.</summary>
    private static string FingerprintOf(DashboardDocument doc)
    {
        var text = DashboardRepository.Serialize(new DashboardDocument
        {
            Id = doc.Id,
            Name = doc.Name,
            Tiles = doc.Tiles,
            Background = doc.Background,
            Screen = doc.Screen,
            MoveGroups = doc.MoveGroups,
            DeviceKeys = doc.DeviceKeys,
            LateDevices = doc.LateDevices,
            UnreadTiles = doc.UnreadTiles,
            OtherKeys = doc.OtherKeys,
        });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }
}
