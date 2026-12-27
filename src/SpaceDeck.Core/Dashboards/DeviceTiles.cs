using SpaceDeck.Core.Customization;

namespace SpaceDeck.Core.Dashboards;

/// <summary>The tiles of a dashboard with a tile per device ("All devices"): where they go, and which are missing. Pure.</summary>
public static class DeviceTiles
{
    /// <summary>Three beside each other.</summary>
    public const int ColSpan = 4;

    /// <summary>The line above a card with its heading, and the line with "Choose rows…" below it.</summary>
    public const double HeadHeight = 46, FootHeight = 34;

    /// <summary>The width of a card at the usual size of the grid.</summary>
    private const double CardWidth = (ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx;

    /// <summary>
    /// The one tile with all devices of the first version (<see cref="IsForAll"/>) as a tile for each: in its order, with its
    /// choices, headings and colours, in columns of about the same height from its place on.
    /// </summary>
    /// <param name="cards">What it shows, in its order (<see cref="DeviceCards.Build"/>).</param>
    /// <param name="hidden">The devices switched off on it: no tile.</param>
    public static IReadOnlyList<TileSpec> Separate(TileSpec all, IReadOnlyList<DeviceCard> cards, IReadOnlyList<DeviceCard> hidden)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(hidden);
        List<TileSpec> tiles = [.. cards.Select(card =>
        {
            var tile = New(card);
            TakeOver(tile, card, all);
            TakeColours(tile, all);
            return tile;
        })];

        var columns = Math.Max(1, all.ColSpan / ColSpan);
        var left = Math.Min(all.Col, GridLayout.Columns - (columns * ColSpan));
        var flow = CardColumns.Balance([.. tiles.Select(t => ((double)t.RowSpan * GridLayout.RowPitchPx) - CardColumns.Gap)], columns);
        for (var c = 0; c < flow.Count; c++)
        {
            var row = all.Row;
            foreach (var i in flow[c])
            {
                (tiles[i].Col, tiles[i].Row) = (left + (c * ColSpan), row);
                row += tiles[i].RowSpan;
            }
        }

        return tiles;
    }

    /// <summary>What <paramref name="all"/> has saved for this device, also for a reading of it that isn't there now.</summary>
    private static void TakeOver(TileSpec tile, DeviceCard card, TileSpec all)
    {
        List<string>? Own(List<string>? ids) => ids?.Where(id => IsOf(card, id)).ToList() is { Count: > 0 } own ? own : null;
        tile.Rows = Own(all.Rows);
        tile.HiddenRows = Own(all.HiddenRows);
        tile.Labels = all.Labels?.GetValueOrDefault(card.Key) is { } heading ? new(StringComparer.Ordinal) { [card.Key] = heading } : null;
    }

    private static void TakeColours(TileSpec tile, TileSpec from)
    {
        tile.KindColours = from.KindColours is null ? null : new(from.KindColours, StringComparer.Ordinal);
        tile.OneColour = from.OneColour;
    }

    /// <summary>One of the card's readings, or of the same hardware: a sensor's id is its hardware's with two more parts.</summary>
    private static bool IsOf(DeviceCard card, string id) =>
        card.AllSensorIds.Contains(id) || (HardwareOf(id) is { Length: > 0 } hardware && card.AllSensorIds.Any(own => HardwareOf(own) == hardware));

    private static string HardwareOf(string id)
    {
        var kind = id.LastIndexOf('/') is > 0 and var name ? id.LastIndexOf('/', name - 1) : -1;
        return kind > 0 ? id[..kind] : "";
    }

    /// <summary>The first version's tile with all devices, also what "All devices" makes while no sensors are known.</summary>
    public static bool IsForAll(TileSpec tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return tile is { Type: WidgetType.Devices, Hardware: null };
    }

    /// <summary>
    /// Puts <see cref="Separate"/>'s tiles in the place of <paramref name="all"/>, which is on the dashboard, and notes the
    /// devices. The other tiles stay where they are: where the new ones have no room between them they go below.
    /// </summary>
    public static void Replace(DashboardDocument doc, TileSpec all, IReadOnlyList<DeviceCard> cards, IReadOnlyList<DeviceCard> hidden)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var tiles = Separate(all, cards, hidden);
        var at = doc.Tiles.IndexOf(all);
        if (at < 0)
        {
            return;
        }

        doc.Tiles.RemoveAt(at);
        if (tiles.Any(t => doc.Tiles.Any(o => CellRect.Of(o).Overlaps(CellRect.Of(t)))))
        {
            var down = doc.Tiles.Max(t => CellRect.Of(t).Bottom) - all.Row;
            foreach (var tile in tiles)
            {
                tile.Row += down;
            }
        }

