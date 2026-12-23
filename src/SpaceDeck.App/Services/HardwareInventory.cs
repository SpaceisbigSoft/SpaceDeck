using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpaceDeck.Core.Inventory;

namespace SpaceDeck.App.Services;

/// <summary>
/// The hardware Windows knows about, for the hardware report: the PC and BIOS, CPU, graphics cards, drives, monitors
/// and USB devices (coolers, pumps, fan and lighting hubs first). So a tester's report says which AIO or hub they have
/// without asking them.
/// </summary>
/// <remarks>
/// Read-only and safe next to FanControl and vendor software: it reads Windows' device list and registry and never opens
/// a device, so it can't wake a sleeping drive or disturb a cooler another program talks to. Serial numbers aren't kept
/// (not the USB instance ids, not the monitor's EDID serial), nor the names people give their USB
/// devices. Coolers with no USB link (most Arctic and budget AIOs) can't be seen: only their pump header's speed is.
/// </remarks>
public static class HardwareInventory
{
    private static readonly Guid DiskDrives = new("4d36e967-e325-11ce-bfc1-08002be10318");
    private static readonly Guid DisplayAdapters = new("4d36e968-e325-11ce-bfc1-08002be10318");
    private static readonly Guid Monitors = new("4d36e96e-e325-11ce-bfc1-08002be10318");

    /// <summary>Everything found; a part that fails is reported as its error and the rest is still collected.</summary>
    public static object Collect()
    {
        var problems = new List<string>();
        T? Try<T>(string what, Func<T> read)
            where T : class?
        {
            try
            {
                return read();
            }
            catch (Exception ex) // an extra in the report: whatever goes wrong here, the report is still saved
            {
                problems.Add($"{what}: {ex.Message}");
                return null;
            }
        }

        return new
        {
            System = Try("system", ReadSystem),
            Cpu = Try("CPU", ReadCpu),
            Gpus = Try("graphics cards", () => Names(DisplayAdapters)),
            Drives = Try("drives", () => Names(DiskDrives)),
            Monitors = Try("monitors", ReadMonitors),
            Usb = Try("USB devices", () => UsbDevices.Summarize(UsbNodes()).Select(d => new
            {
                d.Name,
                d.Ids,
                d.Maker,
                d.Count,
                Kind = d.Kind.ToString(),
            }).ToList()),
            Problems = problems.Count > 0 ? problems : null,
        };
    }

    // ── Registry ────────────────────────────────────────────────────────

    private static object? ReadSystem()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (bios is null)
        {
            return null;
        }

