using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Customization;

/// <summary>
/// What a sensor id was before another device took it over: ids count from 0 per maker, so a new card of the same maker gets
/// the old one's, often for other readings.
/// </summary>
public sealed class SwappedSensor
{
    public string Name { get; set; } = "";

    public SensorKind Kind { get; set; }

    /// <summary>The device that is gone.</summary>
    public string Hardware { get; set; } = "";

    /// <summary>What was set for this id when the devices changed (<see cref="SensorSettings.KeysOf"/>): meant for the old device's sensor.</summary>
    public List<string> Settings { get; set; } = [];

    /// <summary>The user decided about these settings, or they need no decision. The entry then only says what the id was.</summary>
    public bool Settled { get; set; }

    /// <summary>The device after this one, gone as well by now, with what was set in its time (<see cref="SwappedSensors.Of"/>).</summary>
    public SwappedSensor? Next { get; set; }
}

/// <summary>One sensor of the list that has just arrived.</summary>
public sealed record SensorNow(string Id, string Name, SensorKind Kind, string Hardware);

/// <summary>Notices ids that belong to another device now (<see cref="SensorCustomizations.Swapped"/>).</summary>
public static class SwappedSensors
{
    /// <summary>What an id was before, oldest first. More than one when the device changed again before the user decided.</summary>
    public static IEnumerable<SwappedSensor> Of(SensorCustomizations data, string id)
    {
        ArgumentNullException.ThrowIfNull(data);
        for (var entry = data.Swapped.GetValueOrDefault(id); entry is not null; entry = entry.Next)
        {
            yield return entry;
        }
    }

    /// <summary>Takes in a sensor list, before <see cref="Remember"/> does. True when something changed.</summary>
    /// <param name="settingsOf">What is set for an id now.</param>
    public static bool Track(SensorCustomizations data, IEnumerable<SensorNow> sensors, Func<string, IReadOnlyList<string>> settingsOf)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(settingsOf);
        List<SensorNow> all = [.. sensors];
        var changed = false;
        var verdicts = new Dictionary<(string?, string), bool>();
        bool IsAnother(string before, SensorNow now)
        {
            if (!TiedHardware.IsUnsure(before, now.Hardware))
            {
                return !IsSameDevice(before, now.Hardware);
            }

            // Told once per device, before anything about it changes.
            var hardwareId = SensorCounterparts.HardwareIdOf(now.Id);
            if (!verdicts.TryGetValue((hardwareId, before), out var isAnother))
            {
                verdicts[(hardwareId, before)] = isAnother = hardwareId is not null && HasOtherSensors(data, hardwareId, before, all);
            }

            return isAnother;
        }

        foreach (var now in all)
        {
            var known = data.Known.GetValueOrDefault(now.Id);
            var before = Of(data, now.Id).ToList();
            if (IsNotReady(known?.Hardware, now.Hardware) || before.Exists(e => IsNotReady(e.Hardware, now.Hardware)))
            {
                continue; // which card this is can't be told until its driver is ready
            }

            changed |= data.Chosen.Remove(now.Id); // it is back, or its number is another sensor's

            // The old one is back, and its settings fit again.
            var back = before.Where(e => !e.Settled && !IsAnother(e.Hardware, now)).ToList();
            before.RemoveAll(back.Contains);
            if (known is not null && IsAnother(known.Hardware, now))
            {
                // What wasn't an earlier one's was set for the one that is gone now.
                var there = settingsOf(now.Id);
                before.RemoveAll(e => e.Settled || !e.Settings.Exists(there.Contains));
                List<string> settings = [.. there.Except(back.Concat(before).SelectMany(e => e.Settings))];
                if (back.Count == 0 || settings.Count > 0)
                {
                    before.Add(new SwappedSensor { Name = known.Name, Kind = known.Kind, Hardware = known.Hardware, Settings = settings, Settled = settings.Count == 0 });
                }

                foreach (var entry in before.Where(e => !e.Settled))
                {
                    entry.Settled = IsSameReading(data, entry, now, all);
                }

                foreach (var old in data.Chosen.Where(c => c.Value == now.Id).Select(c => c.Key).ToList())
                {
                    data.Chosen.Remove(old); // picked for what this was
                }
            }
            else if (back.Count == 0)
            {
                // The same one as last time. What the user took away since is no old setting any more, should it be set again.
                foreach (var entry in before.Where(e => !e.Settled))
                {
                    if (entry.Settings.RemoveAll(k => !settingsOf(now.Id).Contains(k)) > 0)
                    {
                        entry.Settled = entry.Settings.Count == 0;
                        changed = true;
                    }
                }

                continue;
            }

            for (var i = 0; i < before.Count; i++)
            {
                before[i].Next = i + 1 < before.Count ? before[i + 1] : null;
            }

            if (before.Count > 0)
            {
                data.Swapped[now.Id] = before[0];
            }
            else
            {
                data.Swapped.Remove(now.Id);
            }

            changed = true;
        }

