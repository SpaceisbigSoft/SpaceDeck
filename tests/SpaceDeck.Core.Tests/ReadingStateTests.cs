using System.Globalization;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

public class ReadingStateTests
{
    private const string Gpu0 = "lhm:/gpu-nvidia/0";
    private const string Gpu1 = "lhm:/gpu-nvidia/1";
    private static readonly DateTime Evening = new(2026, 12, 22, 21, 14, 0);

    private static string Time(DateTime t) => t.ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static ReadingState Sensor(bool hasValue = false, bool settling = false, bool stale = true, DateTime? last = null, DateTime? now = null) =>
        ReadingState.OfSensor(hasValue, settling, stale, last, HardwareKind.Gpu, now ?? Evening.AddMinutes(5), Time);

    [Fact]
    public void ASilentSensor_SaysSinceWhen()
    {
        Assert.Equal("No reading since 9:14 PM", Sensor(last: Evening).Text);
        Assert.Equal("No reading since SpaceDeck started", Sensor(stale: false).Text);

        // Past midnight: the same words as the status line.
        var tomorrow = Evening.AddHours(3);
        Assert.Equal("No reading since " + StatusNames.When(Evening, tomorrow, Time), Sensor(last: Evening, now: tomorrow).Text);
        Assert.Equal("No readings since " + StatusNames.When(Evening, tomorrow, Time), ReadingState.NoReadingsSince(Evening, tomorrow, Time));
        Assert.Contains(DateWords.Short(Evening, CultureInfo.CurrentCulture) + ", 9:14 PM", Sensor(last: Evening, now: tomorrow).Text, StringComparison.Ordinal);
        Assert.Equal("No reading", Sensor(last: Evening).ShortText);
        Assert.Equal(("Since 9:14 PM", "Not found"), (Sensor(last: Evening).SinceText, ReadingState.NotFound("RTX 3060 Ti").SinceText));
    }

    [Fact]
    public void AValueOrAReadingAPollLate_IsLive()
    {
        Assert.Same(ReadingState.Live, Sensor(hasValue: true, settling: true));
        Assert.Same(ReadingState.Live, Sensor(stale: false, last: Evening));
    }

    [Fact]
    public void AfterAStartOrWake_ItWaits()
    {
        Assert.Equal("Waiting for the graphics card", Sensor(settling: true).Text);
        Assert.Equal("Waiting for the graphics card", Sensor(settling: true, last: Evening).Text);
    }

    [Fact]
    public void NotFound_NamesTheDevice()
    {
        var state = ReadingState.NotFound("RTX 3060 Ti");
        Assert.Equal(("Not found", "Not found: RTX 3060 Ti", true), (state.Text, state.TextWithDevice, state.CanChooseAnother));
        Assert.Equal("Not found", ReadingState.NotFound(null).TextWithDevice);
        var off = ReadingState.SwitchedOff("RTX 3060 Ti");
        Assert.Equal(("Switched off", "Switched off: RTX 3060 Ti", false, false), (off.ShortText, off.TextWithDevice, off.CanChooseAnother, off.HasValue));
        Assert.False(Sensor().CanChooseAnother);
    }

    [Fact]
    public void ADevice_IsLiveWhileAnythingReads_ElseKnowsTheLatestTime()
    {
        var never = Sensor(stale: false);
        var early = Sensor(last: Evening.AddHours(-1));
        var late = Sensor(last: Evening);
        Assert.Equal(late, ReadingState.OfDevice([(never, null), (late, Evening), (early, Evening.AddHours(-1))]));
        Assert.Same(ReadingState.Live, ReadingState.OfDevice([(late, Evening), (ReadingState.Live, Evening)]));
        Assert.Same(ReadingState.Live, ReadingState.OfDevice([]));
    }

    [Theory]
    [InlineData("lhm:/gpu-nvidia/0/temperature/0", HardwareKind.Gpu)]
    [InlineData("lhm:/intelcpu/0/load/0", HardwareKind.Cpu)]
    [InlineData("lhm:/nvme/1/temperature/0", HardwareKind.Storage)]
    [InlineData("lianli:/LianLi/0/coolant", HardwareKind.Cooler)]
    [InlineData("something", HardwareKind.Other)]
    public void KindOfId(string id, HardwareKind expected) => Assert.Equal(expected, ReadingState.KindOfId(id));

