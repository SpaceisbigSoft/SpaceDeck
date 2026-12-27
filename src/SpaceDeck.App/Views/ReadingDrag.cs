using System.Globalization;
using System.Windows;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Views;

/// <summary>A reading or heading as it lies on the dashboard while the layout is edited.</summary>
/// <param name="IsWide">It has its line for itself: another one goes above or below it, not beside it.</param>
/// <param name="HiddenId">Of a closed heading: the first reading behind it.</param>
internal sealed record ReadingSpot(string Id, Rect Bounds, bool IsHeading, bool IsWide, string? HiddenId = null);

/// <summary>A device's card with what is on it, in its order.</summary>
internal sealed record CardSpot(string TileId, Rect Bounds, IReadOnlyList<ReadingSpot> Items)
{
    /// <summary>The part where its readings are seen: a card higher than its tile scrolls in it.</summary>
    public Rect View { get; init; } = Bounds;
}

/// <summary>Where everything is at one moment of a drag, in the coordinates of the dashboard's grid: scrolling and the content size don't matter.</summary>
/// <param name="Room">The grid with the free rows below it.</param>
/// <param name="Tiles">What a new tile can't lie on.</param>
/// <param name="Columns">How many a new tile may use.</param>
internal sealed record ReadingScene(Rect Room, IReadOnlyList<CardSpot> Cards, IReadOnlyList<CellRect> Tiles, double ColumnPitch, double RowPitch, int Columns = GridLayout.Columns);

/// <summary>What happens when the button is let go here.</summary>
/// <param name="TileId">The card it goes to; null = to none.</param>
/// <param name="BeforeId">On that card in front of this one; null = at the end.</param>
/// <param name="Mark">The line that shows the place.</param>
/// <param name="Cells">The place of a tile of its own.</param>
/// <param name="Pointer">The cell the pointer is at, which that place is found by.</param>
internal sealed record ReadingDrop(string? TileId, string? BeforeId, Rect Mark, CellRect? Cells = null, (int Col, int Row) Pointer = default)
{
    /// <summary>Everything stays as it is.</summary>
    public static readonly ReadingDrop None = new(null, null, Rect.Empty);
}

/// <summary>A drag of one reading, or of a heading with its section: positions in, the drop out. Knows nothing of windows or of what is saved.</summary>
/// <param name="ids">What moves: a sensor's id; or a heading's key and the readings below it.</param>
/// <param name="start">Where the button went down, in the grid's coordinates.</param>
/// <param name="scale">How large the grid is drawn: the pointer has to move as far at any size.</param>
/// <param name="alone">The place of the card when this is all it shows: then the whole tile moves, and it isn't in its own way.</param>
/// <param name="rows">The height of a tile of its own.</param>
internal sealed class ReadingDrag(string tileId, IReadOnlyList<string> ids, Point start, double scale = 1, CellRect? alone = null, int rows = 4)
{
    /// <summary>A click is no drag.</summary>
    public const double Threshold = 5;

    /// <summary>The thickness of the line that shows the place.</summary>
    public const double MarkSize = 3;

    public bool IsStarted { get; private set; }

    public ReadingDrop Drop { get; private set; } = ReadingDrop.None;

    /// <summary>False = still a click.</summary>
    public bool Move(Point at, Func<ReadingScene> scene)
    {
        IsStarted |= (at - start).Length * scale >= Threshold;
        if (IsStarted)
        {
            Drop = DropAt(at, scene());
        }

        return IsStarted;
    }

    private ReadingDrop DropAt(Point at, ReadingScene scene)
    {
        if (scene.Cards.FirstOrDefault(c => c.Bounds.Contains(at)) is { } card)
        {
            return OnCard(at, card);
        }

        if (!scene.Room.Contains(at))
        {
            return ReadingDrop.None;
        }

        var (col, row) = ((int)(at.X / scene.ColumnPitch), (int)(at.Y / scene.RowPitch));
        var taken = alone is { } own ? [.. scene.Tiles.Where(t => t != own)] : scene.Tiles;
        if (taken.Any(t => t.Overlaps(new CellRect(col, row, 1, 1))))
        {
            return ReadingDrop.None; // on a tile that takes no readings
        }

        var (colSpan, rowSpan) = alone is { } its ? (its.ColSpan, its.RowSpan) : (DeviceTiles.ColSpan, rows);
        var cells = CardMoves.PlaceFor(taken, col, row, colSpan, rowSpan, scene.Columns);
        return cells == alone ? ReadingDrop.None : new ReadingDrop(null, null, Rect.Empty, cells, (col, row));
    }

    private ReadingDrop OnCard(Point at, CardSpot card)
    {
        var items = card.Items;
        var on = card.View.Contains(at) ? items.FirstOrDefault(i => IsOn(at, i, items)) : null;
        bool IsMoving(ReadingSpot item) => card.TileId == tileId && ids.Contains(item.Id);
        if (on is not null && IsMoving(on))
        {
            return ReadingDrop.None;
        }

        var isAfter = on is null || (on.IsWide ? at.Y >= on.Bounds.Top + (on.Bounds.Height / 2) : at.X >= on.Bounds.Left + (on.Bounds.Width / 2));
        var place = on is null ? items.Count : items.ToList().IndexOf(on) + (isAfter ? 1 : 0);
        var before = items.Skip(place).FirstOrDefault(i => !IsMoving(i))?.Id;
        if (items.ToList().FindLastIndex(IsMoving) is >= 0 and var last && items.ElementAtOrDefault(last + 1)?.Id == before)
        {
            return ReadingDrop.None; // it stands there now
        }

        // Right below a closed heading is in front of what it hides. A section can't go there: it would take that over.
        before = place > 0 && items[place - 1].HiddenId is { } hidden && !CardFlow.IsHeading(ids[0]) ? hidden : before;
        return new ReadingDrop(card.TileId, before, MarkAt(card, on ?? items.LastOrDefault(), isAfter));
    }

