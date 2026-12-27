namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// What is saved when the user drags a reading of a device's card, or a heading, to another place while editing the layout: in
/// the same card, on another one, or on the free dashboard. Pure; whoever calls it saves the dashboard as one step.
/// </summary>
public static class CardMoves
{
    /// <summary>Puts an item of the card in front of another one. False = it stands there already.</summary>
    /// <param name="id">A sensor's id or a heading's key.</param>
    /// <param name="beforeId">Null = at the end.</param>
    public static bool Reorder(IReadOnlyList<CardSensor> sensors, TileSpec tile, string id, string? beforeId)
    {
        if (DeviceCards.CardFor(sensors, tile) is not { } card)
        {
            return false;
        }

        var order = CardFlow.Order(card, tile);
        var moved = CardFlow.Move(order, id, beforeId);
        if (!order.Contains(id) || moved.SequenceEqual(order))
        {
            return false;
        }

        var before = NeededRows(card, tile);
        CardFlow.SaveOrder(tile, card, moved);
        Fit(sensors, tile, before);
        return true;
    }

    /// <summary>A reading moves from one card to another and lives there from now on. False = nothing changed.</summary>
    public static bool MoveTo(IReadOnlyList<CardSensor> sensors, TileSpec from, TileSpec to, string id, string? beforeId)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (ReferenceEquals(from, to))
        {
            return Reorder(sensors, to, id, beforeId);
        }

        if (DeviceCards.CardFor(sensors, from) is not { } source || !Shows(source, id) || DeviceCards.CardFor(sensors, to) is not { } target)
        {
            return false;
        }

        var before = NeededRows(target, to);
        var size = CardFlow.SizeOf(from, id);
        if (!Shows(target, id))
        {
            if (target.AllSensorIds.Contains(id))
            {
                DeviceCards.Choose(to, target, Shown(target).Append(id));
            }
            else
            {
                to.Rows = [.. to.Rows ?? [], id];
                to.HiddenRows = Without(to.HiddenRows, id);
            }
        }

