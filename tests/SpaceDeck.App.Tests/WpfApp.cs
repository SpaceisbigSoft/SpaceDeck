using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Tests;

/// <summary>
/// The one Application a process may have, on a UI thread of its own that lives until the tests end: for tests that load
/// views, which look their styles up in it.
/// </summary>
internal static class WpfApp
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        Ui.Value.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        error?.Throw();
    }

    /// <summary>Layout, bindings, Loaded and whatever they started.</summary>
    public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static Dispatcher Start()
    {
        if (Application.Current is { } existing)
        {
            return existing.Dispatcher;
        }

        using var ready = new ManualResetEventSlim();
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US"); // the tests compare shown numbers
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Themes/Tokens.xaml", UriKind.Relative)));
                SkinManager.Apply("MonochromeDark", newLook: false);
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
