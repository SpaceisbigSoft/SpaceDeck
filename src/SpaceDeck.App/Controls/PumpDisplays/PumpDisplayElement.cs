using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;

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
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PumpDisplayElement)d).UpdateMoving()));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(ArtModel), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The user's colours, slot id → "#RRGGBB"; null = the design's own. A changed set is a new object.</summary>
    public static readonly DependencyProperty ColoursProperty = DependencyProperty.Register(nameof(Colours), typeof(IReadOnlyDictionary<string, string>), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMovingProperty = DependencyProperty.Register(nameof(IsMoving), typeof(bool), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PumpDisplayElement)d).UpdateMoving()));

    public static readonly DependencyProperty DrawsLaterProperty = DependencyProperty.Register(nameof(DrawsLater), typeof(bool), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(false));

    private readonly Stopwatch _clock = new();
    private ArtAnimator? _animator;
    private DispatcherTimer? _frames;
    private bool _isAsked;
    private bool _isDue;

    public PumpDisplayElement()
    {
        IsVisibleChanged += (_, _) => UpdateMoving();
        Unloaded += (_, _) => _frames?.Stop();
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

    /// <summary>Its first picture may wait until the app has nothing else to do: for a page with thirty of them. Until then only its ground.</summary>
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
        if (_frames is { IsEnabled: true } && _animator is { } animator)
        {
            model = animator.Next(model, _clock.Elapsed.TotalSeconds);
        }

        design.Paint(drawingContext, RenderSize, model, new ArtPalette(design.Colours, Colours), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private void UpdateMoving()
    {
        if (IsMoving && IsVisible && SystemParameters.ClientAreaAnimation && PumpDisplays.Find(Design).IsMoving)
        {
            if (_frames is null)
            {
                _animator = new ArtAnimator();
                _frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = FrameTime };
                _frames.Tick += (_, _) => InvalidateVisual();
            }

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
