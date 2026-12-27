using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;

namespace SpaceDeck.App.Tests;

/// <summary>The "All devices" tile over a long time: nothing old is kept, nothing is done unseen, and nothing jumps.</summary>
public sealed partial class DevicesTileTests
{
    private const int Times = 5; // measured with 50

    /// <summary>What was made and should be gone by now.</summary>
    private sealed class Old
    {
        private readonly List<WeakReference> _seen = [];

        public void Note(params IEnumerable<object> things) => _seen.AddRange(things.Select(t => new WeakReference(t)));

        /// <summary>The view, its boxes, and what they show.</summary>
        public void Note(FrameworkElement view, Pc pc)
        {
            var boxes = All<ReadingBox>(view);
            Assert.NotEmpty(boxes);
            Note([view, .. boxes, .. All<DevicesView>(view), .. All<DeviceCardFrame>(view)]);
            Note(pc);
        }

        public void Note(Pc pc) => Note([pc.Tile, pc.Devices, .. pc.Devices.Cards, .. pc.Devices.Cards.SelectMany(c => c.Groups)]);

        /// <param name="now">What there still is.</param>
        public void AssertGone(Pc pc, FrameworkElement? now = null)
        {
            pc.Read(); // the static lists of an update let go of the boxes
            for (var i = 0; i < 4; i++)
            {
                WpfApp.Settle();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            GC.Collect();
            HashSet<object> current = [pc.Tile, pc.Devices, .. pc.Devices.Cards, .. pc.Devices.Cards.SelectMany(c => c.Groups)];
            if (now is not null)
            {
                current.UnionWith([now, .. All<ReadingBox>(now), .. All<DevicesView>(now), .. All<DeviceCardFrame>(now)]);
            }

            var left = _seen.Select(s => s.Target).OfType<object>().Where(t => !current.Contains(t)).GroupBy(t => t.GetType().Name).Select(g => $"{g.Count()} {g.Key}").ToList();
            Assert.True(left.Count == 0, $"Of {_seen.Count} still there: {string.Join(", ", left)}");
        }
    }

    private static void Repeat(Action once)
    {
        for (var i = 0; i < (int.TryParse(Environment.GetEnvironmentVariable("DEVICES_TIMES"), out var n) ? n : Times); i++)
        {
            Once(once);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Once(Action action) => action();

    private static void Place(Window window) => (window.Left, window.Top, window.ShowActivated, window.WindowStartupLocation) = (-10000, -10000, false, WindowStartupLocation.Manual);

    private static DashboardWindow OwnWindow(Pc pc)
    {
        var window = new DashboardWindow(new DashboardWindowState { HasPosition = true, Width = 1100, Height = 800 }, () => { }, pc.Dashboard, () => [pc.Dashboard], pc.Store);
        Place(window);
        window.Show();
        WpfApp.Settle();
        return window;
    }

    [Fact]
    public void AClosedDashboard_LeavesNothing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var old = new Old();
        Repeat(() => WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            pc.Read();
            old.Note(view, pc);
        }));
        old.AssertGone(pc);
    });

    [Fact]
    public void AnotherSkin_LeavesNothingOfTheOneBefore() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var old = new Old();
            var dark = true;
            Repeat(() =>
            {
                old.Note(view, pc);
                SkinManager.Apply((dark = !dark) ? "MonochromeDark" : "Nord", newLook: true);
                view.UpdateLayout();
                pc.Read();
            });
            old.AssertGone(pc, view);
        });
    });

    [Fact]
    public void AnotherDashboard_LeavesNothingOfTheOneBefore() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var devices = pc.Dashboard;
        pc.Dashboards.AddStarter(DefaultDashboard.Create(pc.Store.Sensors));
        pc.Dashboards.IsEditing = false;
        var other = pc.Dashboard;
        Assert.NotSame(devices, other);
        WpfApp.Show(() => new DashboardPage { DataContext = pc.Dashboards }, 1200, 900, view =>
        {
            var old = new Old();
            Repeat(() =>
            {
                pc.Dashboards.Selected = devices;
                WpfApp.Settle();
                view.UpdateLayout();
                pc.Read();
                old.Note([.. All<ReadingBox>(view), .. All<DevicesView>(view), .. All<DeviceCardFrame>(view)]);
                Assert.NotEmpty(All<ReadingBox>(view));
                pc.Dashboards.Selected = other;
                WpfApp.Settle();
                view.UpdateLayout();
                Assert.Empty(All<ReadingBox>(view));
            });
            pc.Dashboards.Selected = other;
            pc.Read();
            pc.Dashboards.Selected = devices;
            WpfApp.Settle();
            view.UpdateLayout();
            old.AssertGone(pc, view);
        });
    });

    [Fact]
    public void WindowsThatWereClosed_LeaveNothing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var old = new Old();
        Repeat(() =>
        {
            using var model = new ReadingDetailViewModel(pc.Store, pc.Devices.Shown.First(), Brushes.Orange);
            var window = new ReadingDetailWindow(model);
            Place(window);
            window.Show();
            pc.Read();
            old.Note([window, model]);
            window.Close();
        });
        old.AssertGone(pc);

        Repeat(() =>
        {
            var window = OwnWindow(pc);
            pc.Read();
            old.Note(window, pc);
            window.Close();
        });
        old.AssertGone(pc);
    });

    /// <summary>WPF still calls a minimized window visible.</summary>
    [Fact]
    public void InAMinimizedWindow_NothingIsDrawn_AndItIsRightWhenBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var window = OwnWindow(pc);
        try
        {
            const string id = Gpu + "/temperature/gpu-core";
            var box = Assert.Single(All<ReadingBox>(window), b => b.Sensor!.Id == id);
            Assert.Equal("35 °C", box.ValueText);
            window.WindowState = WindowState.Minimized;
            WpfApp.Settle();
            pc.Change(id, 52);
            Assert.True(window.IsVisible);
            Assert.Equal("35 °C", box.ValueText);
            window.WindowState = WindowState.Normal;
            WpfApp.Settle(); // without another reading
            Assert.Equal("52 °C", box.ValueText);
            pc.Change(id, 53);
            Assert.Equal("53 °C", box.ValueText);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void LookedAtAgain_WithNothingNew_EverythingStays() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var window = OwnWindow(pc);
        try
        {
            var scroller = All<ScrollViewer>(window).First(s => s.ScrollableHeight > 50);
            scroller.ScrollToVerticalOffset(50);
            WpfApp.Settle();
            var boxes = All<ReadingBox>(window);
            FocusManager.SetFocusedElement(window, boxes[3]);
            var menu = new ContextMenu { PlacementTarget = boxes[3], ItemsSource = new[] { "one" } };
            menu.IsOpen = true;
            WpfApp.Settle();
            var layouts = 0;
            void Count(object? sender, EventArgs e) => layouts++;
            window.LayoutUpdated += Count;
            pc.Devices.Refresh();
            WpfApp.Settle();
            window.LayoutUpdated -= Count;
            Assert.Equal(0, layouts);
            Assert.True(menu.IsOpen);
            menu.IsOpen = false;
            Assert.Equal(50, scroller.VerticalOffset);
            Assert.Equal(boxes, All<ReadingBox>(window));
            Assert.Same(boxes[3], FocusManager.GetFocusedElement(window));
        }
        finally
        {
            window.Close();
        }
    });
}
