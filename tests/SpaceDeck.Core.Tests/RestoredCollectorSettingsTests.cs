using System.Text.Json;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Tests;

public class RestoredCollectorSettingsTests
{
    [Theory]
    [InlineData("\"Off\"", true, null)] // graphics cards were not read: they aren't switched on
    [InlineData("\"off\"", true, null)]
    [InlineData("2", true, null)]
    [InlineData("\"02\"", true, null)]
    [InlineData("\"Off\"", false, false)]
    [InlineData("\"InCollector\"", true, true)]
    [InlineData("\"SeparateProcess\"", false, false)]
    public void GraphicsReaderOff_IsNotSwitchedOn(string reader, bool enabled, bool? expected)
    {
        var json = $$"""{ "Collector": { "PollIntervalMs": 500, "gpuReader": {{reader}}, "GpuEnabled": {{(enabled ? "true" : "false")}} } }""";
        Assert.Equal(new SetConfigRequest(500, null, null, Persist: true, GpuEnabled: expected), RestoredCollectorSettings.Request(json));
    }

    [Theory]
    [InlineData("""{ "collector": { "gpuReader": "off" } }""", true, null)] // written by hand on this PC: a backup doesn't undo it
    [InlineData("""{ "Collector": { "GpuReader": 2, /* driver */ "GpuEnabled": true, } }""", true, null)]
    [InlineData("""{ "Collector": { "GpuReader": "Off" } }""", false, false)]
    [InlineData("""{ "Collector": { "GpuEnabled": false } }""", true, true)] // the switch: the backup's setting wins
    [InlineData("{ broken", true, true)]
    [InlineData(null, true, true)]
    public void GraphicsReaderOffOnThisPc_Stays(string? current, bool enabled, bool? expected)
    {
        var json = $$"""{ "Collector": { "PollIntervalMs": 500, "GpuEnabled": {{(enabled ? "true" : "false")}} } }""";
        Assert.Equal(new SetConfigRequest(500, null, null, Persist: true, GpuEnabled: expected), RestoredCollectorSettings.Request(json, current));
    }

    [Fact]
    public void TakesEverySwitch_FromAFileEditedByHand()
    {
        const string json = """
            {
              // mine
              "collector": { "storageEnabled": true, "NetworkEnabled": false, "ControllersEnabled": false, "MemoryTemperaturesEnabled": false, "GpuEnabled": true, },
            }
            """;
        Assert.Equal(new SetConfigRequest(null, true, false, false, Persist: true, MemoryTemperaturesEnabled: false, GpuEnabled: true), RestoredCollectorSettings.Request(json));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{ "Collector": { "HistorySeconds": 600, "StorageEnabled": "yes" } }""")]
    [InlineData("""{ "Collector": { "GpuReader": "Off", "GpuEnabled": true } }""")]
    public void NothingToChange_IsNull(string json) => Assert.Null(RestoredCollectorSettings.Request(json));

    [Fact]
    public void ADamagedFile_Throws()
    {
        Assert.ThrowsAny<JsonException>(() => RestoredCollectorSettings.Request("{ broken"));
        Assert.Throws<ArgumentException>(() => RestoredCollectorSettings.Request("""{ "Collector": { "GpuEnabled": true, "gpuEnabled": false } }"""));
    }
}
