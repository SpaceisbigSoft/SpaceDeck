using System.Runtime.InteropServices;
using Microsoft.Win32;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Services;

/// <summary>The monitors behind one display device name.</summary>
internal sealed record MonitorIdentityInfo(IReadOnlyList<string> Paths, string? Fingerprint, string? Name);

/// <summary>
/// Which real monitor is behind each \\.\DISPLAYn, from Windows' display configuration (QueryDisplayConfig). Those
/// numbers change at restarts and reconnections; the device paths don't.
/// </summary>
internal static class MonitorIdentities
{
    /// <summary>By display device name. Empty when Windows doesn't say (a remote session): then only place and size are known.</summary>
    public static IReadOnlyDictionary<string, MonitorIdentityInfo> Read()
    {
        var result = new Dictionary<string, MonitorIdentityInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ActivePaths())
        {
            var source = new SourceDeviceName { Header = Header(GetSourceName, Marshal.SizeOf<SourceDeviceName>(), path.SourceAdapterId, path.SourceId) };
            var target = new TargetDeviceName { Header = Header(GetTargetName, Marshal.SizeOf<TargetDeviceName>(), path.TargetAdapterId, path.TargetId) };
            if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0
                || string.IsNullOrEmpty(source.GdiDeviceName) || string.IsNullOrEmpty(target.DevicePath))
            {
                continue;
            }

            // Duplicated displays share a device name: the first one's name, every one's path.
            result[source.GdiDeviceName] = result.TryGetValue(source.GdiDeviceName, out var first)
                ? first with { Paths = [.. first.Paths, target.DevicePath] }
                : new MonitorIdentityInfo(
                    [target.DevicePath],
                    ReadFingerprint(target.DevicePath),
                    string.IsNullOrWhiteSpace(target.FriendlyName) ? null : target.FriendlyName.Trim());
        }

        return result;
    }

    private static PathInfo[] ActivePaths()
    {
        // The set can grow between the two calls while displays change: ask again then.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0)
            {
                return [];
            }

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            var error = QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (error == 0)
            {
                return paths[..(int)pathCount];
            }

            if (error != ErrorInsufficientBuffer)
            {
                return [];
            }
        }

        return [];
    }

    /// <summary>From the EDID that Windows keeps for the monitor: \\?\DISPLAY#model#instance#{class} → Enum\DISPLAY\model\instance.</summary>
    private static string? ReadFingerprint(string devicePath)
    {
        var parts = devicePath.Split('#');
        if (parts.Length < 3)
        {
            return null;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
            return key?.GetValue("EDID") is byte[] edid ? MonitorMatch.Fingerprint(edid) : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return null; // the device path still identifies it
        }
    }

    private static DeviceInfoHeader Header(uint type, int size, Luid adapter, uint id) => new() { Type = type, Size = (uint)size, AdapterId = adapter, Id = id };

    private const uint OnlyActivePaths = 2;
    private const uint GetSourceName = 1;
    private const uint GetTargetName = 2;
    private const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    // DISPLAYCONFIG_PATH_INFO, 72 bytes: source (20), target (48), flags (4).
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public Luid SourceAdapterId;
        public uint SourceId;
        public uint SourceModeInfoIdx;
        public uint SourceStatusFlags;
        public Luid TargetAdapterId;
        public uint TargetId;
        public uint TargetModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatusFlags;
        public uint Flags;
    }

    // DISPLAYCONFIG_MODE_INFO: only its size matters here.
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        public uint InfoType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public uint Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string GdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string FriendlyName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr currentTopology);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);
}
