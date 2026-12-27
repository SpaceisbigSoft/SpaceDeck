using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Views;

/// <summary>
/// Picks a tile's DataTemplate ("Tile.&lt;WidgetType&gt;", or "Tile.Missing") from the canvas resources; in the new look
/// "New.Tile.&lt;…&gt;" where there is one. A change of look rebuilds the tiles, so they are picked again.
/// </summary>
public sealed class TileTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not TileViewModel tile || container is not FrameworkElement element)
        {
            return null;
        }

        return KeysOf(tile, SkinManager.NewLook).Select(element.TryFindResource).OfType<DataTemplate>().FirstOrDefault();
    }

    /// <summary>
    /// The templates to try, best first. In the new look a section laid out as a part of the PC has a template of its own. The
    /// kinds that came with 0.3.0 have one template for both looks.
    /// </summary>
    internal static IEnumerable<string> KeysOf(TileViewModel tile, bool newLook)
    {
        var key = KeyOf(tile);
        if (newLook)
        {
            if (tile.Type == WidgetType.Section && SectionLayouts.IsPart(tile.Spec.Layout))
            {
                yield return "Part." + key;
            }

            yield return "New." + key;
        }

        yield return key;
        yield return "New." + key;
    }

    internal static string KeyOf(TileViewModel tile) =>
        tile.IsMissing ? (tile.IsForScreen ? "Tile.Missing.Screen" : "Tile.Missing") : tile.IsForScreen ? "Tile.BigNumber.Screen" : $"Tile.{tile.Type}";
}

/// <summary>Visible when some (not all) of a tile's sensors are missing, outside edit mode.</summary>
public sealed class PartialMissingConverter : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        values is [int missing, bool isMissing, bool waiting, bool editing] && missing > 0 && !isMissing && !waiting && !editing
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A width made for a tile's usual width, for the one it is drawn with (<see cref="DashboardGridPanel.StretchProperty"/>).</summary>
public sealed class StretchedConverter : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        values is [double width, double stretch] && double.IsFinite(width) && double.IsFinite(stretch) ? Math.Round(width * stretch) : double.PositiveInfinity;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Shows one dashboard (DataContext: <see cref="DashboardDocumentViewModel"/>) and handles dragging and resizing
/// tiles in edit mode. Positions snap to grid cells; the drop is committed (with collision push-down) on mouse-up.
/// </summary>
public partial class DashboardCanvas : UserControl
{
    public static readonly DependencyProperty IsEditableProperty = DependencyProperty.Register(
        nameof(IsEditable), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(true, OnEditStateChanged));

    private static readonly DependencyProperty IsEditingProperty = DependencyProperty.Register(
        "IsEditing", typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(false, OnEditStateChanged));

    private static readonly DependencyPropertyKey EditModeKey = DependencyProperty.RegisterReadOnly(
        nameof(EditMode), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(false));

    public static readonly DependencyProperty EditModeProperty = EditModeKey.DependencyProperty;

    private static readonly DependencyPropertyKey SharesColumnsKey = DependencyProperty.RegisterReadOnly(
        nameof(SharesColumns), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(false));

    public static readonly DependencyProperty SharesColumnsProperty = SharesColumnsKey.DependencyProperty;

    /// <summary>Right-clicking a section row offers "Hide …" (off where the host window builds its own menu, like the sidebar).</summary>
    public static readonly DependencyProperty RowMenusProperty = DependencyProperty.Register(
        nameof(RowMenus), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(true));

    /// <summary>Tiles offer buttons for what is missing (off for a picture nobody can click: the cooler screen).</summary>
    public static readonly DependencyProperty ShowsRepairsProperty = DependencyProperty.Register(
        nameof(ShowsRepairs), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(true));

    /// <summary>Stack tiles in one column, each as tall as needed (the sidebar). Ignored while editing.</summary>
    public static readonly DependencyProperty StackedProperty = DependencyProperty.Register(
        nameof(Stacked), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(false, (d, _) =>
        {
            ((DashboardCanvas)d).ApplyFullLoadTone();
            ((DashboardCanvas)d).ApplyEditMode();
        }));

    /// <summary>
    /// Shows the dashboard's background picture (on by default). Off in the cooler screen renderer, which draws the
    /// background across the whole screen itself.
    /// </summary>
    public static readonly DependencyProperty ShowsBackgroundProperty = DependencyProperty.Register(
        nameof(ShowsBackground), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(true, (d, _) => ((DashboardCanvas)d).UpdateScreenLayer()));

    /// <summary>"Choose card…" on a tile (the parameter) whose device is gone; for templates outside this file.</summary>
    public static readonly RoutedUICommand ChooseDeviceCommand = new("Choose another…", nameof(ChooseDeviceCommand), typeof(DashboardCanvas));

