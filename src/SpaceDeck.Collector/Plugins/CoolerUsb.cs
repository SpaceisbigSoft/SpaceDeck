using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SpaceDeck.Core.Cooling;

namespace SpaceDeck.Collector.Plugins;

/// <summary>Windows' side of restarting the cooler's USB connection. Swappable: tests never touch a device.</summary>
internal interface ICoolerUsb
{
    /// <summary>The instance ids of the present USB devices that are exactly a supported cooler. Only asks Windows for its list.</summary>
    IReadOnlyList<string> FindCoolers();

    /// <summary>Asks Windows to stop and start this device; returns its exit code (0 = done). Nothing is sent to the device.</summary>
    Task<int> RestartAsync(string instanceId);
}

/// <summary>
/// Restarts through <c>pnputil /restart-device</c>, the command that brought the hung cooler back on 2026-12-19 (in Windows
/// since version 2004, which the installer requires). A program of its own rather than a call in the service: a driver that
/// hangs while it stops the device can't hold up the collector.
/// </summary>
internal sealed class WindowsCoolerUsb : ICoolerUsb
{
    public IReadOnlyList<string> FindCoolers()
    {
        var set = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (set == new IntPtr(-1))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            var found = new List<string>();
            var buffer = new char[512];
            for (uint i = 0; i < 4096; i++)
            {
                var data = new SpDevinfoData { CbSize = Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref data))
                {
                    break; // no more devices
                }

                if (SetupDiGetDeviceInstanceId(set, ref data, buffer, buffer.Length, out var length) && length > 1
                    && new string(buffer, 0, length - 1) is var id && CoolerUsbDevice.IsCooler(id))
                {
                    found.Add(id);
                }
            }

            return found;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    public async Task<int> RestartAsync(string instanceId)
    {
        // Never killed: ended half-way, it could leave the cooler stopped.
        using var process = Process.Start(Command(instanceId)) ?? throw new InvalidOperationException("pnputil didn't start.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }

    /// <summary>What is run, for this device and no other.</summary>
    internal static ProcessStartInfo Command(string instanceId)
    {
        if (!CoolerUsbDevice.IsCooler(instanceId))
        {
            throw new ArgumentException("Not a supported cooler.", nameof(instanceId)); // the last line of defence
        }

        // The full path: a program of the same name elsewhere is never run as LocalSystem. No shell.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        start.ArgumentList.Add("/restart-device");
        start.ArgumentList.Add(instanceId);
        return start;
    }

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public int CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData,
        [Out] char[] deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
