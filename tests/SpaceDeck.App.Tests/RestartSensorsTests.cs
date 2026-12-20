using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>"Restart sensors" is offered only by a collector that says it takes it, and only sent when allowed.</summary>
public sealed class RestartSensorsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;

    public RestartSensorsTests()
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

    private static CollectorStatusMessage Status(bool canRestart, string? refused = null) =>
        new(1000, false, true, false, 3600, true, true, "x", null, ChangesRefused: refused, CanRestartSensors: canRestart);

    [Fact]
    public async Task AnOlderCollector_DoesntOfferIt_AndNothingIsSent()
    {
        _store.ConnectionState = ConnectionState.Connected;
        _store.CollectorStatus = Status(canRestart: false); // as an older collector's status reads

        Assert.False(_store.SupportsRestartSensors);
        Assert.Contains("can't restart its sensors", await _store.RestartSensorsAsync());
    }

    [Fact]
    public async Task ANewerCollector_OffersIt_WhileConnected_AndSaysWhyWhenRefused()
    {
        _store.CollectorStatus = Status(canRestart: true);
        Assert.False(_store.SupportsRestartSensors); // still connecting

        _store.ConnectionState = ConnectionState.Connected;
        Assert.True(_store.SupportsRestartSensors);

        _store.CollectorStatus = Status(canRestart: true, refused: "Only the user at this PC's screen can change this.");
        Assert.Equal("Only the user at this PC's screen can change this.", await _store.RestartSensorsAsync());
    }

    [Fact]
    public async Task WithoutAConnection_ItSaysSo()
    {
        _store.ConnectionState = ConnectionState.Connected;
        _store.CollectorStatus = Status(canRestart: true);

        Assert.Equal("Couldn't reach the collector.", await _store.RestartSensorsAsync()); // the client has no pipe
    }
}
