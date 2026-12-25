using System.Globalization;

namespace SpaceDeck.Core.Inventory;

/// <summary>What a USB device's maker usually makes, for the hardware report.</summary>
public enum UsbDeviceKind
{
    Other,

    /// <summary>Coolers, pumps, fan hubs, lighting controllers and power supplies with a USB link.</summary>
    Cooling,

    /// <summary>Keyboards, mice and headsets.</summary>
    Peripheral,

    /// <summary>Motherboard makers: usually the board's own lighting or audio, now and then a cooler.</summary>
    Motherboard,
}

/// <summary>One present USB device as Windows lists it (one entry per device node, composite parts included).</summary>
/// <param name="InstanceId">The device instance id, e.g. <c>USB\VID_0416&amp;PID_7395&amp;MI_00\7&amp;1E605747&amp;1&amp;0000</c>.</param>
/// <param name="Name">Windows' description of it, often generic ("USB Input Device"). Never its friendly name, which can be one the
/// owner gave it ("Anna's phone").</param>
/// <param name="ProductName">The name the device reports about itself (its USB product string), when there is one.</param>
public sealed record UsbDeviceNode(string InstanceId, string? Name, string? ProductName);

/// <summary>One USB device in the report: its parts merged, with no serial number.</summary>
/// <param name="Ids">"VVVV:PPPP" vendor and product id.</param>
/// <param name="Count">How many of it are connected (two identical fan hubs).</param>
public sealed record UsbDevice(string Name, string Ids, string? Maker, UsbDeviceKind Kind, int Count = 1);

/// <summary>Turns Windows' list of present USB device nodes into the report's list of devices.</summary>
/// <remarks>
/// Only names and vendor/product ids are kept: instance ids end in a serial number or port path, which a report someone
/// sends to us has no need for. A name that repeats the device's own serial number is passed over.
/// Hubs and the host controllers' root hubs are left out.
/// </remarks>
public static class UsbDevices
{
    // Vendor ids of makers whose USB devices matter for cooling and lighting (some also make peripherals).
    private static readonly Dictionary<ushort, (string Maker, UsbDeviceKind Kind)> Makers = new()
    {
        [0x1B1C] = ("Corsair", UsbDeviceKind.Cooling),
        [0x1E71] = ("NZXT", UsbDeviceKind.Cooling),
        [0x0CF2] = ("ENE (Lian Li hubs and fans)", UsbDeviceKind.Cooling),
        [0x0416] = ("Winbond/Nuvoton (Lian Li coolers and wireless fans)", UsbDeviceKind.Cooling),
        [0x3633] = ("DeepCool", UsbDeviceKind.Cooling),
        [0x264A] = ("Thermaltake", UsbDeviceKind.Cooling),
        [0x2516] = ("Cooler Master", UsbDeviceKind.Cooling),
        [0x0C70] = ("MCT (Aqua Computer and others)", UsbDeviceKind.Cooling),
        [0x3842] = ("EVGA", UsbDeviceKind.Cooling),
        [0x0B05] = ("ASUS", UsbDeviceKind.Motherboard),
        [0x0DB0] = ("MSI", UsbDeviceKind.Motherboard),
        [0x1462] = ("MSI", UsbDeviceKind.Motherboard),
        [0x2433] = ("Asetek", UsbDeviceKind.Cooling),
        [0x048D] = ("ITE (Gigabyte and other lighting)", UsbDeviceKind.Motherboard),
        [0x26CE] = ("ASRock", UsbDeviceKind.Motherboard),
        [0x1532] = ("Razer", UsbDeviceKind.Peripheral),
        [0x046D] = ("Logitech", UsbDeviceKind.Peripheral),
        [0x1038] = ("SteelSeries", UsbDeviceKind.Peripheral),
        [0x0951] = ("Kingston/HyperX", UsbDeviceKind.Peripheral),
    };

    // Names Windows gives to whole classes of devices: a device's own product string says more.
    private static readonly string[] GenericNames =
    [
        "USB Composite Device", "USB Input Device", "HID-compliant", "USB Mass Storage Device", "USB Serial Device",
        "USB Audio Device", "WinUsb Device", "Unknown USB Device", "USB Printing Support",
    ];

