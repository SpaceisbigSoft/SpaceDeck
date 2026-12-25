using System.Text.Json;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.Collector.Tests;

/// <summary>A fan's full speed from FanControl's saved configs.</summary>
public sealed class FanCalibrationsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sd-fc-").FullName;
    private readonly FanControlInstall _install;

    public FanCalibrationsTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Configurations"));
        _install = new FanControlInstall(Path.Combine(_folder, "FanControl.exe"), false, "test");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, string controls)
    {
        var path = Path.Combine(_folder, "Configurations", name + ".json");
        File.WriteAllText(path, $$"""{ "FanControl": { "Controls": [ {{controls}} ] } }""");
        return path;
    }

    private static string Fan(string id, string points) => $$"""{ "PairedFanSensor": { "Identifier": "{{id}}" }, "Calibration": [ {{points}} ] }""";

    [Fact]
    public void FullSpeed_IsTheOneAtTheHighestPercent_NotAWrongReadingBelow()
    {
        var path = Save("Quiet", Fan("/fan/1", "[0, 0, 0], [30, 9000, 1], [50, 900, 1], [100, 1800, 1]"));
        Assert.Equal(new FanCalibration("/fan/1", 1800, 900), Assert.Single(FanCalibrations.ReadFile(path)));
    }

    [Fact]
    public void TheConfigInUse_WinsOverAHigherSpeedInAnother()
    {
        Save("Old fan", Fan("/fan/1", "[100, 3000, 1]") + "," + Fan("/fan/2", "[100, 1200, 1]"));
        Save("Older", Fan("/fan/2", "[100, 1500, 1]"));
        Save("Now", Fan("/fan/1", "[100, 1800, 1]"));
        Assert.Equal(3000, FanCalibrations.Read(_install)["/fan/1"].MaxRpm); // nothing says which one is in use

        File.WriteAllText(Path.Combine(_folder, "Configurations", "CACHE"), """{ "CurrentConfigFileName": "now.json" }""");
        var read = FanCalibrations.Read(_install);
        Assert.Equal(1800, read["/fan/1"].MaxRpm);
        Assert.Equal(1500, read["/fan/2"].MaxRpm); // only the others know this one
    }

    [Fact]
    public void AnOddEntry_DoesNotCostTheOthers()
    {
        var path = Save("Quiet", "null, { \"PairedFanSensor\": { \"Identifier\": 5 } }, " + Fan("/fan/1", "[100, 1800, 1]"));
        Assert.Equal("/fan/1", Assert.Single(FanCalibrations.ReadFile(path)).FanIdentifier);
        File.WriteAllText(path, "[]");
        Assert.Empty(FanCalibrations.ReadFile(path));
    }

    [Fact]
    public void AConfigFanControlIsWriting_IsStillRead()
    {
        var path = Save("Quiet", Fan("/fan/1", "[100, 1800, 1]"));
        using var writing = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        Assert.Single(FanCalibrations.ReadFile(path));
        Assert.True(Assert.Single(FanControlConfigs.List(_install)).LooksLikeConfig);
    }
}