        doc.Tiles.InsertRange(at, tiles);

        // Also a hidden one that is gone at the moment: among its hidden rows is its key, and a sensor's id does no harm there.
        List<DeviceCard> known = [.. cards, .. hidden];
        Note(doc, [.. known.Select(c => c.Key), .. all.HiddenRows ?? []]);
        bool IsLate(string id) => !known.Exists(c => c.Key == id || IsOf(c, id));
        if (new[] { all.Rows, all.HiddenRows, all.RowOrder, all.Labels?.Keys.ToList() }.Any(ids => ids?.Exists(IsLate) == true))
        {
            doc.LateDevices = all.Clone();
            known.ForEach(c => Taken(doc.LateDevices, c));
        }
    }

    /// <summary>What was taken over for a device isn't taken a second time: the user may have changed it since.</summary>
    private static void Taken(TileSpec late, DeviceCard card)
    {
        late.Rows?.RemoveAll(id => IsOf(card, id));
        late.HiddenRows?.RemoveAll(id => IsOf(card, id));
    }

    /// <summary>A tile for a device in the column that ends first, below everything there, in the colours of the dashboard's other device tiles.</summary>
    public static TileSpec TileFor(DeviceCard card, DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return TileFor(card, doc.Tiles);
    }

    /// <summary>A tile with one reading of a device, dragged out of its card: the caller gives it its place.</summary>
    public static TileSpec TileWith(string sensorId, DeviceCard card, DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var tile = TileFor(card, doc);
        tile.Only = [sensorId];
        tile.RowSpan = RowsFor(card with { Groups = [new CardGroup(null, CardGroupStyle.Readings, [sensorId])] }, tile, CardWidth);
        return tile;
    }

    /// <summary>The tile's device had this id, and now another one has it: the drives are numbered anew when one is added or taken out.</summary>
    internal static bool IsAnother(TileSpec tile, DeviceCard card) =>
        tile.HardwareName is { } name && card.Key == tile.Hardware && HasNumber(card.Key) && !TiedHardware.IsSame(WithoutNumber(name), WithoutNumber(card.Name));

    /// <summary>The same for a reading of another device on a card, which is known by the name its device had when it came there.</summary>
    internal static bool IsAnother(TileSpec tile, string guestId, DeviceCard home) =>
        tile.SensorDevices?.GetValueOrDefault(guestId) is { } name && HasNumber(home.Key) && !TiedHardware.IsSame(WithoutNumber(name), WithoutNumber(home.Name));

    /// <summary>There is one motherboard and one memory, whatever it is called.</summary>
    private static bool HasNumber(string key) => key is not (DeviceCards.BoardKey or DeviceCards.MemoryKey);

    /// <summary>"Samsung SSD 980 1TB #2" is told from its twin by a number that comes and goes with the other one.</summary>
    private static string WithoutNumber(string name) =>
        name.LastIndexOf(" #", StringComparison.Ordinal) is > 0 and var at && name.AsSpan(at + 2) is { Length: > 0 } number && !number.ContainsAnyExceptInRange('0', '9') ? name[..at] : name;

    /// <summary>
    /// A device that has another id now takes its tiles along, with all they have saved. One that is gone leaves its tile, and
    /// what has its id now is a new device (<see cref="Missing"/>). For any dashboard.
    /// </summary>
    /// <returns>The tiles that changed.</returns>
    public static IReadOnlyList<TileSpec> FollowDevices(DashboardDocument doc, IReadOnlyList<DeviceCard> cards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(cards);
        var tiles = doc.Tiles.Where(t => t is { Type: WidgetType.Devices, Hardware: { } key } && HasNumber(key)).ToList();
        var taken = tiles.Where(t => cards.Any(c => c.Key == t.Hardware && !IsAnother(t, c))).Select(t => t.Hardware!).ToHashSet(StringComparer.Ordinal);

        // Only what can't be mistaken: one old device, by a name that says the model, for one new one, and neither id is in use for another.
        // Whatever isn't clear stays "Not found", which loses nothing.
        var free = cards.Where(c => HasNumber(c.Key) && !taken.Contains(c.Key) && TiedHardware.IsRealName(c.Name)).ToList();
        var pairs = tiles.GroupBy(t => t.Hardware!, StringComparer.Ordinal).Where(g => !taken.Contains(g.Key) && g.Select(t => t.HardwareName).Distinct().Count() == 1)
            .Select(g => (From: g.Key, Name: g.First().HardwareName ?? "")).Where(old => TiedHardware.IsRealName(WithoutNumber(old.Name)))
            .SelectMany(old => free.Where(c => c.Key != old.From && TiedHardware.IsSame(WithoutNumber(old.Name), WithoutNumber(c.Name))).Select(c => (old.From, To: c.Key))).ToList();
        pairs = [.. pairs.Where(p => pairs.Count(o => o.From == p.From) == 1 && pairs.Count(o => o.To == p.To) == 1)];
        while (pairs.Find(p => !pairs.Exists(o => o.From == p.To) && doc.Tiles.Exists(t => t.Hardware != p.To && Ids(t).Any(id => IsUnder(id, p.To)))) is { From: not null } mixed)
        {
            pairs.Remove(mixed); // readings of what had that id before are still on other cards
        }

        if (pairs.Count == 0)
        {
            return [];
        }

        string To(string id) => pairs.Find(p => IsUnder(id, p.From)) is { From: { } from, To: var to } ? to + id[from.Length..] : id;
        var changed = doc.Tiles.Where(t => t.Type == WidgetType.Devices && Ids(t).Any(id => To(id) != id)).ToList();
        foreach (var tile in changed)
        {
            (tile.Rows, tile.HiddenRows, tile.Only, tile.RowOrder) = (All(tile.Rows), All(tile.HiddenRows), All(tile.Only), All(tile.RowOrder));
            (tile.ReadingSizes, tile.Labels, tile.SensorDevices, tile.Hardware) = (Keys(tile.ReadingSizes), Keys(tile.Labels), Keys(tile.SensorDevices), To(tile.Hardware!));
        }

        doc.DeviceKeys?.RemoveAll(k => pairs.Exists(p => p.From == k)); // free: what has it now is new here
        return changed;

        List<string>? All(List<string>? ids) => ids?.Select(To).Distinct(StringComparer.Ordinal).ToList();
        Dictionary<string, string>? Keys(Dictionary<string, string>? map) => map?.DistinctBy(p => To(p.Key)).ToDictionary(p => To(p.Key), p => p.Value, StringComparer.Ordinal);
    }

    private static bool IsUnder(string id, string hardware) => id == hardware || id.StartsWith(hardware + "/", StringComparison.Ordinal);

    /// <summary>Every device and sensor a tile names.</summary>
    private static IEnumerable<string> Ids(TileSpec tile) => tile.Type != WidgetType.Devices ? []
        : new[] { tile.Rows, tile.HiddenRows, tile.Only, tile.RowOrder, tile.ReadingSizes?.Keys.ToList(), tile.Labels?.Keys.ToList(), tile.SensorDevices?.Keys.ToList() }.SelectMany(ids => ids ?? []).Append(tile.Hardware ?? "");

    /// <summary>
    /// The tiles for devices that this dashboard hasn't had yet: only on one with <see cref="DashboardDocument.DeviceKeys"/>,
    /// where they are noted. The tiles still have to be added, and to make room: one that had a place among the others before
    /// (<see cref="DashboardDocument.LateDevices"/>) stands below the one it followed.
    /// </summary>
    /// <param name="cards">All devices there are, with their standard selection.</param>
    /// <param name="cardFor">The card of a tile with its choices, for its height.</param>
    public static IReadOnlyList<TileSpec> Missing(DashboardDocument doc, IReadOnlyList<DeviceCard> cards, Func<TileSpec, DeviceCard?>? cardFor = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(cards);
        if (doc.DeviceKeys is null || doc.Tiles.Any(IsForAll))
        {
            return [];
        }

        // Noted by its id; where another device's tile has that id, also by its name.
        var its = doc.Tiles.Where(t => t.Type == WidgetType.Devices).ToLookup(t => t.Hardware!, StringComparer.Ordinal);
        bool IsNew(DeviceCard card) => !its[card.Key].Any(t => !IsAnother(t, card)) && !doc.DeviceKeys.Contains(its[card.Key].Any() ? NamedKey(card) : card.Key);
        List<TileSpec> tiles = [.. doc.Tiles];
        foreach (var card in cards.Where(IsNew).ToList())
        {
            var tile = TileFor(card, tiles);
            if (doc.LateDevices is { } late)
            {
                TakeOver(tile, card, late);
                Taken(late, card);
                if (!tiles.Exists(t => t.Type == WidgetType.Devices))
                {
                    TakeColours(tile, late); // else those of the others, which the user may have changed since
                }

                tile.RowSpan = RowsFor(cardFor?.Invoke(tile) ?? card, tile, CardWidth);
                if (late.RowOrder?.IndexOf(card.Key) is >= 0 and var place)
                {
                    var before = late.RowOrder.Take(place).Reverse().Select(key => tiles.Find(t => t.Type == WidgetType.Devices && t.Hardware == key && t.Only is null)).FirstOrDefault(t => t is not null);
                    (tile.Col, tile.Row) = before is null ? (0, tiles.Where(t => t.Type == WidgetType.Devices).Select(t => t.Row).DefaultIfEmpty(0).Min())
                        : (Math.Min(before.Col, GridLayout.Columns - ColSpan), before.Row + before.RowSpan);
                }
            }

            tiles.Add(tile);
        }

        TakeLateReadings(doc, cards, cardFor);
        Note(doc, [.. cards.Select(c => c.Key), .. cards.Where(c => its[c.Key].Any(t => IsAnother(t, c))).Select(NamedKey)]);
        return tiles[doc.Tiles.Count..];
    }

    /// <summary>A part of a card that came late: the motherboard's second chip. Its card has a tile already.</summary>
    private static void TakeLateReadings(DashboardDocument doc, IReadOnlyList<DeviceCard> cards, Func<TileSpec, DeviceCard?>? cardFor)
    {
        foreach (var card in doc.LateDevices is null ? [] : cards)
        {
            var late = doc.LateDevices!;
            var (rows, hidden) = ((late.Rows ?? []).Where(id => IsOf(card, id)).ToList(), (late.HiddenRows ?? []).Where(id => IsOf(card, id)).ToList());
            if (rows.Count + hidden.Count == 0 || doc.Tiles.Find(t => t.Type == WidgetType.Devices && t.Hardware == card.Key && t.Only is null) is not { } tile)
            {
                continue;
            }

            int? Needed() => cardFor?.Invoke(tile) is { } now ? RowsFor(now, tile, CardWidth) : null;
            var before = Needed();
            tile.Rows = [.. (tile.Rows ?? []).Union(rows)];
            tile.HiddenRows = [.. (tile.HiddenRows ?? []).Union(hidden)];
            tile.RowSpan = tile.RowSpan == before && Needed() is { } needed ? needed : tile.RowSpan;
            Taken(late, card);
        }
    }

    private static string NamedKey(DeviceCard card) => $"{card.Key}|{WithoutNumber(card.Name)}";

    /// <summary>Notes the devices that have a tile, however they got it: removed they don't come back by themselves.</summary>
    public static void NoteTiles(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.DeviceKeys is not { } had)
        {
            return;
        }

        // By its name too where a device that is gone had the same id.
        var devices = doc.Tiles.Where(t => t is { Type: WidgetType.Devices, Hardware: not null }).GroupBy(t => t.Hardware!, t => WithoutNumber(t.HardwareName ?? ""), StringComparer.Ordinal);
        if (devices.SelectMany(d => d.Distinct().Skip(1).Any() ? d.Select(name => $"{d.Key}|{name}").Prepend(d.Key) : [d.Key]).Except(had).ToList() is { Count: > 0 } keys)
        {
            Note(doc, keys);
        }
    }

    /// <summary>How many rows of the grid a tile needs for its card.</summary>
    /// <param name="width">Of the tile, in pixels.</param>
    public static int RowsFor(DeviceCard card, TileSpec spec, double width)
    {
        var height = HeadHeight + CardFlow.Place(CardFlow.Items(card, spec), CardFlow.UnitsFor(width)).Height + FootHeight;
        return Math.Clamp((int)Math.Ceiling((height + GridLayout.GapPx) / GridLayout.RowPitchPx), TileSpec.MinimumSize(WidgetType.Devices).RowSpan, GridLayout.MaxRowSpan);
    }

    private static TileSpec TileFor(DeviceCard card, IReadOnlyList<TileSpec> tiles)
    {
        var tile = New(card);
        var column = Enumerable.Range(0, GridLayout.Columns / ColSpan).Select(c => c * ColSpan)
            .Select(col => (Col: col, Bottom: tiles.Where(t => t.Col < col + ColSpan && t.Col + t.ColSpan > col).Select(t => t.Row + t.RowSpan).DefaultIfEmpty(0).Max())).MinBy(c => c.Bottom);
        (tile.Col, tile.Row) = column;
        if (tiles.FirstOrDefault(t => t.Type == WidgetType.Devices) is { } other)
        {
            TakeColours(tile, other);
        }

        return tile;
    }

    private static TileSpec New(DeviceCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var tile = new TileSpec { Type = WidgetType.Devices, Hardware = card.Key, HardwareName = card.Name, ColSpan = ColSpan };
        tile.RowSpan = RowsFor(card, tile, CardWidth);
        return tile;
    }

    private static void Note(DashboardDocument doc, IEnumerable<string> keys) => doc.DeviceKeys = [.. (doc.DeviceKeys ?? []).Union(keys, StringComparer.Ordinal)];
}
