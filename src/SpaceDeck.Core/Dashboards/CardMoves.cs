namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// What is saved when the user drags a reading of a device's card, or a heading, to another place while editing the layout: in
/// the same card, on another one, or on the free dashboard. Pure; whoever calls it saves the dashboard as one step.
/// </summary>
public static class CardMoves
{
    /// <summary>Puts an item of the card in front of another one, a heading with its section. False = it stands there already.</summary>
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

    /// <summary>A reading, or a heading with its section, moves from one card to another and lives there from now on. False = nothing changed.</summary>
    public static bool MoveTo(IReadOnlyList<CardSensor> sensors, TileSpec from, TileSpec to, string id, string? beforeId)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (ReferenceEquals(from, to))
        {
            return Reorder(sensors, to, id, beforeId);
        }

        if (DeviceCards.CardFor(sensors, from) is not { } source || SectionOf(source, from, id) is not { Count: > 0 } section || DeviceCards.CardFor(sensors, to) is not { } target)
        {
            return false;
        }

        var before = NeededRows(target, to);
        var readings = section.Where(i => !CardFlow.IsHeading(i)).ToList();
        foreach (var guest in readings.Except(target.AllSensorIds))
        {
            to.Rows = [.. (to.Rows ?? []).Union([guest])];
            to.HiddenRows = Without(to.HiddenRows, [guest]);
        }

        Remember(sensors, to, readings);
        List<string> landing = CardFlow.IsHeading(id) && Home(sensors, readings[0]) is { } home ? [KeyThere(id, home), .. readings] : [.. section];

        DeviceCards.Choose(to, target, Shown(target).Union(readings));
        target = DeviceCards.CardFor(sensors, to)!;
        CardFlow.SaveOrder(to, target, CardFlow.Move(CardFlow.Order(target, to), landing, beforeId));
        foreach (var reading in readings)
        {
            CardFlow.Resize(to, reading, CardFlow.SizeOf(from, reading));
        }

        Fit(sensors, to, before);
        Remove(sensors, from, source, section);
        return true;