        return changed;
    }

    /// <summary>Remembers what a sensor is now, after <see cref="Track"/>. True when that changed.</summary>
    public static bool Remember(SensorCustomizations data, SensorNow now)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(now);
        var known = data.Known.GetValueOrDefault(now.Id);
        if (IsNotReady(known?.Hardware, now.Hardware)
            || (known is not null && known.Name == now.Name && known.Kind == now.Kind && known.Hardware == now.Hardware))
        {
            return false; // a card that only says "NVIDIA" would pass for any other afterwards: the last real name stays
        }

        data.Known[now.Id] = new KnownSensor
        {
            Name = now.Name, Kind = now.Kind, Hardware = now.Hardware,
            FirstName = known?.FirstName ?? (known is not null && known.Name != now.Name ? known.Name : null),
        };
        return true;
    }

    /// <summary>What a sensor was called on this device; the name first seen when that isn't known. Null for one never seen.</summary>
    public static string? NameOn(SensorCustomizations data, string id, string? hardware)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Known.GetValueOrDefault(id) is not { } known)
        {
            return null;
        }

        bool Is(string other) => other.Equals(hardware, StringComparison.OrdinalIgnoreCase) || (TiedHardware.IsRealName(hardware) && TiedHardware.IsRealName(other) && IsSameDevice(other, hardware!));
        return Of(data, id).FirstOrDefault(e => Is(e.Hardware))?.Name ?? (Is(known.Hardware) ? known.Name : known.FirstName ?? known.Name);
    }

    /// <summary>What is still meant for a sensor that is gone, of all that is set for this id.</summary>
    public static IReadOnlyList<string> MeantForAnother(SensorCustomizations data, string id) => [.. Of(data, id).Where(e => !e.Settled).SelectMany(e => e.Settings)];

    /// <summary>The user set these since the device changed: they are the new sensor's and never move with the old one's. True when something changed.</summary>
    public static bool Claim(SensorCustomizations data, string id, IReadOnlyCollection<string> keys)
    {
        var changed = false;
        foreach (var entry in Of(data, id).Where(e => !e.Settled))
        {
            if (entry.Settings.RemoveAll(keys.Contains) > 0)
            {
                entry.Settled = entry.Settings.Count == 0;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>The settings are right where they are: the new device has the same reading there, also by another maker's name.</summary>
    private static bool IsSameReading(SensorCustomizations data, SwappedSensor entry, SensorNow now, List<SensorNow> all)
    {
        if (entry.Kind != now.Kind || SensorCounterparts.HardwareIdOf(now.Id) is not { } hardwareId)
        {
            return entry.Kind == now.Kind && entry.Name.Equals(now.Name, StringComparison.OrdinalIgnoreCase);
        }

        // The old device is still there and only has another number (two cards found in another order): its settings follow it.
        // Not its twin that was there all along.
        if (!TiedHardware.IsBareName(entry.Hardware)
            && all.Exists(s => IsNamed(s.Hardware, entry.Hardware) && SensorCounterparts.HardwareIdOf(s.Id) is { } id && id != hardwareId
                && !(data.Known.TryGetValue(s.Id, out var known) && IsNamed(known.Hardware, entry.Hardware))))
        {
            return false;
        }

        // The same answer as the list gives: of "GPU Core" and "GPU Package" one can be the other, unless the new card has both.
        List<GoneSensor> gone = [new(now.Id, entry.Name, entry.Kind), .. SensorsOf(data, hardwareId, entry.Hardware).Where(s => s.Id != now.Id)];
        HardwareKind? kind = SensorMatcher.Family(now.Id) == "gpu" ? HardwareKind.Gpu : null;
        var there = all.Where(s => SensorCounterparts.HardwareIdOf(s.Id) == hardwareId).Select(s => new SensorCandidate(s.Id, s.Name, s.Kind, s.Hardware, kind)).ToList();
        return SensorCounterparts.Match(gone, there).GetValueOrDefault(now.Id)?.Id == now.Id;
    }

    /// <summary>What is known of a device that has or had this hardware id.</summary>
    private static List<GoneSensor> SensorsOf(SensorCustomizations data, string hardwareId, string hardware)
    {
        var sensors = new List<GoneSensor>();
        foreach (var (id, known) in data.Known.Where(k => SensorCounterparts.HardwareIdOf(k.Key) == hardwareId))
        {
            if (IsNamed(known.Hardware, hardware))
            {
                sensors.Add(new(id, known.Name, known.Kind));
            }
            else if (Of(data, id).FirstOrDefault(e => IsNamed(e.Hardware, hardware)) is { } earlier)
            {
                sensors.Add(new(id, earlier.Name, earlier.Kind));
            }
        }

        return sensors;
    }

    /// <summary>
    /// A graphics chip in the processor ("AMD Radeon(TM) Graphics") that got a card's number: its name doesn't tell, but it has
    /// another reading under one of the numbers. The same card under another name has the same ones.
    /// </summary>
    private static bool HasOtherSensors(SensorCustomizations data, string hardwareId, string before, List<SensorNow> all) =>
        SensorsOf(data, hardwareId, before).Exists(old => all.Exists(s => s.Id == old.Id && (s.Kind != old.Kind || !s.Name.Equals(old.Name, StringComparison.OrdinalIgnoreCase))));

    /// <summary>The entry is about the device of this name; null = unknown, so it may be.</summary>
    public static bool IsOf(SwappedSensor entry, string? hardware)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return hardware is null || IsNamed(entry.Hardware, hardware);
    }

    /// <summary>The same model, or neither says one.</summary>
    private static bool IsNamed(string a, string b) => IsSameDevice(a, b) && !TiedHardware.IsUnsure(a, b);

    private static bool IsSameDevice(string a, string b) => TiedHardware.IsSame(a, b); // also when a name says no model

    /// <summary>The device had a real name before and has none now.</summary>
    private static bool IsNotReady(string? before, string now) => !TiedHardware.IsBareName(before) && TiedHardware.IsBareName(now);
}

/// <summary>What is said while settings go by another reading than the one they were made for.</summary>
/// <param name="NewDevice">Short names, as in "RTX 4070".</param>
/// <param name="Limits">How many sensors' alert limits.</param>
/// <param name="Rules">Switching rules.</param>
/// <param name="Others">Calculated sensors, History's sensors, names and corrections.</param>
/// <param name="IsMoved">The old device is still there, with other numbers.</param>
/// <param name="IsWaiting">Nothing goes by another reading: these are still on sensors that were replaced by hand, because the new ones had their own.</param>
public sealed record SwapNotice(string OldDevice, string NewDevice, int Limits, int Rules, int Others, bool IsMoved = false, bool IsWaiting = false)
{
    /// <summary>"RTX 4070 numbers its sensors differently than RTX 3060 Ti: 1 alert limit and 1 switching rule now go by another reading."</summary>
    public string Text
    {
        get
        {
            var parts = new[] { SensorUses.Count(Limits, "alert limit"), SensorUses.Count(Rules, "switching rule"), SensorUses.Count(Others, "other setting") }.OfType<string>().ToList();
            var list = parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.SkipLast(1))} and {parts[^1]}";
            if (IsWaiting)
            {
                return $"{NewDevice} replaced {OldDevice}: {list} still {(Limits + Rules + Others == 1 ? "waits" : "wait")} for your answer.";
            }

            var why = IsMoved ? $"{NewDevice} has the sensor numbers {OldDevice} had" : $"{NewDevice} numbers its sensors differently than {OldDevice}";
            return $"{why}: {list} now {(Limits + Rules + Others == 1 ? "goes" : "go")} by another reading.";
        }
    }
}
