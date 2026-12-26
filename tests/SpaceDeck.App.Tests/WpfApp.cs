using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Tests;

/// <summary>
/// The one Application a process may have, on a UI thread of its own that lives until the tests end: for every test that
/// loads views, which look their styles up in it.
/// </summary>
internal static class WpfApp
{
    private const string Skin = "MonochromeDark";

    private static readonly Lazy<Dispatcher> Ui = new(Start);

    /// <summary>Runs a test on the UI thread, starting in the classic look; that is on again afterwards.</summary>
    public static void Run(Action test) => Run(false, test);

    /// <summary>Runs a test in the given look; the classic one is on again afterwards.</summary>
    public static void Run(bool newLook, Action test)
    {
        ExceptionDispatchInfo? error = null;
        Ui.Value.Invoke(() =>
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US"); // the tests compare shown numbers
            try
            {
                SkinManager.Apply(Skin, newLook);
                test();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                SkinManager.Apply(Skin, newLook: false);
                Settle(); // what this test's views still had queued must not reach the next test's BindingErrors
            }
        });
        error?.Throw();
    }

    /// <summary>
    /// The app's tray service without its icon on this PC. What it is asked to show goes nowhere: Windows shows balloons only for
    /// a visible icon. Something may well be: "Monitoring stopped" comes after a minute, and a slow run takes longer.
    /// </summary>
    public static TrayService SilentTray()
    {
        var tray = (TrayService)RuntimeHelpers.GetUninitializedObject(typeof(TrayService));
        var icon = typeof(TrayService).GetField("_icon", BindingFlags.Instance | BindingFlags.NonPublic)!;
        icon.SetValue(tray, Activator.CreateInstance(icon.FieldType)); // a NotifyIcon starts invisible
        return tray;
    }

    /// <summary>Layout, bindings, Loaded and whatever they started.</summary>
    public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>
    /// Makes a view, lays it out at this size in a window that is never shown, lets its bindings run, and returns what they
    /// complained about.
    /// </summary>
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
        Settle();
        look?.Invoke(view);
        source.RootVisual = null;
        return errors.Found;
    }

    private static Dispatcher Start()
    {
        using var ready = new ManualResetEventSlim();
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Themes/Tokens.xaml", UriKind.Relative)));
                SkinManager.Apply(Skin, newLook: false);
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }

            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF tests" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        error?.Throw();
        return Dispatcher.FromThread(thread) ?? throw new InvalidOperationException("No dispatcher.");
    }
}

/// <summary>
/// Collects what WPF's bindings would only write to the debugger, until disposed: whole lines, "System.Windows.Data
/// Error: 40 : BindingExpression path error: …".
/// </summary>
internal sealed class BindingErrors : TraceListener
{
    private readonly SourceLevels _level;
    private string _start = "";

    public BindingErrors()
    {
        PresentationTraceSources.Refresh();
        var source = PresentationTraceSources.DataBindingSource;
        _level = source.Switch.Level;
        source.Switch.Level = SourceLevels.Error;
        source.Listeners.Add(this);
    }

    public List<string> Found { get; } = [];

    /// <summary>The start of a line, with the error's number.</summary>
    public override void Write(string? message) => _start += message;

    public override void WriteLine(string? message)
    {
        Found.Add(_start + message);
        _start = "";
    }

    public void AssertNone() => AssertNone(Found);

    /// <summary>Fails with the whole lines: xUnit cuts a collection's texts before the path that is wrong.</summary>
    public static void AssertNone(IEnumerable<string> errors)
    {
        var lines = errors.Distinct(StringComparer.Ordinal).Take(12).ToList();
        Assert.True(lines.Count == 0, string.Join(Environment.NewLine, lines));
    }

    /// <summary>
    /// A tile's template used without its <see cref="Views.DashboardCanvas"/>, which it asks whether it may offer buttons:
    /// not a fault of the template. Any other line is.
    /// </summary>
    public static bool IsMissingCanvas(string line) =>
        line.Contains("Data Error: 4 :", StringComparison.Ordinal) && line.Contains("AncestorType='SpaceDeck.App.Views.DashboardCanvas'", StringComparison.Ordinal);

    /// <summary>
    /// WPF's own style of a list's or drop-down's item asks the list for its alignment, which fails for an item that is
    /// taken out again before its bindings ran. It has nothing to do with SpaceDeck's views, none of which bind to that.
    /// </summary>
    public static bool IsWpfsOwn(string line) =>
        line.Contains("Data Error: 4 :", StringComparison.Ordinal) && line.Contains("AncestorType='System.Windows.Controls.ItemsControl'", StringComparison.Ordinal)
        && (line.Contains("Path=HorizontalContentAlignment;", StringComparison.Ordinal) || line.Contains("Path=VerticalContentAlignment;", StringComparison.Ordinal));

    protected override void Dispose(bool disposing)
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
        PresentationTraceSources.DataBindingSource.Switch.Level = _level;
        base.Dispose(disposing);
    }
}
