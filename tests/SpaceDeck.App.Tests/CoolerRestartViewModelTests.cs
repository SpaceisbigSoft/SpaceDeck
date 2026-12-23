using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The states of "Restart cooler USB" in the app; the words are tested in the Core tests.</summary>
public sealed class CoolerRestartViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;
    private readonly CoolerRestartViewModel _model;

    public CoolerRestartViewModelTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        _model = new CoolerRestartViewModel(_store);
        _store.ConnectionState = ConnectionState.Connected;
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

    private static CollectorStatusMessage Status(string? refused = null) => new(1000, false, true, false, 3600, true, true, "x", null, ChangesRefused: refused);

    private static CoolerRestartMessage Silent(CoolerRestartBlock block = CoolerRestartBlock.None) => new(block, SilentSinceUnixMs: 1_766_000_000_000, PumpRpm: 2910);

    [Fact]
    public void AnOlderCollector_ShowsTheButtonUnavailable_OnlyWhenTheCoolerIsSilent()
    {
        _store.CollectorStatus = Status();
        Assert.False(_model.IsVisible);

        _store.SourceStatuses = [new SourceStatusEntry("lianli", SourceStatus.Error, "UNI FAN TL stopped answering 3 minutes ago. Check its fans in FanControl.")];
        Assert.False(_model.IsVisible);

        _store.SourceStatuses = [new SourceStatusEntry("lianli", SourceStatus.Error,
            "The cooler stopped answering 7 minutes ago. Its temperature and screen are off. Check the pump speed in FanControl.")];
        Assert.Equal(CoolerRestartView.Blocked, _model.View);
        Assert.Equal(CoolerRestartText.OlderCollector, _model.Content.Body);
        Assert.False(_model.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Press_AsksFirst_CancelGoesBack()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent();
        Assert.Equal(CoolerRestartView.Offered, _model.View);

        await _model.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(CoolerRestartView.Asking, _model.View);
        _model.SecondaryCommand.Execute(null);
        Assert.Equal(CoolerRestartView.Offered, _model.View);
    }

    [Fact]
    public async Task ABlockWhileAsking_TakesTheQuestionAway_ForGood()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent();
        await _model.PrimaryCommand.ExecuteAsync(null);

        _store.CoolerRestart = Silent(CoolerRestartBlock.PumpSlow);
        Assert.Equal(CoolerRestartView.Blocked, _model.View);
        _store.CoolerRestart = Silent();
        Assert.Equal(CoolerRestartView.Offered, _model.View); // a click meant for the old question can't restart anything
    }

    [Fact]
    public async Task ARequestThatDoesntGoOut_SaysSo()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent();
        await _model.PrimaryCommand.ExecuteAsync(null);
        await _model.PrimaryCommand.ExecuteAsync(null); // the client has no pipe

        Assert.Equal(CoolerRestartView.Offered, _model.View);
        Assert.Equal("Couldn't reach SpaceDeck's background service.", _model.Content.Body);
    }

    [Fact]
    public void NewsWithoutAPress_IsNoFailedStart()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent();
        _store.CoolerRestart = Silent() with { PumpRpm = 2900 };
        Assert.DoesNotContain(CoolerRestartText.NotStarted, _model.Content.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void AClientThatMayChangeNothing_ReadsWhy()
    {
        _store.CoolerRestart = Silent();
        _store.CollectorStatus = Status("Only the user at this PC's screen can change this.");
        Assert.Equal(CoolerRestartView.Blocked, _model.View);
        Assert.Equal("Only the user at this PC's screen can change this.", _model.Content.Body);
    }

    [Fact]
    public void AfterTheConnectionIsLost_NothingIsShown()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent() with { Stage = CoolerRestartStage.StillNoAnswer };
        Assert.Equal(CoolerRestartView.NoAnswer, _model.View);
        Assert.NotNull(_model.DetailsText());

        _store.ConnectionState = ConnectionState.Disconnected;
        Assert.False(_model.IsVisible);
    }
}
