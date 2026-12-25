using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Services;

/// <summary>App-wide look settings that aren't part of a skin: text/layout size and the clock format.</summary>
public static class Appearance
{
    private static double _scale = 1;

    /// <summary>Raised after <see cref="Scale"/> or <see cref="ClockFormat"/> changes.</summary>
    public static event Action? Changed;

    public static double Scale => _scale;

    /// <summary>"system", "12" or "24".</summary>
    public static string ClockFormat { get; private set; } = "system";

    public static void Set(double scale, string clockFormat)
    {
        _scale = Math.Clamp(double.IsFinite(scale) ? scale : 1, 0.8, 1.6);
        ClockFormat = clockFormat is "12" or "24" ? clockFormat : "system";
        Changed?.Invoke();
    }

    /// <summary>
    /// Scales a window's content (call once per window; follows later changes). <paramref name="minWidth"/>: its smallest
    /// width at 100 %, where that depends on the look; otherwise the window's own.
    /// </summary>
    public static void Attach(Window window, Func<double>? minWidth = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var ownMinWidth = window.MinWidth;
        var minHeight = window.MinHeight;
        void Apply()
        {
            if (window.Content is FrameworkElement root)
            {
                root.LayoutTransform = Math.Abs(_scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(_scale, _scale);
                PixelGrid.SetScale(root, _scale);
            }

            // Scaled content needs a scaled minimum, or pages get squeezed at 150 %. A window larger than its monitor would
            // hide its own buttons, though.
            var room = RoomFor(window);
            window.MinWidth = WindowPlacementRules.MinimumThatFits((minWidth?.Invoke() ?? ownMinWidth) * _scale, room.Width);
            window.MinHeight = WindowPlacementRules.MinimumThatFits(minHeight * _scale, room.Height);
        }

        Changed += Apply;
        window.SourceInitialized += (_, _) => Apply(); // only now is its monitor known
        window.DpiChanged += (_, _) => Apply();
        window.Closed += (_, _) => Changed -= Apply;
        if (minWidth is not null)
        {
            void OnLookChanged(object? sender, EventArgs e) => Apply();
            Themes.SkinManager.NewLookChanged += OnLookChanged;
            window.Closed += (_, _) => Themes.SkinManager.NewLookChanged -= OnLookChanged;
        }

        Apply();
    }

    /// <summary>
    /// The size of the monitor a window is on, without the taskbar, in the window's units. Before it has a handle: its owner's
    /// monitor, or the main one.
    /// </summary>
    internal static Size RoomFor(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var on = new WindowInteropHelper(window).Handle != IntPtr.Zero ? window : window.Owner;
        var handle = on is null ? IntPtr.Zero : new WindowInteropHelper(on).Handle;
        if (on is null || handle == IntPtr.Zero)
        {
            return SystemParameters.WorkArea.Size;
        }

        var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(on);
        return new Size(area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
    }

    /// <summary>"#C2410C" → color; false for null/invalid.</summary>
    public static bool TryParseColor(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            color = (Color)ColorConverter.ConvertFromString(text.Trim());
            return true;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or NullReferenceException)
        {
            return false;
        }
    }

    /// <summary>A saved time of day ("22:30") as the new look shows it; the classic look shows it as saved.</summary>
    public static string TimeOfDay(string saved) => Themes.SkinManager.NewLook ? Core.Automation.TimeWindow.Shown(saved, t => Time(t))! : saved;

    /// <summary>"Dec 17, 9:14 PM", or just the time when it was today. The classic look keeps the system's clock here.</summary>
    /// <param name="isKept">The text stays as it is past midnight, so it has the date today too.</param>
    public static string When(DateTime at, bool isKept = false)
    {
        static string Clock(DateTime time) => Themes.SkinManager.NewLook ? Time(time) : time.ToString("t", CultureInfo.CurrentCulture);
        return isKept ? $"{Core.Formatting.DateWords.Short(at, DateTime.Now, CultureInfo.CurrentCulture)}, {Clock(at)}"
            : Core.Status.StatusNames.When(at, DateTime.Now, Clock);
    }

    /// <summary>"14:05", "2:05 PM" or the system's short time; with seconds when asked.</summary>
    public static string Time(DateTime time, bool seconds = false) => ClockFormat switch
    {
        "24" => time.ToString(seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.CurrentCulture),
        "12" => time.ToString(seconds ? "h:mm:ss tt" : "h:mm tt", CultureInfo.CurrentCulture),
        _ => time.ToString(seconds ? "T" : "t", CultureInfo.CurrentCulture),
    };

    /// <summary>The same for a text that may wrap: AM and PM stay with their time. Not for boxes to type in, or files.</summary>
    public static string TimeInText(DateTime time, bool seconds = false) => Unbroken(Time(time, seconds));

    /// <summary>With no-break spaces.</summary>
    public static string Unbroken(string time) => time.Replace(' ', '\u00A0');
}
