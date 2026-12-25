using System.Text;
using SpaceDeck.Core.Inventory;

namespace SpaceDeck.Core.Tests;

public sealed class HardwareInventoryTests
{
    // ── EDID ────────────────────────────────────────────────────────────

    /// <summary>A 128-byte EDID base block for maker "AUS", product 0x27A2, with a serial and a name descriptor.</summary>
    private static byte[] AsusEdid(string? name = "ROG PG278Q")
    {
        var edid = new byte[128];
        byte[] header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
        header.CopyTo(edid, 0);
        edid[8] = 0x06; // "AUS" = 1, 21, 19 in 5-bit letters
        edid[9] = 0xB3;
        edid[10] = 0xA2;
        edid[11] = 0x27;
        Descriptor(edid, 72, 0xFF, "ABC123456789"); // serial: must never be read
        if (name is not null)
        {
            Descriptor(edid, 90, 0xFC, name);
        }

        return edid;
    }

    private static void Descriptor(byte[] edid, int offset, byte tag, string text)
    {
        edid[offset + 3] = tag;
        var bytes = Encoding.ASCII.GetBytes(text + "\n");
        for (var i = 0; i < 13; i++)
        {
            edid[offset + 5 + i] = i < bytes.Length ? bytes[i] : (byte)0x20;
        }
    }

    [Fact]
    public void AnEdidGivesItsMakerProductAndName()
    {
        var monitor = Edid.Parse(AsusEdid());
        Assert.NotNull(monitor);
        Assert.Equal("AUS", monitor.Maker);
        Assert.Equal("27A2", monitor.ProductCode);
        Assert.Equal("ROG PG278Q", monitor.Name);
    }

    [Fact]
    public void AnEdidWithoutANameStillGivesItsMaker()
    {
        var monitor = Edid.Parse(AsusEdid(name: null));
        Assert.NotNull(monitor);
        Assert.Equal("AUS", monitor.Maker);
        Assert.Null(monitor.Name);
    }

    [Fact]
    public void ShortOrHeaderlessDataIsNoEdid()
    {
        Assert.Null(Edid.Parse(new byte[127]));
        var edid = AsusEdid();
        edid[0] = 0x01;
        Assert.Null(Edid.Parse(edid));
    }

    // ── USB ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(@"USB\VID_0416&PID_7395&MI_00\7&1E605747&1&0000", 0x0416, 0x7395)]
    [InlineData(@"USB\vid_1b1c&pid_0c1c\5&2B4C1F&0&3", 0x1B1C, 0x0C1C)]
    public void IdsComeFromTheInstanceId(string id, int vendor, int product)
    {
        Assert.Equal(((ushort, ushort)?)((ushort)vendor, (ushort)product), UsbDevices.ParseIds(id));
    }

    [Theory]
    [InlineData(@"USB\ROOT_HUB30\4&1234&0&0")]
    [InlineData(@"USB\VID_ZZZZ&PID_0001\1")]
    [InlineData(null)]
    public void NoIdsGiveNothing(string? id)
    {
        Assert.Null(UsbDevices.ParseIds(id));
    }

    [Fact]
    public void TheOwnersCoolerAndDonglesAreFoundAndNamed()
    {
        // From the owner's Get-PnpDevice output, 2026-12-14, with a mouse and a hub added.
        UsbDeviceNode[] nodes =
        [
            new(@"USB\VID_0416&PID_8040\7&1F0A2B67&0&3", "SLV3TX_V1.6", "SLV3TX_V1.6"),
            new(@"USB\VID_0416&PID_7395\00000055FA92", "USB Composite Device", "LianLi-GA_II-LCD_v1.6"),
            new(@"USB\VID_0416&PID_7395&MI_00\7&1E605747&1&0000", "LianLi-GA_II-LCD_v1.6", null),
            new(@"USB\VID_0416&PID_7395&MI_01\7&1E605747&1&0001", "USB Input Device", null),
            new(@"USB\VID_0416&PID_8041\7&1F0A2B67&0&2", "SLV3RX_V1.6", "SLV3RX_V1.6"),
            new(@"USB\VID_046D&PID_C539\6&ABC&0&1", "USB Composite Device", "USB Receiver"),
            new(@"USB\VID_05E3&PID_0610\5&DEF&0&4", "Generic USB Hub", null),
            new(@"USB\ROOT_HUB30\4&1234&0&0", "USB Root Hub (USB 3.0)", null),
        ];

        var devices = UsbDevices.Summarize(nodes);

        Assert.Equal(4, devices.Count); // the cooler's three parts are one device; hubs left out
        string[] expected = ["LianLi-GA_II-LCD_v1.6", "SLV3RX_V1.6", "SLV3TX_V1.6", "USB Receiver"];
        Assert.Equal(expected, devices.Select(d => d.Name).ToArray());
        var cooler = devices[0];
        Assert.Equal("0416:7395", cooler.Ids);
        Assert.Equal(UsbDeviceKind.Cooling, cooler.Kind);
        Assert.Contains("Lian Li", cooler.Maker ?? "", StringComparison.Ordinal);
        Assert.Equal(UsbDeviceKind.Peripheral, devices[3].Kind);
        Assert.Equal("Logitech", devices[3].Maker);
    }

