using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.App.Services;

/// <summary>
/// Draws a dashboard offscreen for a cooler screen: the real <see cref="DashboardCanvas"/> (the same tile templates, the
/// active skin), cut to the tiles' area, scaled to fit the screen and rendered with <see cref="RenderTargetBitmap"/>.
/// </summary>
/// <remarks>
/// <para>UI thread only (the dashboard's tiles and sensors live there). The canvas sits in a hidden
/// <see cref="HwndSource"/> (never shown, no taskbar button, never activated), so it is a real presentation source:
/// tiles get Loaded (sparklines and charts attach to their data, GIFs play) and resources resolve as in a window.</para>
/// <para>The canvas is laid out at the full 12-column width, so tiles keep their places (no reflow), and the result is
/// clipped to the columns and rows the tiles use: a 6-column dashboard fills a square screen. A screen layout
/// (<see cref="DashboardDocumentViewModel.ScreenGrid"/>) is clipped to its own area instead, exactly what its editor's
/// frame shows. A dashboard background fills the whole screen, edges included.</para>
/// </remarks>
internal sealed class CoolerScreenRenderer : IDisposable
{
    /// <summary>The canvas's own margin around the tiles (DashboardCanvas ScaleHost: 6 above, 16 right, 12 below).</summary>
    private const double CanvasTop = 6;
    private const double CanvasRight = 16;
    private const double CanvasBottom = 12;

    /// <summary>Space kept free at the screen's edges, as a share of its size.</summary>
    private const double EdgeMargin = 0.04;

    private readonly Border _outer;
    private readonly Border _root;
    private readonly Border _clip;
    private readonly DashboardCanvas _canvas;
    private readonly AnimatedImage _background;
    private readonly TextBlock _notice;
    private readonly TextBlock _strip;
    private readonly Border _stripPlace;
    private HwndSource? _source;
    private bool _showsBackground;

