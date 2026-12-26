using System.Globalization;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>One line of what would be replaced: "GPU Hot Spot" → "GPU Hot Spot", "Temperature: 2 tiles, alert limits".</summary>
public sealed record RestRow(string Name, string NewName, string Uses)
{
    /// <summary>The whole line for a screen reader.</summary>
    public string Spoken => $"{Name}, replaced by {NewName}. {Uses}";
}

/// <summary>What the user wants done with a <see cref="RestOfDevice"/>.</summary>
public enum RestAnswer
{
    NotNow,
    Replace,

    /// <summary>The settings on reused ids are right as they are: no more about them.</summary>
    Keep,
}

/// <summary>
/// After one sensor (or tile) of a graphics card, board, processor or drive that is gone was set to another one: everything
/// else that still uses the old device, and what takes its place there (<see cref="SensorCounterparts"/>). Also what goes by
/// an id that another device has now (<see cref="SwappedSensors"/>), without any sensor missing.
/// </summary>
public sealed class RestOfDevice
{
    /// <summary>"E-Core #2" before "E-Core #10".</summary>
    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private RestOfDevice(TileDevice from, string hardwareId, string newDevice)
    {
        From = from;
        HardwareId = hardwareId;
        NewDevice = newDevice;
    }

    public TileDevice From { get; }

    /// <summary>The device that takes over.</summary>
    public string HardwareId { get; }

    public string NewDevice { get; }

    public string OldDevice => From.Name is { } name ? DisplayNames.Short(name) : "the old one";

    /// <summary>For tiles: old sensor id → the new one, for every sensor that has a counterpart (used or not).</summary>
    public IReadOnlyDictionary<string, SensorItem> Sensors { get; private init; } = new Dictionary<string, SensorItem>();

    /// <summary>For everything else: what moves, all at once.</summary>
    public IReadOnlyList<SensorMove> Moves { get; private init; } = [];

    /// <summary>Reused ids whose old sensor has no counterpart.</summary>
    public IReadOnlyList<SensorMove> Stranded { get; private init; } = [];

    /// <summary>What was set on reused ids for the old sensors, which this list decides about, and which of the moves is for it.</summary>
    public IReadOnlyList<(SwappedSensor Entry, SensorMove Move)> Decides { get; private init; } = [];

    /// <summary>Missing sensors that were replaced by hand while the new one had settings of its own: theirs are still here.</summary>
    public IReadOnlyList<string> Waiting { get; private init; } = [];

    /// <summary>"Replace all" would change something. Else the list only says what still goes by another reading.</summary>
    public bool CanReplace { get; private init; }

    /// <summary>The old device is still there, with other numbers.</summary>
    public bool IsMoved { get; private init; }

    /// <summary>Some of these go by another reading now; null when none does.</summary>
    public SwapNotice? Swapped { get; private init; }

    public IReadOnlyList<RestRow> Rows { get; private init; } = [];

    /// <summary>Used sensors that are gone and that the new device has nothing for.</summary>
    public IReadOnlyList<string> Unmatched { get; private init; } = [];

    /// <summary>The device a sensor that is gone belonged to, as it was last seen; null when that isn't known.</summary>
    public static TileDevice? DeviceOf(string sensorId, SensorCustomizationService customizations)
    {
        ArgumentNullException.ThrowIfNull(customizations);
        return customizations.Known(sensorId) is { } known && HardwareIdOf(sensorId, customizations) is { } id
            ? new TileDevice(id, known.Hardware, ReadingState.KindOfId(sensorId))
            : null;
    }

    /// <summary>What kind of reading a sensor was before another device took its id.</summary>
    public static SensorKind? OldKindOf(string sensorId, SensorCustomizationService customizations)
    {
        ArgumentNullException.ThrowIfNull(customizations);
        return customizations.Swapped.TryGetValue(sensorId, out var swapped) ? swapped.Kind : customizations.Known(sensorId)?.Kind ?? SensorMatcher.KindFromId(sensorId);
    }