    /// <summary>The board's sound and lighting (Mystic Light) aren't coolers.</summary>
    [Fact]
    public void ABoardMakersDevice_IsNotCalledCooling()
    {
        var devices = UsbDevices.Summarize([new(@"USB\VID_0DB0&PID_CD0E\5&1&0&1", "USB Audio", null), new(@"USB\VID_1462&PID_7E07\5&1&0&2", "MYSTIC LIGHT", null)]);
        Assert.All(devices, d => Assert.Equal((UsbDeviceKind.BoardMaker, "MSI"), (d.Kind, d.Maker)));
    }

    [Fact]
    public void ABoardsOwnLightingAndAudio_AreNotCooling()
    {
        var devices = UsbDevices.Summarize(
        [
            new(@"USB\VID_0DB0&PID_D1D7\7&1&0&3", "USB Audio", null),
            new(@"USB\VID_1462&PID_7E07\7&1&0&4", "MYSTIC LIGHT", null),
            new(@"USB\VID_0416&PID_8041\7&1&0&2", "SLV3RX_V1.6", null),
        ]);
        Assert.Equal([UsbDeviceKind.Cooling, UsbDeviceKind.BoardMaker, UsbDeviceKind.BoardMaker], devices.Select(d => d.Kind));
    }

    [Fact]
    public void ARadioAddressIsNotInTheReport_AndTheIdsStillMatch()
    {
        var report = ReportPrivacy.HideAddresses("""
            {"Id":"lianli:/LianLi/wf8b9ef6232e1/f0/fan","Name":"UNI FAN TL V2 Wireless 6232e1 Fan 1","HardwareId":"lianli:/LianLi/wf8b9ef6232e1"}
            {"Id":"lianli:/LianLi/w0123456789ab/ctl","Name":"UNI FAN SL Wireless 6789ab Control","HardwareId":"lianli:/LianLi/w0123456789ab"}
            {"Id":"lhm:/gpu-nvidia/0/fan/1","Name":"6232e1"}
            """);
        Assert.Equal("""
            {"Id":"lianli:/LianLi/w1/f0/fan","Name":"UNI FAN TL V2 Wireless #1 Fan 1","HardwareId":"lianli:/LianLi/w1"}
            {"Id":"lianli:/LianLi/w2/ctl","Name":"UNI FAN SL Wireless #2 Control","HardwareId":"lianli:/LianLi/w2"}
            {"Id":"lhm:/gpu-nvidia/0/fan/1","Name":"6232e1"}
            """, report);
    }

    [Fact]
    public void NoSerialNumberReachesTheReport()
    {
        var devices = UsbDevices.Summarize([new(@"USB\VID_1B1C&PID_0C1C\SERIAL12345", "Corsair Commander Core", null)]);
        var device = Assert.Single(devices);
        Assert.DoesNotContain("SERIAL", device.Name + device.Ids + device.Maker, StringComparison.Ordinal);
        Assert.Equal("Corsair", device.Maker);
    }

    [Fact]
    public void ANameThatRepeatsTheSerialNumberIsPassedOver()
    {
        var device = Assert.Single(UsbDevices.Summarize([new(@"USB\VID_ABCD&PID_0002\SN998877", "USB Input Device", "Widget sn998877")]));
        Assert.Equal("USB Input Device", device.Name);
    }

    [Fact]
    public void IdenticalDevicesAreCountedAndPartsAreNot()
    {
        var device = Assert.Single(UsbDevices.Summarize(
        [
            new(@"USB\VID_1E71&PID_2007\5&1&0&1", "USB Composite Device", "NZXT Hub"),
            new(@"USB\VID_1E71&PID_2007&MI_00\6&1&0&0000", "USB Input Device", null),
            new(@"USB\VID_1E71&PID_2007\5&1&0&2", "USB Composite Device", "NZXT Hub"),
            new(@"USB\VID_1E71&PID_2007&MI_00\6&2&0&0000", "USB Input Device", null),
        ]));
        Assert.Equal(2, device.Count);
    }

    [Fact]
    public void AMonitorNamePaddedWithNulsIsRead()
    {
        var edid = AsusEdid("PG27");
        for (var i = 90 + 5 + 4; i < 108; i++)
        {
            edid[i] = 0;
        }

        Assert.Equal("PG27", Edid.Parse(edid)?.Name);
    }

    [Fact]
    public void AnUnknownMakersDeviceKeepsAGenericNameWhenThatIsAllThereIs()
    {
        var device = Assert.Single(UsbDevices.Summarize([new(@"USB\VID_ABCD&PID_0001\1", "USB Input Device", null)]));
        Assert.Equal("USB Input Device", device.Name);
        Assert.Null(device.Maker);
        Assert.Equal(UsbDeviceKind.Other, device.Kind);
    }
}
