using System.Globalization;

namespace SpaceDeck.Core.Dashboards;

/// <summary>How a reading on a device's card is drawn.</summary>
public enum CardItemLook
{
    Heading,

    /// <summary>Name, number and a line, as the cores.</summary>
    Small,

    /// <summary>The graph below the number.</summary>
    Normal,

    /// <summary>The graph beside the number: a wide reading alone in its line.</summary>
    Beside,
    Large,
}

/// <summary>The size the user gave a reading. Saved as "4x1" (<see cref="TileSpec.ReadingSizes"/>).</summary>
/// <param name="Units">Width: one of <see cref="CardFlow.Widths"/>.</param>
/// <param name="Step">Height: 0 = small, 1 = normal, 2 = large.</param>
public readonly record struct CardSize(int Units, int Step)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Units}x{Step}");

    /// <summary>Null for anything that is no size: such a reading has its automatic one.</summary>
    public static CardSize? Parse(string? text) =>
        text?.Split('x') is [var units, var step] && int.TryParse(units, NumberStyles.None, CultureInfo.InvariantCulture, out var u) && int.TryParse(step, NumberStyles.None, CultureInfo.InvariantCulture, out var s)
            && CardFlow.Widths.Contains(u) && s <= CardFlow.MaxStep ? new CardSize(u, s) : null;
}

/// <summary>One thing on a card: a reading or a heading.</summary>
/// <param name="Id">The sensor's id, or a heading's key ("#fans").</param>
/// <param name="Heading">The text of a heading; null = a reading.</param>
/// <param name="IsCore">By itself it is small, four in a line.</param>
/// <param name="Size">The user's; null = automatic.</param>
/// <param name="FoldedCount">Of a heading with very many cores: how many there are to open or close with its button; 0 = no button.</param>
public sealed record CardItem(string Id, string? Heading = null, bool IsCore = false, CardSize? Size = null, int FoldedCount = 0)
{
    public bool IsHeading => Heading is not null;
}

/// <summary>Where an item is on the card.</summary>
/// <param name="Col">The first unit it takes, from 0.</param>
/// <param name="Line">The items of one line stand side by side, from the same top.</param>
/// <param name="Top">In pixels from the first line's.</param>
/// <param name="Height">Its own; another one in the line can be higher.</param>
public sealed record CardCell(CardItem Item, int Col, int Units, int Line, double Top, double Height, CardItemLook Look);

/// <param name="Units">How many units a line has.</param>
public sealed record CardPlan(IReadOnlyList<CardCell> Cells, int Units, double Height);

/// <summary>
/// The readings and headings on a device's card (<see cref="WidgetType.Devices"/>): one order, flowing from left to right in lines
/// of <see cref="Units"/> units, so nothing overlaps and there are no holes to look after. Pure.
/// </summary>
public static class CardFlow
{
    public const int Units = 12;

    /// <summary>The widths a reading can have.</summary>
    public static readonly IReadOnlyList<int> Widths = [3, 4, 6, 8, 12];

    public const int MaxStep = 2;

    /// <summary>Between two readings in a line, in pixels.</summary>
    public const double Gap = 12;

    /// <summary>The heights in pixels at the normal text size. The app's reading box draws them.</summary>
    public const double SmallHeight = 66, NormalHeight = 128, BesideHeight = 92, LargeHeight = 200;

    /// <summary>A heading with the space around it, and its button when very many cores can be folded.</summary>
    public const double HeadingHeight = 43, FoldHeight = 36;

    /// <summary>The narrowest an automatic reading gets, in pixels.</summary>
    private const double LeastReading = 90;

    /// <summary>A reading alone in its line has the graph beside the number from this many units on.</summary>
    private const int LeastBeside = 8;

    // ── The order. ──

    /// <summary>A heading's key in the order.</summary>
    public static string KeyOf(CardGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return "#" + group.Key;
    }

    /// <summary>The key it has on another device's card.</summary>
    public static string KeyOf(CardGroup group, DeviceCard home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return $"{KeyOf(group)}@{home.Key}";
    }

    /// <summary>What a heading of this device is called on that card.</summary>
    internal static string KeyOn(string key, string homeKey, string? cardKey) =>
        (key.IndexOf('@', StringComparison.Ordinal) is > 0 and var at ? key[..at] : key) + (homeKey == cardKey ? "" : "@" + homeKey);

