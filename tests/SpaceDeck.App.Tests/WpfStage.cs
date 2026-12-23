using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Tests;

/// <summary>
/// One WPF application on one thread for tests that load real views: it can only be made once per process. Views stand in a
/// window that is never shown.
/// </summary>
internal static class WpfStage
{
    private static readonly Lazy<Dispatcher> Stage = new(Start);

    /// <summary>Runs <paramref name="test"/> in the given look; the classic one is on again afterwards.</summary>
    public static void Run(bool newLook, Action test) => Stage.Value.Invoke(() =>
    {
        SkinManager.Apply("MonochromeDark", newLook);
        try
        {
            test();
        }
        finally
        {
            SkinManager.Apply("MonochromeDark", newLook: false);
        }
    });

    /// <summary>Makes a view, lays it out at this size, lets its bindings run, and returns what they complained about.</summary>
    public static IReadOnlyList<string> Show(Func<FrameworkElement> make, double width, double height, Action<FrameworkElement>? look = null)
    {
        using var errors = new BindingErrors();
        var view = make();
        const int popup = unchecked((int)0x80000000); // without WS_VISIBLE it is never on screen
        using var source = new HwndSource(new HwndSourceParameters("SpaceDeck test") { WindowStyle = popup, PositionX = -32000, PositionY = -32000, Width = (int)width, Height = (int)height })
        {
            RootVisual = view,
        };
        view.Width = width;
        view.Height = height;
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        look?.Invoke(view);
        source.RootVisual = null;
        return errors.Found;
    }

    private static Dispatcher Start()
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SpaceDeck;component/Themes/Tokens.xaml", UriKind.Absolute) });
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    private sealed class BindingErrors : TraceListener
    {
        public BindingErrors()
        {
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
        }

        public List<string> Found { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Found.Add(message ?? "");

        protected override void Dispose(bool disposing)
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }
}
