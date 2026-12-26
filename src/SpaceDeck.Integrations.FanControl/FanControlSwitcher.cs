using System.ComponentModel;
using System.Diagnostics;

namespace SpaceDeck.Integrations.FanControl;

public enum SwitchOutcome
{
    /// <summary>The command was handed to FanControl. FanControl reports nothing back, so this means "sent", not "confirmed".</summary>
    Sent,
    /// <summary>FanControl wasn't running, so the command started it with the requested config.</summary>
    StartedWithConfig,
    /// <summary>The user cancelled the Windows administrator (UAC) prompt.</summary>
    ElevationCancelled,
    Failed,
    /// <summary>Starting FanControl takes unusually long, e.g. behind an administrator prompt. It may still work later.</summary>
    NoAnswer,
    /// <summary>Never tried: an earlier switch still hangs, or it was no longer wanted when its turn came.</summary>
    NotStarted,
}

public sealed record SwitchResult(SwitchOutcome Outcome, string Message)
{
    /// <summary>FanControl was given the config.</summary>
    public bool IsDone => Outcome is SwitchOutcome.Sent or SwitchOutcome.StartedWithConfig;
}

/// <summary>
/// Switches FanControl's configuration by running <c>FanControl.exe -c &lt;config&gt;.json</c>.
/// If FanControl is already running, the new process forwards the request to it and exits.
/// </summary>
/// <remarks>
/// FanControl is the only program that writes to fans. SpaceDeck never does, so the two can't fight.
/// FanControl may request administrator rights when launched; if Windows shows a UAC prompt on every
/// switch, a scheduled-task launcher is the planned workaround.
/// </remarks>
public static class FanControlSwitcher
{
    /// <summary>ERROR_CANCELLED: the user declined the UAC prompt.</summary>
    private const int ErrorCancelled = 1223;

    public static SwitchResult Switch(FanControlInstall install, FanControlConfig config)
    {
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(config);

        if (!File.Exists(config.FullPath))
        {
            return new SwitchResult(SwitchOutcome.Failed, $"Config file not found: {config.FullPath}");
        }

        // Hold the exe open while it is checked and started: without delete sharing, neither it nor any folder above it
        // can be renamed or replaced until Windows has started it.
        FileStream held;
        try
        {
            held = new FileStream(install.ExePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SwitchResult(SwitchOutcome.Failed, $"Couldn't open FanControl: {ex.Message}");
        }

        using (held)
        {
            // An install found automatically may have been found hours ago (automation and the phone switch long after
            // the picker looked): check it again now, so a folder moved away since then can't put another exe in its place.
            if (!install.IsConfigured && FanControlLocator.UntrustedReason(install.ExePath) is { } untrusted)
            {
                return new SwitchResult(SwitchOutcome.Failed,
                    $"FanControl wasn't run: {untrusted}. Set its location yourself (Settings, or --exe) if you trust it.");
            }

            return Start(install, config);
        }
    }

    private static SwitchResult Start(FanControlInstall install, FanControlConfig config)
    {
        var wasRunning = FanControlLocator.IsRunning();

        // The FanControl wiki uses a bare file name with "Start in" set to the folder holding the exe and configs.
        // Match that when the config sits next to the exe; otherwise pass the full path.
        var configDir = Path.GetDirectoryName(config.FullPath)!;
        var sameFolder = string.Equals(Path.GetFullPath(configDir), Path.GetFullPath(install.Directory), StringComparison.OrdinalIgnoreCase);
        var argument = sameFolder ? config.FileName : config.FullPath;

        var startInfo = new ProcessStartInfo
        {
            FileName = install.ExePath,
            WorkingDirectory = install.Directory,
            // Shell execute lets Windows show a UAC prompt if FanControl requires elevation.
            UseShellExecute = true,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            return wasRunning
                ? new SwitchResult(SwitchOutcome.Sent, $"Asked FanControl to load '{config.Name}'.")
                : new SwitchResult(SwitchOutcome.StartedWithConfig, $"FanControl wasn't running; started it with '{config.Name}'.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new SwitchResult(SwitchOutcome.ElevationCancelled, "The administrator prompt was canceled, so the config wasn't changed.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new SwitchResult(SwitchOutcome.Failed, $"Couldn't run FanControl: {ex.Message}");
        }
    }
}
