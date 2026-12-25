using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Accessibility;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.App.Services;

/// <summary>
/// Shows the look from the settings, or the High contrast skin in its place while Windows has a contrast theme on
/// (<see cref="AppSettings.FollowContrastTheme"/>). The saved look and accent colour are never touched by that.
/// </summary>
public static class ChosenLook
{
    /// <summary>A contrast theme comes with several messages (on or off, then its colours): look when they are through.</summary>
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(1);

    private static AppSettings? _settings;
    private static DispatcherTimer? _settle;

    /// <summary>Raised when what Windows says or what shows because of it has changed.</summary>
    public static event Action? Changed;

    /// <summary>Whether a contrast theme is on, and whether it is a light one. Replaced in tests.</summary>
    internal static Func<(bool IsOn, bool IsLight)> AskWindows { get; set; } = () =>
        (SystemParameters.HighContrast, !ColorContrast.PrefersDarkText(SystemColors.WindowTextColor.R, SystemColors.WindowTextColor.G, SystemColors.WindowTextColor.B));

    /// <summary>Windows has a contrast theme on.</summary>
    public static bool IsThemeOn { get; private set; }

    /// <summary>High contrast shows in place of the chosen skin.</summary>
    public static bool IsStandIn { get; private set; }

    /// <summary>At startup: shows the look and follows Windows from then on.</summary>
    public static void Start(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Decide(settings);
        _settings = settings;
        Show(settings);
        if (_settle is null)
        {
            _settle = new DispatcherTimer { Interval = Settling };
            _settle.Tick += (_, _) =>
            {
                _settle.Stop();
                if (_settings is { } now)
                {
                    Show(now);
                }
            };
            SystemParameters.StaticPropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SystemParameters.HighContrast))
                {
                    _settle.Dispatcher.BeginInvoke(() =>
                    {
                        _settle.Stop();
                        _settle.Start();
                    });
                }
            };
        }
    }

    /// <summary>Settings from before there was this choice get one, and it is saved: later a contrast theme may be on for the first time.</summary>
    internal static void Decide(AppSettings settings)
    {
        if (settings.FollowContrastTheme is null)
        {
            settings.FollowContrastTheme = WindowsAids.FollowsAtFirst(AskWindows().IsOn);
            settings.Save();
        }
    }

    /// <summary>Shows what the settings say now.</summary>
    public static void Show(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var (isOn, isLight) = AskWindows();
        var skin = WindowsAids.SkinToShow(settings.Skin, settings.NewLook, settings.FollowContrastTheme ?? false, isOn, isLight);
        IsThemeOn = isOn;
        IsStandIn = skin != settings.Skin;
        SkinManager.Apply(skin, settings.NewLook);

        // An accent picked for another skin may be too dark on black: the stand-in has its own.
        Color? accent = !IsStandIn && Appearance.TryParseColor(settings.AccentColor, out var picked) ? picked : null;
        if (accent != SkinManager.AccentOverride)
        {
            SkinManager.SetAccent(accent);
        }

        Changed?.Invoke();
    }

    /// <summary>Windows' text size in percent (Settings, Accessibility, Text size); 100 if it can't be read.</summary>
    internal static int WindowsTextSize()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return key?.GetValue("TextScaleFactor") is int percent ? percent : 100;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return 100;
        }
    }
}