        target = DeviceCards.CardFor(sensors, to)!;
        CardFlow.SaveOrder(to, target, CardFlow.Move(CardFlow.Order(target, to), id, beforeId));
        CardFlow.Resize(to, id, size);
        Fit(sensors, to, before);
        Remove(sensors, from, source, id);
        return true;
    }

    /// <summary>
    /// A reading leaves its card for a tile of its own, which is returned with its size; the caller gives it its place. It fills
    /// the tile, so a size it had on the card doesn't come along. Null = it isn't there any more.
    /// </summary>
    public static TileSpec? TakeOut(IReadOnlyList<CardSensor> sensors, TileSpec from, string id)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (DeviceCards.CardFor(sensors, from) is not { } source || !Shows(source, id) || Home(sensors, id) is not { } home)
        {
            return null;
        }

        var tile = new TileSpec
        {
            Type = WidgetType.Devices,
            Hardware = home.Key,
            HardwareName = home.Name,
            Only = [id],
            ColSpan = DeviceTiles.ColSpan,
            KindColours = from.KindColours is null ? null : new(from.KindColours, StringComparer.Ordinal),
            OneColour = from.OneColour,
        };
        if (DeviceCards.CardFor(sensors, tile) is not { } card || !Shows(card, id))
        {
            return null;
        }

        tile.RowSpan = NeededRows(card, tile);
        Remove(sensors, from, source, id);
        return tile;
    }

    /// <summary>Gives a reading a size; null = automatic. False = it has that already.</summary>
    public static bool Resize(IReadOnlyList<CardSensor> sensors, TileSpec tile, string id, CardSize? size)
    {
        if (CardFlow.SizeOf(tile, id) == size || DeviceCards.CardFor(sensors, tile) is not { } card)
        {
            return false;
        }

        var before = NeededRows(card, tile);
        CardFlow.Resize(tile, id, size);
        Fit(sensors, tile, before);
        return true;
    }

    /// <summary>The card in its standard order again. False = it is.</summary>
    public static bool UseStandardOrder(IReadOnlyList<CardSensor> sensors, TileSpec tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (tile.RowOrder is null)
        {
            return false;
        }

        int? before = DeviceCards.CardFor(sensors, tile) is { } card ? NeededRows(card, tile) : null;
        tile.RowOrder = null;
        if (before is { } rows)
        {
            Fit(sensors, tile, rows);
        }

        return true;
    }

    /// <summary>Its device is there and the last reading has left it: then the tile goes too.</summary>
    public static bool IsEmpty(IReadOnlyList<CardSensor> sensors, TileSpec tile) =>
        DeviceCards.CardFor(sensors, tile) is { } card && !Shown(card).Any();

    /// <summary>
    /// The place for a new tile dropped at a cell: around it, in columns where nothing is in the way if there are any near by; else
    /// what is there gives way.
    /// </summary>
    /// <param name="columns">How many there are to use.</param>
    public static CellRect PlaceFor(IReadOnlyList<CellRect> tiles, int col, int row, int colSpan, int rowSpan, int columns = GridLayout.Columns)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        colSpan = Math.Clamp(colSpan, 1, columns);
        col = Math.Clamp(col, 0, columns - 1);
        row = Math.Clamp(row, 0, GridLayout.MaxRow);
        var last = columns - colSpan;
        var middle = Math.Clamp(col - ((colSpan - 1) / 2), 0, last);
        var free = Enumerable.Range(Math.Max(0, col - colSpan + 1), colSpan).Where(c => c <= last)
            .Where(c => !tiles.Any(t => t.Overlaps(new CellRect(c, row, colSpan, rowSpan)))).OrderBy(c => Math.Abs(c - middle)).ThenBy(c => c).ToList();
        return new CellRect(free.Count > 0 ? free[0] : middle, row, colSpan, rowSpan);
    }

    private static void Remove(IReadOnlyList<CardSensor> sensors, TileSpec from, DeviceCard card, string id)
    {
        var before = NeededRows(card, from);
        if (Home(sensors, id)?.Key == from.Hardware)
        {
            DeviceCards.Choose(from, card, Shown(card).Where(s => s != id));
        }
        else
        {
            from.Rows = Without(from.Rows, id);
        }

        // Shown there again some day it is where it usually is.
        from.RowOrder = Without(from.RowOrder, id);
        CardFlow.Resize(from, id, null);
        Fit(sensors, from, before);
    }

    /// <summary>The device a reading belongs to, on whichever card it is.</summary>
    private static DeviceCard? Home(IReadOnlyList<CardSensor> sensors, string id) =>
        DeviceCards.Build(sensors, new TileSpec { Type = WidgetType.Devices, Rows = [id] }).FirstOrDefault(c => c.AllSensorIds.Contains(id));

    private static IEnumerable<string> Shown(DeviceCard card) => card.Groups.SelectMany(g => g.SensorIds);

    private static bool Shows(DeviceCard card, string id) => Shown(card).Contains(id);

    private static List<string>? Without(List<string>? ids, string id) => ids?.Where(i => i != id).ToList() is { Count: > 0 } left ? left : null;

    private static int NeededRows(DeviceCard card, TileSpec tile) =>
        DeviceTiles.RowsFor(card, tile, (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx);

    /// <summary>A tile as high as its card stays so; one the user made higher only grows when it has to, one he made lower stays as it is.</summary>
    private static void Fit(IReadOnlyList<CardSensor> sensors, TileSpec tile, int before)
    {
        if (tile.RowSpan >= before && DeviceCards.CardFor(sensors, tile) is { } card)
        {
            var needed = NeededRows(card, tile);
            tile.RowSpan = tile.RowSpan == before ? needed : Math.Max(tile.RowSpan, needed);
        }
    }
}