    /// <summary>"Replace sensor…" on a tile (the parameter) with sensors that are gone.</summary>
    public static readonly RoutedUICommand ReplaceSensorCommand = new("Replace sensor…", nameof(ReplaceSensorCommand), typeof(DashboardCanvas));

    /// <summary>In a window of its own: a layout made for a monitor (<see cref="DashboardScreen.IsMonitor"/>) is drawn as large as fits.</summary>
    public static readonly DependencyProperty FillsMonitorProperty = DependencyProperty.Register(
        nameof(FillsMonitor), typeof(bool), typeof(DashboardCanvas), new PropertyMetadata(false, (d, _) => ((DashboardCanvas)d).FillMonitor()));

    private const int EditExtraRows = 6;

    /// <summary>Space between the square editor's frame and the preview beside it, and the preview's largest side.</summary>
    private const double PreviewGap = 28;
    private const double PreviewMaxSide = 300;
    private const double AutoScrollMargin = 36;
    private const double AutoScrollStep = 14;

    /// <summary>Wait for bursts (catalog rebuilds, monitor changes, several rows hidden) to settle before fitting again.</summary>
    private static readonly TimeSpan FitDelay = TimeSpan.FromMilliseconds(200);

    private readonly DispatcherTimer _fitTimer;

    /// <summary>While a layout fills its monitor (<see cref="FillMonitor"/>): its area, and the margin that centres it.</summary>
    private (ScreenLayoutGrid Area, Thickness Margin)? _filled;

    private Thickness _usualMargin;
    private bool _fitToHeight;
    private double _manualScale = 1;
    private double _scale = 1;

    private DashboardGridPanel? _panel;
    private DragKind _drag;
    private TileViewModel? _tile;
    private FrameworkElement? _container;
    private UIElement? _captured;
    private Point _start;
    private CellRect _origin;
    private CellRect _target;
    private TileRoom _dragRoom;
    private DashboardDocumentViewModel? _watched;

