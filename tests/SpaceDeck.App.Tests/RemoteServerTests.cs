using System.Net;
using System.Net.NetworkInformation;
using SpaceDeck.App.Remote;

namespace SpaceDeck.App.Tests;

/// <summary>Who the network dashboard answers at all, before any pairing.</summary>
public class RemoteServerTests
{
    /// <summary>Before pairing the phone's page knows the look only from this mark.</summary>
    [Fact]
    public void ThePage_IsMarkedWithTheNewLook()
    {
        using var stream = typeof(RemoteServer).Assembly.GetManifestResourceStream("SpaceDeck.Web.index.html")!;
        using var reader = new System.IO.StreamReader(stream);
        var page = reader.ReadToEnd();
        Assert.Same(page, RemoteServer.PageFor(page, newLook: false));
        Assert.Contains("<html lang=\"en\" data-look=\"new\">", RemoteServer.PageFor(page, newLook: true), StringComparison.Ordinal);
    }

    /// <summary>In an address the key ends up in logs and histories; a header doesn't.</summary>
    [Fact]
    public void ThePage_NeverPutsItsKeyInAnAddress()
    {
        using var stream = typeof(RemoteServer).Assembly.GetManifestResourceStream("SpaceDeck.Web.index.html")!;
        using var reader = new System.IO.StreamReader(stream);
        Assert.DoesNotContain("token=", reader.ReadToEnd(), StringComparison.Ordinal);
    }

    /// <summary>A tile the phone can't draw says so, instead of showing its bare kind or "Not found".</summary>
    [Theory]
    [InlineData("ClosestToLimit")]
    [InlineData("ActiveWarnings")]
    [InlineData("Devices")]
    public void ThePage_SaysWhatIsShownOnThePcOnly(string type)
    {
        using var stream = typeof(RemoteServer).Assembly.GetManifestResourceStream("SpaceDeck.Web.index.html")!;
        using var reader = new System.IO.StreamReader(stream);
        var lines = reader.ReadToEnd().Split('\n');
        Assert.Contains($"case \"{type}\":", Assert.Single(lines, l => l.Contains("Shown on the PC only.", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains($"\"{type}\"", Assert.Single(lines, l => l.StartsWith("const NO_SENSOR", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public void TheHomeAddress_ComesBeforeVpnsAndVirtualMachines()
    {
        int[] ranks =
        [
            RemoteServer.Rank(IPAddress.Parse("192.168.1.20"), hasRouter: true, NetworkInterfaceType.Wireless80211),
            RemoteServer.Rank(IPAddress.Parse("10.8.0.2"), hasRouter: true, NetworkInterfaceType.Tunnel),
            RemoteServer.Rank(IPAddress.Parse("172.20.0.1"), hasRouter: false, NetworkInterfaceType.Ethernet), // a virtual switch
            RemoteServer.Rank(IPAddress.Parse("100.64.3.4"), hasRouter: true, NetworkInterfaceType.Ethernet), // refused by the page anyway
        ];
        Assert.Equal(ranks.Order(), ranks);
        Assert.Equal(ranks.Length, ranks.Distinct().Count());
    }

    [Theory]
    [InlineData(new int[0], false)] // Windows doesn't say
    [InlineData(new[] { 0 }, true)]
    [InlineData(new[] { 0, 0 }, true)]
    [InlineData(new[] { 0, 1 }, false)] // a virtual machine's network beside the one at home
    [InlineData(new[] { 2 }, false)]
    public void APublicPlace_IsOneWithoutAPrivateNetwork(int[] categories, bool expected) =>
        Assert.Equal(expected, NetworkPlace.AllPublic(categories));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("10.0.0.5")]
    [InlineData("10.255.255.255")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.1.20")]
    [InlineData("169.254.10.10")] // link-local
    [InlineData("::ffff:192.168.1.20")] // IPv4 as Kestrel reports it on a dual-stack socket
    [InlineData("fe80::1")]
    [InlineData("fd12:3456::1")]
    public void HomeNetworkClients_AreAnswered(string address) =>
        Assert.True(RemoteServer.IsLocalNetwork(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("9.255.255.255")]
    [InlineData("11.0.0.1")]
    [InlineData("172.15.255.255")] // just outside 172.16-31
    [InlineData("172.32.0.1")]
    [InlineData("192.167.1.1")]
    [InlineData("192.169.1.1")]
    [InlineData("100.64.0.1")] // a provider's shared network
    [InlineData("0.0.0.0")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2001:4860:4860::8888")]
    public void InternetClients_AreRefused(string address) =>
        Assert.False(RemoteServer.IsLocalNetwork(IPAddress.Parse(address)));

    [Fact]
    public void Host_MayBeAnIpAddressOrThisPcsOwnName()
    {
        var names = RemoteServer.HostNames();
        Assert.All(
            new[] { "192.168.1.20", "[fe80::1]", "[::1]", "localhost", "LOCALHOST", Environment.MachineName, Environment.MachineName.ToLowerInvariant() + ".local" },
            host => Assert.True(RemoteServer.IsAllowedHost(host, names), host));
    }

    /// <summary>DNS rebinding: a web page's own domain that now points at this PC must not get an answer.</summary>
    [Fact]
    public void Host_OfAnyOtherName_IsRefused()
    {
        var names = RemoteServer.HostNames();
        Assert.All(
            new[]
            {
                "", "attacker.example", Environment.MachineName + ".attacker.example", "localhost.attacker.example",
                "192.168.1.20.attacker.example", "x" + Environment.MachineName + ".local",
            },
            host => Assert.False(RemoteServer.IsAllowedHost(host, names), host));
    }

    [Theory]
    [InlineData("/data.json", true)]
    [InlineData("/METRICS", true)]
    [InlineData("/", false)]
    [InlineData("/api/state", false)]
    [InlineData("/api/pair", false)]
    [InlineData("/data.json/x", false)]
    [InlineData("/metricsx", false)]
    public void DataPort_ServesOnlyTheTwoDataPages(string path, bool served) =>
        Assert.Equal(served, RemoteServer.IsDataPath(path));
}
