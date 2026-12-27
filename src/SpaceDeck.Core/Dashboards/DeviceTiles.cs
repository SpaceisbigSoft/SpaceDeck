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

        var had = doc.DeviceKeys.Concat(doc.Tiles.Where(t => t.Type == WidgetType.Devices).Select(t => t.Hardware!)).ToHashSet(StringComparer.Ordinal);
        List<TileSpec> tiles = [.. doc.Tiles];
        foreach (var card in cards.Where(c => !had.Contains(c.Key)))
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

        Note(doc, cards.Select(c => c.Key));
        return tiles[doc.Tiles.Count..];
    }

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
