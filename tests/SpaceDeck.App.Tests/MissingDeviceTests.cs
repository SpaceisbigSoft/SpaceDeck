using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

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