    [Fact]
    public void DeviceWait_LastsHalfAMinute_AndStartsOverAfterASleep()
    {
        var wait = new DeviceWait();
        Assert.True(wait.Check(0));
        Assert.True(wait.Check(60_000)); // no collector yet

        wait.Begin(61_000);
        Assert.True(wait.Check(62_000));
        for (var t = 63_000; t < 91_000; t += 1000)
        {
            Assert.True(wait.Check(t));
        }

        Assert.False(wait.Check(91_000));
        Assert.True(wait.Check(9_000_000)); // slept
        for (var t = 9_001_000; t < 9_030_000; t += 1000)
        {
            Assert.True(wait.Check(t));
        }

        Assert.False(wait.Check(9_030_000));
    }

    [Fact]
    public void TiedHardware_NeverGivesAnotherCard()
    {
        Assert.Null(TiedHardware.Resolve(Gpu1, "NVIDIA GeForce RTX 3060 Ti", [(Gpu0, "NVIDIA GeForce GT 1030")])); // taken out
        Assert.Null(TiedHardware.Resolve(Gpu0, "NVIDIA GeForce RTX 3060 Ti", [(Gpu0, "NVIDIA GeForce GT 1030")])); // the other one got its id
        Assert.Null(TiedHardware.Resolve(Gpu1, "NVIDIA GeForce RTX 3060 Ti", [(Gpu0, "NVIDIA GeForce RTX 3060 Ti")])); // its twin
    }