    public CoolerScreenRenderer()
    {
        _canvas = new DashboardCanvas
        {
            IsEditable = false,
            RowMenus = false,
            ShowsRepairs = false, // text only: nobody can click there
            FitsWindow = false, // the saved layout, as its editor shows it
            ShowsBackground = false, // drawn here instead, over the whole screen
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -CanvasTop, 0, 0),
        };
        _clip = new Border
        {
            ClipToBounds = true,
            Child = _canvas,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _notice = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };
        DockPanel.SetDock(_notice, Dock.Bottom);
        var content = new DockPanel();
        content.Children.Add(_notice);
        content.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, Child = _clip });
        _root = new Border { Child = content, SnapsToDevicePixels = true };

        // As a dashboard window: the skin's background, text color and font.
        _root.SetResourceReference(Border.BackgroundProperty, "Skin.Background");
        _root.SetResourceReference(TextElement.ForegroundProperty, "Skin.Text");
        _root.SetResourceReference(TextElement.FontFamilyProperty, "Skin.Font.Body");

        // The dashboard's background picture, under the tiles, across the whole screen.
        _background = new AnimatedImage();
        var layers = new Grid();
        layers.Children.Add(_background);
        layers.Children.Add(_root);

        // The new look says it in the place of the bottom line, so the tiles stay where they are.
        _strip = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        _strip.SetResourceReference(TextBlock.ForegroundProperty, "Skin.Text");
        _strip.SetResourceReference(TextBlock.FontFamilyProperty, "Skin.Font.Body");
        _stripPlace = new Border { Child = _strip, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        layers.Children.Add(_stripPlace);

        // An opaque layer under it: a JPEG has no transparency, and see-through skins would otherwise turn black.
        _outer = new Border { Child = layers, Background = Brushes.Black };
        AnimatedImage.SetPlaysUnseen(_outer, true);

        // Every picture or GIF frame shown on it (tiles and background) changes the picture.
        _outer.AddHandler(AnimatedImage.FrameShownEvent, new RoutedEventHandler((_, _) =>
        {
            FramesShown++;
            FrameShown?.Invoke();
        }));
    }

    /// <summary>With every count of <see cref="FramesShown"/>.</summary>
    public event Action? FrameShown;

    /// <summary>
    /// How many times a picture or GIF frame on the dashboard was shown (only grows): it changes whenever a GIF on it moves on,
    /// so a dashboard with a GIF is drawn when its picture changed, not on every check.
    /// </summary>
    public long FramesShown { get; private set; }

    /// <summary>
    /// Draws <paramref name="dashboard"/> upright at exactly <paramref name="drawWidth"/> × <paramref name="drawHeight"/>
    /// pixels (<see cref="ScreenGeometry.DrawSize"/>: the screen's size, swapped for a quarter turn). The result is
    /// frozen, so it can be turned (<see cref="Rotate"/>) and encoded on another thread.
    /// </summary>
    /// <param name="notice">A line under the tiles ("No readings since 9:14 PM"), or null.</param>
    public BitmapSource Render(DashboardDocumentViewModel dashboard, int drawWidth, int drawHeight, string? notice = null)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        if (!ReferenceEquals(_canvas.DataContext, dashboard))
        {
            _canvas.DataContext = dashboard;
        }

        var background = dashboard.Document.Background;
        _background.MediaPath = background?.Path;
        _background.Fit = background?.Fit ?? ImageFit.Fill;
        _background.Opacity = background?.Opacity ?? 1;
        if ((background is not null) != _showsBackground)
        {
            // The skin's background would cover the picture: the opaque layer below gives the same colour.
            _showsBackground = background is not null;
            if (_showsBackground)
            {
                _root.Background = Brushes.Transparent;
            }
            else
            {
                _root.SetResourceReference(Border.BackgroundProperty, "Skin.Background");
            }
        }

        var (contentWidth, contentHeight) = dashboard.ScreenGrid is { } grid
            ? ((double)grid.WidthPx, (double)grid.HeightPx)
            : ContentSize(dashboard.Document.Tiles);
        _clip.Width = contentWidth;
        _clip.Height = contentHeight;
        _canvas.Width = GridLayout.FullWidthPx + CanvasRight;
        _canvas.Height = CanvasTop + contentHeight + CanvasBottom + 2; // a pixel or two spare, so no scrollbar shows

        var side = Math.Min(drawWidth, drawHeight);
        var newLook = SkinManager.NewLook;
        _notice.Text = notice ?? "";
        _notice.FontSize = side * 0.06; // as on the design sheet: about 29 px on a 480-pixel LCD
        _notice.Visibility = notice is null || newLook ? Visibility.Collapsed : Visibility.Visible;
        _strip.Text = notice ?? "";
        _strip.FontSize = _notice.FontSize;
        _stripPlace.Height = Math.Round(side * 0.135);
        _stripPlace.Padding = new Thickness(Math.Round(side * 0.06), 0, Math.Round(side * 0.04), 0);
        _stripPlace.Visibility = notice is not null && newLook ? Visibility.Visible : Visibility.Collapsed;

        _outer.Width = drawWidth;
        _outer.Height = drawHeight;
        _outer.Background = OpaqueBackground();
        _stripPlace.Background = _outer.Background;
        _root.Padding = new Thickness(Math.Round(Math.Min(drawWidth, drawHeight) * EdgeMargin));

        EnsureSource(drawWidth, drawHeight);
        _outer.Measure(new Size(drawWidth, drawHeight));
        _outer.Arrange(new Rect(0, 0, drawWidth, drawHeight));
        _outer.UpdateLayout();

        var bitmap = new RenderTargetBitmap(drawWidth, drawHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(_outer);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// The same for a ready-made display (<see cref="PumpDisplays"/>). It takes nothing from the skin and has no parts that
    /// load, so it needs no offscreen window.
    /// </summary>
    public static BitmapSource RenderDisplay(string? design, ArtModel model, int drawWidth, int drawHeight, IReadOnlyDictionary<string, string>? colours = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var element = new PumpDisplayElement { Design = design, Model = model, Colours = colours, Width = drawWidth, Height = drawHeight };
        element.Measure(new Size(drawWidth, drawHeight));
        element.Arrange(new Rect(0, 0, drawWidth, drawHeight));
        var bitmap = new RenderTargetBitmap(drawWidth, drawHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary><paramref name="upright"/> turned clockwise by <paramref name="rotation"/> (0, 90, 180, 270), frozen. Any thread.</summary>
    public static BitmapSource Rotate(BitmapSource upright, int rotation)
    {
        ArgumentNullException.ThrowIfNull(upright);
        rotation = CoolerScreenSettings.NormalizeRotation(rotation);
        if (rotation == 0)
        {
            return upright;
        }

        var rotated = new TransformedBitmap(upright, new RotateTransform(rotation));
        rotated.Freeze();
        return rotated;
    }

    /// <summary>
    /// A baseline JPEG of <paramref name="frame"/> within <paramref name="picker"/>'s budget: encoded at the picker's
    /// quality, then lower in its steps while too large (the picker remembers where frames fit, so most frames are encoded
    /// once). A frame still over the budget at the lowest quality is returned if it fits in
    /// <see cref="ScreenFrameRules.MaxJpegBytes"/>; null if it doesn't. Any thread (the frame is frozen); one picker per
    /// screen, never used from two threads at once.
    /// </summary>
    public static byte[]? EncodeJpeg(BitmapSource frame, JpegQualityPicker picker)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(picker);
        byte[]? fitting = null;
        for (int? next = picker.Start; next is { } quality; )
        {
            var jpeg = Encode(frame, quality);
            if (jpeg.Length <= ScreenFrameRules.MaxJpegBytes)
            {
                fitting = jpeg; // each try is at a lower quality than the last: keep the newest that may be sent at all
            }

            next = picker.After(quality, jpeg.Length);
        }

        return fitting;
    }

    [ThreadStatic]
    private static MemoryStream? _jpeg;

    private static byte[] Encode(BitmapSource frame, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(frame));
        var stream = _jpeg ??= new MemoryStream(); // kept: up to 30 frames a second, and a new one grows in large pieces
        stream.SetLength(0);
        encoder.Save(stream);
        return stream.ToArray();
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            _source.RootVisual = null;
            _source.Dispose();
            _source = null;
        }

        _canvas.DataContext = null;
        _background.MediaPath = null;
    }

    /// <summary>The area the tiles cover, in pixels at 100 % (an empty dashboard gets a 6 × 10 cell area for its hint).</summary>
    internal static (double Width, double Height) ContentSize(IReadOnlyCollection<TileSpec> tiles)
    {
        var columns = tiles.Count == 0 ? 6 : Math.Clamp(tiles.Max(t => t.Col + t.ColSpan), 1, GridLayout.Columns);
        var rows = tiles.Count == 0 ? 10 : Math.Clamp(tiles.Max(t => t.Row + t.RowSpan), 1, GridLayout.MaxRow);
        return ((columns * GridLayout.ColumnPitchPx) - GridLayout.GapPx, (rows * GridLayout.RowPitchPx) - GridLayout.GapPx);
    }

    /// <summary>The skin's background without transparency (black when it isn't a plain color).</summary>
    private Brush OpaqueBackground()
    {
        if (_root.TryFindResource("Skin.Background") is SolidColorBrush { Color: var color })
        {
            var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }

        return Brushes.Black;
    }

    private void EnsureSource(int width, int height)
    {
        if (_source is not null)
        {
            return;
        }

        const int WsPopup = unchecked((int)0x80000000);
        const int WsExToolWindow = 0x00000080;
        const int WsExNoActivate = 0x08000000;
        var parameters = new HwndSourceParameters("SpaceDeck cooler screen")
        {
            WindowStyle = WsPopup, // no WS_VISIBLE: the window is never shown
            ExtendedWindowStyle = WsExToolWindow | WsExNoActivate,
            PositionX = -32000,
            PositionY = -32000,
            Width = width,
            Height = height,
        };
        _source = new HwndSource(parameters) { SizeToContent = SizeToContent.WidthAndHeight, RootVisual = _outer };
    }
}
