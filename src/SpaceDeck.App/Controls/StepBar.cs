using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A section row's bar in the new look: steps on whole device pixels, 1 px apart; the unlit ones are a 2 px line, lit ones
/// 8 px high, critical ones 10. It jumps to a new share (<see cref="CalmShare"/>) instead of
/// easing: a step is lit or it isn't, and an animated sidebar would redraw itself 30 times a second.
/// </summary>
public sealed class StepBar : FrameworkElement, IPixelGridElement
{
    private const double UnlitHeight = 2;
    private const double LitHeight = 8;
    private const double CriticalHeight = 10;
    private const double MarkHeight = 14;
    private const double MarkWidth = 2;
    private const double PeakWidth = 1;

    /// <summary>0–1; NaN = no reading.</summary>
    public static readonly DependencyProperty FractionProperty = Register(nameof(Fraction), double.NaN);

    /// <summary>0–1: a thin mark at the highest reading; NaN = none.</summary>
    public static readonly DependencyProperty PeakProperty = Register(nameof(Peak), double.NaN);

    /// <summary>The section's bar style (<see cref="SectionBars.Styles"/>). The marker style of the classic look has an end mark here.</summary>
    public static readonly DependencyProperty BarStyleProperty = Register(nameof(BarStyle), SectionBars.Steps5);

    public static readonly DependencyProperty DecisionProperty = Register(nameof(Decision), default(BarDecision));

    public static readonly DependencyProperty WarnPercentProperty = Register(nameof(WarnPercent), SectionColours.DefaultWarnPercent);

    public static readonly DependencyProperty CriticalPercentProperty = Register(nameof(CriticalPercent), SectionColours.DefaultCriticalPercent);

    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);

    private static readonly DependencyProperty TrackProperty = Register<Brush?>("Track", null);
    private static readonly DependencyProperty MarkProperty = Register<Brush?>("Mark", null);
    private static readonly DependencyProperty FullLoadProperty = Register<Brush?>("FullLoad", null);
    private static readonly DependencyProperty QuietFullLoadProperty = Register<Brush?>("QuietFullLoad", null);
    private static readonly DependencyProperty WarningProperty = Register<Brush?>("Warning", null);
    private static readonly DependencyProperty CriticalProperty = Register<Brush?>("Critical", null);

    public StepBar()
    {
        SetResourceReference(TrackProperty, "Skin.Track");
        SetResourceReference(MarkProperty, "Skin.Text");
        SetResourceReference(FullLoadProperty, "Skin.FullLoad");
        SetResourceReference(QuietFullLoadProperty, "Skin.FullLoad.Quiet");
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        PixelGrid.Follow(this);
    }

    double IPixelGridElement.DrawnUnit => _drawnUnit;

    private double _drawnUnit;

    /// <summary>The lit steps drawn last, and of how many.</summary>
    private (int Lit, int Of) _shown;

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    public string BarStyle
    {
        get => (string)GetValue(BarStyleProperty);
        set => SetValue(BarStyleProperty, value);
    }

    public BarDecision Decision
    {
        get => (BarDecision)GetValue(DecisionProperty);
        set => SetValue(DecisionProperty, value);
    }

    public int WarnPercent
    {
        get => (int)GetValue(WarnPercentProperty);
        set => SetValue(WarnPercentProperty, value);
    }

    public int CriticalPercent
    {
        get => (int)GetValue(CriticalPercentProperty);
        set => SetValue(CriticalPercentProperty, value);
    }

    /// <summary>The section's bar colour.</summary>
    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, HasEndMark ? MarkHeight : CriticalHeight);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PixelGrid.RedrawLater(this);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var scale = _drawnUnit = PixelGrid.UnitOf(this);
        var width = (int)Math.Floor((ActualWidth * scale) + 0.001);
        var height = (int)Math.Floor((ActualHeight * scale) + 0.001);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var style = SectionBars.NormalizeStyle(BarStyle);
        var pieces = BarPieces.Of(width, PixelGrid.Whole(1, scale), SectionBars.StepsOf(style) ?? 0, Fraction, Decision, WarnPercent, CriticalPercent, _shown);
        _shown = (pieces.Count(p => p.State is not null), pieces.Count);
        PixelGrid.PushCorner(dc);
        foreach (var piece in pieces)
        {
            var (brush, tall) = piece.State switch
            {
                null => ((Brush?)GetValue(TrackProperty), UnlitHeight),
                BarState.Critical => ((Brush?)GetValue(CriticalProperty), CriticalHeight),
                BarState.Warning => ((Brush?)GetValue(WarningProperty), LitHeight),
                BarState.FullLoad => ((Brush?)GetValue(FullLoadTone.GetIsStrong(this) ? FullLoadProperty : QuietFullLoadProperty), LitHeight),
                _ => (Fill, LitHeight),
            };
            Draw(brush, piece.X, piece.Width, tall);
        }

        if (HasEndMark && pieces.LastOrDefault(p => p.State is not null) is { Width: > 0 } last)
        {
            var mark = PixelGrid.Whole(MarkWidth, scale);
            Draw((Brush?)GetValue(MarkProperty), Math.Clamp(last.X + last.Width - (mark / 2), 0, Math.Max(0, width - mark)), mark, MarkHeight);
        }

        if (double.IsFinite(Peak))
        {
            var mark = PixelGrid.Whole(PeakWidth, scale);
            Draw((Brush?)GetValue(MarkProperty), Math.Clamp((int)Math.Round(Peak * width) - mark, 0, Math.Max(0, width - mark)), mark, CriticalHeight);
        }

        dc.Pop();

        void Draw(Brush? brush, int x, int wide, double tall)
        {
            var pixels = Math.Min(height, PixelGrid.Whole(tall, scale));
            dc.DrawRectangle(brush, null, new Rect(x / scale, (height - pixels) / 2 / scale, wide / scale, pixels / scale));
        }
    }

    /// <summary>Read out like a ruler: a row may have its number switched off.</summary>
    private sealed class Peer(StepBar owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } own ? own : RulerWords.Of(owner.Fraction);

        protected override bool IsControlElementCore() => GetNameCore().Length > 0;

        protected override bool IsContentElementCore() => GetNameCore().Length > 0;
    }

    private bool HasEndMark => SectionBars.NormalizeStyle(BarStyle) is SectionBars.Accent or SectionBars.Marker;

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(StepBar),
        new FrameworkPropertyMetadata(value, name == nameof(BarStyle)
            ? FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure
            : FrameworkPropertyMetadataOptions.AffectsRender));
}
