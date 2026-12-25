using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A ready-made cooler display (<see cref="PumpDisplays"/>), drawn at any size from 480 × 480 units. Its colours and font are
/// its own: the cooler shows the same whatever skin the app has.
/// </summary>
public sealed class PumpDisplayElement : FrameworkElement
{
    /// <summary>Both sides of the square every design is drawn in.</summary>
    public const double Units = PumpDisplayModel.Units;

    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(33);

    public static readonly DependencyProperty DesignProperty = DependencyProperty.Register(nameof(Design), typeof(string), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PumpDisplayElement)d).OnDesignChanged()));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(ArtModel), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The user's colours, slot id → "#RRGGBB"; null = the design's own. A changed set is a new object.</summary>
    public static readonly DependencyProperty ColoursProperty = DependencyProperty.Register(nameof(Colours), typeof(IReadOnlyDictionary<string, string>), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMovingProperty = DependencyProperty.Register(nameof(IsMoving), typeof(bool), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PumpDisplayElement)d).UpdateMoving()));

    /// <summary>What a growing display grows with.</summary>
    public static readonly DependencyProperty GrowsWithProperty = DependencyProperty.Register(nameof(GrowsWith), typeof(PixelGrowth), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(PixelGrowth.LoadAndTemperature, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DrawsLaterProperty = DependencyProperty.Register(nameof(DrawsLater), typeof(bool), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(false));

    /// <summary>One still picture is computed at a time: a page asks for a dozen, beside a game perhaps.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1);

    private readonly Stopwatch _clock = new();
    private ArtAnimator? _animator;
    private DispatcherTimer? _frames;
    private BitmapSource? _grown;
    private bool _isGrowing;
    private PixelBitmap? _pixels;
    private IPixelDesign? _pixelsOf;
    private bool _isAsked;
    private bool _isDue;
    private bool _hasFailed;
    private BitmapSource? _still;
    private StillKey? _stillOf;
    private StillKey? _stillAsked;

    public PumpDisplayElement()
    {
        IsVisibleChanged += (_, _) => UpdateMoving();
        Unloaded += (_, _) =>
        {
            _frames?.Stop();
            Release();
        };
        Loaded += (_, _) => UpdateMoving();
    }

    /// <summary>The design's id; an unknown one draws the first.</summary>
    public string? Design
    {
        get => (string?)GetValue(DesignProperty);
        set => SetValue(DesignProperty, value);
    }

    /// <summary>What it says; null draws <see cref="ArtModel.Example"/>, for the settings.</summary>
    public ArtModel? Model
    {
        get => (ArtModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public PixelGrowth GrowsWith
    {
        get => (PixelGrowth)GetValue(GrowsWithProperty);
        set => SetValue(GrowsWithProperty, value);
    }

    public IReadOnlyDictionary<string, string>? Colours
    {
        get => (IReadOnlyDictionary<string, string>?)GetValue(ColoursProperty);
        set => SetValue(ColoursProperty, value);
    }

    /// <summary>It moves while it can be seen, as on the cooler; not when Windows' animations are off.</summary>
    public bool IsMoving
    {
        get => (bool)GetValue(IsMovingProperty);
        set => SetValue(IsMovingProperty, value);
    }

    /// <summary>
    /// Its first picture may wait until the app has nothing else to do: for a page with thirty of them. Until then only its ground.
    /// The still picture of a growing one is computed beside the window's thread then.
    /// </summary>
    public bool DrawsLater
    {
        get => (bool)GetValue(DrawsLaterProperty);
        set => SetValue(DrawsLaterProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Min(availableSize.Width, Units), Math.Min(availableSize.Height, Units));

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (DrawsLater && !_isDue)
        {
            drawingContext.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
            if (!_isAsked)
            {
                _isAsked = true;
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                {
                    _isDue = true;
                    InvalidateVisual();
                });
            }

            return;
        }

        var design = PumpDisplays.Find(Design);
        var model = Model ?? ArtModel.Example;
        if (DrawsLater && design.Pixel is { } still && !(_frames is { IsEnabled: true } && _grown is not null && _pixelsOf == still))
        {
            DrawStill(drawingContext, still, model);
            return;
        }

        if (_frames is { IsEnabled: true } && design.Pixel is { } pixel)
        {
            if (_grown is not null && _pixelsOf == pixel)
            {
                drawingContext.DrawImage(_grown, new Rect(RenderSize));
                PumpDisplayDesign.PaintAlarm(drawingContext, RenderSize, model);
                return;
            }
        }
        else if (_frames is { IsEnabled: true } && _animator is { } animator)
        {
            model = animator.Next(model, _clock.Elapsed.TotalSeconds);
        }

        design.Paint(drawingContext, RenderSize, model, new ArtPalette(design.Colours, Colours), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    /// <summary>The picture there is, and a new one asked for when it no longer fits.</summary>
    private void DrawStill(DrawingContext dc, IPixelDesign pixel, ArtModel model)
    {
        if (RenderSize.Width < 1 || RenderSize.Height < 1)
        {
            return;
        }

        if (_still is not null && _stillOf?.Pixel == pixel)
        {
            dc.DrawImage(_still, new Rect(RenderSize));
            PumpDisplayDesign.PaintAlarm(dc, RenderSize, model);
        }
        else
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
        }

        var key = new StillKey(pixel, model, Colours, GrowsWith, RenderSize, VisualTreeHelper.GetDpi(this).PixelsPerDip * PumpDisplayDesign.StillFineness);
        if (key != _stillOf && _stillAsked is null) // while one is being computed, the next is asked for when it is there
        {
            _stillAsked = key;
            _ = ComputeStillAsync(key);
        }
    }

    private async Task ComputeStillAsync(StillKey key)
    {
        BitmapSource? made = null;
        try
        {
            using var pixels = PixelBitmap.For(key.Pixel, key.Area, key.Pixels);
            var palette = new ArtPalette(key.Pixel.Colours, key.Colours);
            await OneAtATime.WaitAsync();
            byte[] picture;
            try
            {
                picture = await Task.Run(() => pixels.StillPixels(key.Model, key.Growth, palette));
            }
            finally
            {
                OneAtATime.Release();
            }

            made = pixels.Picture(picture);
        }
        catch (Exception ex)
        {
            Log(ex); // the ground stays; not asked for again until something changes
        }

        (_still, _stillOf, _stillAsked) = (made, key, null);
        InvalidateVisual();
    }

    /// <summary>What a still picture was computed from.</summary>
    private sealed record StillKey(IPixelDesign Pixel, ArtModel Model, IReadOnlyDictionary<string, string>? Colours, PixelGrowth Growth, Size Area, double Pixels);

    private static void Log(Exception ex) => LogFiles.Append(Path.Combine(AppSettings.Directory, "app-errors.log"),
        string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Picture of a cooler display: {ex}{Environment.NewLine}"));

    /// <summary>For the tests: a growing display's renderer is kept.</summary>
    internal bool HasRenderer => _pixels is not null;

    /// <summary>The renderer keeps megabytes; one that computes a frame is let go when that is done.</summary>
    private void Release()
    {
        if (!_isGrowing)
        {
            _pixels?.Dispose();
        }

        (_pixels, _pixelsOf, _grown) = (null, null, null);
    }

    private void OnFrame()
    {
        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized)
        {
            return; // still "visible" to WPF, but nobody sees it: nothing to compute beside a game
        }

        if (PumpDisplays.Find(Design).Pixel is not { } pixel)
        {
            InvalidateVisual();
            return;
        }

        if (_isGrowing)
        {
            return; // still at the last one: this frame falls out
        }

        // Computed beside the window's thread; only the finished picture comes here.
        var (model, palette, growth, now) = (Model ?? ArtModel.Example, new ArtPalette(pixel.Colours, Colours), GrowsWith, _clock.Elapsed.TotalSeconds);
        if (_pixelsOf != pixel)
        {
            Release();
            (_pixels, _pixelsOf) = (new PixelBitmap(pixel, (int)Units, (int)Units), pixel);
        }

        var pixels = _pixels!;
        _isGrowing = true; // until its picture is made: the pixels are written over by the next one
        Task.Run(() =>
        {
            byte[]? picture = null;
            try
            {
                picture = pixels.NextPixels(model, growth, palette, now);
            }
            catch (Exception ex)
            {
                Log(ex);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                _isGrowing = false;
                if (_pixels != pixels)
                {
                    pixels.Dispose(); // the page went away, or shows another display
                }
                else if (picture is not null)
                {
                    _grown = pixels.Picture(picture);
                    _frames!.Interval = TimeSpan.FromSeconds(1.0 / pixels.FramesPerSecond); // as many as this PC has room for
                    InvalidateVisual();
                }
                else
                {
                    _hasFailed = true; // it would fail again at every frame
                    UpdateMoving();
                }
            });
        });
    }

    private void OnDesignChanged()
    {
        _hasFailed = false;
        if (_pixelsOf != PumpDisplays.Find(Design).Pixel)
        {
            Release(); // also for a display that needs none
        }

        UpdateMoving();
    }

    private void UpdateMoving()
    {
        if (IsMoving && !_hasFailed && IsVisible && SystemParameters.ClientAreaAnimation && PumpDisplays.Find(Design).IsMoving)
        {
            if (_frames is null)
            {
                _animator = new ArtAnimator();
                _frames = new DispatcherTimer(DispatcherPriority.Input) { Interval = FrameTime }; // not above the mouse and keyboard, should a frame take long
                _frames.Tick += (_, _) => OnFrame();
            }

            _frames.Interval = FrameTime;
            _clock.Start();
            _frames.Start();
        }
        else if (_frames is { IsEnabled: true } frames)
        {
            frames.Stop();
            InvalidateVisual(); // the still picture again
        }
    }
}
