using System.Globalization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What the device cards need to know about a sensor (the app maps its live sensors to this).</summary>
/// <param name="HardwareName">"NVIDIA GeForce RTX 3060 Ti".</param>
/// <param name="OriginalName">The name the hardware reports (never the user's rename), so the rules recognize it.</param>
/// <param name="Name">The name shown elsewhere.</param>
/// <param name="IsHidden">Hidden by the user on the Sensors page: on no card and in no list.</param>
/// <param name="IsAdvanced">A reading few people want (a fixed limit, a distance): offered in the list, never on a card by itself.</param>
/// <param name="HasDelivered">It has given a reading at least once.</param>
/// <param name="HasTurned">A fan that has been seen turning; null = not known yet.</param>
/// <param name="NominalValue">Of a voltage rail: what it should be.</param>
/// <param name="BoardName">The motherboard's name, on any sensor (its sensors sit on a chip with a name of its own).</param>
public sealed record CardSensor(string Id, string HardwareId, string HardwareName, HardwareKind HardwareKind, SensorKind Kind, string OriginalName, string Name,
    bool IsHidden = false, bool IsAdvanced = false, bool HasDelivered = true, bool? HasTurned = null, double? NominalValue = null, string? BoardName = null);

/// <summary>How the readings of a <see cref="CardGroup"/> are drawn.</summary>
public enum CardGroupStyle
{
    Readings,

    /// <summary>The small grid with an entry per processor core.</summary>
    Cores,
}

/// <param name="Heading">The small heading above it; null = none.</param>
public sealed record CardGroup(string? Heading, CardGroupStyle Style, IReadOnlyList<string> SensorIds)
{
    /// <summary>Very many cores: the group starts closed, behind "Show 96 cores".</summary>
    public bool StartsFolded { get; init; }

    /// <summary>What a heading is known by in the saved order (<see cref="CardFlow.KeyOf"/>): "system", "voltages", "fans", "cores"; empty without a heading.</summary>
    public string Key { get; init; } = "";
}

/// <summary>One device's card on a <see cref="WidgetType.Devices"/> tile.</summary>
/// <param name="Key">The hardware's id, or <see cref="DeviceCards.BoardKey"/> or <see cref="DeviceCards.MemoryKey"/> where several devices share a card.</param>
/// <param name="KindText">"Processor"; empty when the title says it.</param>
/// <param name="AllSensorIds">Every reading that can be chosen for it, also advanced ones and those not shown.</param>
/// <param name="HiddenCount">Usable readings that aren't shown: without the advanced ones and headers with no fan on them.</param>
public sealed record DeviceCard(string Key, string Title, string KindText, IReadOnlyList<CardGroup> Groups, IReadOnlyList<string> AllSensorIds, int HiddenCount)
{
    /// <summary>The device's own name, whatever the user called it.</summary>
    public string Name { get; init; } = Title;

    /// <summary>Readings of other devices that the user put on it, also those switched off there.</summary>
    public IReadOnlyList<string> GuestIds { get; init; } = [];

    /// <summary>The headings of the other devices by their key ("#fans@board"): one that was dragged here with its readings has none of its own on this card.</summary>
    public IReadOnlyDictionary<string, string> OtherHeadings { get; init; } = new Dictionary<string, string>();

    /// <summary>The readings it has when nobody chose ("Standard selection").</summary>
    public IReadOnlyList<string> StandardSensorIds { get; init; } = [];

    /// <summary>What each of <see cref="AllSensorIds"/> is called on the card: "Temperature", "P-core 1"; no two are the same.</summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Which cards a <see cref="WidgetType.Devices"/> tile has, and which readings are on them. Pure; nothing about the devices found
/// is saved, only what the user changed.
/// </summary>
public static partial class DeviceCards
{
    public const string BoardKey = "board";
    public const string MemoryKey = "memory";

    /// <summary>The hardware id of the user's calculated sensors.</summary>
    private const string CalculatedId = "calc";

    /// <summary>A card without groups of its own starts with this many readings at most; the cores come on top.</summary>
    private const int MostReadings = 12;

    /// <summary>With more cores the group starts folded.</summary>
    private const int MostOpenCores = 32;
    private const int MostBoardTemperatures = 6;
    private const int MostBoardRails = 6;

    /// <summary>More chiplets than this (Threadripper) are one reading, the hottest.</summary>
    private const int MostChiplets = 4;

    /// <summary>A core's readings, best first: AMD's processors have no temperature per core.</summary>
    private static readonly SensorKind[] CoreKinds = [SensorKind.Temperature, SensorKind.Load, SensorKind.Clock];

    private static readonly string[] BoardVcoreNames = ["Vcore", "CPU Vcore", "CPU Core"];
    private static readonly string[] CpuVcoreNames = ["CPU Core", "Core (SVI2 TFN)", "VDDCR"];

    /// <summary>The cards in their order, without the devices switched off.</summary>
    public static IReadOnlyList<DeviceCard> Build(IReadOnlyList<CardSensor> sensors, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. All(sensors, spec).Where(c => spec.HiddenRows?.Contains(c.Key) != true)];
    }

