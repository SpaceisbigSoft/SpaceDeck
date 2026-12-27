using System.Text.Json;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>Which device cards a PC gets, and which readings are on them. Names are LibreHardwareMonitor 0.9.6's.</summary>
public sealed class DeviceCardsTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Amd = "lhm:/amdcpu/0";
    private const string Gpu = "lhm:/gpu-nvidia/0";
    private const string Chip = "lhm:/lpc/nct6687d/0";
    private const string Cooler = "lianli:/LianLi/0";

    private static List<CardSensor> Device(string id, string name, HardwareKind kind, params (SensorKind Kind, string[] Names)[] readings) =>
    [
        .. readings.SelectMany(r => r.Names.Select(n => new CardSensor($"{id}/{r.Kind}/{n}", id, name, kind, r.Kind, n, n, IsAdvanced: IsAdvanced(r.Kind, n),
            NominalValue: r.Kind == SensorKind.Voltage && kind == HardwareKind.SuperIo ? VoltageRails.InferNominal(n) : null,
            HasTurned: r.Kind == SensorKind.Fan ? true : null))),
    ];

    /// <summary>As the app's SensorItem.IsAdvanced.</summary>
    private static bool IsAdvanced(SensorKind kind, string name) =>
        kind is SensorKind.Timing or SensorKind.Other || name.Contains("Limit", StringComparison.Ordinal) || name.Contains("Resolution", StringComparison.Ordinal)
        || name.Contains("Distance to TjMax", StringComparison.Ordinal) || name.StartsWith("D3D ", StringComparison.Ordinal);

    private static string[] Many(int count, Func<int, string> name) => [.. Enumerable.Range(1, count).Select(name)];

    /// <summary>8 P-cores with two threads and 16 E-cores; the loads count all of them through.</summary>
    private static string[] IntelLoads() => ["CPU Total", "CPU Core Max", .. Many(8, n => $"CPU Core #{n} Thread #1"), .. Many(8, n => $"CPU Core #{n} Thread #2"), .. Many(16, n => $"CPU Core #{n + 8}")];

    private static List<CardSensor> Intel()
    {
        string[] cores = [.. Many(8, n => $"P-Core #{n}"), .. Many(16, n => $"E-Core #{n}")];
        return Device(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu,
            (SensorKind.Load, IntelLoads()),
            (SensorKind.Temperature, [.. cores, .. cores.Select(c => c + " Distance to TjMax"), "CPU Package", "Core Max", "Core Average"]),
            (SensorKind.Clock, ["Bus Speed", .. cores]),
            (SensorKind.Power, ["CPU Package", "CPU Cores", "CPU Platform"]),
            (SensorKind.Voltage, ["CPU Core", .. cores]));
    }

    private static List<CardSensor> Sticks(params int[] numbers) =>
    [
        .. Device("lhm:/vram", "Virtual Memory", HardwareKind.Memory, (SensorKind.Load, ["Memory"]), (SensorKind.Data, ["Memory Used", "Memory Available"])),
        .. Device("lhm:/ram", "Total Memory", HardwareKind.Memory, (SensorKind.Load, ["Memory"]), (SensorKind.Data, ["Memory Used", "Memory Available"])),
        .. numbers.SelectMany(n => Device($"lhm:/memory/dimm/{n}", $"G Skill Intl - F5-6000J3038F16G (#{n})", HardwareKind.Memory,
                (SensorKind.Temperature, [$"DIMM #{n}", "Temperature Sensor Resolution", "Thermal Sensor Low Limit", "Thermal Sensor High Limit"]),
                (SensorKind.Data, ["Capacity"]), (SensorKind.Timing, ["tAA (CAS Latency Time)"]))
            .Select(s => s.OriginalName == $"DIMM #{n}" ? s with { Name = $"DIMM {n + 1}" } : s)),
    ];

    private static List<CardSensor> Drive(int number, string name = "Samsung SSD 980 1TB") => Device($"lhm:/nvme/{number}", name, HardwareKind.Storage,
        (SensorKind.Temperature, ["Composite Temperature", "Temperature #1", "Warning Temperature", "Critical Temperature"]),
        (SensorKind.Load, ["Used Space", "Read Activity", "Write Activity", "Total Activity"]), (SensorKind.Data, ["Free Space", "Total Space"]), (SensorKind.Throughput, ["Read Rate", "Write Rate"]));

    /// <summary>i9-14900K, RTX 3060 Ti, MSI Z790-A, GA II LCD, two DIMMs. Nothing is on System Fan #4.</summary>
    private static List<CardSensor> Owner() =>
    [
        .. Device(Chip, "Nuvoton NCT6687D", HardwareKind.SuperIo,
                (SensorKind.Voltage, ["+12V", "+5V", "Vcore", "Vcore SoC", "AVCC3", "+3.3V", "VSB", "AVSB", "CMOS Battery"]),
                (SensorKind.Temperature, ["CPU", "System", "VRM MOS", "PCH", "CPU Socket", "PCIe x1", "M2 #1"]),
                (SensorKind.Fan, ["CPU Fan", "Pump Fan", .. Many(6, n => $"System Fan #{n}")]),
                (SensorKind.Control, ["CPU Fan", "Pump Fan", .. Many(6, n => $"System Fan #{n}")]))
            .Select(s => s with { BoardName = "PRO Z790-A WIFI (MS-7E07)", HasTurned = s is { Kind: SensorKind.Fan, OriginalName: "System Fan #4" } ? false : s.HasTurned }),
        .. Intel(),
        .. Sticks(1, 3),
        .. Device(Gpu, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu,
            (SensorKind.Power, ["GPU Package"]), (SensorKind.Clock, ["GPU Core", "GPU Memory"]), (SensorKind.Temperature, ["GPU Core", "GPU Hot Spot"]),
            (SensorKind.Load, ["GPU Core", "GPU Memory Controller", "GPU Video Engine", "GPU Memory", "GPU Power", "GPU Board Power", "D3D 3D"]),
            (SensorKind.Fan, ["GPU Fan 1", "GPU Fan 2"]), (SensorKind.Control, ["GPU Fan 1", "GPU Fan 2"]), (SensorKind.SmallData, ["GPU Memory Free", "GPU Memory Used", "GPU Memory Total"])),
        .. Device(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler,
            (SensorKind.Temperature, ["Coolant"]), (SensorKind.Fan, ["Lian Li GA II LCD Pump RPM", "Lian Li GA II LCD Fan RPM"]), (SensorKind.Control, ["Lian Li GA II LCD Pump RPM"])),
        .. Drive(0),
        .. Device("lhm:/nic/1", "Realtek Gaming 2.5GbE Family Controller", HardwareKind.Network,
            (SensorKind.Data, ["Data Uploaded", "Data Downloaded"]), (SensorKind.Throughput, ["Upload Speed", "Download Speed"]), (SensorKind.Load, ["Network Utilization"])),
        .. Device("lhm:/nic/2", "vEthernet (WSL)", HardwareKind.Network, (SensorKind.Throughput, ["Upload Speed", "Download Speed"])),
    ];

    private static List<CardSensor> Ryzen(int cores, int chiplets, bool driver = true) => Device(Amd, "AMD Ryzen 9 7950X", HardwareKind.Cpu,
        [
            (SensorKind.Load, ["CPU Total", "CPU Core Max", .. Many(cores * 2, n => $"CPU Core #{(n + 1) / 2} Thread #{((n + 1) % 2) + 1}")]),
            .. driver ? new (SensorKind, string[])[]
            {
                (SensorKind.Temperature, ["Core (Tctl/Tdie)", "Package", "IOD Hotspot", "L3 (CCD1)", .. Many(chiplets, n => $"CCD{n} (Tdie)"), "CCDs Max (Tdie)", "CCDs Average (Tdie)"]),
                (SensorKind.Clock, ["Bus Speed", "Cores (Average)", "Cores (Average Effective)", .. Many(cores, n => $"Core #{n}"), .. Many(cores, n => $"Core #{n} (Effective)")]),
                (SensorKind.Power, ["Package", .. Many(cores, n => $"Core #{n} (SMU)")]),
                (SensorKind.Voltage, ["VDDCR", .. Many(cores, n => $"Core #{n} VID")]),
                (SensorKind.Factor, Many(cores, n => $"Core #{n}")),
            } : [],
        ]);

    private static TileSpec Spec() => new() { Type = WidgetType.Devices };

    private static DeviceCard Card(IEnumerable<CardSensor> pc, string key, TileSpec? spec = null) => DeviceCards.Build([.. pc], spec ?? Spec()).Single(c => c.Key == key);

    private static string[] LabelsOf(DeviceCard card, int group = 0) => [.. card.Groups[group].SensorIds.Select(id => card.Labels[id])];

    // ── The owner's PC. ──

    [Fact]
    public void TheOwnersPc_HasACardPerDevice()
    {
        var cards = DeviceCards.Build(Owner(), Spec());
        Assert.Equal(
        [
            ("Core i9-14900K", "Processor"), ("RTX 3060 Ti", "Graphics card"), ("PRO Z790-A WIFI (MS-7E07)", "Motherboard"), ("Lian Li GA II LCD", "Liquid cooler"),
            ("Memory", "2 sticks"), ("Samsung SSD 980 1TB", "Drive"), ("Realtek Gaming 2.5GbE Family Controller", "Network"),
        ], cards.Select(c => (c.Title, c.KindText)));
        Assert.Equal([Cpu, Gpu, DeviceCards.BoardKey, Cooler, DeviceCards.MemoryKey, "lhm:/nvme/0", "lhm:/nic/1"], cards.Select(c => c.Key));
        Assert.InRange(cards.Sum(c => c.Groups.Sum(g => g.SensorIds.Count)), 55, 85); // what the drawing is made for
    }

    [Fact]
    public void All24Cores_AreEntriesOfTheirOwn()
    {
        var card = Card(Owner(), Cpu);
        Assert.Equal([(null, CardGroupStyle.Readings), ("Cores", CardGroupStyle.Cores)], card.Groups.Select(g => (g.Heading, g.Style)));
        Assert.Equal(["Temperature", "Load", "Power", "Hottest core"], LabelsOf(card)); // the board measures the Vcore
        Assert.Equal([.. Many(8, n => $"P-core {n}"), .. Many(16, n => $"E-core {n}")], LabelsOf(card, 1));
        Assert.All(card.Groups[1].SensorIds, id => Assert.StartsWith($"{Cpu}/Temperature/", id, StringComparison.Ordinal));
    }

    [Fact]
    public void TheOwnersOtherCards()
    {
        var pc = Owner();
        Assert.Equal(["Temperature", "Hot spot", "Load", "Memory used", "Power", "Core clock", "Fan 1", "Fan 2"], LabelsOf(Card(pc, Gpu)));
        Assert.Contains($"{Gpu}/Load/GPU Memory", Card(pc, Gpu).StandardSensorIds); // in percent
        Assert.Equal(["Coolant", "Cooler pump", "Fan"], LabelsOf(Card(pc, Cooler)));
        Assert.Equal(["Used", "DIMM 2", "DIMM 4"], LabelsOf(Card(pc, DeviceCards.MemoryKey)));
        Assert.Equal(4, Card(pc, DeviceCards.MemoryKey).HiddenCount); // used and free in GB, and each stick's size
        Assert.Equal(["Temperature", "Used space", "Read", "Write"], LabelsOf(Card(pc, "lhm:/nvme/0")));
        Assert.Equal(["Download", "Upload"], LabelsOf(Card(pc, "lhm:/nic/1")));
    }

    /// <summary>A cooler's fan output that nothing hangs on. A pump that stands stays in sight.</summary>
    [Fact]
    public void OnACooler_AFanThatNeverTurned_IsOnlyOffered()
    {
        var pc = Owner().Select(s => s.HardwareId == Cooler && s.Kind == SensorKind.Fan ? s with { HasTurned = false } : s);
        var card = Card(pc, Cooler);
        var shown = card.Groups.SelectMany(g => g.SensorIds).ToList();
        Assert.DoesNotContain(shown, id => id.EndsWith("Fan RPM", StringComparison.Ordinal));
        Assert.Contains(shown, id => id.EndsWith("Pump RPM", StringComparison.Ordinal));
        Assert.Contains(card.AllSensorIds, id => id.EndsWith("Fan RPM", StringComparison.Ordinal));
    }

    [Fact]
    public void TheBoard_HasThreeGroups_WithoutTheEmptyHeader()
    {
        var card = Card(Owner(), DeviceCards.BoardKey);
        Assert.Equal(["System", "Voltages", "Fans and pump"], card.Groups.Select(g => g.Heading));
        Assert.Equal(["CPU", "System", "VRM MOS", "PCH", "CPU Socket", "M2 #1"], LabelsOf(card));
        Assert.Contains(card.AllSensorIds, id => id.EndsWith("PCIe x1", StringComparison.Ordinal)); // colder than the room: only offered
        Assert.Equal(["+12V", "+5V", "+3.3V", "AVCC3", "AVSB", "Vcore", "CMOS Battery"], LabelsOf(card, 1).Where(l => l != "VSB"));
        Assert.Equal(["Board pump", "CPU Fan", "System Fan #1", "System Fan #2", "System Fan #3", "System Fan #5", "System Fan #6"], LabelsOf(card, 2));
        Assert.Equal(1 + 1 + 8, card.HiddenCount); // a temperature, "Vcore SoC" and the duties; nothing is on System Fan #4
        Assert.Contains($"{Chip}/Fan/System Fan #4", card.AllSensorIds);
    }

    [Fact]
    public void WithoutItsDriver_TheIntelCoresAreLoads_AndNothingGuessesTheirKind()
    {
        var pc = Device(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, (SensorKind.Load, IntelLoads()));
        var card = Assert.Single(DeviceCards.Build(pc, Spec()));
        Assert.Equal(["Load"], LabelsOf(card));
        Assert.Equal(Many(24, n => $"Core {n}"), LabelsOf(card, 1));
        Assert.Equal(1 + 8, card.HiddenCount); // the busiest thread, and the second threads

        // Listed, but without a reading: the same.
        var silent = Intel().Select(s => s.Kind == SensorKind.Load ? s : s with { HasDelivered = false });
        Assert.Equal(card.Groups.SelectMany(g => g.SensorIds), Card(silent, Cpu).Groups.SelectMany(g => g.SensorIds));
    }

    /// <summary>One version numbers the E-cores on from the P-cores.</summary>
    [Fact]
    public void ECoresNumberedFromNine_KeepTheirNumbers()
    {
        var pc = Device(Cpu, "Intel", HardwareKind.Cpu, (SensorKind.Temperature, ["P-Core #1", "P-Core #2", "E-Core #3", "E-Core #4"]), (SensorKind.Load, Many(4, n => $"CPU Core #{n}")));
        Assert.Equal(["P-core 1", "P-core 2", "E-core 3", "E-core 4"], LabelsOf(Card(pc, Cpu)));
        Assert.Equal("E-core 4 load", Card(pc, Cpu).Labels[$"{Cpu}/Load/CPU Core #4"]);
    }

    // ── AMD. ──

    [Fact]
    public void ARyzen_HasALoadPerCore_AsItHasNoTemperaturePerCore()
    {
        var card = Card(Ryzen(16, 2), Amd);
        Assert.Equal(["Temperature", "Load", "Power", "CCD 1", "CCD 2", "Average clock", "Core voltage"], LabelsOf(card)); // no board here
        Assert.Contains($"{Amd}/Temperature/Core (Tctl/Tdie)", card.StandardSensorIds);
        Assert.Equal(Many(16, n => $"Core {n}"), LabelsOf(card, 1));
        Assert.All(card.Groups[1].SensorIds, id => Assert.EndsWith(" Thread #1", id, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, new string[0])]
    [InlineData(4, new[] { "CCD 1", "CCD 2", "CCD 3", "CCD 4" })]
    [InlineData(12, new[] { "Hottest CCD" })]
    public void Chiplets_AreShownWhereTheyTellSomething(int chiplets, string[] expected) =>
        Assert.Equal(expected, LabelsOf(Card(Ryzen(8, chiplets), Amd)).Where(l => l.Contains("CCD", StringComparison.Ordinal)));

    [Fact]
    public void WithoutThreads_ACoreHasItsLoad_AndWithoutLoadsItsClock()
    {
        var off = Device(Amd, "AMD Ryzen 5 5600X", HardwareKind.Cpu, (SensorKind.Load, ["CPU Total", .. Many(6, n => $"CPU Core #{n}")]), (SensorKind.Clock, Many(6, n => $"Core #{n}")));
        Assert.All(Card(off, Amd).Groups[1].SensorIds, id => Assert.Contains("/Load/", id, StringComparison.Ordinal));
        var clocks = off.Where(s => s.Kind == SensorKind.Clock);
        Assert.Equal(6, Assert.Single(Card(clocks, Amd).Groups).SensorIds.Count);
    }

    /// <summary>They are all there; the group only starts closed.</summary>
    [Theory]
    [InlineData(32, false)]
    [InlineData(33, true)]
    [InlineData(96, true)]
    public void VeryManyCores_StartFolded(int cores, bool folded)
    {
        var card = Card(Ryzen(cores, 12), Amd);
        Assert.Equal((cores, folded), (card.Groups[1].SensorIds.Count, card.Groups[1].StartsFolded));
        Assert.False(card.Groups[0].StartsFolded);
    }

    [Fact]
    public void AnAmdLaptop_HasNoBoardCard()
    {
        List<CardSensor> pc =
        [
            .. Device("lhm:/motherboard", "ASUS ProArt P16 H7606WP", HardwareKind.Motherboard),
            .. Ryzen(12, 0),
            .. Sticks(),
            .. Device("bat", "ASUS Battery", HardwareKind.Battery, (SensorKind.Voltage, ["Voltage"]), (SensorKind.Power, ["Discharge Rate"]), (SensorKind.Level, ["Charge Level", "Degradation Level"]),
                (SensorKind.TimeSpan, ["Remaining Time (Estimated)"]), (SensorKind.Energy, ["Designed Capacity"])),
            .. Device("lhm:/gpu-amd/0", "AMD Radeon(TM) 890M Graphics", HardwareKind.Gpu, (SensorKind.Power, ["GPU Core", "GPU SoC"]), (SensorKind.Temperature, ["GPU Core", "GPU VR SoC"]),
                (SensorKind.Load, ["GPU Core", "GPU Memory Activity"]), (SensorKind.SmallData, ["GPU Memory Used", "D3D Dedicated Memory Used"])),
        ];
        var cards = DeviceCards.Build(pc, Spec());
        Assert.Equal(["Processor", "Integrated graphics", "", "Battery"], cards.Select(c => c.KindText));
        Assert.Equal(["Temperature", "Load", "Memory used", "Core power"], LabelsOf(cards[1]));
        Assert.Contains("lhm:/gpu-amd/0/SmallData/GPU Memory Used", cards[1].StandardSensorIds);
        Assert.Equal(["Charge", "Discharge Rate", "Time left", "Wear"], LabelsOf(cards[3]));
    }

    /// <summary>On AMD's cards the load "GPU Memory" is how busy the memory is. Its older name is still in saved catalogs.</summary>
    [Fact]
    public void ARadeonsMemory_IsHowMuchIsUsed()
    {
        var pc = Device("lhm:/gpu-amd/0", "AMD Radeon RX 7900 XTX", HardwareKind.Gpu, (SensorKind.Load, ["GPU Core", "GPU Memory", "D3D 3D"]), (SensorKind.SmallData, ["GPU Memory Used"]),
            (SensorKind.Temperature, ["GPU Core", "GPU Memory", "GPU Hot Spot"]));
        var card = Card(pc, "lhm:/gpu-amd/0");
        Assert.Equal(["Temperature", "Hot spot", "Memory chips", "Load", "Memory used"], LabelsOf(card));
        Assert.Contains("lhm:/gpu-amd/0/SmallData/GPU Memory Used", card.StandardSensorIds);
        Assert.Equal(("Memory activity", "D3D 3D"), (card.Labels["lhm:/gpu-amd/0/Load/GPU Memory"], card.Labels["lhm:/gpu-amd/0/Load/D3D 3D"]));
    }

    /// <summary>Gigabyte's X670E: two chips, and nobody named their inputs.</summary>
    [Fact]
    public void ABoardWithTwoChips_IsOneCard()
    {
        List<CardSensor> Ite(string id, string name) => Device(id, name, HardwareKind.SuperIo, (SensorKind.Voltage, ["Voltage #1", "CMOS Battery"]),
            (SensorKind.Temperature, Many(5, n => $"Temperature #{n}")), (SensorKind.Fan, Many(3, n => $"Fan #{n}")));
        List<CardSensor> pc = [.. Ite("a", "ITE IT8689E"), .. Ite("b", "ITE IT87952E")];
        var card = Assert.Single(DeviceCards.Build(pc, Spec()));
        Assert.Equal(("Motherboard", ""), (card.Title, card.KindText)); // no name known
        Assert.Equal([6, 1, 6], card.Groups.Select(g => g.SensorIds.Count));
        Assert.Equal("Fans", card.Groups[2].Heading);
        Assert.Equal(["Fan #1", "Fan #2", "Fan #3", "Fan #1 (ITE IT87952E)", "Fan #2 (ITE IT87952E)", "Fan #3 (ITE IT87952E)"], LabelsOf(card, 2));

        pc[2] = pc[2] with { Name = "Radiator" }; // named by the user
        Assert.Equal(["Radiator"], LabelsOf(Assert.Single(DeviceCards.Build(pc, Spec()))));
    }

    [Fact]
    public void AnEmbeddedController_AddsOnlyWhatTheChipHasNot()
    {
        List<CardSensor> pc =
        [
            .. Device("sio", "Nuvoton", HardwareKind.SuperIo, (SensorKind.Temperature, ["CPU"]), (SensorKind.Fan, ["CPU Fan"])),
            .. Device("ec", "ASUS EC", HardwareKind.EmbeddedController, (SensorKind.Temperature, ["CPU", "Chipset", "Water In"]), (SensorKind.Fan, ["CPU Fan"]))
                .Select(s => s.OriginalName == "Water In" ? s with { HasDelivered = false } : s),
        ];
        var card = Card(pc, DeviceCards.BoardKey);
        Assert.Equal(["sio/Temperature/CPU", "ec/Temperature/Chipset"], card.Groups[0].SensorIds);
        Assert.Equal(["sio/Fan/CPU Fan"], card.Groups[1].SensorIds);
        Assert.DoesNotContain("ec/Temperature/Water In", card.AllSensorIds);
        Assert.Equal((0, 5), (card.HiddenCount, card.AllSensorIds.Count)); // the same reading isn't counted twice, but can be chosen
        Assert.Equal("CPU Fan (ASUS EC)", card.Labels["ec/Fan/CPU Fan"]);
        var spec = Spec();
        spec.Rows = ["ec/Fan/CPU Fan"];
        Assert.Equal(["sio/Fan/CPU Fan", "ec/Fan/CPU Fan"], Card(pc, DeviceCards.BoardKey, spec).Groups[1].SensorIds);

        // The chip's input reads nothing and the controller sees a fan turning.
        var still = pc.Select(s => s.Id == "sio/Fan/CPU Fan" ? s with { HasTurned = false } : s);
        Assert.Equal(["ec/Fan/CPU Fan"], Card(still, DeviceCards.BoardKey).Groups[1].SensorIds);

        // Hidden by the user on the chip: the controller's doesn't come in its place.
        pc[0] = pc[0] with { IsHidden = true };
        Assert.Equal(["ec/Temperature/Chipset"], Card(pc, DeviceCards.BoardKey).Groups[0].SensorIds);
    }

    // ── What isn't there. ──

    [Fact]
    public void WithoutSensorsOrReadings_ThereAreNoCards()
    {
        Assert.Empty(DeviceCards.Build([], Spec()));
        Assert.Empty(DeviceCards.Build([.. Owner().Select(s => s with { HasDelivered = false })], Spec()));
        Assert.Empty(DeviceCards.Build([.. Owner().Select(s => s with { IsHidden = true })], Spec()));
    }

    [Fact]
    public void AReadingHiddenEverywhere_IsNotOfferedEither_AndACoreGetsNoOtherInItsPlace()
    {
        var hidden = $"{Cpu}/Temperature/P-Core #3";
        List<CardSensor> pc = [.. Owner().Select(s => s.Id == hidden ? s with { IsHidden = true } : s)];
        var spec = Spec();
        spec.Rows = [hidden];
        var card = Card(pc, Cpu, spec);
        Assert.Equal(23, card.Groups[1].SensorIds.Count);
        Assert.DoesNotContain("P-core 3", LabelsOf(card, 1));
        Assert.DoesNotContain(hidden, card.AllSensorIds);
    }

    [Fact]
    public void AdvancedReadings_AreOffered_ButNeitherShownNorCounted()
    {
        var card = Card(Owner(), Cpu);
        var advanced = card.AllSensorIds.Where(id => id.EndsWith("TjMax", StringComparison.Ordinal)).ToList();
        Assert.Equal(24, advanced.Count);
        var shown = card.Groups.SelectMany(g => g.SensorIds).ToList();
        Assert.Empty(shown.Intersect(advanced));
        Assert.Equal(card.AllSensorIds.Count - 24 - shown.Count, card.HiddenCount);
    }

    [Fact]
    public void AVirtualMachinesMemoryAndAdapters_AreLeftOut()
    {
        var cards = DeviceCards.Build(Owner(), Spec());
        Assert.DoesNotContain(cards.SelectMany(c => c.AllSensorIds), id => id.StartsWith("lhm:/vram", StringComparison.Ordinal) || id.StartsWith("lhm:/nic/2", StringComparison.Ordinal));
    }

    [Fact]
    public void ACardWithoutTheLimit_IsCut_AndFansBeforeTheirDuty()
    {
        var psu = Device("psu", "Corsair HX1000i", HardwareKind.Psu, (SensorKind.Voltage, Many(9, n => $"Rail {n}")), (SensorKind.Current, Many(9, n => $"Rail {n}")),
            (SensorKind.Power, ["Total watts"]), (SensorKind.TimeSpan, ["Uptime"]), (SensorKind.Fan, ["Case"]), (SensorKind.Control, ["Case"]), (SensorKind.Temperature, ["VRM"]));
        var card = Card(psu, "psu");
        Assert.Equal(["VRM", "Case", "Total watts", "Rail 1"], LabelsOf(card).Take(4));
        Assert.Equal(12, card.StandardSensorIds.Count);
        Assert.Equal("Power supply", card.KindText);
    }

    [Fact]
    public void CalculatedSensors_ComeLast()
    {
        List<CardSensor> pc = [new("calc/1", "calc", "Calculated", HardwareKind.Other, SensorKind.TemperatureDifference, "Coolant over room", "Coolant over room"), .. Drive(0)];
        Assert.Equal(["lhm:/nvme/0", "calc"], DeviceCards.Build(pc, Spec()).Select(c => c.Key));
    }

    // ── What the user chose. ──

    [Fact]
    public void ChoosingReadings_SavesOnlyTheDifference()
    {
        var pc = Owner();
        var spec = Spec();
        var card = Card(pc, Cpu);
        DeviceCards.Choose(spec, card, card.StandardSensorIds);
        Assert.Equal((null, null), (spec.Rows, spec.HiddenRows));

        var (off, on) = ($"{Cpu}/Temperature/E-Core #16", $"{Cpu}/Clock/P-Core #1");
        spec.Rows = ["gone/1"];
        spec.HiddenRows = [Gpu];
        DeviceCards.Choose(spec, card, [.. card.StandardSensorIds.Where(id => id != off), on]);
        Assert.Equal(["gone/1", on], spec.Rows);
        Assert.Equal([Gpu, off], spec.HiddenRows);

        var changed = Card(pc, Cpu, spec);
        Assert.Equal(card.HiddenCount, changed.HiddenCount); // one off, one on
        Assert.Equal(["Cores", "Core clocks"], changed.Groups.Skip(1).Select(g => g.Heading));
        Assert.Equal((23, "P-core 1 clock"), (changed.Groups[1].SensorIds.Count, LabelsOf(changed, 2).Single()));
        Assert.Equal(card.StandardSensorIds, changed.StandardSensorIds);

        // What was shown before can be more than is on the card now: a reading that dropped out meanwhile.
        var other = Spec();
        DeviceCards.Choose(other, card with { Groups = [] }, [], [off]);
        Assert.Equal([off], other.HiddenRows!);

        DeviceCards.Choose(spec, changed, []);
        var empty = Card(pc, Cpu, spec);
        Assert.Empty(empty.Groups); // still there, for choosing again
        Assert.Equal(empty.AllSensorIds.Count - 24, empty.HiddenCount);
        DeviceCards.Choose(spec, empty, empty.StandardSensorIds);
        Assert.Equal(["gone/1"], spec.Rows);
        Assert.Equal([Gpu], spec.HiddenRows);
    }

    /// <summary>The first temperature is there and the others are late: every core still has its own entry, under its own name.</summary>
    [Fact]
    public void WhileTemperaturesAreLate_NoCoreIsMissing()
    {
        var pc = Intel().Select(s => s.Kind is SensorKind.Temperature or SensorKind.Clock && s.OriginalName != "P-Core #1" ? s with { HasDelivered = false } : s).ToList();
        var card = Card(pc, Cpu);
        Assert.Equal([.. Many(8, n => $"P-core {n}"), .. Many(16, n => $"E-core {n}")], LabelsOf(card, 1));
        Assert.EndsWith("Temperature/P-Core #1", card.Groups[1].SensorIds[0], StringComparison.Ordinal);
        Assert.EndsWith("Load/CPU Core #9", card.Groups[1].SensorIds[8], StringComparison.Ordinal);
    }

    /// <summary>A few clocks with names of their own that never sent anything, beside loads that did: the loads are shown.</summary>
    [Fact]
    public void WhereTheNamedCoresAreSilent_TheLoadsAreShown()
    {
        var pc = Device(Cpu, "Intel Core Ultra", HardwareKind.Cpu, (SensorKind.Clock, ["P-Core #1", "P-Core #2", "E-Core #1"]), (SensorKind.Load, ["CPU Core #1", "CPU Core #2"]));
        Assert.Equal(["Core 1", "Core 2"], LabelsOf(Card(pc.Select(s => s.Kind == SensorKind.Clock ? s with { HasDelivered = false } : s), Cpu)));
        Assert.Equal(["P-core 1", "P-core 2", "E-core 1"], LabelsOf(Card(pc, Cpu)));
    }

    /// <summary>One core hidden everywhere: the loads of the others keep their names.</summary>
    [Fact]
    public void AHiddenCore_DoesNotRenameTheOthers()
    {
        var pc = Intel().Select(s => s.OriginalName.StartsWith("P-Core #1", StringComparison.Ordinal) ? s with { IsHidden = true } : s).ToList();
        var card = Card(pc, Cpu);
        Assert.Equal("P-core 2 load", card.Labels[$"{Cpu}/Load/CPU Core #2 Thread #1"]);
        Assert.Equal("E-core 16 load", card.Labels[$"{Cpu}/Load/CPU Core #24"]);
        Assert.Equal(23, card.Groups[1].SensorIds.Count);
    }

    /// <summary>The processor names only some of its cores by their kind: the loads, which count them all, are the entries.</summary>
    [Fact]
    public void WhereTheTwoCountsDisagree_TheWholeOneCounts()
    {
        var pc = Intel().Where(s => s.OriginalName != "P-Core #3").ToList();
        Assert.Equal(Many(24, n => $"Core {n}"), LabelsOf(Card(pc, Cpu), 1));
        pc = [.. Intel().Where(s => s.Kind != SensorKind.Load || s.OriginalName == "CPU Core #1 Thread #1")];
        Assert.Equal(24, Card(pc, Cpu).Groups[1].SensorIds.Count);
    }

    /// <summary>A fan is hidden, then it stands still after a restart: another choice on the card doesn't bring it back when it turns.</summary>
    [Fact]
    public void AnEarlierChoice_SurvivesOneForAnotherReading()
    {
        var fan = $"{Chip}/Fan/System Fan #1";
        var spec = Spec();
        spec.HiddenRows = [fan];
        var still = Owner().Select(s => s.Id == fan ? s with { HasTurned = false } : s).ToList();
        var card = Card(still, DeviceCards.BoardKey, spec);
        var shown = card.Groups.SelectMany(g => g.SensorIds).ToList();
        DeviceCards.Choose(spec, card, shown.Skip(1));
        Assert.Equal([fan, shown[0]], spec.HiddenRows);
        Assert.DoesNotContain(fan, Card(Owner(), DeviceCards.BoardKey, spec).Groups.SelectMany(g => g.SensorIds));
    }

    /// <summary>The thirteenth reading was switched on by hand. While another one is late it is among the first twelve; it must not lose its place.</summary>
    [Fact]
    public void AReadingSwitchedOnByHand_StaysOn()
    {
        var pc = Device("x", "Box", HardwareKind.Other, (SensorKind.Level, Many(13, n => $"L{n}")));
        var spec = Spec();
        spec.Rows = ["x/Level/L13"];
        var card = Card(pc.Select(s => s.OriginalName == "L1" ? s with { HasDelivered = false } : s), "x", spec);
        Assert.Contains("x/Level/L13", card.StandardSensorIds);
        DeviceCards.Choose(spec, card, card.StandardSensorIds.Where(id => id != "x/Level/L5"));
        Assert.Contains("x/Level/L13", Card(pc, "x", spec).Groups[0].SensorIds);
        Assert.DoesNotContain("x/Level/L5", Card(pc, "x", spec).Groups[0].SensorIds);
    }

    [Fact]
    public void AnAdvancedReading_NeverTakesThePlaceOfAnOrdinaryOne()
    {
        List<CardSensor> Doubled(HardwareKind kind, params (SensorKind, string[])[] readings) =>
            [.. Device("d", "Device", kind, readings).SelectMany(s => new[] { s with { Id = s.Id + "!", IsAdvanced = true }, s })];
        foreach (var pc in new[]
        {
            Doubled(HardwareKind.Battery, (SensorKind.Power, ["Discharge Rate"]), (SensorKind.Level, ["Charge Level"]), (SensorKind.TimeSpan, ["Remaining"])),
            Doubled(HardwareKind.Storage, (SensorKind.Load, ["Used Space"]), (SensorKind.Throughput, ["Read Rate", "Write Rate"])),
            Doubled(HardwareKind.Gpu, (SensorKind.Control, ["GPU Fan"])),
            Doubled(HardwareKind.Memory, (SensorKind.Load, ["Memory"])),
        })
        {
            var card = Assert.Single(DeviceCards.Build(pc, Spec()));
            Assert.NotEmpty(card.StandardSensorIds);
            Assert.All(card.StandardSensorIds, id => Assert.False(id.EndsWith('!')));
        }
    }

    [Fact]
    public void WithThePumpHidden_TheHeadingSaysFans()
    {
        var spec = Spec();
        Assert.Equal("Fans and pump", Card(Owner(), DeviceCards.BoardKey, spec).Groups[2].Heading);
        spec.HiddenRows = [$"{Chip}/Fan/Pump Fan"];
        Assert.Equal("Fans", Card(Owner(), DeviceCards.BoardKey, spec).Groups[2].Heading);
    }

    [Fact]
    public void AFurtherThreadsLoad_StandsBesideItsCore()
    {
        var spec = Spec();
        spec.Rows = [$"{Amd}/Load/CPU Core #1 Thread #2"];
        Assert.Equal(["Core 1", "Core 1, thread 2 load", "Core 2"], LabelsOf(Card(Ryzen(8, 1), Amd, spec), 1).Take(3));
    }

    [Fact]
    public void AnAdvancedOrSilentReadingThatWasChosen_IsShown()
    {
        List<CardSensor> pc = [.. Drive(0).Select(s => s.OriginalName == "Free Space" ? s with { HasDelivered = false } : s with { IsAdvanced = s.OriginalName == "Total Space" })];
        var spec = Spec();
        spec.Rows = ["lhm:/nvme/0/Data/Free Space", "lhm:/nvme/0/Data/Total Space"];
        Assert.Equal(["Temperature", "Used space", "Read", "Write", "Free Space", "Total Space"], LabelsOf(Card(pc, "lhm:/nvme/0", spec)));
    }

    [Fact]
    public void DevicesSwitchedOff_AreListedApart()
    {
        var spec = Spec();
        spec.HiddenRows = [Gpu, DeviceCards.MemoryKey, "gone"];
        Assert.Equal([Cpu, DeviceCards.BoardKey, Cooler, "lhm:/nvme/0", "lhm:/nic/1"], DeviceCards.Build(Owner(), spec).Select(c => c.Key));
        Assert.Equal(["RTX 3060 Ti", "Memory"], DeviceCards.Hidden(Owner(), spec).Select(c => c.Title));
    }

    [Fact]
    public void OwnOrderAndHeadings()
    {
        var spec = Spec();
        spec.RowOrder = ["gone", DeviceCards.MemoryKey, Gpu];
        spec.Labels = new() { [Gpu] = " My card ", [Cpu] = " " };
        var cards = DeviceCards.Build(Owner(), spec);
        Assert.Equal(["Memory", "Samsung SSD 980 1TB", "Realtek Gaming 2.5GbE Family Controller", "Core i9-14900K", "My card"], cards.Take(5).Select(c => c.Title)); // the others beside their usual neighbours
    }

    [Fact]
    public void TwoEqualDrives_AreNumbered()
    {
        List<CardSensor> cards = [.. Device("a", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, (SensorKind.Load, ["GPU Core"])), .. Device("b", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, (SensorKind.Load, ["GPU Core"]))];
        Assert.Equal(["RTX 3060 Ti #1", "RTX 3060 Ti #2"], DeviceCards.Build(cards, Spec()).Select(c => c.Title));
        List<CardSensor> pc = [.. Drive(0), .. Drive(1), .. Drive(2, "WD Black")];
        Assert.Equal(["Samsung SSD 980 1TB #1", "Samsung SSD 980 1TB #2", "WD Black"], DeviceCards.Build(pc, Spec()).Select(c => c.Title));
        pc = [.. Drive(10), .. Drive(1), .. Drive(0)]; // listed the other way round
        Assert.Equal([("lhm:/nvme/10", " #3"), ("lhm:/nvme/1", " #2"), ("lhm:/nvme/0", " #1")], DeviceCards.Build(pc, Spec()).Select(c => (c.Key, c.Title[^3..])));
    }

    [Theory]
    [InlineData("P-Core #1", "P-core 1")]
    [InlineData("E-Core #9", "E-core 9")]
    [InlineData("CPU Core #1", "Core 1")]
    [InlineData("Core #16", "Core 16")]
    [InlineData("CPU Core #3 Thread #1", "Core 3")]
    [InlineData("CPU Core #3 Thread #2", "Core 3, thread 2")]
    [InlineData("CPU Core", null)]
    [InlineData("Core Max", null)]
    [InlineData("Core #1 VID", null)]
    [InlineData("P-Core #1 Distance to TjMax", null)]
    [InlineData("Core #999999", null)]
    public void ShortNamesOfCores(string name, string? expected) => Assert.Equal(expected, DeviceCards.ShortCoreName(name));

    /// <summary>Whatever the PC: each reading is on one card once, with a label of its own.</summary>
    [Fact]
    public void EveryReading_IsThereOnce_WithItsOwnLabel()
    {
        List<List<CardSensor>> pcs = [Owner(), Ryzen(16, 2), Ryzen(64, 8), Ryzen(8, 1, driver: false), [.. Owner(), .. Ryzen(8, 1)], [.. Drive(0), .. Drive(0)]];
        foreach (var pc in pcs)
        {
            var spec = Spec();
            spec.Rows = [.. pc.Select(s => s.Id)]; // everything on
            foreach (var cards in new[] { DeviceCards.Build(pc, Spec()), DeviceCards.Build(pc, spec) })
            {
                var ids = cards.SelectMany(c => c.AllSensorIds).ToList();
                Assert.Distinct(ids);
                foreach (var card in cards)
                {
                    var shown = card.Groups.SelectMany(g => g.SensorIds).ToList();
                    Assert.Distinct(shown);
                    Assert.Empty(shown.Except(card.AllSensorIds));
                    Assert.All(card.Groups, g => Assert.NotEmpty(g.SensorIds));
                    Assert.Equal(card.AllSensorIds.Order(), card.Labels.Keys.Order());
                    Assert.Distinct(card.Labels.Values);
                }
            }

            Assert.All(DeviceCards.Build(pc, spec), c => Assert.Equal((0, c.AllSensorIds.Count), (c.HiddenCount, c.Groups.Sum(g => g.SensorIds.Count))));
        }
    }

    // ── The file. ──

    private static DashboardDocument Document()
    {
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, []).Document;
        var tile = doc.Tiles[0];
        tile.HiddenRows = [Gpu];
        tile.Rows = [$"{Cpu}/Clock/P-Core #1"];
        tile.RowOrder = [DeviceCards.MemoryKey, Cpu];
        tile.Labels = new() { [Cpu] = "My processor" };
        tile.KindColours = new() { ["Temperature"] = "#ff0000" };
        tile.OneColour = "#70baff";
        return doc;
    }

    [Fact]
    public void WithoutSensorsYet_TheStarterIsOneTileOverTheWholeWidth_WithNothingSavedOfTheDevices()
    {
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, [], new DashboardScreen()).Document;
        var tile = Assert.Single(doc.Tiles);
        Assert.Equal(("Devices", null), (doc.Name, doc.Screen));
        Assert.Equal((WidgetType.Devices, 0, 0, GridLayout.Columns), (tile.Type, tile.Col, tile.Row, tile.ColSpan));
        var json = DashboardRepository.Serialize(doc);
        Assert.All(new[] { "hiddenRows", "rows\"", "rowOrder", "labels", "kindColours", "oneColour", "deviceKeys", "only", "readingSizes" }, key => Assert.DoesNotContain(key, json, StringComparison.Ordinal));
    }

    [Fact]
    public void ChoicesAreInTheFile_AndInACopy()
    {
        var doc = Document();
        var json = DashboardRepository.Serialize(doc);
        Assert.Equal(json, DashboardRepository.Serialize(DashboardRepository.Deserialize(DashboardRepository.ForFile(doc))!));

        var tile = doc.Tiles[0];
        var copy = tile.Clone();
        Assert.Equal(tile.KindColours, copy.KindColours);
        Assert.Equal(tile.HiddenRows, copy.HiddenRows);
        Assert.Equal("#70baff", copy.OneColour);
        copy.KindColours!["Load"] = "#000000";
        Assert.Single(tile.KindColours!);
    }

    /// <summary>0.2.3 can't read a file with a kind it doesn't know; 0.3.0 leaves such a tile aside in the file.</summary>
    [Fact]
    public void OlderVersions_FindNoTileTheyCantRead()
    {
        using var file = JsonDocument.Parse(DashboardRepository.ForFile(Document()));
        Assert.Equal(0, file.RootElement.GetProperty("tiles").GetArrayLength());
        Assert.Equal("Devices", file.RootElement.GetProperty("unreadTiles")[0].GetProperty("type").GetString());
        Assert.Equal("#ff0000", file.RootElement.GetProperty("unreadTiles")[0].GetProperty("kindColours").GetProperty("Temperature").GetString());
    }

    [Fact]
    public void ADamagedChoice_CostsOnlyItself()
    {
        var doc = DashboardRepository.Deserialize("""
            { "tiles": [ { "type": "Devices", "hiddenRows": [ null, "a" ], "labels": { "a": null }, "kindColours": { "Temperature": null, "Load": "red", "Power": "#123456" }, "oneColour": "" } ] }
            """)!;
        var tile = Assert.Single(doc.Tiles);
        Assert.Equal(["a"], tile.HiddenRows);
        Assert.Equal((ReadingColours.Default(ReadingColour.Temperature), ReadingColours.Default(ReadingColour.Load), "#123456"),
            (ReadingColours.For(tile, SensorKind.Temperature), ReadingColours.For(tile, SensorKind.Load), ReadingColours.For(tile, SensorKind.Power)));
        Assert.NotEmpty(DeviceCards.Build(Owner(), tile));
    }

    [Fact]
    public void AReplacedSensor_KeepsItsChoice()
    {
        var doc = new DashboardDocument { Tiles = [new TileSpec { Type = WidgetType.Devices, Rows = ["a", "b"], HiddenRows = ["c"] }, new TileSpec { Type = WidgetType.Section, Rows = ["a"] }] };
        Assert.True(doc.ReplaceSensor("a", "new"));
        Assert.True(doc.ReplaceSensor("c", "d"));
        Assert.True(doc.ReplaceSensor("b", "new"));
        Assert.False(doc.ReplaceSensor("b", "new"));
        Assert.Equal(["new"], doc.Tiles[0].Rows);
        Assert.Equal(["d"], doc.Tiles[0].HiddenRows);
        Assert.Equal(["a"], doc.Tiles[1].Rows); // a section's rows are options, not sensors
    }
}