    public DashboardCanvas()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ChooseDeviceCommand, (_, e) => ChooseDevice(e.OriginalSource as FrameworkElement, e.Parameter as TileViewModel)));
        CommandBindings.Add(new CommandBinding(ReplaceSensorCommand, (_, e) => Document?.FixSensorsCommand.Execute(e.Parameter)));
        SetBinding(IsEditingProperty, new Binding(nameof(DashboardDocumentViewModel.IsEditing)) { FallbackValue = false });

        // Elements inside tiles (focus changes, inner lists, layout updates) ask the page to scroll them into view,
        // which pushed the top rows out of sight on smaller windows. Only the user (or drag auto-scroll) scrolls the page.
        Surface.AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) => e.Handled = true));

        // But what Tab reaches must be seen. (While editing in the new look the tiles do it themselves.)
        Surface.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (InputManager.Current.MostRecentInputDevice is KeyboardDevice && !(EditMode && SkinManager.NewLook)
                && e.NewFocus is FrameworkElement focused && Surface.IsAncestorOf(focused))
            {
                ScrollTo(focused);
            }
        }));

        // A different dashboard starts at the top.
        DataContextChanged += (_, _) =>
        {
            CancelReading();
            Scroller.ScrollToTop();
            Watch(DataContext as DashboardDocumentViewModel);
        };
        ContextMenuOpening += OnContextMenuOpening;
        PreviewKeyDown += (_, e) => e.Handled |= KeyWhileDragging(e.Key);

        // Fit to height: re-fit when the room changes (window resize, monitor/DPI/taskbar, global UI size) or the
        // content's height does (rows hidden/shown, sections edited, tiles or catalog changed, skin fonts). Value updates
        // don't change heights, and a re-fit after our own scale change measures the same unscaled height again, so it
        // settles at once (see Fit).
        _fitTimer = new DispatcherTimer { Interval = FitDelay };
        _fitTimer.Tick += (_, _) =>
        {
            _fitTimer.Stop();
            Fit();
        };
        SizeChanged += (_, _) =>
        {
            FillMonitor();
            ScheduleFit();
        };
        Legend.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged)
            {
                ScheduleFit();
            }
        };
        Surface.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged)
            {
                ScheduleFit();
            }

            UpdateScreenLayer();
        };
        Loaded += (_, _) =>
        {
            ScheduleFit();
            Watch(DataContext as DashboardDocumentViewModel);
        };
        Unloaded += (_, _) =>
        {
            _fitTimer.Stop();
            CancelReading();
            HideNote();
            Watch(null);
        };
    }

    private enum DragKind
    {
        None,
        Move,
        Resize,
    }

    /// <summary>False where tiles can't be moved (a window of its own, the sidebar): no edit chrome even while the page is editing.</summary>
    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    public bool FillsMonitor
    {
        get => (bool)GetValue(FillsMonitorProperty);
        set => SetValue(FillsMonitorProperty, value);
    }

    public bool ShowsRepairs
    {
        get => (bool)GetValue(ShowsRepairsProperty);
        set => SetValue(ShowsRepairsProperty, value);
    }

    public bool RowMenus
    {
        get => (bool)GetValue(RowMenusProperty);
        set => SetValue(RowMenusProperty, value);
    }

    public bool Stacked
    {
        get => (bool)GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    public bool ShowsBackground
    {
        get => (bool)GetValue(ShowsBackgroundProperty);
        set => SetValue(ShowsBackgroundProperty, value);
    }

    /// <summary>In the new look the dashboard takes the window's whole width and shows all fans (<see cref="DashboardGridPanel.FitsWindow"/>). Off for the cooler's picture.</summary>
    public bool FitsWindow { get; init; } = true;

    /// <summary>True when tiles show their edit chrome and can be dragged.</summary>
    public bool EditMode => (bool)GetValue(EditModeProperty);

    /// <summary>It is the sidebar: the bars of all its sections stand in one column (<see cref="SectionView.SharesColumns"/>).</summary>
    public bool SharesColumns => (bool)GetValue(SharesColumnsProperty);

    /// <summary>The content size in use now (the fitted one while fitting); 1 = 100 %.</summary>
    public double EffectiveScale => _scale;

    /// <summary>
    /// Sets the per-window content size (<see cref="ContentSize"/>): fit to height, or a manual 70–150 %. Off (the
    /// default, used by the main window) leaves the content at 100 %.
    /// </summary>
    public void SetContentSize(bool fitToHeight, double manualScale)
    {
        _fitToHeight = fitToHeight;
        _manualScale = ContentSize.Clamp(manualScale);
        if (_filled is not null)
        {
            return; // filling a monitor decides the size; these count again for another dashboard
        }

        if (fitToHeight)
        {
            Fit();
        }
        else
        {
            _fitTimer.Stop();
            ApplyScale(_manualScale, overflow: false);
        }
    }

    /// <summary>
    /// A layout made for a monitor, in its window: exactly its area, as large as fits and in the middle, like a cooler
    /// screen's picture. Laid out at the full 12 columns, so nothing wraps on a narrow screen. Any other dashboard is put
    /// back to its usual size.
    /// </summary>
    private void FillMonitor()
    {
        if (!FillsMonitor || Document is not { EffectiveScreen.IsMonitor: true, ScreenGrid: { } area })
        {
            if (_filled is { } filled)
            {
                _filled = null;
                if (ScaleHost.Margin == filled.Margin)
                {
                    ScaleHost.Margin = _usualMargin;
                }

                Surface.Width = double.NaN;
                Surface.Height = double.NaN;
                Surface.HorizontalAlignment = HorizontalAlignment.Stretch;
                Surface.Clip = null;
                SetContentSize(_fitToHeight, _manualScale);
            }

            return;
        }

        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return; // not laid out yet: comes again with its size
        }

        // A pixel spare for layout rounding, or a scroll bar shows.
        var scale = Math.Max(0.1, Math.Floor(Math.Min((ActualWidth - 1) / area.WidthPx, (ActualHeight - 1) / area.HeightPx) * 200) / 200);
        var margin = new Thickness(
            Math.Max(0, Math.Floor((ActualWidth - (area.WidthPx * scale)) / 2)), Math.Max(0, Math.Floor((ActualHeight - (area.HeightPx * scale)) / 2)), 0, 0);
        if (ScaleHost.Margin != _filled?.Margin)
        {
            _usualMargin = ScaleHost.Margin;
        }

        if (_filled?.Area != area)
        {
            _fitTimer.Stop();
            Surface.Width = GridLayout.FullWidthPx;
            Surface.Height = area.HeightPx;
            Surface.HorizontalAlignment = HorizontalAlignment.Left;
            Surface.Clip = new RectangleGeometry(new Rect(0, 0, area.WidthPx, area.HeightPx));
        }

        _filled = (area, margin);
        ScaleHost.Margin = margin;
        ApplyScale(scale, overflow: false);
    }

    private void ScheduleFit()
    {
        if (_filled is not null)
        {
            FillMonitor();
            return;
        }

        if (!_fitToHeight)
        {
            return;
        }

        _fitTimer.Stop();
        _fitTimer.Start();
    }

    /// <summary>
    /// Scale = min(1, room ÷ content height at 100 %), floored at <see cref="ContentSize.Minimum"/> or, in the new look's
    /// sidebar, at 12 px text (then it scrolls and a hint shows). The content is measured unscaled — at the unscaled width with unlimited height — so the result
    /// depends only on the content and the room, never on the scale currently applied: no layout loop.
    /// </summary>
    private void Fit()
    {
        if (!_fitToHeight || !IsLoaded || _filled is not null)
        {
            return;
        }

        var margin = ScaleHost.Margin;
        var width = Scroller.ActualWidth - margin.Left - margin.Right;

        // The whole control (hint row included), so showing the hint doesn't change the answer.
        var room = ActualHeight - margin.Top - margin.Bottom;
        if (width <= 0 || room <= 0)
        {
            return; // not laid out yet, or hidden; Loaded/SizeChanged fit again later
        }

        Surface.Measure(new Size(width, double.PositiveInfinity));
        Legend.Measure(new Size(width, double.PositiveInfinity)); // drawn at the same scale
        var content = Legend.DesiredSize.Height + Surface.DesiredSize.Height + (_panel?.RoomTaken ?? 0); // as if none were taken: the answer stays the same

        // That probe left Surface measured for the probe size; re-measure it for real in the next layout pass.
        ScaleHost.InvalidateMeasure();

        if (content <= 0 || double.IsNaN(content))
        {
            ApplyScale(1, overflow: false);
            return;
        }

        // A pixel spare for layout rounding (or the scrollbar shows); half-percent steps so tiny height changes don't
        // re-layout the whole page.
        var fit = Math.Floor((room - 1) / content * 200) / 200;
        var floor = Stacked && SkinManager.NewLook ? ContentSize.SidebarFloor(SkinManager.Double("Skin.Size.Row", 13)) : ContentSize.Minimum;
        var keepsTooMuch = fit < floor && KeepsRoomForSensors;
        if (_panel is not null)
        {
            // Room kept for rows still to come is no reason to scroll. (The Surface may have more than the panel: that stays.)
            _panel.KeptRoom = keepsTooMuch
                ? Math.Max(0, Math.Floor((room - 1) / floor) - Math.Max(0, content - _panel.RoomTaken - _panel.DesiredSize.Height))
                : double.PositiveInfinity;
        }

        ApplyScale(Math.Clamp(fit, floor, 1), overflow: fit < floor && !keepsTooMuch);
    }

    /// <summary>
    /// No sensor list yet: a sidebar's sections keep their saved height (<see cref="TileViewModel.FitsContent"/>). There are no
    /// rows to hide, and with them it may well fit.
    /// </summary>
    private bool KeepsRoomForSensors => Stacked && Document?.Tiles.Any(t => t.Type == WidgetType.Section && !t.FitsContent) == true;

    private void ApplyScale(double scale, bool overflow)
    {
        if (Math.Abs(scale - _scale) > 0.001)
        {
            _scale = scale;
            ScaleHost.LayoutTransform = Math.Abs(scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);
            PixelGrid.SetScale(ScaleHost, scale);
        }

        FitHint.Text = Stacked && SkinManager.NewLook ? "Doesn't fit: scroll, or hide some rows (right-click a row)"
            : Stacked
            ? "Doesn't fit — hide some rows (right-click a row)"
            : "Doesn't fit — scroll for the rest, or make the window taller";
        FitHint.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
    }

    private DashboardDocumentViewModel? Document => DataContext as DashboardDocumentViewModel;

    private static void OnEditStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (DashboardCanvas)d;
        canvas.SetValue(EditModeKey, canvas.IsEditable && (bool)canvas.GetValue(IsEditingProperty));
        canvas.ApplyEditMode();
    }

    /// <summary>Right-click on a section row: hide it / show hidden rows / edit (the window's own menu shows elsewhere).</summary>
    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // While editing only in the new look: the classic one keeps its buttons alone.
        if (!RowMenus || (EditMode && !SkinManager.NewLook) || DataContext is not DashboardDocumentViewModel dashboard)
        {
            return;
        }

        if (OpenCardMenu(e, dashboard))
        {
            e.Handled = true;
            return;
        }

        var (tile, row) = SectionRowMenu.Find(e.OriginalSource);
        if (tile is null || tile.Type != WidgetType.Section)
        {
            return;
        }

        var menu = new ContextMenu { PlacementTarget = this };
        foreach (var item in SectionRowMenu.Items(dashboard, tile, row))
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>
    /// "Choose another…" where a device is gone: the ones there are now, first for every tile and section of this dashboard
    /// that was set to the missing one, then for this one alone.
    /// </summary>
    private void ChooseDevice_Click(object sender, RoutedEventArgs e) => ChooseDevice(sender as FrameworkElement);

    /// <summary>The same for a tile view of its own; <paramref name="button"/>'s DataContext is the tile.</summary>
    internal void ChooseDevice(FrameworkElement? button) => ChooseDevice(button, button?.DataContext as TileViewModel);

    /// <summary>From the status line, on the page only: the choices open at the button that asked for them.</summary>
    private void OnChooseDeviceRequested(TileViewModel tile, TileDevice? missing)
    {
        if (IsEditable && IsVisible && !Stacked && ShowsRepairs)
        {
            ChooseDevice(Keyboard.FocusedElement as System.Windows.Controls.Primitives.ButtonBase ?? (FrameworkElement)this, tile, missing);
        }
    }

    private void ChooseDevice(FrameworkElement? button, TileViewModel? tile, TileDevice? missing = null)
    {
        if (button is null || tile is null || DataContext is not DashboardDocumentViewModel dashboard)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = button,
            Placement = button == this ? System.Windows.Controls.Primitives.PlacementMode.Center : System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        void Add(string text, Action choose)
        {
            var item = new MenuItem { Header = SectionRowMenu.MenuText(text) };
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }

        var devices = dashboard.DevicesFor(tile, missing);
        foreach (var device in devices)
        {
            if (device.Value is { } id && dashboard.CountFor(tile, id, missing) is > 1 and var count)
            {
                Add($"{device.Label}, for all {count} tiles set to {missing?.ShortName ?? tile.State.Device ?? "the missing one"}", () => dashboard.SetDevice(tile, id, all: true, missing));
            }
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Only this one:", IsEnabled = false });
        }

        foreach (var device in devices)
        {
            Add(device.Label, () => dashboard.SetDevice(tile, device.Value, missing: missing));
        }

        if (tile.Section is null)
        {
            Add("Another sensor…", () => dashboard.ChooseSensor(tile, missing));
        }

        menu.IsOpen = true;
    }

    private void Panel_Loaded(object sender, RoutedEventArgs e)
    {
        _panel = (DashboardGridPanel)sender;
        _panel.SizeChanged -= OnPanelSizeChanged;
        _panel.SizeChanged += OnPanelSizeChanged;
        ApplyEditMode();
    }

    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e) => UpdateScreenLayer();

    /// <summary>Follows the shown dashboard's background and screen layout settings.</summary>
    private void Watch(DashboardDocumentViewModel? dashboard)
    {
        if (!ReferenceEquals(_watched, dashboard))
        {
            if (_watched is not null)
            {
                _watched.PropertyChanged -= OnDashboardPropertyChanged;
                _watched.ChooseDeviceRequested -= OnChooseDeviceRequested;
            }

            _watched = dashboard;
            if (dashboard is not null)
            {
                dashboard.PropertyChanged += OnDashboardPropertyChanged;
                dashboard.ChooseDeviceRequested += OnChooseDeviceRequested;
            }
        }

        ApplyFullLoadTone();
        UpdateScreenLayer();
    }

    /// <summary>The sidebar keeps the deep blue, and its sections their common columns, also while it is edited on the Dashboard page.</summary>
    private void ApplyFullLoadTone()
    {
        var isSidebar = Stacked || Document?.IsSidebar == true;
        FullLoadTone.SetIsStrong(this, isSidebar);
        SetValue(SharesColumnsKey, isSidebar);
    }

    private void OnDashboardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DashboardDocumentViewModel.IsScreenLayout) or nameof(DashboardDocumentViewModel.ScreenGrid)
            or nameof(DashboardDocumentViewModel.HasBackground))
        {
            UpdateScreenLayer();
        }
    }

    /// <summary>
    /// The background (behind the page, or in a screen layout's area) and, while editing a screen layout, the frame of
    /// the screen's area with its caption and the live preview beside it.
    /// </summary>
    private void UpdateScreenLayer()
    {
        FillMonitor();
        var dashboard = DataContext as DashboardDocumentViewModel;
        var grid = dashboard?.ScreenGrid;
        if (_panel is not null && _panel.FitsWindow != (FitsWindow && grid is null))
        {
            _panel.FitsWindow = !_panel.FitsWindow;
            Dispatcher.InvokeAsync(UpdateScreenLayer, DispatcherPriority.Loaded); // the frame again, once the columns have their new width
        }

        var background = ShowsBackground && dashboard?.HasBackground == true;
        PageBackground.Margin = new Thickness(0, 0, FillsMonitor && SkinManager.NewLook ? ScaleHost.Margin.Right : 0, 0); // in line with the tiles: DashboardWindow's right margin is smaller by this
        PageBackground.Visibility = background && grid is null ? Visibility.Visible : Visibility.Collapsed;

        if (grid is not { } area || _panel is null || (Stacked && !EditMode))
        {
            ScreenBackground.Visibility = Visibility.Collapsed;
            SetFrameVisible(false);
            ScreenLayer.MinHeight = 0;
            return;
        }

        var bounds = _panel.CellBounds(area.Cells);
        var topLeft = _panel.TranslatePoint(bounds.TopLeft, ScreenLayer);
        Place(ScreenBackground, topLeft.X, topLeft.Y, bounds.Width, bounds.Height);
        ScreenBackground.Visibility = background ? Visibility.Visible : Visibility.Collapsed;

        SetFrameVisible(EditMode);
        if (!EditMode)
        {
            ScreenLayer.MinHeight = 0;
            return;
        }

        // The frame sits just outside the area, so it doesn't cover the tiles' edges.
        Place(ScreenFrame, topLeft.X - 3, topLeft.Y - 3, bounds.Width + 6, bounds.Height + 6);
        Canvas.SetLeft(ScreenCaption, topLeft.X);
        Canvas.SetTop(ScreenCaption, topLeft.Y + bounds.Height + 8);
        ScreenCaption.MaxWidth = Math.Max(120, bounds.Width);

        var side = Math.Min(PreviewMaxSide, bounds.Height);
        var screen = dashboard?.EffectiveScreen;
        var aspect = screen is { Width: > 0, Height: > 0 } ? screen.Width / (double)screen.Height : 1;
        ScreenPreviewBox.Width = aspect >= 1 ? side : side * aspect;
        ScreenPreviewBox.Height = aspect >= 1 ? side / aspect : side;
        Canvas.SetLeft(ScreenPreviewPanel, topLeft.X + bounds.Width + PreviewGap);
        Canvas.SetTop(ScreenPreviewPanel, topLeft.Y);

        // Room below the frame for its caption, even while the tiles end higher up.
        ScreenLayer.MinHeight = topLeft.Y + bounds.Height + 32;
    }

    private void SetFrameVisible(bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ScreenFrame.Visibility = visibility;
        ScreenCaption.Visibility = visibility;
        ScreenPreviewPanel.Visibility = visible && Document?.EffectiveScreen is { IsMonitor: false } ? Visibility.Visible : Visibility.Collapsed; // the preview is the cooler's
    }

    private static void Place(FrameworkElement element, double left, double top, double width, double height)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        element.Width = Math.Max(0, width);
        element.Height = Math.Max(0, height);
    }

    /// <summary>
    /// While editing, the frames of the first column's tiles lie outside the tiles, where the scroll area would cut them off:
    /// it starts further left then, and its content as much further right, so no tile moves.
    /// </summary>
    private void MakeRoomForFrames()
    {
        var room = EditMode ? FrameRoom : 0;
        if (Scroller.Margin.Left != -room)
        {
            Scroller.Margin = new Thickness(-room, 0, 0, 0);
            ScaleHost.Margin = ScaleHost.Margin with { Left = room };
        }
    }

    private void ApplyEditMode()
    {
        MakeRoomForFrames();
        if (!EditMode)
        {
            EndDrag(commit: false);
            CancelReading();
            HideNote();
        }

        if (_panel is not null)
        {
            // While editing, show the true 12-column layout (no reflow) with spare rows to drag into.
            _panel.Reflow = !EditMode;
            _panel.ExtraRows = EditMode ? EditExtraRows : 0;
            _panel.Stacked = Stacked && !EditMode;
        }

        UpdateScreenLayer();
    }

    private void Move_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is TileViewModel tile)
        {
            EndDrag(commit: false);
            Document?.EditTileCommand.Execute(tile);
            e.Handled = true;
            return;
        }

        BeginDrag(DragKind.Move, sender, e);
    }

    private void Resize_MouseDown(object sender, MouseButtonEventArgs e) => BeginDrag(DragKind.Resize, sender, e);

    private void BeginDrag(DragKind kind, object sender, MouseButtonEventArgs e)
    {
        if (!EditMode || _panel is null || _drag != DragKind.None || _reading is not null
            || sender is not FrameworkElement element || element.DataContext is not TileViewModel tile)
        {
            return;
        }

        _drag = kind;
        _tile = tile;
        _container = TilesHost.ItemContainerGenerator.ContainerFromItem(tile) as FrameworkElement;
        _start = e.GetPosition(_panel);
        _origin = tile.Cells;
        _target = _origin;
        _captured = element;

        // The new look's surface can be chosen: its buttons show while it has the focus. (Classic: nothing to focus.)
        if (element.Focusable)
        {
            element.Focus();
        }
        else
        {
            ChooseTile(tile);
        }

        _dragRoom = TileRoom.For(_origin, Document?.ScreenGrid);
        if (_container is not null)
        {
            Panel.SetZIndex(_container, 10);
            SetBacking(_container, isOn: true);
        }

        ShowTarget();
        element.CaptureMouse();
        e.Handled = true;
    }

    private void Drag_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag == DragKind.None || _panel is null || _tile is null)
        {
            return;
        }

        AutoScroll(e);
        var position = e.GetPosition(_panel);
        var dx = position.X - _start.X;
        var dy = position.Y - _start.Y;
        var colSteps = (int)Math.Round(dx / _panel.ColumnPitch);
        var rowSteps = (int)Math.Round(dy / DashboardGridPanel.RowPitch);

        if (_drag == DragKind.Move)
        {
            if (_container is not null)
            {
                _container.RenderTransform = new TranslateTransform(dx, dy);
            }

            _target = _dragRoom.Moved(_origin, colSteps, rowSteps);
        }
        else
        {
            _target = _dragRoom.Resized(_tile.Type, _origin, _origin.ColSpan + colSteps, _origin.RowSpan + rowSteps);

            // Resize live so the content reflows as you drag.
            _tile.ColSpan = _target.ColSpan;
            _tile.RowSpan = _target.RowSpan;
        }

        ShowTarget();
    }

    private void Drag_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag != DragKind.None)
        {
            EndDrag(commit: true);
            e.Handled = true;
        }
    }

    private void Drag_LostCapture(object sender, MouseEventArgs e)
    {
        // Capture lost without a mouse-up (Alt+Tab, a dialog popping up): cancel.
        if (_drag != DragKind.None && ReferenceEquals(sender, _captured))
        {
            EndDrag(commit: false);
        }
    }

    private void EndDrag(bool commit)
    {
        if (_drag == DragKind.None)
        {
            return;
        }

        var tile = _tile;
        var target = _target;
        var changed = target != _origin;
        _drag = DragKind.None;
        _tile = null;

        if (_container is not null)
        {
            _container.ClearValue(RenderTransformProperty);
            SetBacking(_container, isOn: false);
            Panel.SetZIndex(_container, SkinManager.NewLook && _container.IsKeyboardFocusWithin ? ChosenZIndex : 0);
            _container = null;
        }

        Ghost.Visibility = Visibility.Collapsed;
        DropPlace.Visibility = Visibility.Collapsed;
        var captured = _captured;
        _captured = null;
        captured?.ReleaseMouseCapture();

        if (tile is null)
        {
            return;
        }

        if (commit && changed && Document is { } doc)
        {
            doc.CommitLayout(tile, target);
        }
        else
        {
            tile.LoadPosition(); // undo a live resize
        }
    }

    /// <summary>New look: its tiles are transparent, so without a background the readings below ran through those of the dragged tile.</summary>
    private static void SetBacking(FrameworkElement container, bool isOn)
    {
        if (VisualTreeHelper.GetChildrenCount(container) == 0 || VisualTreeHelper.GetChild(container, 0) is not Panel tile)
        {
            return;
        }

        if (tile.Children.OfType<Border>().FirstOrDefault(b => b.Name == BackingName) is { } old)
        {
            tile.Children.Remove(old);
        }

        if (isOn && SkinManager.NewLook)
        {
            var backing = new Border { Name = BackingName, Margin = new Thickness(-OutlineMargin), IsHitTestVisible = false }; // as far as the outline
            backing.SetResourceReference(Border.BackgroundProperty, "Skin.Background");
            tile.Children.Insert(0, backing);
        }
    }

    /// <summary>The place where the dragged tile ends up.</summary>
    private void ShowTarget() => ShowGhost(_tile is { } tile && Document is { } dashboard ? InSight(dashboard.LandingOf(tile, _target), _target) : _target);

    /// <summary>Where it ends up, or while that is scrolled out of sight the place at the pointer: a drag always shows one.</summary>
    private CellRect InSight(CellRect landing, CellRect target)
    {
        var bounds = _panel!.TransformToVisual(Scroller).TransformBounds(_panel.CellBounds(landing));
        return bounds.Bottom > 0 && bounds.Top < Scroller.ActualHeight ? landing : target;
    }

    private void ShowGhost(CellRect cells)
    {
        if (_panel is null)
        {
            return;
        }

        var bounds = _panel.CellBounds(cells);
        var topLeft = _panel.TranslatePoint(bounds.TopLeft, GhostLayer);
        if (SkinManager.NewLook)
        {
            // As large as a tile's outline.
            Place(DropPlace, topLeft.X - OutlineMargin, topLeft.Y - OutlineMargin, bounds.Width + (2 * OutlineMargin), bounds.Height + (2 * OutlineMargin));
            DropPlace.Visibility = Visibility.Visible;
            return;
        }

        Canvas.SetLeft(Ghost, topLeft.X);
        Canvas.SetTop(Ghost, topLeft.Y);
        Ghost.Width = bounds.Width;
        Ghost.Height = bounds.Height;
        Ghost.Visibility = Visibility.Visible;
    }

    private const string BackingName = "Backing";

    /// <summary>How far the new look's outline lies outside a tile (the margin of "NewEditChrome").</summary>
    private const double OutlineMargin = 5;

    /// <summary>Room left of the first column while editing; both looks' frames lie up to 6 px outside a tile.</summary>
    private const double FrameRoom = 8;

    /// <summary>The chosen tile lies over its neighbours, where its buttons are.</summary>
    private const int ChosenZIndex = 5;

    /// <summary>The resize grip can't have the focus: give it to the tile it belongs to (new look).</summary>
    private void ChooseTile(TileViewModel tile)
    {
        if (SkinManager.NewLook && Surfaces().FirstOrDefault(s => s.DataContext == tile) is { } surface)
        {
            surface.Focus();
        }
    }

    private IEnumerable<Button> Surfaces()
    {
        var style = TryFindResource("NewEditSurface");
        var open = new Stack<DependencyObject>([TilesHost]);
        while (open.TryPop(out var at))
        {
            if (at is Button button)
            {
                if (button.Style == style)
                {
                    yield return button;
                }

                continue;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                open.Push(VisualTreeHelper.GetChild(at, i));
            }
        }
    }

    private void NewChrome_FocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TileViewModel tile }
            || TilesHost.ItemContainerGenerator.ContainerFromItem(tile) is not FrameworkElement container)
        {
            return;
        }

        var isChosen = e.NewValue is true;
        if (!isChosen || _drag == DragKind.None)
        {
            Panel.SetZIndex(container, isChosen ? ChosenZIndex : 0);
        }

        if (isChosen)
        {
            NumberTiles();
        }

        if (isChosen && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
        {
            ScrollTo(container);
        }
    }

    /// <summary>
    /// Tab goes by what lies on top, and the chosen tile lies over all others: Tab would never get past it. With numbers it goes on
    /// to the next one.
    /// </summary>
    private void NumberTiles()
    {
        KeyboardNavigation.SetTabNavigation(TilesHost, KeyboardNavigationMode.Local);
        for (var i = 0; i < TilesHost.Items.Count; i++)
        {
            if (TilesHost.ItemContainerGenerator.ContainerFromIndex(i) is { } container)
            {
                KeyboardNavigation.SetTabNavigation(container, KeyboardNavigationMode.Local);
                KeyboardNavigation.SetTabIndex(container, i);
            }
        }
    }

    /// <summary>Enter or Space (a mouse click starts a drag instead).</summary>
    private void NewChrome_Click(object sender, RoutedEventArgs e) =>
        Document?.EditTileCommand.Execute((sender as FrameworkElement)?.DataContext);

    private void NewChrome_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TileViewModel tile } || Document is not { } dashboard || _drag != DragKind.None)
        {
            return;
        }

        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            dashboard.DeleteTileCommand.Execute(tile);
            return;
        }

        var (dx, dy) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if ((dx, dy) == (0, 0) || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift))
        {
            return;
        }

        e.Handled = true;
        var cells = tile.Cells;
        var room = TileRoom.For(cells, dashboard.ScreenGrid);
        var target = Keyboard.Modifiers == ModifierKeys.Shift
            ? room.Resized(tile.Type, cells, cells.ColSpan + dx, cells.RowSpan + dy)
            : room.Moved(cells, dx, dy);
        if (target == cells)
        {
            return;
        }

        dashboard.Nudge(tile, target);
        if (TilesHost.ItemContainerGenerator.ContainerFromItem(tile) is FrameworkElement container)
        {
            UpdateLayout();
            ScrollTo(container);
        }
    }

    /// <summary>Brings what the keyboard chose or moved into view, a tile with its buttons (<see cref="Surface"/> stops WPF's own way).</summary>
    private void ScrollTo(FrameworkElement container)
    {
        const double Tools = 44;
        var top = container.TranslatePoint(default, Scroller).Y - Tools;
        var bottom = top + (container.ActualHeight * _scale) + (2 * Tools);
        if (top < 0 || bottom - top > Scroller.ActualHeight)
        {
            Scroller.ScrollToVerticalOffset(Math.Max(0, Scroller.VerticalOffset + top));
        }
        else if (bottom > Scroller.ActualHeight)
        {
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + bottom - Scroller.ActualHeight);
        }
    }

    private void AutoScroll(MouseEventArgs e)
    {
        var y = e.GetPosition(Scroller).Y;
        if (y > Scroller.ActualHeight - AutoScrollMargin)
        {
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + AutoScrollStep);
        }
        else if (y < AutoScrollMargin)
        {
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - AutoScrollStep);
        }
    }
}
