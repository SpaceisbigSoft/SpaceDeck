using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Lays tiles out on a 12-column grid of fixed-size cells (see <see cref="GridLayout"/>). Each child says where it goes with
/// the attached Col/Row/ColSpan/RowSpan properties. When the window is too narrow for 12 columns: with <see cref="Reflow"/> on
/// (viewing), tiles wrap into fewer columns; with it off (editing), the grid shrinks to fit. In the new look the columns
/// stretch to the width that is there (<see cref="FitsWindow"/>); else tiles keep their size and extra width stays empty.
/// </summary>
/// <remarks>
/// The scroll bar beside it can't make it flicker: in the Fluent theme that lies over the content, so the width here is the
/// same with it and without it.
/// </remarks>
public sealed class DashboardGridPanel : Panel
{
    public static readonly DependencyProperty ColProperty = DependencyProperty.RegisterAttached(
        "Col", typeof(int), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(int), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty ColSpanProperty = DependencyProperty.RegisterAttached(
        "ColSpan", typeof(int), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty RowSpanProperty = DependencyProperty.RegisterAttached(
        "RowSpan", typeof(int), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty ReflowProperty = DependencyProperty.Register(
        nameof(Reflow), typeof(bool), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Empty rows added below the last tile (room to drag into while editing).</summary>
    public static readonly DependencyProperty ExtraRowsProperty = DependencyProperty.Register(
        nameof(ExtraRows), typeof(int), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>While viewing in a window with room for more than 12 columns: the last groups move to the right (<see cref="GroupFlow"/>).</summary>
    public static readonly DependencyProperty MoveGroupsProperty = DependencyProperty.Register(
        nameof(MoveGroups), typeof(bool), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Stacked layout (the sidebar): one column, tiles in reading order, no grid snapping.</summary>
    public static readonly DependencyProperty StackedProperty = DependencyProperty.Register(
        nameof(Stacked), typeof(bool), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>In the stacked layout, the tile takes its content's height instead of its row span.</summary>
    public static readonly DependencyProperty FitsContentProperty = DependencyProperty.RegisterAttached(
        "FitsContent", typeof(bool), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>
    /// The dashboard is fitted to its window (new look): the columns stretch to its width, and a group that grows with its rows
    /// (<see cref="TileViewModel.GrowsWithRows"/>) shows them all. Off for a screen layout and the cooler's picture.
    /// </summary>
    public static readonly DependencyProperty FitsWindowProperty = DependencyProperty.Register(
        nameof(FitsWindow), typeof(bool), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>
    /// On each tile, for what is inside it: how much wider it is drawn than its saved columns usually are, less than 1 where a
    /// narrow window has fewer columns; 1 where the columns don't stretch.
    /// </summary>
    public static readonly DependencyProperty StretchProperty = DependencyProperty.RegisterAttached(
        "Stretch", typeof(double), typeof(DashboardGridPanel), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>By tile id, for the tiles are made again whenever the list of sensors changes.</summary>
    private readonly Dictionary<string, HeldRows> _held = new(StringComparer.Ordinal);

    /// <summary>What the growing tiles needed at the last measuring.</summary>
    private readonly List<(TileViewModel Tile, int Rows, int Width)> _needed = [];

    /// <summary>
    /// The highest each growing tile was shown in this layout and room, with the user's choices it had then. It only goes up
    /// until those change, so the columns chosen by it (<see cref="GridLayout.ColumnsToFill"/>) can't go back and forth, nor
    /// change for a fan that drops out.
    /// </summary>
    private readonly Dictionary<string, (string Setup, int Rows)> _highest = new(StringComparer.Ordinal);

    /// <summary>The last choice of columns, and what it was made for; 0 = to be made.</summary>
    private ((CellRect Cells, string? Growing, string? Setup)[] Tiles, int Fitting, int Columns) _fill = ([], 0, 0);

    /// <summary>Measured since <see cref="HoldRows"/> last looked.</summary>
    private bool _wasMeasured;

    /// <summary>The time for <see cref="HoldRows"/>; tests have their own.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    /// <summary>How many groups' heights are kept, and whether the timer runs that gives room back; for the tests.</summary>
    internal (int Groups, bool IsTiming) Watched => (Math.Max(_held.Count, _needed.Count), _holdTimer?.IsEnabled == true);

    private DispatcherTimer? _holdTimer;
    private bool _isStretched;
    private double _keptRoom = double.PositiveInfinity;
    private CellRect[] _cells = [];
    private Rect[] _stacked = [];
    private int _columns = GridLayout.Columns;
    private double _pitch = GridLayout.ColumnPitchPx;

    public DashboardGridPanel()
    {
        // Only while it is in a window: LayoutUpdated comes for every layout anywhere in the app.
        Loaded += (_, _) =>
        {
            LayoutUpdated -= OnLayoutUpdated; // Loaded can come twice
            LayoutUpdated += OnLayoutUpdated;
            InvalidateMeasure(); // what it needs was forgotten when it went out of sight
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= OnLayoutUpdated;
            StopHolding();
        };
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_wasMeasured) // else it was another layout; the timer does the rest
        {
            HoldRows();
        }
    }

    private void StopHolding()
    {
        _held.Clear();
        _needed.Clear();
        _holdTimer?.Stop();
    }

    public bool FitsWindow
    {
        get => (bool)GetValue(FitsWindowProperty);
        set => SetValue(FitsWindowProperty, value);
    }

    public static double GetStretch(DependencyObject element) => (double)element.GetValue(StretchProperty);

    public static void SetStretch(DependencyObject element, double value) => element.SetValue(StretchProperty, value);

    public bool Reflow
    {
        get => (bool)GetValue(ReflowProperty);
        set => SetValue(ReflowProperty, value);
    }

    public bool MoveGroups
    {
        get => (bool)GetValue(MoveGroupsProperty);
        set => SetValue(MoveGroupsProperty, value);
    }

    public bool Stacked
    {
        get => (bool)GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    /// <summary>
    /// In the stacked layout, how high it may get while its sections wait for their sensors: the room they keep
    /// (<see cref="SpaceDeck.App.ViewModels.TileViewModel.FitsContent"/>) shrinks to it, never below what they show now.
    /// </summary>
    public double KeptRoom
    {
        get => _keptRoom;
        set
        {
            if (!_keptRoom.Equals(value))
            {
                _keptRoom = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>What <see cref="KeptRoom"/> took off the height at the last measuring.</summary>
    public double RoomTaken { get; private set; }

    public static bool GetFitsContent(DependencyObject element) => (bool)element.GetValue(FitsContentProperty);

    public static void SetFitsContent(DependencyObject element, bool value) => element.SetValue(FitsContentProperty, value);

    public int ExtraRows
    {
        get => (int)GetValue(ExtraRowsProperty);
        set => SetValue(ExtraRowsProperty, value);
    }

    /// <summary>Horizontal distance from one column's left edge to the next.</summary>
    public double ColumnPitch => _pitch;

    public static double RowPitch => GridLayout.RowPitchPx;

    public static int GetCol(DependencyObject element) => (int)element.GetValue(ColProperty);

    public static void SetCol(DependencyObject element, int value) => element.SetValue(ColProperty, value);

    public static int GetRow(DependencyObject element) => (int)element.GetValue(RowProperty);

    public static void SetRow(DependencyObject element, int value) => element.SetValue(RowProperty, value);

    public static int GetColSpan(DependencyObject element) => (int)element.GetValue(ColSpanProperty);

    public static void SetColSpan(DependencyObject element, int value) => element.SetValue(ColSpanProperty, value);

    public static int GetRowSpan(DependencyObject element) => (int)element.GetValue(RowSpanProperty);

    public static void SetRowSpan(DependencyObject element, int value) => element.SetValue(RowSpanProperty, value);

    /// <summary>Pixel rectangle of a cell range, in panel coordinates.</summary>
    public Rect CellBounds(CellRect cells)
    {
        var pitch = ColumnPitch;
        var left = cells.Col * pitch;
        var right = cells.Right * pitch;
        if (_isStretched)
        {
            // Whole pixels: every gap is as wide as the others, and the edges of all rows are in line.
            (left, right) = (Math.Round(left), Math.Round(right));
        }

        return new Rect(
            left,
            cells.Row * RowPitch,
            Math.Max(0, right - left - GridLayout.GapPx),
            Math.Max(0, (cells.RowSpan * RowPitch) - GridLayout.GapPx));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _needed.Clear();
        _wasMeasured = true;
        if (Stacked)
        {
            _isStretched = false;
            SetStretches();
            return MeasureStacked(availableSize);
        }

        RoomTaken = 0;

        var width = double.IsInfinity(availableSize.Width) ? GridLayout.FullWidthPx : availableSize.Width;
        if (width >= GridLayout.FullWidthPx)
        {
            _columns = GridLayout.Columns;
            _pitch = GridLayout.ColumnPitchPx;
        }
        else if (!Reflow)
        {
            // Editing in a narrow window: keep all 12 columns visible, smaller.
            _columns = GridLayout.Columns;
            _pitch = Math.Max(8, (width + GridLayout.GapPx) / GridLayout.Columns);
        }
        else
        {
            // Viewing in a narrow window: same size tiles, fewer columns.
            _columns = Math.Clamp((int)((width + GridLayout.GapPx) / GridLayout.ColumnPitchPx), 1, GridLayout.Columns);
            _pitch = GridLayout.ColumnPitchPx;
        }

        var children = InternalChildren;
        var layout = new CellRect[children.Count];
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            layout[i] = new CellRect(GetCol(child), GetRow(child), Math.Max(1, GetColSpan(child)), Math.Max(1, GetRowSpan(child)));
        }

        _isStretched = FitsWindow && SkinManager.NewLook;
        if (_isStretched && _columns < GridLayout.Columns)
        {
            _columns = ColumnsToFill(layout, _columns);
        }

        _cells = _columns == GridLayout.Columns ? layout : [.. GridLayout.Reflow(layout, _columns)];
        if (MoveGroups && Reflow && GroupFlow.ColumnsFor(width) is > GridLayout.Columns and var wide)
        {
            var headings = children.Cast<UIElement>()
                .Select(c => (c as FrameworkElement)?.DataContext is SpaceDeck.App.ViewModels.TileViewModel { Type: WidgetType.Label })
                .ToList();
            _cells = [.. GroupFlow.Arrange(layout, headings, wide)];
            _columns = _cells.Aggregate(GridLayout.Columns, (right, cell) => Math.Max(right, cell.Right));
        }

        if (_isStretched)
        {
            _pitch = Math.Max(8, (Math.Floor(width) + GridLayout.GapPx) / _columns);
        }

        SetStretches();
        ShowAllRows();

        var rows = 0;
        for (var i = 0; i < children.Count; i++)
        {
            if (!Grows(children[i], out _))
            {
                children[i].Measure(CellBounds(_cells[i]).Size);
            }

            rows = Math.Max(rows, _cells[i].Bottom);
        }

        rows += ExtraRows;
        return new Size(Math.Min(width, (_columns * _pitch) - GridLayout.GapPx), rows == 0 ? 0 : (rows * RowPitch) - GridLayout.GapPx);
    }

    private int ColumnsToFill(CellRect[] layout, int fitting)
    {
        // For a tile that grows also which one it is, and the user's choices for its rows.
        var tiles = layout.Select((cells, i) => Grows(InternalChildren[i], out var tile) ? (cells, tile.Id, tile.RowsSetup) : (cells, (string?)null, (string?)null)).ToArray();
        if (_fill.Fitting != fitting || !_fill.Tiles.AsSpan().SequenceEqual(tiles))
        {
            _highest.Clear();
            _fill = (tiles, fitting, 0);
        }

        if (_fill.Columns == 0)
        {
            _fill.Columns = GridLayout.ColumnsToFill(layout, fitting, [.. tiles.Select(t => t.Item2 is { } id ? _highest.GetValueOrDefault(id).Rows : 0)]);
        }

        return _fill.Columns;
    }

    /// <summary>Before the tiles are measured (<see cref="StretchProperty"/>).</summary>
    private void SetStretches()
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (_isStretched)
            {
                SetStretch(child, CellBounds(_cells[i]).Width / ((Math.Max(1, GetColSpan(child)) * GridLayout.ColumnPitchPx) - GridLayout.GapPx));
            }
            else
            {
                child.ClearValue(StretchProperty);
            }
        }
    }

    /// <summary>Not while editing: tiles are dragged on the layout as it is saved.</summary>
    private bool Grows(UIElement child, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TileViewModel? tile)
    {
        tile = (child as FrameworkElement)?.DataContext as TileViewModel;
        return _isStretched && Reflow && tile is { GrowsWithRows: true };
    }

    /// <summary>
    /// Makes the tiles that grow with their rows as many whole grid rows high as those take. They are measured without a limit
    /// and stay so: then they have no scroll bar, and a row more or less always comes here.
    /// </summary>
    private void ShowAllRows()
    {
        var children = InternalChildren;
        var spans = _cells.Select(c => c.RowSpan).ToArray();
        for (var i = 0; i < children.Count; i++)
        {
            if (Grows(children[i], out var tile))
            {
                var width = CellBounds(_cells[i]).Width;
                children[i].Measure(new Size(width, double.PositiveInfinity));
                var needed = (int)Math.Ceiling((children[i].DesiredSize.Height + GridLayout.GapPx) / RowPitch);
                _needed.Add((tile, needed, (int)width));
                spans[i] = Math.Max(needed, _held.TryGetValue(tile.Id, out var held) ? held.Rows : 0);
            }
        }

        if (_needed.Count > 0)
        {
            _cells = [.. GridLayout.Grow(_cells, spans)];
        }
    }

    /// <summary>
    /// After a layout, when the groups have their final sizes: remembers how high they are, and gives room back once it wasn't
    /// needed for a while (<see cref="HeldRows"/>).
    /// </summary>
    internal void HoldRows()
    {
        if (_needed.Count == 0)
        {
            _wasMeasured = false;
            StopHolding();
            return;
        }

        if (!IsMeasureValid)
        {
            return; // comes again
        }

        _wasMeasured = false;
        foreach (var gone in _held.Keys.Where(id => !_needed.Exists(n => n.Tile.Id == id)).ToList())
        {
            _held.Remove(gone);
        }

        foreach (var (tile, rows, width) in _needed)
        {
            if (!_held.TryGetValue(tile.Id, out var held))
            {
                _held[tile.Id] = held = new HeldRows();
            }

            if (!_highest.TryGetValue(tile.Id, out var highest) || highest.Setup != tile.RowsSetup || rows > highest.Rows)
            {
                _highest[tile.Id] = (tile.RowsSetup, rows);
                _fill.Columns = 0; // chosen again with this height, now or when the window is narrow again
                if (_columns < GridLayout.Columns)
                {
                    InvalidateMeasure();
                }
            }

            var before = held.Rows;
            if (held.Update(rows, (width, tile.RowsSetup), tile.IsWaiting, Now()) && held.Rows < before)
            {
                InvalidateMeasure();
            }
        }

        if (IsLoaded && _needed.Exists(n => _held[n.Tile.Id].IsHolding))
        {
            if (_holdTimer is null)
            {
                _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _holdTimer.Tick += (_, _) => HoldRows();
            }

            _holdTimer.Start();
        }
        else
        {
            _holdTimer?.Stop();
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        if (Stacked)
        {
            for (var i = 0; i < children.Count && i < _stacked.Length; i++)
            {
                children[i].Arrange(_stacked[i]);
            }

            return finalSize;
        }

        for (var i = 0; i < children.Count && i < _cells.Length; i++)
        {
            children[i].Arrange(CellBounds(_cells[i]));
        }

        return finalSize;
    }

    /// <summary>
    /// One column the full width, tiles top to bottom in their dashboard order (row, then column), a gap apart.
    /// Content-sized tiles (sections) take exactly their height; the rest keep their row-span height.
    /// </summary>
    private Size MeasureStacked(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? (3 * GridLayout.ColumnPitchPx) - GridLayout.GapPx : availableSize.Width;
        var children = InternalChildren;
        var order = Enumerable.Range(0, children.Count)
            .OrderBy(i => GetRow(children[i]))
            .ThenBy(i => GetCol(children[i]))
            .ToList();

        _stacked = new Rect[children.Count];
        var heights = new double[children.Count];
        var waiting = new List<int>();
        foreach (var i in order)
        {
            var child = children[i];
            double height;
            if (GetFitsContent(child) || (child as FrameworkElement)?.DataContext is SpaceDeck.App.ViewModels.TileViewModel { FitsContent: true })
            {
                child.Measure(new Size(width, double.PositiveInfinity));
                height = Math.Ceiling(child.DesiredSize.Height);
            }
            else
            {
                height = Math.Max(0, (Math.Max(1, GetRowSpan(child)) * RowPitch) - GridLayout.GapPx);
                child.Measure(new Size(width, height));
                if ((child as FrameworkElement)?.DataContext is SpaceDeck.App.ViewModels.TileViewModel { Type: WidgetType.Section })
                {
                    waiting.Add(i);
                }
            }

            heights[i] = height;
        }

        TakeRoom(width, heights, waiting);

        var y = 0.0;
        foreach (var i in order)
        {
            _stacked[i] = new Rect(0, y, width, heights[i]);
            y += heights[i] + GridLayout.GapPx;
        }

        return new Size(width, Math.Max(0, y - GridLayout.GapPx));
    }

    /// <summary>Makes the waiting sections lower, each by the same share of its empty room, until all fits <see cref="KeptRoom"/>.</summary>
    private void TakeRoom(double width, double[] heights, List<int> waiting)
    {
        RoomTaken = 0;
        var tooMuch = heights.Sum() + (Math.Max(0, heights.Length - 1) * GridLayout.GapPx) - KeptRoom;
        if (tooMuch <= 0 || waiting.Count == 0)
        {
            return;
        }

        var empty = new double[waiting.Count];
        for (var n = 0; n < waiting.Count; n++)
        {
            var child = InternalChildren[waiting[n]];
            child.Measure(new Size(width, double.PositiveInfinity));
            empty[n] = Math.Max(0, heights[waiting[n]] - Math.Ceiling(child.DesiredSize.Height));
        }

        var share = empty.Sum() is > 0 and var all ? Math.Min(1, tooMuch / all) : 0;
        for (var n = 0; n < waiting.Count; n++)
        {
            var i = waiting[n];
            var lower = Math.Min(empty[n], Math.Ceiling(empty[n] * share));
            heights[i] -= lower;
            RoomTaken += lower;
            InternalChildren[i].Measure(new Size(width, heights[i]));
        }
    }
}