    /// <summary>The maker and kind for a vendor id, when it is one of the makers this knows.</summary>
    public static (string Maker, UsbDeviceKind Kind)? MakerOf(ushort vendorId) =>
        Makers.TryGetValue(vendorId, out var maker) ? maker : null;

    /// <summary>Vendor and product id from an instance or hardware id ("USB\VID_1B1C&amp;PID_0C1C…"), if it has them.</summary>
    public static (ushort Vendor, ushort Product)? ParseIds(string? id)
    {
        if (id is null)
        {
            return null;
        }

        var vid = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        var pid = id.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        if (vid < 0 || pid < 0 || vid + 8 > id.Length || pid + 8 > id.Length)
        {
            return null;
        }

        return ushort.TryParse(id.AsSpan(vid + 4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)
            && ushort.TryParse(id.AsSpan(pid + 4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var p)
            ? (v, p)
            : null;
    }

    /// <summary>The report's devices: one per vendor/product id, cooling makers first, then board makers, then by name.</summary>
    public static IReadOnlyList<UsbDevice> Summarize(IEnumerable<UsbDeviceNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var devices = new List<UsbDevice>();
        foreach (var group in nodes
            .Select(n => (Node: n, Ids: ParseIds(n.InstanceId)))
            .Where(x => x.Ids is not null && !IsHub(x.Node))
            .GroupBy(x => x.Ids!.Value))
        {
            var (vendor, product) = group.Key;
            var parts = group.Select(x => x.Node).ToList();
            var name = BestName(parts) ?? "USB device";
            var maker = MakerOf(vendor);
            devices.Add(new UsbDevice(name, string.Create(CultureInfo.InvariantCulture, $"{vendor:X4}:{product:X4}"),
                maker?.Maker, maker?.Kind ?? UsbDeviceKind.Other, Math.Max(1, parts.Count(p => !IsInterface(p)))));
        }

        return [.. devices.OrderBy(d => d.Kind switch
            {
                UsbDeviceKind.Cooling => 0,
                UsbDeviceKind.Motherboard => 1,
                UsbDeviceKind.Peripheral => 2,
                _ => 3,
            })
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Ids, StringComparer.Ordinal)];
    }

    private static bool IsHub(UsbDeviceNode node) =>
        node.InstanceId.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase)
        || (node.Name is { } name && name.Contains("USB Hub", StringComparison.OrdinalIgnoreCase));

    /// <summary>One part of a composite device (its instance id has an interface number), not a device of its own.</summary>
    private static bool IsInterface(UsbDeviceNode node) => node.InstanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The serial numbers in the parts' instance ids: the last segment, unless Windows made it up (those contain "&amp;").</summary>
    private static List<string> Serials(List<UsbDeviceNode> parts) =>
        [.. parts.Select(p => p.InstanceId[(p.InstanceId.LastIndexOf('\\') + 1)..]).Where(s => s.Length >= 4 && !s.Contains('&', StringComparison.Ordinal))];

    /// <summary>The device's own product string if any part has one, else a Windows name that isn't generic, else any.</summary>
    private static string? BestName(List<UsbDeviceNode> parts)
    {
        var serials = Serials(parts);
        string? Safe(string? name) =>
            Clean(name) is { } n && !serials.Any(s => n.Contains(s, StringComparison.OrdinalIgnoreCase)) ? n : null;

        var product = parts.Select(p => Safe(p.ProductName)).FirstOrDefault(n => n is not null && !IsGeneric(n));
        if (product is not null)
        {
            return product;
        }

        var names = parts.Select(p => Safe(p.Name)).Where(n => n is not null).ToList();
        return names.FirstOrDefault(n => !IsGeneric(n!)) ?? names.FirstOrDefault();
    }

    private static bool IsGeneric(string name) =>
        GenericNames.Any(g => name.StartsWith(g, StringComparison.OrdinalIgnoreCase));

    private static string? Clean(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
