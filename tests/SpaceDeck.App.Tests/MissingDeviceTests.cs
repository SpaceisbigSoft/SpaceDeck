using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>A section set to a graphics card that is gone never shows another card's numbers.</summary>
public sealed class MissingDeviceTests : IDisposable
{
    private const string Card = "NVIDIA GeForce RTX 3060 Ti";
    private const string Other = "NVIDIA GeForce GT 1030";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;

    public MissingDeviceTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
    }

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string Id(int index) => $"lhm:/gpu-nvidia/{index}";

    private void Cards(int version, params string[] names) => _store.ApplyCatalog(new SensorCatalog(version,
        [.. names.Select((n, i) => new HardwareInfo(Id(i), n, HardwareKind.Gpu, null, "lhm"))],
        [.. names.Select((_, i) => new SensorInfo(Id(i) + "/temperature/0", Id(i), "GPU Core", SensorKind.Temperature, "°C", "lhm", null))]));

    private static TileSpec Section(string? hardware) => new() { Type = WidgetType.Section, Section = "gpu", Hardware = hardware, Rows = ["name", "temp"] };

    [Fact]
    public void ACardThatIsGone_IsWaitedForThenNotFound()
    {
        Cards(1, Other, Card);
        Cards(2, Other);
        using var section = new SectionTile(Section(Id(1)), _store);
        Assert.Empty(section.Rows);
        Assert.Null(section.HardwareName);
        Assert.Equal("Waiting for the graphics card", section.EmptyText);

        _store.ShowSettling(false);

        Assert.Equal("Not found: RTX 3060 Ti", section.EmptyText);
        Assert.True(section.State.CanChooseAnother);
    }

    /// <summary>At a start the tiles are there before the sensor list, and are asked once more when it comes, before they are made again.</summary>
    [Fact]
    public void ATileMadeBeforeTheSensorList_CanSayItsState_WhenItComes() => WpfApp.Run(true, () =>
    {
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.BigNumber, Sensors = [Id(1) + "/temperature/0"] }, _store, null!, fillNumbers: true);
        var screen = tile.Screen; // the cooler's picture looks at the state with every change of the store
        Assert.Equal(ReadingStateKind.Waiting, tile.State.Kind);
        Cards(1, Other);
        _store.IsStale = !_store.IsStale;
        Assert.Equal("Waiting for the graphics card", screen.Message);
        _store.ShowSettling(false);
        Assert.Equal(ReadingStateKind.NotFound, tile.State.Kind);
    });

    [Fact]
    public void AnotherCardWithTheSameId_IsNotShown()
    {
        _store.ShowSettling(false);
        Cards(1, Card);
        Cards(2, Other); // swapped: it gets index 0 too
        using var section = new SectionTile(Section(Id(0)), _store);
        Assert.Empty(section.Rows);
        Assert.Equal("RTX 3060 Ti", section.State.Device);

        var chosen = Section(Id(0));
        chosen.HardwareName = Other; // chosen again
        using var again = new SectionTile(chosen, _store);
        Assert.Single(again.Rows);
    }

    [Fact]
    public void AnAutomaticSection_TakesTheCardThereIs()
    {
        Cards(1, Card);
        Cards(2, Other);
        using var section = new SectionTile(Section(null), _store);
        Assert.Single(section.Rows);
        Assert.Equal(Other, section.HardwareName);
    }

    [Fact]
    public void ASilentSensor_SaysSoAfterTheWait()
    {
        Cards(1, Card);
        var sensor = _store.SensorsById[Id(0) + "/temperature/0"];
        Assert.Equal("Waiting for the graphics card", sensor.State.Text);
        _store.ShowSettling(false);
        Assert.Equal("No reading since SpaceDeck started", sensor.State.Text);

        var at = DateTimeOffset.Now;
        sensor.Update(50, 50, 50, at.ToUnixTimeMilliseconds());
        Assert.Same(ReadingState.Live, sensor.State);
        sensor.Update(null, 50, 50, at.ToUnixTimeMilliseconds() + 1000);
        Assert.Same(ReadingState.Live, sensor.State); // one late poll is nothing

        sensor.Blank();
        Assert.StartsWith("No reading since ", sensor.State.Text, StringComparison.Ordinal);
        Assert.Contains(Appearance.Time(at.LocalDateTime), sensor.State.Text, StringComparison.Ordinal);
    }

    private static TileSpec Number(string? hardwareName = null) =>
        new() { Type = WidgetType.BigNumber, Sensors = [Id(0) + "/temperature/0"], HardwareName = hardwareName };

    [Fact]
    public void ATile_DoesNotShowTheNewCardsNumber()
    {
        _store.ShowSettling(false);
        Cards(1, Card);
        Assert.NotNull(TileDevices.SensorFor(Number(), _store));
        Cards(2, Other); // swapped: same sensor ids

        using var tile = new TileViewModel(Number(), _store, null!); // from a file without the name
        Assert.True(tile.IsMissing);
        Assert.Equal("Not found: RTX 3060 Ti", tile.MissingText);
        Assert.True(tile.CanChooseDevice);
        Assert.False(tile.CanReplace);

        var chosen = Number();
        TileDevices.Remember(chosen, _store.Sensors);
        Assert.Equal(Other, chosen.HardwareName);
        Assert.NotNull(TileDevices.SensorFor(chosen, _store));
    }

    /// <summary>Lists, charts, fans and text: each sensor by itself.</summary>
    [Fact]
    public void ATileWithSeveralSensors_DoesNotShowTheNewCardsNumbersEither()
    {
        const string Cpu = "lhm:/intelcpu/0";
        void Catalog(int version, string card) => _store.ApplyCatalog(new SensorCatalog(version,
            [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo(Id(0), card, HardwareKind.Gpu, null, "lhm")],
            [
                new SensorInfo(Cpu + "/temperature/0", Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo(Id(0) + "/temperature/0", Id(0), "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
            ]));

        _store.ShowSettling(false);
        Catalog(1, Card);
        Catalog(2, Other); // swapped: same sensor ids
        TileSpec List(WidgetType type) => new() { Type = type, Sensors = [Id(0) + "/temperature/0", Cpu + "/temperature/0"], Text = "{1:name} {2:name}" };

        foreach (var type in new[] { WidgetType.List, WidgetType.Chart, WidgetType.Rails, WidgetType.Fans, WidgetType.Text })
        {
            using var tile = new TileViewModel(List(type), _store, null!);
            Assert.Equal("CPU Package", Assert.Single(tile.Readings).Name, ignoreCase: true); // "CPU package" in the new look
            Assert.Equal(1, tile.MissingCount);
            var row = Assert.Single(tile.MissingRows);
            Assert.Equal(("GPU Core", "Not found: RTX 3060 Ti"), (row.Name, row.State.TextWithDevice));
            Assert.Equal(["RTX 3060 Ti"], tile.MissingNames);
            Assert.Equal([false, true], tile.Slots().Select(s => s.Sensor is not null));
        }

        using (var text = new TileViewModel(List(WidgetType.Text), _store, null!))
        {
            Assert.Equal("– CPU Package", text.TextValue); // numbered by place; classic words
        }

        // Chosen again: the new card's, although the id is the old one's.
        var chosen = List(WidgetType.List);
        TileDevices.Remember(chosen, [_store.SensorsById[Id(0) + "/temperature/0"]]);
        using var again = new TileViewModel(chosen, _store, null!);
        Assert.Equal(2, again.Readings.Count);
        Assert.Empty(again.MissingRows);
    }

    private void Switch(bool graphics = true, bool drives = true) => _store.CollectorStatus =
        new CollectorStatusMessage(1000, drives, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: graphics);

    private void OnlyABoard(int version) => _store.ApplyCatalog(new SensorCatalog(version, [new HardwareInfo("x", "Board", HardwareKind.SuperIo, null, "lhm")],
        [new SensorInfo("x/fan/1", "x", "Fan #1", SensorKind.Fan, "RPM", "lhm", null)]));

    /// <summary>The user did it: nothing is missing, and there is no other card to choose.</summary>
    [Fact]
    public void ACardThatIsSwitchedOff_IsCalledThat_WithoutAButton()
    {
        Cards(1, Card);
        OnlyABoard(2);
        using var tile = new TileViewModel(Number(), _store, null!);
        using var list = new TileViewModel(new TileSpec { Type = WidgetType.List, Sensors = [Id(0) + "/temperature/0", "x/fan/1"] }, _store, null!);
        using var section = new SectionTile(Section(Id(0)), _store);
        using var automatic = new SectionTile(Section(null), _store);
        var told = new List<string?>();
        tile.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        Switch(graphics: false); // still in the first half minute: not waited for either
        Assert.Contains(nameof(TileViewModel.CanReplace), told);
        AssertOff();

        _store.ShowSettling(false);
        AssertOff();
        _store.CollectorStatus = null; // the connection is down: no other word yet
        AssertOff();

        Switch(); // the collector opens it only now
        Assert.Equal(ReadingStateKind.Waiting, tile.State.Kind);
        Assert.Equal("Waiting for the graphics card", section.EmptyText);
        _store.ShowSettling(false);
        Assert.Equal(("Sensor not found", true, 1), (tile.MissingText, tile.CanReplace, list.GoneCount));
        Assert.Equal("Not found: RTX 3060 Ti", section.EmptyText);

        void AssertOff()
        {
            Assert.Equal(("Switched off: RTX 3060 Ti", false, false, false), (tile.MissingText, tile.CanReplace, tile.CanChooseDevice, tile.AsksForSensor));
            Assert.Equal((0, false, "Switched off"), (list.GoneCount, list.NeedsRepair, Assert.Single(list.MissingRows).State.ShortText));
            Assert.Equal(("Switched off: RTX 3060 Ti", false), (section.EmptyText, section.State.CanChooseAnother));
            Assert.Equal("Switched off", automatic.EmptyText);
        }
    }

    [Fact]
    public void ADrivesSection_SaysThatDrivesAreSwitchedOff()
    {
        OnlyABoard(1);
        _store.ShowSettling(false);
        using var drives = new SectionTile(new TileSpec { Type = WidgetType.Section, Section = "storage" }, _store);
        Assert.StartsWith("Nothing to show", drives.EmptyText, StringComparison.Ordinal);
        Switch(drives: false);
        Assert.Equal("Switched off", drives.EmptyText);
    }

    [Fact]
    public void ReplacingOneSensor_LeavesTheOthersOfThatCardMissing()
    {
        Cards(1, Card);
        Cards(2, Other);
        var spec = new TileSpec { Type = WidgetType.List, Sensors = ["gone", Id(0) + "/temperature/0"] };
        var taker = _store.SensorsById[Id(0) + "/temperature/0"];
        TileDevices.Replace(spec, "gone", taker); // now once in the list, and the new card's
        Assert.Equal([taker.Id], spec.Sensors);
        Assert.Same(taker, TileDevices.SensorFor(spec, taker.Id, _store));

        var other = new TileSpec { Type = WidgetType.List, Sensors = [Id(0) + "/temperature/0"] };
        TileDevices.Remember(other, []);
        Assert.Null(TileDevices.SensorFor(other, Id(0) + "/temperature/0", _store));
    }

    [Fact]
    public void TheClassicLook_KeepsItsWordsForASensorThatIsGone()
    {
        Cards(1, Card);
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo("x", "Board", HardwareKind.SuperIo, null, "lhm")],
            [new SensorInfo("x/fan/1", "x", "Fan #1", SensorKind.Fan, "RPM", "lhm", null)]));
        using var tile = new TileViewModel(Number(), _store, null!); // also in the first half minute
        Assert.Equal("Sensor not found", tile.MissingText);
        Assert.Equal("Sensor", tile.Title);
        Assert.True(tile.CanReplace);
        Assert.False(tile.CanChooseDevice);
        Assert.Equal(["RTX 3060 Ti"], tile.MissingNames);
    }

    /// <summary>Without the new look's status line the tile itself has the button, also for a card that is gone. As in 0.3.0.</summary>
    [Fact]
    public void TheClassicLook_KeepsItsRepairButtons_ForACardThatIsGone() => WpfApp.Run(false, () =>
    {
        void Catalog(int version, params (string Id, string Name)[] cards) => _store.ApplyCatalog(new SensorCatalog(version,
            [new HardwareInfo("x", "Board", HardwareKind.SuperIo, null, "lhm"), .. cards.Select(c => new HardwareInfo(c.Id, c.Name, HardwareKind.Gpu, null, "lhm"))],
            [
                new SensorInfo("x/fan/1", "x", "Fan #1", SensorKind.Fan, "RPM", "lhm", null),
                .. cards.Select(c => new SensorInfo(c.Id + "/temperature/0", c.Id, "GPU Core", SensorKind.Temperature, "°C", "lhm", null)),
            ]));
        TileSpec List(params string[] sensors) => new() { Type = WidgetType.List, Sensors = [.. sensors] };
        var core = Id(0) + "/temperature/0";

        Catalog(1, (Id(0), Card));
        Catalog(2, (Id(1), Other)); // the card is gone, another one is there
        _store.ShowSettling(false);
        using (var number = new TileViewModel(Number(), _store, null!))
        using (var all = new TileViewModel(List(core), _store, null!))
        using (var some = new TileViewModel(List(core, "x/fan/1"), _store, null!))
        using (var mixed = new TileViewModel(List(core, "x/fan/9"), _store, null!))
        {
            Assert.All([number, all, mixed], t => Assert.Equal(("Sensor not found", true, false, true), (t.MissingText, t.CanReplace, t.CanChooseDevice, t.AsksForSensor)));
            Assert.Equal((true, true, "Choose card…"), (some.NeedsRepair, some.RepairsDevice, some.ChooseText));
            Assert.Equal((1, 2), (some.GoneCount, mixed.GoneCount));
        }

        Catalog(3, (Id(0), Card));
        Catalog(4, (Id(0), Other)); // the other card has its number
        using var taken = new TileViewModel(Number(), _store, null!);
        Assert.Equal(("Not found: RTX 3060 Ti", false, true), (taken.MissingText, taken.CanReplace, taken.CanChooseDevice));
    });

    [Fact]
    public void ForAll_TakesOnlyWhatWasSetToTheSameDevice()
    {
        Cards(1, Card);
        var section = TileDevices.Of(Section(Id(0)), _store)!;
        Assert.True(TileDevices.IsSame(section, TileDevices.Of(Number(), _store))); // "for all" takes both
        Assert.False(TileDevices.IsSame(section, TileDevices.Of(Number(Other), _store)));
        Assert.Null(TileDevices.Of(Section(null), _store));
    }

    [Fact]
    public void ACardFoundAtAnotherIndex_IsFollowed()
    {
        Cards(1, Card, Other);
        Cards(2, Other, Card);
        Assert.Equal(Id(1) + "/temperature/0", TileDevices.SensorFor(Number(), _store)!.Id);
    }

    [Fact]
    public void AFanAtZero_IsStoppedOnlyWithALowDuty()
    {
        SensorItem Item(string name, SensorKind kind) => new(new SensorInfo(name + kind, "board", name, kind, "", "lhm", null), "Board", HardwareKind.SuperIo, new DisplayOptions());
        var duty = Item("System Fan #1", SensorKind.Control);
        var fan = Item("System Fan #1", SensorKind.Fan);
        fan.Duty = duty;
        var pump = Item("Pump Fan", SensorKind.Fan);
        pump.Duty = duty;

        duty.Update(0, 0, 0, 1000);
        fan.Update(0, 0, 0, 1000);
        pump.Update(0, 0, 0, 1000);
        Assert.Equal("0 RPM, stopped", fan.State.Text);
        Assert.Same(ReadingState.Live, pump.State);

        duty.Update(60, 0, 60, 2000);
        fan.Update(0, 0, 0, 2000);
        Assert.Same(ReadingState.Live, fan.State); // stalled or unplugged: SensorAdvisories.IsStalled
    }
}
