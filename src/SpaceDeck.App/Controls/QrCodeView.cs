using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Remote;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Draws <see cref="Text"/> as a QR code. Black on white in every look: many phones can't read a light code on dark. Give it
/// a name for screen readers and show the text itself beside it.
/// </summary>
public sealed class QrCodeView : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(QrCodeView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public QrCodeView() => RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

    /// <summary>At most <see cref="QrCode.MaxBytes"/> bytes; nothing is drawn for a longer one.</summary>
    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (QrCode.Of(Text) is not { } code)
        {
            return;
        }

        // Every module the same whole number of device pixels, or a scanner sees uneven ones.
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var modules = code.Size + (2 * QrCode.QuietZone);
        var side = Math.Min(ActualWidth, ActualHeight);
        var module = Math.Floor(side * dpi / modules) / dpi;
        if (module <= 0)
        {
            return;
        }

        drawingContext.DrawRectangle(Brushes.White, null, new Rect(0, 0, module * modules, module * modules));
        var dark = new StreamGeometry();
        using (var context = dark.Open())
        {
            for (var row = 0; row < code.Size; row++)
            {
                for (var column = 0; column < code.Size; column++)
                {
                    if (code[column, row])
                    {
                        var (x, y) = ((column + QrCode.QuietZone) * module, (row + QrCode.QuietZone) * module);
                        context.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
                        context.PolyLineTo([new(x + module, y), new(x + module, y + module), new(x, y + module)], isStroked: false, isSmoothJoin: false);
                    }
                }
            }
        }

        dark.Freeze();
        drawingContext.DrawGeometry(Brushes.Black, null, dark);
    }

    private sealed class Peer(QrCodeView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }
}