        // One that is of this card or of a third one's already has its device in its key.
        string KeyThere(string key, DeviceCard home) =>
            key.IndexOf('@', StringComparison.Ordinal) is > 0 and var at ? CardFlow.KeyOn(key, key[(at + 1)..], to.Hardware)
            : CardFlow.KeyOn(key, source.Groups.Any(g => g.Heading is not null && CardFlow.KeyOf(g) == key) ? from.Hardware! : home.Key, to.Hardware);
    }

    /// <summary>Notes whose the readings of other devices on a tile are: another one can get their ids.</summary>
    private static void Remember(IReadOnlyList<CardSensor> sensors, TileSpec tile, IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            tile.SensorDevices?.Remove(id);
            if (Home(sensors, id) is { } home && home.Key != tile.Hardware)
            {
                (tile.SensorDevices ??= new(StringComparer.Ordinal))[id] = home.Name;
            }
        }

        tile.SensorDevices = tile.SensorDevices is { Count: > 0 } left ? left : null;
    }

    /// <summary>
    /// A reading leaves its card for a tile of its own, or a heading with its section, which is then the tile's heading. The tile
    /// is returned with its size; the caller gives it its place. One reading fills it, so a size it had on the card doesn't come
    /// along. Null = it isn't there any more.
    /// </summary>
    public static TileSpec? TakeOut(IReadOnlyList<CardSensor> sensors, TileSpec from, string id)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (DeviceCards.CardFor(sensors, from) is not { } source || SectionOf(source, from, id) is not { Count: > 0 } section)
        {
            return null;
        }

        var readings = section.Where(i => !CardFlow.IsHeading(i)).ToList();
        if (Home(sensors, readings[0]) is not { } home)
        {
            return null;
        }

        var tile = new TileSpec
        {
            Type = WidgetType.Devices,
            Hardware = home.Key,
            HardwareName = home.Name,
            Only = [.. readings.Where(home.AllSensorIds.Contains)],
            Rows = readings.Except(home.AllSensorIds).ToList() is { Count: > 0 } guests ? guests : null,
            Labels = new(StringComparer.Ordinal) { [home.Key] = CardFlow.Items(source, from).FirstOrDefault(i => i.Id == id)?.Heading ?? home.Labels[id] }, // also while its sensor is gone
            ColSpan = DeviceTiles.ColSpan,
            KindColours = from.KindColours is null ? null : new(from.KindColours, StringComparer.Ordinal),
            OneColour = from.OneColour,
        };
        Remember(sensors, tile, readings);
        if (DeviceCards.CardFor(sensors, tile) is not { } card || !Shown(card).Any())
        {
            return null;
        }

        CardFlow.SaveOrder(tile, card, readings);
        foreach (var reading in readings.Count > 1 ? readings : [])
        {
            CardFlow.Resize(tile, reading, CardFlow.SizeOf(from, reading));
        }

        tile.RowSpan = NeededRows(card, tile);
        Remove(sensors, from, source, section);
        return tile;
    }

    /// <summary>
    /// A tile goes: what it had taken from devices shows on their own tiles again, unless another tile has it. Call when it is
    /// off the dashboard.
    /// </summary>
    /// <returns>The tiles that changed.</returns>
    public static IReadOnlyList<TileSpec> GiveBack(IReadOnlyList<CardSensor> sensors, DashboardDocument doc, TileSpec gone)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(gone);
        var changed = new List<TileSpec>();
        if (gone.Type != WidgetType.Devices)
        {
            return changed;
        }

        var tiles = doc.Tiles.Where(t => t.Type == WidgetType.Devices && t != gone).ToList();
        foreach (var id in (gone.Only ?? []).Concat(gone.Rows ?? []).Distinct(StringComparer.Ordinal).Where(id => !tiles.Exists(t => Holds(t, id) && t.HiddenRows?.Contains(id) != true)))
        {
            // A second tile of the same device never lost anything to this one.
            foreach (var tile in tiles.Where(t => t.Only is null && t.HiddenRows?.Contains(id) == true && !Holds(t, id) && (gone.Only is not null || t.Hardware != gone.Hardware)))
            {
                int? before = DeviceCards.CardFor(sensors, tile) is { } old ? NeededRows(old, tile) : null;
                tile.HiddenRows = Without(tile.HiddenRows, [id]);
                var card = DeviceCards.CardFor(sensors, tile);
                if (card is null ? id.StartsWith(tile.Hardware + "/", StringComparison.Ordinal) : card.AllSensorIds.Contains(id) && !Shown(card).Contains(id))
                {
                    tile.Rows = [.. tile.Rows ?? [], id]; // the user had switched it on, or that can't be told while the device is gone
                }

                if (before is { } rows)
                {
                    Fit(sensors, tile, rows);
                }

                changed.Add(tile);
            }
        }

        return changed;
    }

    /// <summary>
    /// After <see cref="DashboardDocument.ReplaceSensor"/>: a tile that only shows readings, now another device's, belongs to that
    /// one, and that device's own tile doesn't show the reading a second time.
    /// </summary>
    public static void Rehome(IReadOnlyList<CardSensor> sensors, DashboardDocument doc, string id)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var holders = doc.Tiles.Where(t => t.Type == WidgetType.Devices && Holds(t, id)).ToList();
        if (holders.Count == 0 || Home(sensors, id) is not { } home)
        {
            return;
        }

        foreach (var tile in holders.Where(t => t.Only?.Contains(id) == true && t.Hardware != home.Key))
        {
            var others = tile.Only!.Where(o => o != id).ToList();
            if (others.Exists(o => sensors.Any(s => s.Id == o) && !home.AllSensorIds.Contains(o)))
            {
                // The rest of it is still the old device's: this one is a guest.
                (tile.Only, tile.Rows) = (others, [.. tile.Rows ?? [], id]);
                continue;
            }

            tile.Labels = tile.Labels?.GetValueOrDefault(tile.Hardware ?? "") is { } heading ? new(StringComparer.Ordinal) { [home.Key] = heading } : null;
            (tile.Hardware, tile.HardwareName) = (home.Key, home.Name);
        }

        // Only where it is seen: the old device's own tile may still say "Not found".
        if (holders.Exists(t => (t.Hardware != home.Key || t.Only is not null) && DeviceCards.CardFor(sensors, t) is { } card && Shown(card).Contains(id)))
        {
            foreach (var own in doc.Tiles.Where(t => t.Type == WidgetType.Devices && t.Hardware == home.Key && t.Only is null))
            {
                own.HiddenRows = [.. (own.HiddenRows ?? []).Union([id], StringComparer.Ordinal)];
                own.Rows = Without(own.Rows, [id]);
            }
        }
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

    /// <summary>
    /// Its device is there and the last reading has left it: then the tile goes too. Not while it has a reading of a device that
    /// isn't there now: that comes back to it.
    /// </summary>
    public static bool IsEmpty(IReadOnlyList<CardSensor> sensors, TileSpec tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return DeviceCards.CardFor(sensors, tile) is { } card && !Shown(card).Any() && (tile.Only ?? []).Concat(tile.Rows ?? []).All(card.AllSensorIds.Contains);
    }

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

    private static void Remove(IReadOnlyList<CardSensor> sensors, TileSpec from, DeviceCard card, IReadOnlyList<string> ids)
    {
        var before = NeededRows(card, from);

        // Another card's heading goes with its last reading: it would take in what stands below.
        var order = CardFlow.Order(card, from);
        ids = [.. ids, .. order.Where(h => CardFlow.IsHeading(h) && card.OtherHeadings.ContainsKey(h) && !ids.Contains(h)
            && CardFlow.Section(order, h) is var section && section.Intersect(ids).Any() && !section.Except(ids).Intersect(card.GuestIds).Any())];
        from.Rows = Without(from.Rows, ids);
        if (from.Only is { } only)
        {
            from.Only = [.. only.Except(ids)];
        }
        else
        {
            // Switched off also when it isn't in the standard selection now: that can change, and then it would be there twice.
            from.HiddenRows = [.. (from.HiddenRows ?? []).Union(ids.Where(id => !CardFlow.IsHeading(id) && !card.GuestIds.Contains(id)))];
            from.HiddenRows = Without(from.HiddenRows, card.GuestIds.Intersect(ids));
        }

        foreach (var id in ids)
        {
            from.SensorDevices?.Remove(id);
        }

        from.SensorDevices = from.SensorDevices is { Count: > 0 } devices ? devices : null;

        // Shown there again some day it is where it usually is.
        from.RowOrder = Without(from.RowOrder, ids);
        foreach (var id in ids)
        {
            CardFlow.Resize(from, id, null);
        }

        if (from.RowOrder is { } saved && DeviceCards.CardFor(sensors, from) is { } left && saved.SequenceEqual(CardFlow.StandardOrder(left)))
        {
            from.RowOrder = null; // only the guests made it another one
        }

        Fit(sensors, from, before);
    }

    /// <summary>The device a reading belongs to, on whichever card it is.</summary>
    private static DeviceCard? Home(IReadOnlyList<CardSensor> sensors, string id) =>
        DeviceCards.Build(sensors, new TileSpec { Type = WidgetType.Devices, Rows = [id] }).FirstOrDefault(c => c.AllSensorIds.Contains(id));

    private static IReadOnlyList<string> SectionOf(DeviceCard card, TileSpec tile, string id) => CardFlow.Section(CardFlow.Order(card, tile), id);

    private static bool Holds(TileSpec tile, string id) => tile.Only?.Contains(id) == true || tile.Rows?.Contains(id) == true;

    private static IEnumerable<string> Shown(DeviceCard card) => card.Groups.SelectMany(g => g.SensorIds);

    private static List<string>? Without(List<string>? list, IEnumerable<string> ids) => list?.Except(ids).ToList() is { Count: > 0 } left ? left : null;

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
