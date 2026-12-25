using System.ServiceProcess;
using Microsoft.Win32;

namespace SpaceDeck.Sources.Lhm.SystemChecks;

public enum PawnIoState
{
    NotInstalled,
    Stopped,
    Running,
    Unknown,
}

/// <param name="Version">The installed version, or null when Windows doesn't list one.</param>
public sealed record PawnIoInfo(PawnIoState State, string? ServiceName, string? Detail, Version? Version = null);

/// <summary>
/// Finds the PawnIO kernel driver among installed driver services.
/// </summary>
/// <remarks>
/// Matches any driver service whose name contains "PawnIO", so we don't depend on the exact name
/// (confirmed on a real install: the driver service is named "PawnIO").
/// </remarks>
public static class PawnIoDetector
{
    public const string DownloadUrl = "https://pawnio.eu";

    public static PawnIoInfo Detect()
    {
        try
        {
            var drivers = ServiceController.GetDevices();
            try
            {
                var pawn = drivers.FirstOrDefault(d =>
                    d.ServiceName.Contains("PawnIO", StringComparison.OrdinalIgnoreCase) ||
                    d.DisplayName.Contains("PawnIO", StringComparison.OrdinalIgnoreCase));

                if (pawn is null)
                {
                    return new PawnIoInfo(PawnIoState.NotInstalled, null, $"PawnIO driver not found. Install it from {DownloadUrl}: SpaceDeck notices within a minute.");
                }

                // Driver services often show Stopped until a client first opens the device; LHM can start it on demand.
                return pawn.Status == ServiceControllerStatus.Running
                    ? new PawnIoInfo(PawnIoState.Running, pawn.ServiceName, null, InstalledVersion())
                    : new PawnIoInfo(PawnIoState.Stopped, pawn.ServiceName, $"PawnIO driver is installed but {pawn.Status}.", InstalledVersion());
            }
            finally
            {
                foreach (var d in drivers)
                {
                    d.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            return new PawnIoInfo(PawnIoState.Unknown, null, $"Couldn't query driver services: {ex.Message}");
        }
    }

    /// <summary>What its installer wrote for Windows' list of apps, where LibreHardwareMonitor looks too.</summary>
    private static Version? InstalledVersion()
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                if (Version.TryParse(key?.GetValue("DisplayVersion") as string, out var version))
                {
                    return version;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Not known then; only costs the hint about an old one.
        }

        return null;
    }
}
