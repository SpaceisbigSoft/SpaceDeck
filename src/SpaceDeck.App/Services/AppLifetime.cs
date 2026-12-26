using System.IO;
using Microsoft.Win32;

namespace SpaceDeck.App.Services;

/// <summary>App-wide lifetime state: real exit vs. "close to tray", and the start-with-Windows registration.</summary>
public static class AppLifetime
{
    /// <summary>Command-line switch used by the start-with-Windows entry: start in the tray, no window.</summary>
    public const string TrayArgument = "--tray";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SpaceDeck";

    /// <summary>True once the app is really quitting (tray Exit, or closing the window with close-to-tray off).</summary>
    public static bool IsExiting { get; set; }

    /// <summary>
    /// The installer of an update is being opened: closing the window now asks nothing. Apart from <see cref="IsExiting"/>, which
    /// somebody else may set meanwhile and which must then stay set.
    /// </summary>
    public static bool IsInstallerOpening { get; set; }

    /// <summary>Whether SpaceDeck starts when you sign in (a per-user Run entry; no admin rights needed).</summary>
    public static bool StartsWithWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(RunValue) is string command
                    && Environment.ProcessPath is { } exe
                    && command.Contains(exe, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// At the start: remembers in the settings that SpaceDeck starts with Windows, and puts the entry back where the choice is on
    /// and an uninstall took it away (0.3.0 and later remove it).
    /// </summary>
    public static void KeepStartWithWindows(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var (choice, putBack) = StartupChoice(settings.StartWithWindows, StartsWithWindows, HasStartupEntry, IsInstalled(Environment.ProcessPath));
        if (putBack)
        {
            SetStartWithWindows(true);
        }

        if (choice != settings.StartWithWindows)
        {
            settings.StartWithWindows = choice;
            settings.Save();
        }
    }

    /// <param name="isOn">The entry starts this program.</param>
    /// <param name="hasEntry">There is one, perhaps for another copy of SpaceDeck: that one is left alone.</param>
    internal static (bool? Choice, bool PutBack) StartupChoice(bool? choice, bool isOn, bool hasEntry, bool isInstalled) =>
        isOn ? (true, false) : (choice, choice == true && !hasEntry && isInstalled);

    /// <summary>By the installer, not a build or a copy somewhere else.</summary>
    internal static bool IsInstalled(string? exe) =>
        exe is not null && Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) is { Length: > 0 } programs
        && exe.StartsWith(Path.TrimEndingDirectorySeparator(programs) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>True also when that can't be read: then nothing is changed.</summary>
    private static bool HasStartupEntry
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(RunValue) is not null;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return true;
            }
        }
    }

    /// <summary>Adds or removes the Run entry. Returns false if the registry couldn't be written.</summary>
    public static bool SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled && Environment.ProcessPath is { } exe)
            {
                key.SetValue(RunValue, $"\"{exe}\" {TrayArgument}");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
