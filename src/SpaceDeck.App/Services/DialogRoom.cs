using System.Windows;

namespace SpaceDeck.App.Services;

/// <summary>Keeps a dialog inside the monitor it opens on: a small one may be only 480 pixels high.</summary>
internal static class DialogRoom
{
    /// <summary>
    /// For a dialog with a size of its own: call it after <see cref="Appearance.Attach"/>. It opens no larger than the monitor
    /// without its taskbar, and all of it is in view.
    /// </summary>
    /// <param name="growsWithText">Larger with the text size, so its columns keep their room.</param>
    public static void Fit(Window window, bool growsWithText = false)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (growsWithText)
        {
            window.Width *= Appearance.Scale;
            window.Height *= Appearance.Scale;
        }

        window.SourceInitialized += (_, _) =>
        {
            var room = Of(window);
            window.MinWidth = Math.Min(window.MinWidth, room.Width);
            window.MinHeight = Math.Min(window.MinHeight, room.Height);
            window.Width = Math.Min(window.Width, room.Width);
            if (window.SizeToContent is SizeToContent.Manual or SizeToContent.Width) // else its MaxHeight limits it
            {
                window.Height = Math.Min(window.Height, room.Height);
            }
        };

        // Centered over a window that is smaller than the dialog, it would reach outside.
        window.Loaded += (_, _) =>
        {
            if (window.WindowStartupLocation == WindowStartupLocation.Manual)
            {
                return; // it was put there
            }

            var room = Of(window);
            window.Left = Math.Clamp(window.Left, room.Left, Math.Max(room.Left, room.Right - window.ActualWidth));
            window.Top = Math.Clamp(window.Top, room.Top, Math.Max(room.Top, room.Bottom - window.ActualHeight));
        };
    }

    /// <summary>The monitor a dialog opens on (its owner's) without the taskbar, in the units of a window there.</summary>
    public static Rect Of(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var at = window.Owner is { IsVisible: true } owner && PresentationSource.FromVisual(owner) is not null
            ? owner.PointToScreen(new Point(owner.ActualWidth / 2, owner.ActualHeight / 2))
            : new Point(window.Left, window.Top);
        if (Monitors.All().FirstOrDefault(m => at.X >= m.Bounds.Left && at.X < m.Bounds.Right && at.Y >= m.Bounds.Top && at.Y < m.Bounds.Bottom) is not { } monitor)
        {
            return SystemParameters.WorkArea;
        }

        var scale = Monitors.ScaleOf(monitor);
        var area = monitor.WorkArea;
        return new Rect(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
    }
}