    /// <summary>The devices switched off that are there now, for showing them again.</summary>
    public static IReadOnlyList<DeviceCard> Hidden(IReadOnlyList<CardSensor> sensors, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. All(sensors, spec).Where(c => spec.HiddenRows?.Contains(c.Key) == true)];
    }

    /// <summary><see cref="Build"/> and <see cref="Hidden"/> at once.</summary>
    public static (IReadOnlyList<DeviceCard> Shown, IReadOnlyList<DeviceCard> Hidden) Split(IReadOnlyList<CardSensor> sensors, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var cards = All(sensors, spec).ToLookup(c => spec.HiddenRows?.Contains(c.Key) == true);
        return ([.. cards[false]], [.. cards[true]]);
    }

    /// <summary>
    /// The card of one tile (<see cref="TileSpec.Hardware"/>); null while the device isn't there, also when another one has its id now. It can have readings of other
    /// devices, which the user put on it (<see cref="TileSpec.Rows"/>), and with <see cref="TileSpec.Only"/> it starts with those alone.
    /// </summary>
    /// <param name="key">The device; null = the tile's.</param>
    public static DeviceCard? CardFor(IReadOnlyList<CardSensor> sensors, TileSpec spec, string? key = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        key ??= spec.Hardware;
        var cards = All(sensors, spec.Only is null ? spec : new TileSpec { Rows = [.. spec.Only, .. spec.Rows ?? []], HiddenRows = spec.HiddenRows, Labels = spec.Labels });
        if (cards.Find(c => c.Key == key) is not { } card || DeviceTiles.IsAnother(spec, card))
        {
            return null;
        }

        var own = card.AllSensorIds.ToHashSet(StringComparer.Ordinal);
        var off = (spec.HiddenRows ?? []).ToHashSet(StringComparer.Ordinal);
        var guests = (spec.Rows ?? []).Distinct(StringComparer.Ordinal).Where(id => !own.Contains(id))
            .Select(id => (Id: id, Home: cards.Find(c => c.AllSensorIds.Contains(id)))).Where(g => g.Home is not null && !DeviceTiles.IsAnother(spec, g.Id, g.Home)).ToList();
        if (spec.Only is { } only)
        {
            // It has no headings, and one core by itself isn't small.
            List<string> standard = [.. only.Where(own.Contains).Distinct(StringComparer.Ordinal)];
            var shown = standard.Union((spec.Rows ?? []).Where(own.Contains), StringComparer.Ordinal).Where(id => !off.Contains(id)).ToList();
            var before = card.Groups.SelectMany(g => g.SensorIds).ToHashSet(StringComparer.Ordinal);
            var small = shown.Count == 1 ? [] : card.Groups.Where(g => g.Style == CardGroupStyle.Cores).SelectMany(g => g.SensorIds).Where(shown.Contains).ToHashSet(StringComparer.Ordinal);
            card = card with
            {
                Groups = GroupsOf(shown, small.Contains),
                StandardSensorIds = standard,
                HiddenCount = Math.Max(0, card.HiddenCount + before.Count(id => !shown.Contains(id)) - shown.Count(id => !before.Contains(id))),
            };
        }

        if (spec.Only is not null)
        {
            // Headed by its one reading or by what the user or its section calls it, the device small beside it.
            var heading = card.Title != card.Name ? card.Title : guests.Count == 0 && card.Groups is [{ SensorIds: [var alone] }] ? card.Labels[alone] : null;
            card = heading is null ? card : card with { Title = heading, KindText = card.Name };
        }

        // By their device too: two of them can have a heading of the same kind.
        var headings = cards.Where(c => c.Key != key).SelectMany(c => c.Groups.Where(g => g.Heading is not null).Select(g => (Key: CardFlow.KeyOf(g, c), g.Heading)))
            .DistinctBy(h => h.Key).ToDictionary(h => h.Key, h => h.Heading!, StringComparer.Ordinal);
        card = card with { OtherHeadings = headings };
        if (guests.Count == 0)
        {
            return card;
        }

        var labels = new Dictionary<string, string>(card.Labels, StringComparer.Ordinal);
        var taken = labels.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, home) in guests)
        {
            var label = $"{home!.Labels[id]}, {ShortNameOf(home)}";
            labels[id] = taken.Add(label) ? label : $"{home.Labels[id]}, {home.Title}";
        }

        // Before the first heading: below the last one they would seem to belong to it.
        List<string> added = [.. guests.Select(g => g.Id).Where(id => !off.Contains(id))];
        List<CardGroup> groups = [.. card.Groups];
        groups.InsertRange(groups.TakeWhile(g => g.Heading is null).Count(),
            GroupsOf(added, id => guests.Find(g => g.Id == id).Home!.Groups.Any(g => g.Style == CardGroupStyle.Cores && g.SensorIds.Contains(id))));
        List<string> ids = [.. guests.Select(g => g.Id)];
        return card with { Groups = groups, Labels = labels, AllSensorIds = [.. card.AllSensorIds, .. ids], GuestIds = ids };
    }

    private static List<CardGroup> GroupsOf(List<string> ids, Func<string, bool> isCore) =>
        [.. ids.GroupBy(isCore).OrderBy(g => g.Key).Select(g => new CardGroup(null, g.Key ? CardGroupStyle.Cores : CardGroupStyle.Readings, [.. g]))];

    /// <summary>Behind a reading on another device's card: "Core i9", "Motherboard", "RTX 3060 Ti", or the user's name for it.</summary>
    private static string ShortNameOf(DeviceCard card) =>
        card.Title != card.Name ? card.Title
        : card.Key == BoardKey ? "Motherboard"
        : card.Title.StartsWith("Core i", StringComparison.Ordinal) && card.Title.IndexOf('-', StringComparison.Ordinal) is > 0 and var dash ? card.Title[..dash] : card.Title;

    /// <summary>
    /// Saves which of a card's readings are shown: only what differs from the standard selection, so a later reading of the device
    /// (a fan that turns for the first time) still appears by itself. What was chosen before for a reading that isn't changed now
    /// stays, also while it makes no difference: the standard selection is another one when a sensor is late or a fan stands still.
    /// </summary>
    /// <param name="shownBefore">What was shown before; null = what is on the card.</param>
    public static void Choose(TileSpec spec, DeviceCard card, IEnumerable<string> shownIds, IEnumerable<string>? shownBefore = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(shownIds);
        var shown = shownIds.ToHashSet(StringComparer.Ordinal);
        var before = (shownBefore ?? card.Groups.SelectMany(g => g.SensorIds)).ToHashSet(StringComparer.Ordinal);
        var standard = card.StandardSensorIds.ToHashSet(StringComparer.Ordinal);
        var on = card.AllSensorIds.Where(id => shown.Contains(id) && !before.Contains(id)).ToHashSet(StringComparer.Ordinal);
        var off = before.Where(id => !shown.Contains(id)).ToHashSet(StringComparer.Ordinal);
        var guests = card.GuestIds.ToHashSet(StringComparer.Ordinal); // switched off they still live here, and can be switched on again
        List<string> rows = [.. (spec.Rows ?? []).Where(id => !off.Contains(id) || guests.Contains(id)).Union(card.AllSensorIds.Where(id => on.Contains(id) && !standard.Contains(id)))];
        List<string> hidden = [.. (spec.HiddenRows ?? []).Where(id => !on.Contains(id)).Union(card.StandardSensorIds.Concat(card.GuestIds).Where(off.Contains))];
        spec.Rows = rows.Count > 0 ? rows : null;
        spec.HiddenRows = hidden.Count > 0 ? hidden : null;
    }

    /// <summary>
    /// "P-core 1", "E-core 9" or "Core 1" for a core's reading, "Core 1, thread 2" for a further thread's; null for any other. The
    /// loads of an Intel processor with two kinds of core only have an overall number: <see cref="DeviceCard.Labels"/> knows the kind.
    /// </summary>
    public static string? ShortCoreName(string originalName)
    {
        ArgumentNullException.ThrowIfNull(originalName);
        return CoreName().Match(originalName) is { Success: true } match
            ? CoreText(match.Groups["type"].Value.ToUpperInvariant(), Number(match, "core"), Number(match, "thread")) : null;
    }

    // ── The devices. ──

    private static List<DeviceCard> All(IReadOnlyList<CardSensor> sensors, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var ticked = (spec.Rows ?? []).ToHashSet(StringComparer.Ordinal);
        var off = (spec.HiddenRows ?? []).ToHashSet(StringComparer.Ordinal);

        // What the user hid everywhere, or never gave a reading (an input without a probe), isn't there.
        var there = sensors.Where(s => !s.IsHidden && (s.HasDelivered || ticked.Contains(s.Id))).DistinctBy(s => s.Id, StringComparer.Ordinal).ToList();
        IEnumerable<List<CardSensor>> Each(params HardwareKind[] kinds) =>
            there.Where(s => kinds.Contains(s.HardwareKind) && s.HardwareId != CalculatedId).GroupBy(s => s.HardwareId, StringComparer.Ordinal).Select(g => g.ToList());

        var cards = new List<DeviceCard>();
        void Add(string key, string title, string kindText, List<CardSensor> device, List<CardSensor> standard, Func<CardSensor, int>? groupOf = null, string?[]? headings = null, HashSet<string>? twice = null)
        {
            if (device.Count > 0)
            {
                // The names of all its sensors, also hidden and silent ones, say which cores there are.
                var cores = device[0].HardwareKind != HardwareKind.Cpu ? [] : Cores(sensors.Where(s => s.HardwareId == device[0].HardwareId));
                cards.Add(Card(key, title, kindText, device, standard, cores, ticked, off, groupOf, headings, twice));
            }
        }

        // What the board's chip reads under the same name stays the chip's, also when the user hid it: not the same thing twice by
        // itself. It can be chosen, and a fan that only the controller sees turning is the controller's.
        var ofTheChip = sensors.Where(s => s.HardwareKind == HardwareKind.SuperIo && s.HasDelivered && s is not { Kind: SensorKind.Fan, HasTurned: false })
            .Select(s => (s.Kind, s.OriginalName)).ToHashSet();
        var board = there.Where(s => s.HardwareKind is HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController).ToList();
        var twice = board.Where(s => s.HardwareKind == HardwareKind.EmbeddedController && ofTheChip.Contains((s.Kind, s.OriginalName))).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var boardVcore = Pick(board.Where(s => s.HardwareKind == HardwareKind.SuperIo), SensorKind.Voltage, BoardVcoreNames);

        foreach (var cpu in Each(HardwareKind.Cpu))
        {
            Add(cpu[0].HardwareId, DisplayNames.Short(cpu[0].HardwareName), "Processor", cpu, Processor(cpu, sensors, boardVcore is null));
        }

        foreach (var gpu in GpuOrder.MainFirst(there.Where(s => s.HardwareKind == HardwareKind.Gpu), s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind, s.OriginalName)))
        {
            Add(gpu[0].HardwareId, DisplayNames.Short(gpu[0].HardwareName), GpuNames.IsIntegrated(gpu[0].HardwareName) ? "Integrated graphics" : "Graphics card", gpu, Graphics(gpu));
        }

        if (board.Count > 0)
        {
            var name = sensors.Select(s => s.BoardName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Motherboard)?.HardwareName;
            var standard = Board([.. board.Where(s => !twice.Contains(s.Id))], boardVcore);
            var hasPump = standard.Concat(board.Where(s => ticked.Contains(s.Id))).Any(s => IsPump(s) && !off.Contains(s.Id));
            Add(BoardKey, name ?? "Motherboard", name is null ? "" : "Motherboard", board, standard,
                s => s.Kind switch
                {
                    SensorKind.Temperature => 0,
                    SensorKind.Voltage => 1,
                    SensorKind.Fan or SensorKind.Control => 2,
                    _ => 3,
                },
                ["System", "Voltages", hasPump ? "Fans and pump" : "Fans", "Other"], twice);
        }

        foreach (var cooler in Each(HardwareKind.Cooler))
        {
            Add(cooler[0].HardwareId, cooler[0].HardwareName, "Liquid cooler", cooler,
                Everything([.. cooler.Where(s => s is not { Kind: SensorKind.Fan, HasTurned: false } || IsPump(s))], byKind: true)); // a pump that stands is worth seeing
        }

        var memory = there.Where(s => s.HardwareKind == HardwareKind.Memory && !s.HardwareName.Contains("Virtual", StringComparison.OrdinalIgnoreCase)).ToList();
        var sticks = memory.GroupBy(s => s.HardwareId, StringComparer.Ordinal).Count(g => !g.Any(s => s.Kind == SensorKind.Load || IsUsedMemory(s)));
        Add(MemoryKey, "Memory", sticks == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{sticks} stick{(sticks == 1 ? "" : "s")}"), memory, Memory(memory));

        foreach (var psu in Each(HardwareKind.Psu))
        {
            Add(psu[0].HardwareId, psu[0].HardwareName, "Power supply", psu, Everything(psu, byKind: true));
        }

        foreach (var drive in Each(HardwareKind.Storage))
        {
            Add(drive[0].HardwareId, drive[0].HardwareName, "Drive", drive, Drive(drive));
        }

        foreach (var adapter in Each(HardwareKind.Network).Where(a => !AdapterNames.IsVirtual(a[0].HardwareName) && a.Exists(s => s.Kind == SensorKind.Throughput)))
        {
            Add(adapter[0].HardwareId, adapter[0].HardwareName, "Network", adapter, Adapter(adapter));
        }

        foreach (var battery in Each(HardwareKind.Battery))
        {
            Add(battery[0].HardwareId, battery[0].HardwareName, "Battery", battery, Battery(battery));
        }

        foreach (var other in Each(HardwareKind.Other))
        {
            Add(other[0].HardwareId, other[0].HardwareName, "Device", other, Everything(other, byKind: false));
        }

        var calculated = there.Where(s => s.HardwareId == CalculatedId).ToList();
        Add(CalculatedId, "Calculated", "", calculated, Everything(calculated, byKind: false));

        return [.. CardOrder.Sort(Named(cards, spec), c => c.Key, spec.RowOrder)];
    }

    /// <summary>The user's headings; two devices of one name (two equal drives) are numbered by their ids, however the PC lists them.</summary>
    private static List<DeviceCard> Named(List<DeviceCard> cards, TileSpec spec)
    {
        var numbers = cards.GroupBy(c => c.Title, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .SelectMany(g => g.OrderBy(c => c.Key.Length).ThenBy(c => c.Key, StringComparer.Ordinal).Select((c, i) => (c.Key, Number: i + 1))).ToDictionary(x => x.Key, x => x.Number, StringComparer.Ordinal);
        return [.. cards.Select(c => spec.Labels is { } labels && labels.TryGetValue(c.Key, out var own) && !string.IsNullOrWhiteSpace(own) ? Numbered(c) with { Title = own.Trim() } : Numbered(c))];

        DeviceCard Numbered(DeviceCard card) => !numbers.TryGetValue(card.Key, out var n) ? card
            : string.Create(CultureInfo.InvariantCulture, $"{card.Title} #{n}") is var name ? card with { Title = name, Name = name } : card;
    }

    private static DeviceCard Card(string key, string title, string kindText, List<CardSensor> device, List<CardSensor> standard, Dictionary<string, Core> cores,
        HashSet<string> ticked, HashSet<string> off, Func<CardSensor, int>? groupOf, string?[]? headings, HashSet<string>? twice)
    {
        var standardIds = standard.Select(s => s.Id).ToList();
        var shown = standard.Concat(device.Where(s => ticked.Contains(s.Id) && !standardIds.Contains(s.Id))).Where(s => !off.Contains(s.Id)).ToList();

        var groups = shown.Where(s => !cores.ContainsKey(s.Id)).GroupBy(s => groupOf?.Invoke(s) ?? 0).OrderBy(g => g.Key)
            .Select(g => new CardGroup(headings?[g.Key], CardGroupStyle.Readings, [.. g.Select(s => s.Id)]) { Key = headings is null ? "" : BoardGroups[g.Key] }).ToList();

        // The entry of each core, then what else was chosen of the cores, by kind.
        var ofCores = shown.Where(s => cores.ContainsKey(s.Id)).ToList();
        var entry = standard.Where(s => cores.ContainsKey(s.Id)).GroupBy(s => s.Kind).OrderByDescending(g => g.Count()).Select(g => (SensorKind?)g.Key).FirstOrDefault();
        bool IsEntry(CardSensor s) => s.Kind == entry || standardIds.Contains(s.Id);
        foreach (var group in ofCores.GroupBy(s => IsEntry(s) ? null : (SensorKind?)s.Kind).OrderBy(g => g.Key is null ? 0 : 1).ThenBy(g => g.Key))
        {
            groups.Add(new CardGroup(CoresHeading(group.Key), CardGroupStyle.Cores,
                [.. group.OrderBy(s => cores[s.Id].Order).ThenBy(s => cores[s.Id].Thread).Select(s => s.Id)])
            {
                StartsFolded = group.Count() > MostOpenCores,
                Key = group.Key is null ? "cores" : "cores" + group.Key.Value.ToString().ToLowerInvariant(),
            });
        }

        var shownIds = shown.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        return new DeviceCard(key, title, kindText, groups, [.. device.Select(s => s.Id)], device.Count(s => IsUsable(s) && !shownIds.Contains(s.Id) && twice?.Contains(s.Id) != true))
        {
            StandardSensorIds = standardIds,
            Labels = LabelsOf(device, standardIds.ToHashSet(StringComparer.Ordinal), cores),
        };
    }

    /// <summary>The keys of the motherboard's headings, which can read "Fans" or "Fans and pump".</summary>
    private static readonly string[] BoardGroups = ["system", "voltages", "fans", "other"];

    private static string CoresHeading(SensorKind? kind) => kind switch
    {
        null => "Cores",
        SensorKind.Temperature => "Core temperatures",
        SensorKind.Load => "Core loads",
        SensorKind.Clock => "Core clocks",
        SensorKind.Voltage => "Core voltages",
        SensorKind.Power => "Core power",
        SensorKind.Factor => "Core multipliers",
        _ => "Other core readings",
    };

    // ── Which readings a card starts with. ──

    /// <param name="all">All sensors, also hidden ones: a core whose reading the user hid gets no other in its place.</param>
    private static List<CardSensor> Processor(List<CardSensor> cpu, IReadOnlyList<CardSensor> all, bool withVcore)
    {
        var chiplets = cpu.Where(s => s.Kind == SensorKind.Temperature && ChipletName().IsMatch(s.OriginalName)).ToList();
        List<CardSensor?> main =
        [
            CpuTemperature(cpu),
            Pick(cpu, SensorKind.Load, "CPU Total"),
            CpuPower(cpu),
            Pick(cpu, SensorKind.Temperature, "Core Max"),
            .. chiplets.Count is >= 2 and <= MostChiplets ? chiplets : [],
            chiplets.Count > MostChiplets ? Pick(cpu, SensorKind.Temperature, "CCDs Max (Tdie)") : null,
            Pick(cpu, SensorKind.Clock, "Cores (Average)"),
            withVcore ? Pick(cpu, SensorKind.Voltage, CpuVcoreNames) : null,
        ];

        // Every core, by its best reading. Of its threads' loads the first: the app shows the busiest thread's in its place.
        var withHidden = all.Where(s => s.HardwareId == cpu[0].HardwareId && s.HasDelivered && !s.IsAdvanced).DistinctBy(s => s.Id, StringComparer.Ordinal).ToList();
        var cores = Cores(all.Where(s => s.HardwareId == cpu[0].HardwareId));
        var entries = withHidden.Where(s => cores.TryGetValue(s.Id, out var core) && core.IsCertain && CoreKinds.Contains(s.Kind))
            .GroupBy(s => cores[s.Id].Order).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(s => Array.IndexOf(CoreKinds, s.Kind)).ThenBy(s => cores[s.Id].Thread).First())
            .Where(s => !s.IsHidden);
        return [.. main.OfType<CardSensor>().Distinct(), .. entries];
    }

    private static CardSensor? CpuTemperature(List<CardSensor> cpu) =>
        Pick(cpu, SensorKind.Temperature, [.. CoolerScreenLayout.CpuTemperatureNames])
        ?? cpu.Find(s => IsMeasured(s) && s.Kind == SensorKind.Temperature && !CpuTemperatures.IsOtherPart(s.OriginalName) && !CoreName().IsMatch(s.OriginalName));

    private static CardSensor? CpuPower(List<CardSensor> cpu) => Pick(cpu, SensorKind.Power, "CPU Package", "Package");

    private static List<CardSensor> Graphics(List<CardSensor> gpu)
    {
        var fans = gpu.Where(s => s.Kind == SensorKind.Fan).ToList();
        return Few(
        [
            GpuTemperature(gpu),
            Pick(gpu, SensorKind.Temperature, "GPU Hot Spot"),
            Pick(gpu, SensorKind.Temperature, "GPU Memory Junction", "GPU Memory"),
            GpuLoad(gpu),
            GpuMemory(gpu),
            GpuPower(gpu),
            Pick(gpu, SensorKind.Clock, "GPU Core"),
            .. fans.Count > 0 ? fans : gpu.Where(s => s.Kind == SensorKind.Control && IsMeasured(s)),
        ]);
    }

    private static CardSensor? GpuTemperature(List<CardSensor> gpu) => Pick(gpu, SensorKind.Temperature, [.. CoolerScreenLayout.GpuTemperatureNames]);

    private static CardSensor? GpuLoad(List<CardSensor> gpu) => Pick(gpu, SensorKind.Load, "GPU Core", "D3D 3D");

    private static CardSensor? GpuPower(List<CardSensor> gpu) => Pick(gpu, SensorKind.Power, [.. GpuNames.PowerOrCoreNames]);

    /// <summary>In percent where the card says so (on AMD's cards that name is another reading, <see cref="GpuNames.ReadingName"/>), else how much.</summary>
    private static CardSensor? GpuMemory(List<CardSensor> gpu) =>
        Pick(gpu.Where(s => GpuNames.ReadingName(s.Id, s.Kind, s.OriginalName) == s.OriginalName), SensorKind.Load, "GPU Memory")
        ?? Pick(gpu, SensorKind.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used");

    private static List<CardSensor> Board(List<CardSensor> board, CardSensor? vcore)
    {
        var usable = board.Where(IsMeasured).ToList();

        // Of a board nobody named the inputs of, the first few are better than none.
        var temperatures = usable.Where(s => s.Kind == SensorKind.Temperature && !SlotInput().IsMatch(s.OriginalName)).ToList();
        var named = temperatures.Where(s => s.Name != s.OriginalName || !UnnamedInput().IsMatch(s.OriginalName)).ToList();

        // A second chip measures the same rails again.
        var rails = usable.Where(s => s is { Kind: SensorKind.Voltage, NominalValue: not null } && s != vcore).DistinctBy(s => s.OriginalName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(s => s.NominalValue).ThenBy(s => s.OriginalName.StartsWith('+') ? 0 : 1).ToList();
        return
        [
            .. (named.Count > 0 ? named : temperatures).Take(MostBoardTemperatures),
            .. rails.Where(s => !VoltageRails.IsBattery(s.NominalValue!.Value)).Take(MostBoardRails),
            .. vcore is null ? [] : new[] { vcore },
            .. rails.Where(s => VoltageRails.IsBattery(s.NominalValue!.Value)).Take(1),
            .. usable.Where(s => s is { Kind: SensorKind.Fan, HasTurned: not false }).OrderBy(s => IsPump(s) ? 0 : 1).Take(MostReadings),
        ];
    }

    private static List<CardSensor> Memory(List<CardSensor> memory) => Few(
    [
        memory.Find(s => s.Kind == SensorKind.Load && IsMeasured(s)) ?? memory.Find(IsUsedMemory),
        .. memory.Where(s => s.Kind == SensorKind.Temperature && IsMeasured(s)).GroupBy(s => s.HardwareId, StringComparer.Ordinal).Select(g => g.MinBy(s => s.OriginalName.Length)),
    ]);

    private static List<CardSensor> Drive(List<CardSensor> drive) => Few(
    [
        Pick(drive, SensorKind.Temperature, "Composite Temperature", "Temperature") ?? drive.Find(s => s.Kind == SensorKind.Temperature && IsMeasured(s)),
        drive.Find(s => s.Kind == SensorKind.Load && IsMeasured(s) && Has(s, "Used")),
        drive.Find(s => s.Kind == SensorKind.Throughput && IsMeasured(s) && Has(s, "Read")),
        drive.Find(s => s.Kind == SensorKind.Throughput && IsMeasured(s) && Has(s, "Write")),
    ]);

    private static List<CardSensor> Adapter(List<CardSensor> adapter) => Few(
    [
        adapter.Find(s => s.Kind == SensorKind.Throughput && Has(s, "Download")),
        adapter.Find(s => s.Kind == SensorKind.Throughput && Has(s, "Upload")),
    ]);

    private static List<CardSensor> Battery(List<CardSensor> battery) => Few(
    [
        battery.Find(s => s.Kind == SensorKind.Level && IsMeasured(s) && Has(s, "Charge")),
        battery.Find(s => s.Kind == SensorKind.Power && IsMeasured(s)),
        battery.Find(s => s.Kind == SensorKind.TimeSpan && IsMeasured(s)),
        battery.Find(s => s.Kind == SensorKind.Level && IsMeasured(s) && Has(s, "Degradation")),
    ]);

    /// <summary>All there is, up to <see cref="MostReadings"/>; without the duty of a fan whose speed is there, and without running times.</summary>
    /// <param name="byKind">Temperatures, fans and power before the rest; false = as the device lists them.</param>
    private static List<CardSensor> Everything(List<CardSensor> device, bool byKind)
    {
        var fans = device.Where(s => s.Kind == SensorKind.Fan).Select(s => s.OriginalName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usable = device.Where(s => IsMeasured(s) && !(byKind && s.Kind == SensorKind.TimeSpan) && !(s.Kind == SensorKind.Control && fans.Contains(s.OriginalName)));
        return [.. (byKind ? usable.OrderBy(Rank) : usable).Take(MostReadings)];

        static int Rank(CardSensor s) => s.Kind switch
        {
            SensorKind.Temperature => 0,
            SensorKind.Fan => 1,
            SensorKind.Power => 2,
            SensorKind.Load or SensorKind.Level => 3,
            SensorKind.Voltage => 4,
            _ => 5,
        };
    }

    // ── What they are called on the card, where the device's name stands above. ──

    private static Dictionary<string, string> LabelsOf(List<CardSensor> device, HashSet<string> standard, Dictionary<string, Core> cores)
    {
        var temperature = device[0].HardwareKind switch { HardwareKind.Cpu => CpuTemperature(device), HardwareKind.Gpu => GpuTemperature(device), _ => null };
        var power = device[0].HardwareKind switch { HardwareKind.Cpu => CpuPower(device), HardwareKind.Gpu => GpuPower(device), _ => null };
        var gpuMemory = device[0].HardwareKind == HardwareKind.Gpu ? GpuMemory(device) : null;
        var gpuLoad = device[0].HardwareKind == HardwareKind.Gpu ? GpuLoad(device) : null;
        var oneFan = device.Count(s => s.Kind == SensorKind.Fan) == 1;

        string Short(CardSensor s)
        {
            if (s.Name != s.OriginalName)
            {
                return s.Name; // the user's, or a stick's by its slot
            }

            if (cores.TryGetValue(s.Id, out var core))
            {
                return CoreText(core.Type, core.Number, core.Thread) + (standard.Contains(s.Id) ? "" : KindWord(s.Kind));
            }

            var name = GpuNames.ReadingName(s.Id, s.Kind, s.OriginalName);
            return s.HardwareKind switch
            {
                _ when s == temperature => "Temperature",
                _ when s == power => name == GpuNames.CorePower ? "Core power" : "Power",
                HardwareKind.Cpu => (name, s.Kind) switch
                {
                    ("CPU Total", _) => "Load",
                    ("CPU Core Max", _) => "Busiest thread",
                    ("Core Max", _) => "Hottest core",
                    ("Core Average", _) => "Average core",
                    ("CCDs Max (Tdie)", _) => "Hottest CCD",
                    ("Cores (Average)", _) => "Average clock",
                    (_, SensorKind.Voltage) when CpuVcoreNames.Contains(name) => "Core voltage",
                    _ when ChipletName().Match(name) is { Success: true } chiplet => $"CCD {chiplet.Groups[1].Value}",
                    _ => name,
                },
                HardwareKind.Gpu => (name, s.Kind) switch
                {
                    _ when s == gpuMemory => "Memory used",
                    _ when s == gpuLoad => "Load",
                    (GpuNames.MemoryActivity, _) => "Memory activity",
                    ("GPU Core", SensorKind.Clock) => "Core clock",
                    ("GPU Core", SensorKind.Voltage) => "Core voltage",
                    ("GPU Hot Spot", _) => "Hot spot",
                    ("GPU Memory Junction", _) => "Memory junction",
                    ("GPU Memory", SensorKind.Temperature) => "Memory chips",
                    ("GPU Memory", SensorKind.Clock) => "Memory clock",
                    ("GPU Memory Used", _) => "VRAM used",
                    (_, SensorKind.Fan) when oneFan => "Fan",
                    _ => name.StartsWith("GPU ", StringComparison.Ordinal) && name.Length > 4 ? char.ToUpperInvariant(name[4]) + name[5..] : name,
                },
                HardwareKind.Memory => (name, s.Kind) switch
                {
                    ("Memory", SensorKind.Load) => "Used",
                    ("Memory Used", _) => "Memory used",
                    ("Memory Available", _) => "Available",
                    _ => name,
                },
                HardwareKind.Storage => name switch
                {
                    "Composite Temperature" => "Temperature",
                    "Used Space" => "Used space",
                    "Read Rate" => "Read",
                    "Write Rate" => "Write",
                    _ => name,
                },
                HardwareKind.Network => name switch
                {
                    "Download Speed" => "Download",
                    "Upload Speed" => "Upload",
                    _ => name,
                },
                HardwareKind.Battery => name switch
                {
                    "Charge Level" => "Charge",
                    "Degradation Level" => "Wear",
                    "Remaining Time (Estimated)" => "Time left",
                    _ => name,
                },
                HardwareKind.Cooler => StatusNames.InList(OfCooler(s), s.Kind, s.HardwareKind),
                _ => StatusNames.InList(name, s.Kind, s.HardwareKind),
            };
        }

        // The readings of the standard selection first, so that ticking others never changes their names.
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chips = device.Select(s => s.HardwareId).Distinct(StringComparer.Ordinal).Skip(1).Any();
        var kinds = device.Select(s => (Label: Short(s), s.Kind)).Distinct().ToLookup(x => x.Label, x => x.Kind, StringComparer.OrdinalIgnoreCase);
        foreach (var s in device.OrderBy(s => standard.Contains(s.Id) ? 0 : 1))
        {
            // A name twice: say which kind of reading, or which of the board's chips.
            var label = Short(s);
            string[] names = kinds[label].Skip(1).Any() ? [label, label + KindWord(s.Kind)] : [label];
            string[] choices = [.. names, .. chips ? names.Select(n => $"{n} ({s.HardwareName})") : []];
            var free = choices.FirstOrDefault(c => !taken.Contains(c));
            for (var n = 2; free is null; n++)
            {
                var numbered = string.Create(CultureInfo.InvariantCulture, $"{label} ({n})");
                free = taken.Contains(numbered) ? null : numbered;
            }

            taken.Add(free);
            result[s.Id] = free;
        }

        return result;
    }

    /// <summary>FanControl names a cooler's readings with the device: "Lian Li GA II LCD Pump RPM" is its "Pump".</summary>
    private static string OfCooler(CardSensor s)
    {
        var name = s.OriginalName;
        name = name.StartsWith(s.HardwareName + " ", StringComparison.OrdinalIgnoreCase) ? name[(s.HardwareName.Length + 1)..] : name;
        return s.Kind == SensorKind.Fan && name.EndsWith(" RPM", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private static string KindWord(SensorKind kind) => kind switch
    {
        SensorKind.Fan => " speed",
        SensorKind.Control => " duty",
        SensorKind.Data or SensorKind.SmallData => " size",
        SensorKind.Throughput => " rate",
        SensorKind.TimeSpan => " time",
        SensorKind.Factor => " multiplier",
        SensorKind.TemperatureDifference => " difference",
        SensorKind.Other => "",
        _ => " " + kind.ToString().ToLowerInvariant(),
    };

    // ── The cores. ──

    /// <param name="Order">P-cores first, then E-cores.</param>
    /// <param name="IsCertain">False for a reading of the count that doesn't agree with the other one: such a core would be there twice.</param>
    private readonly record struct Core(string Type, int Number, int Thread, int Order, bool IsCertain);

    /// <summary>
    /// The core of each per-core reading. With both kinds of core, Intel's clocks and temperatures say which ("P-Core #1",
    /// "E-Core #1") while the loads count all cores through, P-cores first. Without the driver there are only loads, and nothing
    /// says which kind a core is: they are "Core 1" to "Core 24". So they are where the two counts don't agree: then the count
    /// with more readings to show is taken, of two equal ones the loads.
    /// </summary>
    /// <param name="processor">All of its sensors, also those the user hid and those that haven't delivered: one that is late must not number the others anew.</param>
    private static Dictionary<string, Core> Cores(IEnumerable<CardSensor> processor)
    {
        var parsed = processor.DistinctBy(s => s.Id, StringComparer.Ordinal).Select(s => (s.Id, Match: CoreName().Match(s.OriginalName), IsThere: s.HasDelivered && !s.IsAdvanced && CoreKinds.Contains(s.Kind))).Where(x => x.Match.Success)
            .Select(x => (x.Id, x.IsThere, Type: x.Match.Groups["type"].Value.ToUpperInvariant(), Number: Number(x.Match, "core"), Thread: Number(x.Match, "thread"))).ToList();
        var plain = parsed.Where(x => x.Type.Length == 0).ToList();
        List<(string Type, int Number)> typed = [.. parsed.Where(x => x.Type.Length > 0).Select(x => (x.Type, x.Number)).Distinct()
            .OrderBy(c => c.Type switch { "P" => 0, "E" => 1, _ => 2 }).ThenBy(c => c.Number)];
        var places = typed.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        var numbers = plain.Select(x => x.Number).Distinct().ToList();
        var agree = typed.Count > 0 && numbers.TrueForAll(n => n >= 1 && n <= typed.Count) && (numbers.Count == 0 || numbers.Count == typed.Count);
        var plainIsWhole = plain.Where(x => x.IsThere).Select(x => x.Number).Distinct().Count()
            >= parsed.Where(x => x.IsThere && x.Type.Length > 0).Select(x => (x.Type, x.Number)).Distinct().Count();
        return parsed.ToDictionary(x => x.Id, x =>
            x.Type.Length > 0 ? new Core(x.Type, x.Number, x.Thread, places[(x.Type, x.Number)], agree || !plainIsWhole)
            : agree ? new Core(typed[x.Number - 1].Type, typed[x.Number - 1].Number, x.Thread, x.Number - 1, true)
            : new Core("", x.Number, x.Thread, x.Number, plainIsWhole), StringComparer.Ordinal);
    }

    private static string CoreText(string type, int number, int thread) =>
        string.Create(CultureInfo.InvariantCulture, $"{(type.Length == 0 ? "Core" : type + "-core")} {number}{(thread > 1 ? $", thread {thread}" : "")}");

    private static int Number(Match match, string group) =>
        match.Groups[group] is { Success: true } g ? int.Parse(g.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : 0;

    // ── Finding a reading. ──

    /// <summary>The first name there is, in the order of the names; also an advanced one, as it was asked for by name.</summary>
    private static CardSensor? Pick(IEnumerable<CardSensor> sensors, SensorKind kind, params string[] names)
    {
        var all = sensors.Where(s => s.Kind == kind).ToList();
        return names.Select(n => all.Find(s => s.OriginalName.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(s => s is not null);
    }

    private static List<CardSensor> Few(IEnumerable<CardSensor?> sensors) => [.. sensors.OfType<CardSensor>().Distinct().Take(MostReadings)];

    private static bool IsMeasured(CardSensor s) => !s.IsAdvanced && (s.Kind != SensorKind.Temperature || TemperatureNames.IsRealTemperature(s.OriginalName));

    private static bool IsUsable(CardSensor s) => !s.IsAdvanced && s.HasDelivered
        && !(s is { Kind: SensorKind.Fan, HasTurned: false } && s.HardwareKind is HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController);

    private static bool IsPump(CardSensor s) => s.Kind == SensorKind.Fan && PumpNames.IsPump(s.OriginalName, s.Name);

    private static bool IsUsedMemory(CardSensor s) => s.Kind == SensorKind.Data && Has(s, "Used");

    private static bool Has(CardSensor s, string text) => s.OriginalName.Contains(text, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(?:CPU )?(?:(?<type>[PE])-)?Core #(?<core>[0-9]{1,5})(?: Thread #(?<thread>[0-9]{1,5}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreName();

    [GeneratedRegex(@"^CCD([0-9]{1,2}) \(Tdie\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChipletName();

    /// <summary>"Temperature #3": the chip's input, of which nobody knows what it measures.</summary>
    [GeneratedRegex(@"^Temperature #[0-9]{1,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnnamedInput();

    /// <summary>"PCIe x1" of MSI's boards: often colder than the room, so likely no probe at all. Still offered in the list.</summary>
    [GeneratedRegex(@"^PCIe x1$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SlotInput();
}