    /// <summary>The space between two belongs to the nearer one, and below a low one to it as far as its line goes.</summary>
    private static bool IsOn(Point at, ReadingSpot item, IReadOnlyList<ReadingSpot> all)
    {
        var bottom = all.Where(i => Math.Abs(i.Bounds.Top - item.Bounds.Top) < 1).Max(i => i.Bounds.Bottom);
        return at.X >= item.Bounds.Left - (CardFlow.Gap / 2) && at.X < item.Bounds.Right + (CardFlow.Gap / 2) && at.Y >= item.Bounds.Top && at.Y < bottom;
    }

    /// <summary>Of a card that is cut off by its tile no more is marked than is seen.</summary>
    private static Rect MarkAt(CardSpot card, ReadingSpot? item, bool isAfter)
    {
        var mark = LineAt(card, item, isAfter);
        var (top, bottom) = (Math.Max(mark.Top, card.View.Top), Math.Min(mark.Bottom, card.View.Bottom));
        return bottom > top ? new Rect(mark.Left, top, mark.Width, bottom - top)
            : new Rect(card.View.Left, mark.Top < card.View.Top ? card.View.Top : card.View.Bottom - MarkSize, card.View.Width, MarkSize);
    }

    private static Rect LineAt(CardSpot card, ReadingSpot? item, bool isAfter) =>
        item is null ? new Rect(card.Bounds.Left, card.Bounds.Top, card.Bounds.Width, MarkSize)
        : item.IsWide ? new Rect(item.Bounds.Left, (isAfter ? item.Bounds.Bottom : item.Bounds.Top) - (MarkSize / 2), item.Bounds.Width, MarkSize)
        : new Rect((isAfter ? item.Bounds.Right + (CardFlow.Gap / 2) : item.Bounds.Left - (CardFlow.Gap / 2)) - (MarkSize / 2), item.Bounds.Top, MarkSize, item.Bounds.Height);
}

/// <summary>The size of one reading while its corner is dragged, or by the arrow keys: steps only, from the size it is shown with.</summary>
internal sealed class ReadingResize
{
    private readonly CardSize? _own;
    private readonly CardSize _shown;
    private readonly Func<int, bool> _isBeside;
    private readonly int _units;
    private readonly double _unitWidth;
    private readonly double _textScale;
    private readonly Point _start;

    /// <param name="units">Of a line on this card (<see cref="CardPlan.Units"/>).</param>
    /// <param name="cardWidth">What a line has for its readings.</param>
    /// <param name="textScale">Larger text makes the heights larger.</param>
    /// <param name="isBeside">Whether it has its graph beside it when normal at a width; null = as it is shown, at that width.</param>
    public ReadingResize(CardCell cell, int units, double cardWidth, double textScale = 1, Point start = default, Func<int, bool>? isBeside = null)
    {
        (_own, _units, _textScale, _start) = (cell.Item.Size, units, textScale, start);
        _unitWidth = Math.Max(1, (cardWidth + CardFlow.Gap) / units);
        _shown = new CardSize(
            cell.Units >= units ? CardFlow.Units : Widths.MinBy(w => Math.Abs(w - cell.Units)),
            cell.Look switch { CardItemLook.Small => 0, CardItemLook.Large => 2, _ => 1 });
        _isBeside = isBeside ?? (width => cell.Look == CardItemLook.Beside && width == _shown.Units);
    }

    /// <summary>A narrow card has fewer; the whole line is always one of them.</summary>
    private IEnumerable<int> Widths => CardFlow.Widths.Where(w => w < _units).Append(CardFlow.Units);

    /// <summary>The nearest size when the pointer is there; the one it had, automatic too, when that is the nearest.</summary>
    public CardSize? At(Point at)
    {
        var units = Shown(_shown.Units) + ((at.X - _start.X) / _unitWidth);
        var width = Widths.MinBy(w => Math.Abs(Shown(w) - units));

        // Wide, with its graph beside it, a normal one is lower; made narrower the graph goes below again.
        double[] heights = [CardFlow.SmallHeight, _isBeside(width) ? CardFlow.BesideHeight : CardFlow.NormalHeight, CardFlow.LargeHeight];
        var height = heights[_shown.Step] + ((at.Y - _start.Y) / _textScale);
        return Chosen(new CardSize(width, Enumerable.Range(0, heights.Length).MinBy(s => Math.Abs(heights[s] - height))));
    }

    /// <summary>One step wider or narrower, higher or lower.</summary>
    public CardSize? Step(int wider, int higher)
    {
        var widths = Widths.ToList();
        return Chosen(new CardSize(widths[Math.Clamp(widths.IndexOf(_shown.Units) + wider, 0, widths.Count - 1)], Math.Clamp(_shown.Step + higher, 0, CardFlow.MaxStep)));
    }

    /// <summary>"Load: 50 % wide, large".</summary>
    public string Describe(string name, CardSize? size)
    {
        var its = size ?? _shown;
        var height = its.Step switch { 0 => "small", 1 => "normal", _ => "large" };
        return string.Create(CultureInfo.CurrentCulture, $"{name}: {Math.Round(100.0 * Shown(its.Units) / _units):0} % wide, {height}");
    }

    /// <summary>Another height alone keeps the width that was saved, also one that a narrow card can't show.</summary>
    private CardSize? Chosen(CardSize size) => size == _shown ? _own : size.Units == _shown.Units && _own is { } own ? size with { Units = own.Units } : size;

    private int Shown(int units) => Math.Min(units, _units);
}