    /// <summary>
    /// The ids and heading keys of a card in the user's order (<see cref="TileSpec.RowOrder"/>). What it doesn't have (a new
    /// fan) stands after the one it usually follows. A heading that came from another card is in it too; one with nothing below it isn't.
    /// </summary>
    public static IReadOnlyList<string> Order(DeviceCard card, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var standard = StandardOrder(card);
        var order = CardOrder.Sort([.. standard, .. (spec.RowOrder ?? []).Where(id => IsHeading(id) && card.OtherHeadings.ContainsKey(id)).Except(standard)], id => id, spec.RowOrder);
        return [.. order.Where((id, i) => !IsHeading(id) || (i + 1 < order.Count && !IsHeading(order[i + 1])))];
    }

    public static bool IsHeading(string id) => id?.StartsWith('#') == true;

    /// <summary>What moves together: a heading with everything up to the next one, or the one reading. Empty when it isn't there.</summary>
    public static IReadOnlyList<string> Section(IReadOnlyList<string> order, string id)
    {
        ArgumentNullException.ThrowIfNull(order);
        return [.. order.SkipWhile(o => o != id).TakeWhile((o, i) => i == 0 || (IsHeading(id) && !IsHeading(o)))];
    }

    public static IReadOnlyList<string> StandardOrder(DeviceCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return [.. card.Groups.SelectMany(g => (string[])[.. g.Heading is null ? [] : new[] { KeyOf(g) }, .. g.SensorIds])];
    }

    /// <summary>What the card shows, in order and with the user's sizes.</summary>
    /// <param name="isOpen">Whether a group of very many cores is open; it takes the heading's key. Null = all closed.</param>
    public static IReadOnlyList<CardItem> Items(DeviceCard card, TileSpec spec, Func<string, bool>? isOpen = null)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(spec);
        var items = card.OtherHeadings.ToDictionary(h => h.Key, h => new CardItem(h.Key, h.Value), StringComparer.Ordinal);
        foreach (var group in card.Groups)
        {
            var isFolded = group is { StartsFolded: true, Heading: not null };
            if (group.Heading is { } heading)
            {
                items[KeyOf(group)] = new CardItem(KeyOf(group), heading, FoldedCount: isFolded ? group.SensorIds.Count : 0);
            }

            foreach (var id in group.SensorIds)
            {
                items[id] = new CardItem(id, IsCore: group.Style == CardGroupStyle.Cores, Size: SizeOf(spec, id));
            }
        }

        // A closed group hides its own under its heading, as far as the next one: a core that was dragged somewhere else is seen.
        var result = new List<CardItem>();
        IReadOnlyList<string> closed = [];
        foreach (var item in Order(card, spec).Select(id => items[id]))
        {
            if (item.IsHeading)
            {
                closed = item.FoldedCount > 0 && isOpen?.Invoke(item.Id) != true ? card.Groups.First(g => g.Heading is not null && KeyOf(g) == item.Id).SensorIds : [];
            }
            else if (closed.Contains(item.Id))
            {
                continue;
            }

            result.Add(item);
        }

