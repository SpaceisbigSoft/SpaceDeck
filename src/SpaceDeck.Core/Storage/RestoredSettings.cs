using System.Text.Json;
using System.Text.Json.Nodes;

namespace SpaceDeck.Core.Storage;

/// <summary>
/// The settings.json that a restored backup leaves on this PC, and what the user has to know about it. A backup may be
/// somebody else's: secrets, and what decides where this PC sends things or what it runs, stay this PC's own.
/// </summary>
/// <param name="Json">The settings to write.</param>
/// <param name="PhoneServer">Set when phone alerts were switched off because the backup sends them to this other server.</param>
/// <param name="TokenDropped">This PC's ntfy access token isn't used for that server.</param>
/// <param name="NeedsNewTopic">Phone alerts are on under a topic the phone doesn't know yet (a new PC).</param>
/// <param name="TurnsOn">In words: what is on in the restored settings and isn't on this PC now.</param>
/// <param name="LeftOff">In words: what the backup has on but stays off, because it is from another PC.</param>
/// <param name="IsOtherPc">The backup is from another PC.</param>
public sealed record RestoredSettings(string Json, string? PhoneServer, bool TokenDropped, bool NeedsNewTopic,
    IReadOnlyList<string> TurnsOn, IReadOnlyList<string> LeftOff, bool IsOtherPc)
{
    /// <summary>The ntfy server when the settings name none.</summary>
    public const string DefaultPhoneServer = "https://ntfy.sh";

    /// <summary>
    /// Settings that decide what SpaceDeck runs or links to and whether it starts with Windows, what it has seen of this PC's fans,
    /// and whether its user knows the new limits.
    /// </summary>
    private static readonly string[] MachineLocalKeys = ["FanControlExePath", "UpdateFeedUrl", "FansSeenSpinning", "StartWithWindows", "NewLimitsPending"];

    /// <summary>What was learned from the hardware: sensor ids can be the same on another PC, where the bars would be wrong.</summary>
    private static readonly string[] LearnedKeys = ["FanMaxRpm", "FanFullRpm", "PeakLearning", "PowerMaxWatts", "PowerBusyWatts", "BarPeaks", "BarLows"];

    /// <summary>Network dashboard settings that grant access: always this PC's own, never the backup's.</summary>
    private static readonly string[] RemoteAccessKeys = ["Devices", "Programs", "Pin", "DataWithoutPairing", "AllowControl"];

    /// <summary>What a backup can switch on. One from another PC doesn't (<c>FromOtherPc</c> false), as that PC's owner decided it.</summary>
    private static readonly (string? Section, string Key, string Name, bool FromOtherPc)[] Switches =
    [
        ("Remote", "Enabled", "the network dashboard", false),
        ("Automation", "Enabled", "automatic fan profiles", false),
        (null, "UpdateCheckEnabled", "the daily check for updates", false),
        ("Ntfy", "Enabled", "phone alerts", true),
    ];

    /// <param name="backupJson">The backup's settings.json.</param>
    /// <param name="currentJson">This PC's; null or unreadable: a new PC.</param>
    /// <param name="isOtherPc">The backup was made on another PC, or doesn't say where.</param>
    /// <param name="newTopic">Makes an ntfy topic nobody knows.</param>
    /// <exception cref="InvalidDataException">The backup's isn't a settings file.</exception>
    public static RestoredSettings From(string backupJson, string? currentJson, bool isOtherPc, Func<string> newTopic)
    {
        ArgumentNullException.ThrowIfNull(backupJson);
        ArgumentNullException.ThrowIfNull(newTopic);
        if (JsonNode.Parse(backupJson) is not JsonObject restored)
        {
            throw new InvalidDataException("The backup's settings.json isn't a settings file.");
        }

        JsonObject? current = null;
        try
        {
            current = currentJson is null ? null : JsonNode.Parse(currentJson) as JsonObject;
        }
        catch (JsonException)
        {
            // Current settings unreadable: nothing to carry over.
        }

        KeepAccess(restored, current);
        var (phoneServer, tokenDropped, needsNewTopic) = KeepPhone(restored, current, newTopic);
        foreach (var key in isOtherPc ? MachineLocalKeys.Concat(LearnedKeys) : MachineLocalKeys)
        {
            restored.Remove(key);
            if (current?[key] is { } value)
            {
                restored[key] = value.DeepClone();
            }
        }

        var turnsOn = new List<string>();
        var leftOff = new List<string>();
        if (isOtherPc && KeepAlertProfiles(restored, current))
        {
            leftOff.Add("fan profiles for alerts");
        }

        foreach (var (section, key, name, fromOtherPc) in Switches)
        {
            var target = section is null ? restored : restored[section] as JsonObject;

            // The rules come from the backup, so theirs must not run just because this PC's own did.
            var isSomeoneElses = isOtherPc && section == "Automation";
            if (target is null || !IsOn(target, key) || (!isSomeoneElses && IsOn(section is null ? current : current?[section] as JsonObject, key)))
            {
                continue;
            }

            if (isOtherPc && !fromOtherPc)
            {
                target[key] = false;
                leftOff.Add(name);
            }
            else
            {
                turnsOn.Add(name);
            }
        }

        // The restored setup is already set up: don't show the first-run checklist again.
        restored["SetupCompleted"] = true;
        return new RestoredSettings(restored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            phoneServer, tokenDropped, needsNewTopic, turnsOn, leftOff, isOtherPc);
    }

    /// <summary>For the question before restoring: what the user can't see from the backup's date. Empty when there is nothing.</summary>
    public string Before()
    {
        var parts = new List<string>();
        if (IsOtherPc)
        {
            parts.Add("The backup is from another PC. That PC's paired devices, what they may do, and its phone alert topic and access token are not in it. What this PC has of these stays; set up the rest here.");
        }

        if (PhoneServer is not null)
        {
            parts.Add($"Phone alerts will be off and get a new topic, because the backup sends them to another server ({PhoneServer}).");
        }

        if (TurnsOn.Count > 0)
        {
            parts.Add($"This turns on: {string.Join(", ", TurnsOn)}.");
        }

        if (LeftOff.Count > 0)
        {
            parts.Add($"On in the backup, but off here until you turn them on: {string.Join(", ", LeftOff)}.");
        }

        return string.Join("\n\n", parts);
    }

    /// <summary>For the message after restoring: what is left to do. Empty when there is nothing.</summary>
    public string After()
    {
        var parts = new List<string>();
        if (PhoneServer is not null)
        {
            parts.Add($"Phone alerts are off, because the backup sends them to another server ({PhoneServer}). If that is right, turn them on in the settings"
                + $"{(TokenDropped ? ", enter the access token for that server" : "")} and subscribe to the new topic in the ntfy app.");
        }
        else if (NeedsNewTopic)
        {
            parts.Add("Phone alerts have a new topic on this PC: subscribe to it in the ntfy app to get them.");
        }

        if (LeftOff.Count > 0)
        {
            parts.Add($"The backup is from another PC, so these are off until you turn them on: {string.Join(", ", LeftOff)}.");
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Whether or not this PC has any yet (a new install is the usual time to restore): a crafted backup's paired devices or
    /// PIN would let its author use the network dashboard, and its "data without pairing" would let anyone on the network
    /// read this PC's sensors.
    /// </summary>
    private static void KeepAccess(JsonObject restored, JsonObject? current)
    {
        var remote = restored["Remote"] as JsonObject;
        foreach (var key in RemoteAccessKeys)
        {
            remote?.Remove(key);
        }

        if (current?["Remote"] is not JsonObject currentRemote)
        {
            return;
        }

        if (remote is null)
        {
            restored["Remote"] = remote = new JsonObject();
        }

        foreach (var key in RemoteAccessKeys)
        {
            if (currentRemote[key] is { } value)
            {
                remote[key] = value.DeepClone();
            }
        }
    }

    /// <summary>
    /// The FanControl profiles that an alert switches to work even with the rules off, so they stay this PC's own. True when
    /// the backup had others.
    /// </summary>
    private static bool KeepAlertProfiles(JsonObject restored, JsonObject? current)
    {
        var alerts = (restored["Automation"] as JsonObject)?["Alerts"] as JsonObject;
        var own = (current?["Automation"] as JsonObject)?["Alerts"] as JsonObject;
        var hadOthers = false;
        foreach (var key in new[] { "WarningProfile", "CriticalProfile" })
        {
            var profile = TextOf(own, key);
            hadOthers |= TextOf(alerts, key) is { } theirs && theirs != profile;
            alerts?.Remove(key);
            if (profile is null)
            {
                continue;
            }

            if (alerts is null)
            {
                if (restored["Automation"] is not JsonObject automation)
                {
                    restored["Automation"] = automation = new JsonObject();
                }

                automation["Alerts"] = alerts = own!.DeepClone().AsObject();
            }

            alerts[key] = profile;
        }

        return hadOthers;
    }

    /// <summary>
    /// The topic and the access token are never the backup's. This PC's own belong to its server: with another server in the
    /// backup, the next alert would tell that server the topic and what this PC reports. So the alerts are off then, under a
    /// topic nobody knows.
    /// </summary>
    private static (string? OtherServer, bool TokenDropped, bool NeedsNewTopic) KeepPhone(JsonObject restored, JsonObject? current, Func<string> newTopic)
    {
        var currentPhone = current?["Ntfy"] as JsonObject;
        var topic = TextOf(currentPhone, "Topic");
        if (restored["Ntfy"] is not JsonObject phone)
        {
            if (currentPhone is null)
            {
                return (null, false, false); // made when the settings load
            }

            restored["Ntfy"] = phone = new JsonObject();
        }

        phone.Remove("AccessToken");
        var isSameServer = ServerOf(phone).Equals(ServerOf(currentPhone), StringComparison.OrdinalIgnoreCase);

        // A new topic is written down now, or every start before the first save would make another.
        phone["Topic"] = isSameServer && topic is not null ? topic : newTopic();
        var token = currentPhone?["AccessToken"];
        var isOn = IsOn(phone, "Enabled");
        if (isSameServer)
        {
            if (token is not null)
            {
                phone["AccessToken"] = token.DeepClone();
            }

            return (null, false, isOn && topic is null);
        }

        phone["Enabled"] = false;
        return (isOn ? ServerOf(phone) : null, isOn && token is not null, false);
    }

    /// <summary>A missing server means the default one (that's what loading the settings does).</summary>
    private static string ServerOf(JsonObject? phone) =>
        (phone?["Server"] is JsonValue node && node.TryGetValue<string>(out var url) ? url : DefaultPhoneServer).Trim().TrimEnd('/');

    private static string? TextOf(JsonObject? section, string key) =>
        section?[key] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static bool IsOn(JsonObject? section, string key) =>
        section?[key] is JsonValue value && value.TryGetValue<bool>(out var on) && on;
}
