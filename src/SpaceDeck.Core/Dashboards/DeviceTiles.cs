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
        TakeColours(tile, all);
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
        }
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
        DeviceCard? Now(TileSpec tile) => cards.FirstOrDefault(c => c.Key == tile.Hardware);
        var staying = tiles.Where(t => Now(t) is { } card && !IsAnother(t, card)).Select(t => t.Hardware!).ToHashSet(StringComparer.Ordinal);

        // By its name, when it says which model it is and only one that nobody has a tile for fits.
        var moved = new Dictionary<TileSpec, string>();
        foreach (var tile in tiles.Where(t => !staying.Contains(t.Hardware!) || (Now(t) is { } card && IsAnother(t, card))))
        {
            var name = tile.HardwareName is null ? "" : WithoutNumber(tile.HardwareName);
            if (TiedHardware.IsRealName(name)
                && cards.Where(c => c.Key != tile.Hardware && !staying.Contains(c.Key) && TiedHardware.IsRealName(c.Name) && TiedHardware.IsSame(name, WithoutNumber(c.Name))).ToList() is [var its])
            {
                moved[tile] = its.Key;
            }
        }

        var changed = new List<TileSpec>();
        foreach (var tile in doc.Tiles.Where(t => t.Type == WidgetType.Devices))
        {
            // Its own readings; and those of other devices on it when all of that one's tiles have moved.
            var ids = moved.Where(m => m.Key == tile || (m.Key.Hardware != tile.Hardware && !staying.Contains(m.Key.Hardware!))).Select(m => (From: m.Key.Hardware!, To: m.Value)).Distinct().ToList();
            if (ids.Count > 0 && Rename(tile, id => ids.Where(m => id == m.From || id.StartsWith(m.From + "/", StringComparison.Ordinal)).Select(m => m.To + id[m.From.Length..]).FirstOrDefault() ?? id))
            {
                changed.Add(tile);
            }
        }

        foreach (var (tile, key) in moved)
        {
            if (!staying.Contains(tile.Hardware!))
            {
                doc.DeviceKeys?.Remove(tile.Hardware!); // free: what has it now is new here
            }

            tile.Hardware = key;
        }

        return changed;
    }

    /// <summary>Gives the sensors and the device other ids. False = none of them is here.</summary>
    private static bool Rename(TileSpec tile, Func<string, string> to)
    {
        var before = (tile.Rows, tile.HiddenRows, tile.Only, tile.RowOrder, tile.ReadingSizes, tile.Labels);
        List<string>? All(List<string>? ids) => ids is null ? null : [.. ids.Select(to)];
        Dictionary<string, string>? Keys(Dictionary<string, string>? map) => map?.ToDictionary(p => to(p.Key), p => p.Value, StringComparer.Ordinal);
        (tile.Rows, tile.HiddenRows, tile.Only, tile.RowOrder) = (All(tile.Rows), All(tile.HiddenRows), All(tile.Only), All(tile.RowOrder));
        (tile.ReadingSizes, tile.Labels) = (Keys(tile.ReadingSizes), Keys(tile.Labels));
        return to(tile.Hardware!) != tile.Hardware || !Same(before.Rows, tile.Rows) || !Same(before.HiddenRows, tile.HiddenRows) || !Same(before.Only, tile.Only)
            || !Same(before.RowOrder, tile.RowOrder) || !Same(before.ReadingSizes?.Keys, tile.ReadingSizes?.Keys);

        static bool Same(IEnumerable<string>? a, IEnumerable<string>? b) => (a ?? []).SequenceEqual(b ?? []);
    }

    /// <summary>
    /// The tiles for devices that this dashboard hasn't had yet: only on one with <see cref="DashboardDocument.DeviceKeys"/>,
    /// where they are noted. The tiles still have to be added, and to make room: one that had a place among the others before
    /// (<see cref="DashboardDocument.LateDevices"/>) stands below the one it followed.
    /// </summary>
    /// <param name="cards">All devices there are, with their standard selection.</param>
    public static IReadOnlyList<TileSpec> Missing(DashboardDocument doc, IReadOnlyList<DeviceCard> cards)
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
                tile.RowSpan = RowsFor(card, tile, CardWidth);
                if (late.RowOrder?.IndexOf(card.Key) is >= 0 and var place)
                {
                    var before = late.RowOrder.Take(place).Reverse().Select(key => tiles.Find(t => t.Type == WidgetType.Devices && t.Hardware == key && t.Only is null)).FirstOrDefault(t => t is not null);
                    (tile.Col, tile.Row) = before is null ? (0, tiles.Where(t => t.Type == WidgetType.Devices).Select(t => t.Row).DefaultIfEmpty(0).Min())
                        : (Math.Min(before.Col, GridLayout.Columns - ColSpan), before.Row + before.RowSpan);
                }
            }

            tiles.Add(tile);
        }

        Note(doc, [.. cards.Select(c => c.Key), .. cards.Where(c => its[c.Key].Any(t => IsAnother(t, c))).Select(NamedKey)]);
        return tiles[doc.Tiles.Count..];
    }

    private static string NamedKey(DeviceCard card) => $"{card.Key}|{WithoutNumber(card.Name)}";

    /// <summary>Notes the devices that have a tile, however they got it: removed they don't come back by themselves.</summary>
    public static void NoteTiles(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.DeviceKeys is { } had && doc.Tiles.Where(t => t.Type == WidgetType.Devices).Select(t => t.Hardware).OfType<string>().Except(had).ToList() is { Count: > 0 } keys)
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