        return result;
    }

    /// <summary>
    /// The order with one item in front of another; one that isn't in it (from another card) comes in. A heading takes its
    /// <see cref="Section"/> along; in front of or behind something of its own section it stays.
    /// </summary>
    /// <param name="targetId">Null, or one that isn't there = at the end.</param>
    /// <param name="after">Behind the target instead.</param>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> order, string id, string? targetId, bool after = false)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(id);
        return Move(order, Section(order, id) is { Count: > 0 } section ? section : [id], targetId, after);
    }

    /// <summary>The same for a section, also from another card.</summary>
    internal static IReadOnlyList<string> Move(IReadOnlyList<string> order, IReadOnlyList<string> ids, string? targetId, bool after = false)
    {
        if (targetId is not null && ids.Contains(targetId))
        {
            return order;
        }

        var result = order.Except(ids).ToList();
        var at = targetId is null ? -1 : result.IndexOf(targetId);
        result.InsertRange(at < 0 ? result.Count : after ? at + 1 : at, ids);
        return result;
    }

    /// <summary>Saves an order (<see cref="Move"/>) on the tile: nothing for the standard one. What isn't there now keeps its place.</summary>
    public static void SaveOrder(TileSpec spec, DeviceCard card, IReadOnlyList<string> order)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(order);
        var all = CardOrder.WithGone(order, spec.RowOrder);
        spec.RowOrder = all.SequenceEqual(StandardOrder(card)) ? null : all;
    }

    // ── The sizes. ──

    public static CardSize? SizeOf(TileSpec spec, string id)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return CardSize.Parse(spec.ReadingSizes?.GetValueOrDefault(id));
    }

    /// <summary>Gives a reading a size; null = automatic again.</summary>
    public static void Resize(TileSpec spec, string id, CardSize? size)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(id);
        var sizes = new Dictionary<string, string>(spec.ReadingSizes ?? [], StringComparer.Ordinal);
        sizes.Remove(id);
        if (size is { } its)
        {
            sizes[id] = its.ToString();
        }

        spec.ReadingSizes = sizes.Count > 0 ? sizes : null;
    }

    /// <summary>The nearest size there is, while an edge is dragged.</summary>
    /// <param name="units">The width in units.</param>
    /// <param name="height">In pixels at the normal text size.</param>
    public static CardSize Nearest(double units, double height) =>
        new(Widths.MinBy(w => Math.Abs(w - units)), height < (SmallHeight + BesideHeight) / 2 ? 0 : height < (NormalHeight + LargeHeight) / 2 ? 1 : 2);

    /// <summary>One step wider, narrower, higher or lower: for the keyboard.</summary>
    public static CardSize Step(CardCell cell, int wider, int higher)
    {
        ArgumentNullException.ThrowIfNull(cell);
        var now = cell.Item.Size ?? new CardSize(Widths.MinBy(w => Math.Abs(w - cell.Units)), cell.Look switch { CardItemLook.Small => 0, CardItemLook.Large => 2, _ => 1 });
        var width = Enumerable.Range(0, Widths.Count).First(i => Widths[i] == now.Units);
        return new CardSize(Widths[Math.Clamp(width + wider, 0, Widths.Count - 1)], Math.Clamp(now.Step + higher, 0, MaxStep));
    }

    // ── The places. ──

    /// <summary>The units of a line at a card's width: fewer on a narrow one, where three readings side by side have no room.</summary>
    public static int UnitsFor(double width) =>
        (width + Gap) / 3 >= LeastReading + Gap ? Units : (width + Gap) / 2 >= LeastReading + Gap ? 8 : 4;

    /// <summary>
    /// Puts the items in lines. An automatic reading takes a third of a line, and the ones of a line that isn't full share what
    /// is left; a core takes a quarter and stays so.
    /// </summary>
    /// <param name="units">Of a line (<see cref="UnitsFor"/>).</param>
    /// <param name="scale">Of the text: 1 = normal.</param>
    public static CardPlan Place(IReadOnlyList<CardItem> items, int units = Units, double scale = 1)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(units, 1);
        var cells = new List<CardCell>();
        var line = new List<(CardItem Item, int Units)>();
        var (used, number, top) = (0, 0, 0.0);
        foreach (var item in items)
        {
            var width = Math.Min(units, item.IsHeading ? units : item.Size?.Units ?? (!item.IsCore ? 4 : units >= Units ? 3 : units >= 8 ? 4 : 2));
            if (used + width > units)
            {
                EndLine();
            }

            line.Add((item, width));
            used += width;
        }

        EndLine();
        return new CardPlan(cells, units, top);

        void EndLine()
        {
            if (line.Count == 0)
            {
                return;
            }

            var growing = line.Count(i => IsGrowing(i.Item));
            var left = units - used;
            var (col, height) = (0, 0.0);
            foreach (var (item, own) in line)
            {
                var width = own;
                if (IsGrowing(item))
                {
                    var more = (left + growing - 1) / growing; // the first ones get the odd units
                    (width, left, growing) = (own + more, left - more, growing - 1);
                }

                var look = item.IsHeading ? CardItemLook.Heading
                    : (item.Size?.Step ?? (item.IsCore ? 0 : 1)) switch
                    {
                        0 => CardItemLook.Small,
                        1 => line.Count == 1 && width >= LeastBeside ? CardItemLook.Beside : CardItemLook.Normal,
                        _ => CardItemLook.Large,
                    };
                var its = HeightOf(look, item.FoldedCount > 0, scale);
                cells.Add(new CardCell(item, col, width, number, top, its, look));
                col += width;
                height = Math.Max(height, its);
            }

            top += height;
            number++;
            used = 0;
            line.Clear();
        }

        static bool IsGrowing(CardItem item) => item is { IsHeading: false, IsCore: false, Size: null };
    }

    private static double HeightOf(CardItemLook look, bool canFold, double scale) => Math.Ceiling(scale * look switch
    {
        CardItemLook.Heading => HeadingHeight + (canFold ? FoldHeight : 0),
        CardItemLook.Small => SmallHeight,
        CardItemLook.Beside => BesideHeight,
        CardItemLook.Large => LargeHeight,
        _ => NormalHeight,
    });
}
