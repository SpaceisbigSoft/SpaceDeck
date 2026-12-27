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
    private readonly Clock _clock = new();
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;
    private readonly CoolerRestartViewModel _model;

    public CoolerRestartViewModelTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        _model = new CoolerRestartViewModel(_store, _clock);
        _store.ConnectionState = ConnectionState.Connected;
    }

    public void Dispose()
    {
        _model.Dispose();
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

    /// <summary>"Fix…" is offered on the same word, so it never leads to a page without the panel.</summary>
    [Fact]
    public void AnOlderCollector_ThatHasntSentItsStatus_ShowsThePanelToo()
    {
        _store.SourceStatuses = [new SourceStatusEntry("lianli", SourceStatus.Error, "The cooler stopped answering 7 minutes ago.")];
        Assert.True(CoolerRestartText.HasPanel(_store.CoolerRestart, _store.SourceStatuses));
        Assert.True(_model.IsVisible);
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
        _clock.Ticks += TimeSpan.FromSeconds(1).Ticks;
        await _model.PrimaryCommand.ExecuteAsync(null); // the client has no pipe

        Assert.Equal(CoolerRestartView.Offered, _model.View);
        Assert.Equal("Couldn't reach SpaceDeck's background service.", _model.Content.Body);
    }

    /// <summary>The status line says the same sentence, with the new look's apostrophe.</summary>
    [Fact]
    public void TheNewLook_HasOneKindOfApostrophe() => WpfApp.Run(true, () =>
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent() with { PumpHeader = "Pump Fan" };
        Assert.Equal("The motherboard’s Pump Fan header reads 2,910 RPM.", _model.Content.Body);
        SpaceDeck.App.Themes.SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal("The motherboard's Pump Fan header reads 2,910 RPM.", _model.Content.Body);
    });

    /// <summary>However it is pressed: a double click, a held Enter, or Tab and Enter right after.</summary>
    [Fact]
    public async Task ASecondPressAtOnce_DoesntConfirm()
    {
        _store.CollectorStatus = Status();
        _store.CoolerRestart = Silent();
        await _model.PrimaryCommand.ExecuteAsync(null);
        _clock.Ticks += TimeSpan.FromMilliseconds(600).Ticks;
        await _model.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(CoolerRestartView.Asking, _model.View);
    }

    [Fact]
    public void ThePanelIsAskedForOnce()
    {
        var asked = 0;
        _model.PanelRequested += () => asked++;
        _model.RequestPanel();
        Assert.Equal(1, asked);
        Assert.True(_model.TakePanelRequest());
        Assert.False(_model.TakePanelRequest());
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

    private sealed class Clock : TimeProvider
    {
        public long Ticks { get; set; } = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }
}
