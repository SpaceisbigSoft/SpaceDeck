using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace SpaceDeck.App.Remote;

/// <summary>What Windows calls the network this PC is on: private (home), public (a café, a hotel) or a company's.</summary>
internal static class NetworkPlace
{
    private const int ConnectedNetworks = 1; // NLM_ENUM_NETWORK_CONNECTED
    private const int Public = 0; // NLM_NETWORK_CATEGORY_PUBLIC
    private static readonly Guid NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    /// <summary>True when Windows calls every connected network public. False also when it doesn't say. Not for the UI thread.</summary>
    public static bool IsPublic()
    {
        try
        {
            if (Type.GetTypeFromCLSID(NetworkListManager) is not { } type || Activator.CreateInstance(type) is not { } manager)
            {
                return false;
            }

            var categories = new List<int>();
            foreach (dynamic network in ((dynamic)manager).GetNetworks(ConnectedNetworks))
            {
                categories.Add((int)network.GetCategory());
            }

            return AllPublic(categories);
        }
        catch (Exception ex) when (ex is COMException or RuntimeBinderException or InvalidCastException or UnauthorizedAccessException
                                       or PlatformNotSupportedException or NotSupportedException or System.Reflection.TargetInvocationException)
        {
            return false; // the service is off or answers differently: say nothing rather than something wrong
        }
    }

    /// <summary>All of them: a virtual machine's own network is often "public" beside the one at home.</summary>
    internal static bool AllPublic(IReadOnlyList<int> categories) => categories.Count > 0 && categories.All(c => c == Public);
}
