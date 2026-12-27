namespace SpaceDeck.Core.Model;

/// <summary>Tells real network adapters from those Windows and programs make up.</summary>
public static class AdapterNames
{
    private static readonly string[] VirtualWords =
        ["vEthernet", "Loopback", "Bluetooth", "Teredo", "isatap", "Virtual", "VPN", "TAP-", "WAN Miniport", "Hyper-V"];

    /// <summary>A virtual, loopback or tunnel adapter.</summary>
    public static bool IsVirtual(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return VirtualWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