    [Fact]
    public void TiedHardware_FollowsACardToTheIdOfOneThatWasTakenOut()
    {
        (string, string)[] present = [(Gpu0, "NVIDIA GeForce RTX 3060 Ti")];
        string? First(string id) => id == Gpu0 ? "NVIDIA GeForce GT 1030" : "NVIDIA GeForce RTX 3060 Ti";
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu1, "NVIDIA GeForce RTX 3060 Ti", present, First));
        Assert.Null(TiedHardware.Resolve(Gpu1, "NVIDIA GeForce RTX 3060 Ti", present, _ => "NVIDIA GeForce RTX 3060 Ti")); // its twin, there all along
        Assert.Null(TiedHardware.Resolve(Gpu1, "NVIDIA GeForce RTX 3060 Ti", present, _ => null)); // can't tell
        Assert.Null(TiedHardware.Resolve(Gpu1, null, present, First));
    }

    /// <summary>A name without a model passes for any card, but not while the card itself is there.</summary>
    [Fact]
    public void TiedHardware_FollowsACardWhoseNumberAChipHasNow()
    {
        const string Card = "AMD Radeon RX 6800";
        const string Chip = "AMD Radeon(TM) Graphics";
        Assert.Equal(Gpu1, TiedHardware.Resolve(Gpu0, Card, [(Gpu0, Chip), (Gpu1, Card)]));
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu1, Chip, [(Gpu0, Chip), (Gpu1, Card)]));
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, Card, [(Gpu0, Chip)]));
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, Card, [(Gpu0, "AMD"), (Gpu1, Card)])); // a twin whose driver isn't ready
    }

    [Theory]
    [InlineData("NVIDIA", true)]
    [InlineData("Intel(R) Corporation", true)]
    [InlineData("", true)]
    [InlineData("AMD Radeon(TM) Graphics", false)]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", false)]
    public void TheMakerAlone_IsNoName(string name, bool isBare) => Assert.Equal(isBare, TiedHardware.IsBareName(name));

    [Fact]
    public void TiedHardware_KeepsTheSameCard()
    {
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, "NVIDIA GeForce RTX 3060 Ti", [(Gpu0, "NVIDIA NVIDIA GeForce RTX 3060 Ti")]));
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, "NVIDIA GeForce RTX 3060 Ti", [(Gpu0, "NVIDIA")])); // driver not ready
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, null, [(Gpu0, "NVIDIA GeForce RTX 4070")])); // an old file, name unknown
        Assert.Equal(Gpu1, TiedHardware.Resolve(Gpu0, "NVIDIA GeForce RTX 3060 Ti", // found in another order
            [(Gpu0, "NVIDIA GeForce GT 1030"), (Gpu1, "NVIDIA GeForce RTX 3060 Ti")]));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "GeForce RTX 3060 Ti")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA(R) GeForce(TM) RTX 3060 Ti  ")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA GeForce RTX 3060Ti")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA GeForce RTX\u00A03060\u00A0Ti")]
    [InlineData("NVIDIA GeForce RTX 3070", "NVIDIA GeForce RTX 3070 Laptop GPU")]
    [InlineData("NVIDIA GeForce RTX 3060", "NVIDIA GeForce RTX 3060 12GB")]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", "GeForce GTX 1660 Super")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA")]
    [InlineData("AMD Radeon RX 7900 XTX", "Radeon(TM) RX 7900 XTX")]
    [InlineData("AMD Radeon RX 7900 XTX", "AMD Radeon RX 7900 Series")]
    [InlineData("AMD Radeon(TM) Graphics", "AMD Radeon 780M Graphics")] // unsure
    [InlineData("Intel(R) UHD Graphics 770", "Intel UHD-Grafik 770")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", "Intel Arc A770")]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)", "Intel Arc 140V")]
    [InlineData("Intel Core i9-14900K", "14th Gen Intel(R) Core(TM) i9-14900K @ 3.20GHz")]
    [InlineData("AMD Ryzen 9 7950X", "AMD Ryzen 9 7950X 16-Core Processor")]
    [InlineData("AMD Ryzen 7 8700G", "AMD Ryzen 7 8700G w/ Radeon 780M Graphics")]
    public void TheSameDevice_NamedDifferently(string a, string b)
    {
        Assert.True(TiedHardware.IsSame(a, b));
        Assert.True(TiedHardware.IsSame(b, a));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3060", "NVIDIA GeForce RTX 3060 Ti")]
    [InlineData("NVIDIA GeForce RTX 4070 Ti", "NVIDIA GeForce RTX 4070 Ti SUPER")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA GeForce RTX 4070")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "NVIDIA GeForce GT 1030")]
    [InlineData("AMD Radeon RX 7900 XT", "AMD Radeon RX 7900 XTX")]
    [InlineData("AMD Radeon RX 6600", "AMD Radeon RX 6600XT")]
    [InlineData("Intel Arc A770 Graphics", "Intel Arc A750 Graphics")]
    [InlineData("Intel UHD Graphics 770", "Intel UHD Graphics 630")]
    [InlineData("Intel Core i9-14900K", "Intel Core i9-14900KF")]
    [InlineData("AMD Ryzen 9 7950X", "AMD Ryzen 9 7950X3D")]
    public void AnotherModel_IsAnotherDevice(string a, string b)
    {
        Assert.False(TiedHardware.IsSame(a, b));
        Assert.False(TiedHardware.IsSame(b, a));
    }

    [Fact]
    public void SensorsJson_FromBefore_KnowsTheCard()
    {
        var old = CustomizationStore.Parse("""{"version":1,"known":{"lhm:/gpu-nvidia/0/temperature/0":{"name":"GPU Core","kind":"Temperature","hardware":"NVIDIA GeForce RTX 3060 Ti"}}}""")!;
        Assert.Empty(old.FirstHardware);
        Assert.Equal("NVIDIA GeForce RTX 3060 Ti", TiedHardware.NameFromSensors(old.Known, Gpu0));
        Assert.Null(TiedHardware.NameFromSensors(old.Known, Gpu1));

        old.FirstHardware[Gpu0] = "NVIDIA GeForce RTX 3060 Ti";
        Assert.Equal("NVIDIA GeForce RTX 3060 Ti", CustomizationStore.Parse(CustomizationStore.Serialize(old))!.FirstHardware[Gpu0]);
    }

    private const string OldCard = "NVIDIA GeForce GTX 1080 Ti";
    private const string NewCard = "NVIDIA GeForce RTX 3060 Ti";
    private const string Shared = Gpu0 + "/temperature/0";
    private const string OnlyOld = Gpu0 + "/temperature/9";

    /// <summary>What 0.2.3 leaves behind after a swap: it renames only the sensors both cards have. The old card's come first.</summary>
    private static SensorCustomizations AfterASwap() => new()
    {
        Known =
        {
            [OnlyOld] = new KnownSensor { Name = "GPU Memory Junction", Hardware = OldCard },
            [Shared] = new KnownSensor { Name = "GPU Core", Hardware = NewCard },
        },
    };

    [Fact]
    public void AnEarlierSwap_LeavesNoNameBehind()
    {
        var data = AfterASwap();
        Assert.Null(TiedHardware.NameFromSensors(data.Known, Gpu0)); // can't tell
        Assert.True(TiedHardware.Remember(data, Gpu0, NewCard, [Shared]));
        Assert.Equal(NewCard, data.FirstHardware[Gpu0]);
        Assert.Equal(Gpu0, TiedHardware.Resolve(Gpu0, data.FirstHardware[Gpu0], [(Gpu0, NewCard)]));
        Assert.False(TiedHardware.Remember(data, Gpu0, NewCard, [Shared])); // nothing to save again

        // Also when a newer driver brings back a sensor only the old card had.
        data = AfterASwap();
        TiedHardware.Remember(data, Gpu0, NewCard, [OnlyOld, Shared]);
        Assert.Equal(NewCard, data.FirstHardware[Gpu0]);
    }

    [Fact]
    public void AWrongName_StoredByAnEarlyBuild_IsHealedOnce()
    {
        var data = AfterASwap();
        data.FirstHardware[Gpu0] = OldCard;
        data = CustomizationStore.Parse(CustomizationStore.Serialize(data))!;
        Assert.True(TiedHardware.Remember(data, Gpu0, NewCard, [Shared]));
        Assert.Equal(NewCard, data.FirstHardware[Gpu0]);

        // From now on a swap is a swap: the tiles stay with the card they were made for.
        data = CustomizationStore.Parse(CustomizationStore.Serialize(data))!;
        Assert.False(TiedHardware.Remember(data, Gpu0, "NVIDIA GeForce RTX 4070", [Shared]));
        Assert.Equal(NewCard, data.FirstHardware[Gpu0]);
    }

    [Fact]
    public void ASwapTogetherWithTheUpdate_IsStillNoticed()
    {
        var data = new SensorCustomizations { Known = { [Shared] = new KnownSensor { Name = "GPU Core", Hardware = OldCard } } };
        Assert.True(TiedHardware.Remember(data, Gpu0, NewCard, [Shared, Gpu0 + "/fan/1"]));
        Assert.Equal(OldCard, data.FirstHardware[Gpu0]);
    }

    [Fact]
    public void ADriverThatIsntReady_StoresNoOldName()
    {
        var data = new SensorCustomizations { Known = { [OnlyOld] = new KnownSensor { Name = "GPU Memory Junction", Hardware = OldCard } } };
        Assert.False(TiedHardware.Remember(data, Gpu0, "NVIDIA", [Shared]));
        Assert.Empty(data.FirstHardware);
        Assert.True(TiedHardware.Remember(data, Gpu0, NewCard, [Shared]));
        Assert.Equal(NewCard, data.FirstHardware[Gpu0]);
    }

    [Theory]
    [InlineData(SensorKind.SmallData, 6963.0, 8188.0, "6.8 of 8 GB")]
    [InlineData(SensorKind.SmallData, 7168.0, 8192.0, "7.0 of 8 GB")]
    [InlineData(SensorKind.Data, 18.24, 47.8, "18.2 of 47.8 GB")]
    [InlineData(SensorKind.SmallData, 100.0, 512.0, "100 of 512 MB")]
    [InlineData(SensorKind.SmallData, 6963.0, null, "6.8 GB")]
    [InlineData(SensorKind.SmallData, null, 8192.0, UnitFormatter.Missing)]
    [InlineData(SensorKind.SmallData, double.NaN, 8192.0, UnitFormatter.Missing)]
    public void Memory(SensorKind kind, double? used, double? total, string expected) =>
        Assert.Equal(expected, ReadingText.Memory(kind, used, total, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(SensorKind.Temperature, 45.6f, "46 °C")]
    [InlineData(SensorKind.Temperature, -0.3f, "0 °C")]
    [InlineData(SensorKind.Load, 93.2f, "93 %")]
    [InlineData(SensorKind.Voltage, 1.234f, "1.234 V")]
    [InlineData(SensorKind.Temperature, null, UnitFormatter.Missing)]
    public void Value_IsWholeForTemperaturesAndPercentages(SensorKind kind, float? value, string expected) =>
        Assert.Equal(expected, ReadingText.Value(kind, value, TemperatureUnit.Celsius, CultureInfo.InvariantCulture));

    [Fact]
    public void StoppedScreen_TellsOnce_AndNeverSendsAnOldFrame()
    {
        var screen = new StoppedScreen();
        Assert.True(screen.ShouldDraw(stopped: false));
        screen.Sent(stopped: false);

        Assert.False(StoppedScreen.MaySend(drawnStopped: false, stopped: true)); // drawn with numbers just before they stopped
        Assert.True(screen.ShouldDraw(stopped: true));
        Assert.True(screen.ShouldDraw(stopped: true)); // not sent yet: try again
        screen.Sent(stopped: true);
        Assert.False(screen.ShouldDraw(stopped: true));

        Assert.True(screen.ShouldDraw(stopped: false));
        screen.Sent(stopped: false);
        Assert.True(screen.ShouldDraw(stopped: true)); // the next stop is told again
    }

    /// <summary>"170 of 172 W" became "174 W" for a second at a short peak.</summary>
    [Theory]
    [InlineData(170, "170 of 172 W")]
    [InlineData(174, "174 of 174 W")]
    [InlineData(8.4f, "8.4 of 172 W")]
    public void Watts_KeepTheirWords_AboveTheHighestHeld(float watts, string expected) =>
        Assert.Equal(expected, ReadingText.Power(watts, 172, CultureInfo.InvariantCulture));
}