        string? Value(string name) => (bios.GetValue(name) as string)?.Trim() is { Length: > 0 } v ? v : null;
        return new
        {
            Manufacturer = Value("SystemManufacturer"),
            Product = Value("SystemProductName"),
            BoardMaker = Value("BaseBoardManufacturer"),
            Board = Value("BaseBoardProduct"),
            BiosVendor = Value("BIOSVendor"),
            BiosVersion = Value("BIOSVersion"),
            BiosDate = Value("BIOSReleaseDate"),
        };
    }

    private static object? ReadCpu()
    {
        using var processors = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor");
        using var first = processors?.OpenSubKey("0");
        var name = (first?.GetValue("ProcessorNameString") as string)?.Trim();
        return name is null ? null : new { Name = name, LogicalProcessors = processors!.SubKeyCount };
    }

    // ── SetupAPI ────────────────────────────────────────────────────────

    /// <summary>The names of the present devices of one class, in Windows' order, repeats kept (two identical drives).</summary>
    private static List<string> Names(Guid deviceClass)
    {
        var names = new List<string>();
        ForEachDevice(deviceClass, null, (set, data) =>
        {
            if (Name(set, ref data) is { } name)
            {
                names.Add(name);
            }
        });
        return names;
    }

    private static List<object> ReadMonitors()
    {
        var monitors = new List<object>();
        ForEachDevice(Monitors, null, (set, data) =>
        {
            var identity = ReadEdid(set, ref data) is { } edid ? Edid.Parse(edid) : null;
            monitors.Add(new
            {
                Name = identity?.Name ?? Name(set, ref data),
                Maker = identity?.Maker,
                Ids = identity is null ? null : $"{identity.Maker}{identity.ProductCode}",
            });
        });
        return monitors;
    }

    private static List<UsbDeviceNode> UsbNodes()
    {
        var nodes = new List<UsbDeviceNode>();
        ForEachDevice(null, "USB", (set, data) =>
        {
            if (InstanceId(set, ref data) is { } id)
            {
                nodes.Add(new UsbDeviceNode(id, RegistryString(set, ref data, SpdrpDeviceDesc), BusReportedName(set, ref data)));
            }
        });
        return nodes;
    }

    private delegate void DeviceAction(IntPtr set, SpDevinfoData data);

    private static void ForEachDevice(Guid? deviceClass, string? enumerator, DeviceAction action)
    {
        var set = deviceClass is { } guid
            ? SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DigcfPresent)
            : SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (set == InvalidHandleValue)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            for (uint i = 0; i < 4096; i++)
            {
                var data = new SpDevinfoData { CbSize = Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref data))
                {
                    break; // ERROR_NO_MORE_ITEMS
                }

                action(set, data);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static string? InstanceId(IntPtr set, ref SpDevinfoData data)
    {
        var buffer = new char[512];
        return SetupDiGetDeviceInstanceId(set, ref data, buffer, buffer.Length, out var length) && length > 1
            ? new string(buffer, 0, length - 1)
            : null;
    }

    /// <summary>The friendly name, else the description.</summary>
    private static string? Name(IntPtr set, ref SpDevinfoData data) =>
        RegistryString(set, ref data, SpdrpFriendlyName) ?? RegistryString(set, ref data, SpdrpDeviceDesc);

    private static string? RegistryString(IntPtr set, ref SpDevinfoData data, uint property)
    {
        var buffer = new byte[1024];
        return SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, buffer, buffer.Length, out var size)
            ? Utf16(buffer, size)
            : null;
    }

    /// <summary>The name the device reports about itself (its USB product string).</summary>
    private static string? BusReportedName(IntPtr set, ref SpDevinfoData data)
    {
        var key = BusReportedDeviceDesc;
        var buffer = new byte[1024];
        return SetupDiGetDeviceProperty(set, ref data, ref key, out var type, buffer, buffer.Length, out var size, 0) && type == DevpropTypeString
            ? Utf16(buffer, size)
            : null;
    }

    private static byte[]? ReadEdid(IntPtr set, ref SpDevinfoData data)
    {
        var handle = SetupDiOpenDevRegKey(set, ref data, DicsFlagGlobal, 0, DiregDev, KeyRead);
        if (handle == InvalidHandleValue)
        {
            return null;
        }

        using var key = RegistryKey.FromHandle(new SafeRegistryHandle(handle, ownsHandle: true));
        return key.GetValue("EDID") as byte[];
    }

    private static string? Utf16(byte[] buffer, int size)
    {
        var text = System.Text.Encoding.Unicode.GetString(buffer, 0, Math.Clamp(size, 0, buffer.Length)).TrimEnd('\0').Trim();
        return text.Length > 0 ? text : null;
    }

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint SpdrpDeviceDesc = 0x00000000;
    private const uint SpdrpFriendlyName = 0x0000000C;
    private const uint DicsFlagGlobal = 0x00000001;
    private const uint DiregDev = 0x00000001;
    private const int KeyRead = 0x20019;
    private const uint DevpropTypeString = 0x00000012;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    // DEVPKEY_Device_BusReportedDeviceDesc
    private static readonly DevPropKey BusReportedDeviceDesc = new() { FmtId = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Pid = 4 };

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public int CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid FmtId;
        public uint Pid;
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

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

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, uint property,
        out uint propertyRegDataType, [Out] byte[] propertyBuffer, int propertyBufferSize, out int requiredSize);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceProperty(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, ref DevPropKey propertyKey,
        out uint propertyType, [Out] byte[] propertyBuffer, int propertyBufferSize, out int requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetupDiOpenDevRegKey(IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, uint scope, uint hwProfile,
        uint keyType, int samDesired);

    [DllImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