    /// <summary>A device whose settings go by another reading, since its ids went to another one; null when there is none.</summary>
    public static RestOfDevice? FindSwapped(SensorStore store, AppSettings settings, IReadOnlyList<DashboardDocument> dashboards)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.IsSettling ? null
            : Undecided(store).Concat(StillWaiting(store, settings)).Select(g => Find(g.From, g.To, store, settings, dashboards)).OfType<RestOfDevice>()
                .Where(r => r.Swapped is not null).MaxBy(r => r.CanReplace); // one that nothing can be done about here must not hide another
    }

    /// <summary>What is left to replace; null when there is nothing, or when the old device is still there.</summary>
    public static RestOfDevice? Find(TileDevice from, string hardwareId, SensorStore store, AppSettings settings, IReadOnlyList<DashboardDocument> dashboards)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dashboards);
        if (store.IsSettling)
        {
            return null; // just started: the others may still turn up
        }

        var there = store.Sensors.Where(s => s.HardwareId == hardwareId).ToList();
        if (there.Count == 0 || !SensorMatcher.IsSameHardware(from.Id, RelinkViewModel.CandidateOf(there[0])))
        {
            return null;
        }

        var now = IdNow(from, store);
        if (now is not null && now != hardwareId)
        {
            return null;
        }

        // Settings that move onto an id whose own old settings are undecided: those must move in the same go.
        var tiles = dashboards.SelectMany(d => d.Tiles).ToList();
        List<(TileDevice From, string To)> devices = [(from, hardwareId)];
        var undecided = Undecided(store).Where(g => !(g.From.Id == from.Id && TiedHardware.IsSame(g.From.Name, from.Name) && !TiedHardware.IsUnsure(g.From.Name, from.Name))).ToList();
        for (var i = 0; i < devices.Count; i++)
        {
            var to = devices[i].To;
            devices.AddRange(undecided.Where(g => g.From.Id == to));
            undecided.RemoveAll(g => g.From.Id == to);
        }

        var sensors = new Dictionary<string, SensorItem>(StringComparer.Ordinal);
        var olds = new List<(GoneSensor Old, SensorItem? New, SwappedSensor? Swapped, bool IsFirst)>();
        foreach (var (device, to) in devices)
        {
            var isFirst = device == from;
            var gone = GoneOf(device, store, tiles);
            var matches = SensorCounterparts.Match(gone, [.. store.Sensors.Where(s => s.HardwareId == to).Select(RelinkViewModel.CandidateOf)], store.Customizations.Chosen);
            foreach (var old in gone)
            {
                var replacement = matches.TryGetValue(old.Id, out var match) ? store.SensorsById[match.Id] : null;
                if (isFirst && replacement is not null)
                {
                    sensors[old.Id] = replacement;
                }

                olds.Add((old, replacement, store.Customizations.SwappedAt(old.Id).FirstOrDefault(e => !e.Settled && SwappedSensors.IsOf(e, device.Name)), isFirst));
            }
        }

        // Another device's sensors the user replaced by one of these: what couldn't join the undecided settings there waits (SensorSettings.Replace).
        var set = store.Customizations.SettingsOf(settings);
        foreach (var (oldId, newId) in store.Customizations.Chosen)
        {
            if (!store.SensorsById.ContainsKey(oldId) && set.IsWaiting(oldId) && store.SensorsById.TryGetValue(newId, out var chosen)
                && devices.Exists(d => d.To == chosen.HardwareId) && !olds.Exists(o => o.Old.Id == oldId) && store.Customizations.Known(oldId) is { } known)
            {
                olds.Add((new(oldId, known.Name, known.Kind), chosen, null, false));
            }
        }

        // What another device's id carries moves only when it is known to be the old one's.
        var movable = olds.Where(o => o.Swapped is not null || !store.SensorsById.ContainsKey(o.Old.Id)).DistinctBy(o => (o.Old.Id, o.Swapped))
            .Select(o => (o.New, o.Swapped, Move: new SensorMove(o.Old.Id, o.New?.Id ?? o.Old.Id, o.Swapped?.Settings))).ToList();
        List<SensorMove> moves = [.. movable.Where(o => o.New is not null).Select(o => o.Move)];
        List<SensorMove> stranded = [.. movable.Where(o => o.New is null && o.Swapped is not null).Select(o => o.Move)];

        var rows = new List<(SensorKind Kind, RestRow Row)>();
        var unmatched = new List<string>();
        var (limits, rules, others) = (0, 0, 0);
        var canReplace = false;
        var waiting = new List<string>();
        var (waitingLimits, waitingOthers) = (0, 0);

        // An id is in here twice when the card was swapped twice: the settings are the first card's, the tiles the second's.
        foreach (var (old, replacement, swapped, isFirst) in olds.DistinctBy(o => (o.Old.Id, o.Swapped)))
        {
            var isThere = store.SensorsById.TryGetValue(old.Id, out var taker);
            var missingIn = isThere && !isFirst ? [] : tiles.Where(t => IsMissingIn(t, old.Id, from, store)).ToList();
            var uses = (swapped is not null || !isThere ? set.UsesOf(old.Id, swapped?.Settings, moves, stranded) : new SensorUses()) with { Tiles = missingIn.Count };
            if (uses.IsEmpty)
            {
                continue;
            }

            if (isThere && uses.HasSettings && replacement?.Id != old.Id)
            {
                limits += uses.Limits ? 1 : 0;
                rules += uses.Rules;
                others += uses.Calculated + uses.Blocked + (uses.History ? 1 : 0) + (uses.Own is null ? 0 : 1) + (uses.Hidden ? 1 : 0);
            }

            if (!isThere && replacement is not null && store.Customizations.Chosen.GetValueOrDefault(old.Id) == replacement.Id && set.IsWaiting(old.Id))
            {
                waiting.Add(old.Id);
                waitingLimits += uses.Limits ? 1 : 0;
                waitingOthers += (uses.History ? 1 : 0) + (uses.Own is null ? 0 : 1) + (uses.Hidden ? 1 : 0);
            }

            var name = !isThere && store.Customizations.Get(old.Id)?.Name is { Length: > 0 } own ? own : old.Name;
            if (replacement is not null)
            {
                var isSame = replacement.Id == old.Id; // the same number and reading: only tiles don't know it yet
                if (!isSame || uses.Tiles > 0)
                {
                    canReplace |= !(uses with { Blocked = 0 }).IsEmpty;
                    rows.Add((old.Kind, new RestRow(name, replacement.OriginalName, $"{SensorWords.For(old.Kind)}: {(isSame ? new SensorUses(uses.Tiles) : uses).Text}")));
                }

                continue;
            }

            if (!isThere)
            {
                unmatched.Add(name);
                continue;
            }

            // Its number is in use for something else, so what stays there is said, and what has to go.
            var pushedOut = missingIn.Count(t => t.Sensors.Any(id => id != old.Id && sensors.GetValueOrDefault(id)?.Id == old.Id && IsMissingIn(t, id, from, store)));
            var notes = new List<string>();
            if (uses.HasSettings)
            {
                notes.Add($"{(uses with { Tiles = 0 }).Text}. Whatever stays goes by {taker!.OriginalName} now: change or remove it.");
            }

            if (pushedOut > 0)
            {
                notes.Add($"It goes from {new SensorUses(pushedOut).Text}: {taker!.OriginalName} has its number now.");
            }

            if (notes.Count > 0)
            {
                rows.Add((old.Kind, new RestRow(name, "no match", $"{SensorWords.For(old.Kind)}: {string.Join(" ", notes)}")));
            }

            if (missingIn.Count > pushedOut)
            {
                unmatched.Add(name);
            }
        }

        var newDevice = DisplayNames.Short(there[0].GroupName);
        var sections = tiles.Count(t => IsSectionOf(t, from, hardwareId, store));
        canReplace |= sections > 0;
        if (rows.Count == 0 && sections == 0)
        {
            return null;
        }

        if (!canReplace && limits + rules + others == 0)
        {
            return null; // only calculated sensors that can't follow: they say themselves that an input is missing
        }

        var oldDevice = from.Name is { } oldName ? DisplayNames.Short(oldName) : "the old one";
        var isMoved = now is not null && now != from.Id;
        return new RestOfDevice(from, hardwareId, newDevice)
        {
            Waiting = waiting,
            CanReplace = canReplace,
            IsMoved = isMoved,
            Sensors = sensors,
            Moves = moves,
            Stranded = stranded,
            Decides = [.. movable.Where(o => o.Swapped is not null).Select(o => (o.Swapped!, o.Move))],
            Swapped = limits + rules + others > 0 ? new SwapNotice(oldDevice, TakerOf(from, store) ?? newDevice, limits, rules, others, isMoved)
                : waiting.Count > 0 ? new SwapNotice(oldDevice, newDevice, waitingLimits, 0, waitingOthers, IsWaiting: true)
                : null,
            Unmatched = [.. unmatched.Distinct(StringComparer.OrdinalIgnoreCase).Order(ByName)],
            Rows =
            [
                .. sections == 0 ? Array.Empty<RestRow>()
                    : [new RestRow(from.Kind == HardwareKind.Cpu ? "Processor sections" : "Graphics card sections", newDevice, new SensorUses(sections).Text)],
                .. rows.OrderBy(r => r.Kind).ThenBy(r => r.Row.Name, ByName).Select(r => r.Row),
            ],
        };
    }

    /// <summary>Both would do the same: nothing changed while the user looked at the list.</summary>
    public bool IsSameAs(RestOfDevice? other)
    {
        return other is not null && HardwareId == other.HardwareId && Rows.SequenceEqual(other.Rows)
            && Pairs(this).SequenceEqual(Pairs(other)) && MovesOf(this).SequenceEqual(MovesOf(other));

        // Sorted: the order comes from a dictionary, which any new sensor can change.
        static IEnumerable<(string, string)> Pairs(RestOfDevice rest) => rest.Sensors.Select(p => (p.Key, p.Value.Id)).OrderBy(p => p.Key, StringComparer.Ordinal);
        static IEnumerable<(string, string)> MovesOf(RestOfDevice rest) => rest.Moves.Concat(rest.Stranded).Select(m => (m.From, m.To)).OrderBy(m => m.From, StringComparer.Ordinal);
    }

    /// <summary>The devices with undecided settings, and where their sensors are now: on the device that has their ids, or where they moved.</summary>
    private static List<(TileDevice From, string To)> Undecided(SensorStore store) =>
    [
        .. store.Customizations.Swapped.Keys.Where(store.SensorsById.ContainsKey)
            .SelectMany(id => store.Customizations.SwappedAt(id).Where(e => !e.Settled)
                .Select(e => new TileDevice(store.SensorsById[id].HardwareId, e.Hardware, store.SensorsById[id].HardwareKind)))
            .Distinct().OrderBy(d => d.Id, StringComparer.Ordinal).Select(d => (d, IdNow(d, store) ?? d.Id)),
    ];

    /// <summary>The devices of sensors that were replaced by hand and whose settings couldn't go along, also when the rest is decided.</summary>
    private static List<(TileDevice From, string To)> StillWaiting(SensorStore store, AppSettings settings)
    {
        var set = store.Customizations.SettingsOf(settings);
        return
        [
            .. store.Customizations.Chosen.Where(c => !store.SensorsById.ContainsKey(c.Key) && store.SensorsById.ContainsKey(c.Value) && set.IsWaiting(c.Key))
                .Select(c => (From: DeviceOf(c.Key, store.Customizations), To: store.SensorsById[c.Value].HardwareId))
                .Where(g => g.From is not null).Select(g => (g.From!, g.To)).Distinct(),
        ];
    }

    private static string? IdNow(TileDevice device, SensorStore store) =>
        TiedHardware.Resolve(device.Id, device.Name, store.Sensors.Select(s => (s.HardwareId, s.GroupName)).Distinct());

    /// <summary>The short name of the device that has these ids now.</summary>
    private static string? TakerOf(TileDevice device, SensorStore store) =>
        store.Sensors.FirstOrDefault(s => s.HardwareId == device.Id) is { } taker ? DisplayNames.Short(taker.GroupName) : null;

    /// <summary>All known sensors of a device that is gone or has other ids now. Never one that only its successor has: that would match itself.</summary>
    private static List<GoneSensor> GoneOf(TileDevice from, SensorStore store, List<TileSpec> tiles)
    {
        var customizations = store.Customizations;
        var isElsewhere = IdNow(from, store) != from.Id;
        var gone = new List<GoneSensor>();
        foreach (var (id, known) in customizations.KnownSensors)
        {
            if ((store.SensorsById.TryGetValue(id, out var taker) ? taker.HardwareId : HardwareIdOf(id, customizations)) != from.Id)
            {
                continue;
            }

            if (taker is null)
            {
                if (TiedHardware.IsSame(from.Name, known.Hardware)) // else of a card that was there before or after it
                {
                    gone.Add(new(id, known.Name, known.Kind));
                }
            }
            else if (!TiedHardware.IsBareName(taker.GroupName) && customizations.SwappedAt(id).FirstOrDefault(e => SwappedSensors.IsOf(e, from.Name)) is { } swapped
                && (isElsewhere || TiedHardware.IsUnsure(from.Name, taker.GroupName)))
            {
                gone.Add(new(id, swapped.Name, swapped.Kind)); // also where the taker's name says no model, and could be the old one's
            }
            else if (!isElsewhere)
            {
                continue; // it still has it
            }
            else if (tiles.Exists(t => IsMissingIn(t, id, from, store)))
            {
                gone.Add(new(id, known.FirstName ?? known.Name, known.Kind)); // swapped before that was written down
            }
        }

        return gone;
    }

    /// <summary>The section is set to the old device, which it doesn't find.</summary>
    public static bool IsSectionOf(TileSpec spec, TileDevice from, string hardwareId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        return spec.Type == WidgetType.Section && TileDevices.Of(spec, store) is { } device && TileDevices.IsSame(from, device)
            && Sections.IsGone(spec, store.Sensors, store.Customizations.FirstHardware, out _)
            && store.Sensors.Any(s => s.HardwareId == hardwareId && s.HardwareKind == device.Kind);
    }

    /// <summary>The tile shows nothing for this sensor, and it was the old device's.</summary>
    public static bool IsMissingIn(TileSpec spec, string sensorId, TileDevice from, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        return !TileSpec.NeedsNoSensor(spec.Type) && spec.Sensors.Contains(sensorId) && TileDevices.SensorFor(spec, sensorId, store) is null
            && (!store.SensorsById.ContainsKey(sensorId) || (TileDevices.Of(spec, sensorId, store) is { } device && TileDevices.IsSame(from, device)));
    }

    private static string? HardwareIdOf(string sensorId, SensorCustomizationService customizations) =>
        customizations.FirstHardwareIdOf(sensorId) ?? SensorCounterparts.HardwareIdOf(sensorId);
}
