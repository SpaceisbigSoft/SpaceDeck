using System.IO;
using System.IO.Pipes;
using System.Windows.Threading;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Replay;

namespace SpaceDeck.App.Tests;

/// <summary>
/// The files the app writes from readings (CSV export, recording, replay file) and FanControl's file it reads. The
/// collector is a pipe of the test's own, spoken to by the app's real client.
/// </summary>
public sealed class RecordedFilesTests : IDisposable
{
    // Not a whole minute, or the rows would count as averages.
    private const long T0 = 1_792_663_201_500;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly string _pipeName = $"SpaceDeck.App.Tests.{Guid.NewGuid():N}";
    private readonly CollectorClient _client;

    public RecordedFilesTests()
    {
        Directory.CreateDirectory(_folder);
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _client = new CollectorClient(_pipeName);
        _client.TrustServerProcess(Environment.ProcessId);
    }

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        Directory.Delete(_folder, recursive: true);
    }

    private static readonly SensorCatalog Catalog = new(1,
        [new HardwareInfo("lhm:/cpu", "CPU, big", HardwareKind.Cpu, null, "lhm")],
        [
            new SensorInfo("lhm:/a", "lhm:/cpu", "Package", SensorKind.Temperature, "°C", "lhm", null),
            new SensorInfo("lhm:/b", "lhm:/cpu", "Fan", SensorKind.Fan, "RPM", "lhm", null),
        ]);

    private static ValuesMessage Values(int i) => new(1, i, T0 + (i * 1000), [50.5f + i, i == 1 ? null : 900], [50, 900], [60, 900]);

    /// <summary>A collector for one connection: what it sends first, and how it answers a history request (null: it hangs up).</summary>
    private NamedPipeServerStream Listen() => new(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private static async Task ServeAsync(NamedPipeServerStream pipe, IProtocolMessage[] first, Func<HistoryRequest, HistoryResponse?> answer, CancellationToken token)
    {
        await using (pipe)
        {
            await pipe.WaitForConnectionAsync(token);
            await FrameCodec.WriteAsync(pipe, new HelloMessage(ProtocolInfo.Version, "test", 1000), token);
            foreach (var message in first)
            {
                await FrameCodec.WriteAsync(pipe, message, token);
            }

            while (await FrameCodec.ReadAsync(pipe, token) is { } message)
            {
                if (message is HistoryRequest request)
                {
                    if (answer(request) is not { } response)
                    {
                        return;
                    }

                    await FrameCodec.WriteAsync(pipe, response with { RequestId = request.RequestId }, token);
                }
            }
        }
    }

    /// <summary>Starts the client and returns once the collector's first messages were taken in.</summary>
    private async Task ConnectAsync(CancellationToken token)
    {
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.HelloReceived += _ => connected.TrySetResult();
        _client.Start();
        await connected.Task.WaitAsync(token);
    }

    private static HistoryResponse Page(HistoryRequest request, int from, int count, long? next) => new(0,
        [.. Enumerable.Range(from, count).Select(i => T0 + (i * 1000L))], request.SensorIds,
        [.. request.SensorIds.Select(id => Enumerable.Range(from, count).Select(i => id == "lhm:/a" ? (float?)(50.5f + i) : i == 1 ? null : 900).ToArray())],
        NextFromUnixMs: next);

    private IReadOnlyList<SensorItem> Sensors()
    {
        IReadOnlyList<SensorItem> sensors = [];
        WpfApp.Run(() =>
        {
            var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
            store.ApplyCatalog(Catalog);
            sensors = [store.SensorsById["lhm:/a"], store.SensorsById["lhm:/b"]];
        });
        return sensors;
    }

    // ---- CSV export -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AnExport_FollowsThePages_AndReplacesTheOlderFile()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = Path.Combine(_folder, "export.csv");
        await File.WriteAllTextAsync(path, "older");
        var sensors = Sensors();
        var asked = new List<long?>();
        var serving = ServeAsync(Listen(), [], request =>
        {
            asked.Add(request.FromUnixMs);
            return asked.Count == 1 ? Page(request, 0, 2, T0 + 2000) : Page(request, 2, 1, null);
        }, timeout.Token);
        await ConnectAsync(timeout.Token);

        var rows = await HistoryExport.ExportAsync(_client, sensors, T0, T0 + 10_000, path, cancellationToken: timeout.Token);

        Assert.Equal(3, rows);
        Assert.Equal([T0, T0 + 2000], asked);
        Assert.Equal(
        [
            "Time,\"Package [°C] (CPU, big)\",\"Fan [RPM] (CPU, big)\",Row",
            $"{HistoryExport.Time(T0)},50.5,900,sample",
            $"{HistoryExport.Time(T0 + 1000)},51.5,,sample",
            $"{HistoryExport.Time(T0 + 2000)},52.5,900,sample",
        ], await File.ReadAllLinesAsync(path));
        Assert.Equal(["export.csv"], Directory.GetFiles(_folder, "export*").Select(Path.GetFileName));
        _client.Dispose();
        await serving;
    }

    [Fact]
    public async Task AnExportThatBreaksOff_LeavesTheOlderFile()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = Path.Combine(_folder, "export.csv");
        await File.WriteAllTextAsync(path, "older");
        var sensors = Sensors();
        var pages = 0;
        var serving = ServeAsync(Listen(), [], request => ++pages == 1 ? Page(request, 0, 2, T0 + 2000) : null, timeout.Token);
        await ConnectAsync(timeout.Token);

        await Assert.ThrowsAnyAsync<IOException>(() => HistoryExport.ExportAsync(_client, sensors, T0, T0 + 10_000, path, cancellationToken: timeout.Token));

        await serving;
        Assert.Equal("older", await File.ReadAllTextAsync(path));
        Assert.Equal(["export.csv"], Directory.GetFiles(_folder, "export*").Select(Path.GetFileName));
    }

    // ---- Replay file ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AReplayFile_HoldsWhatTheCollectorSent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = Path.Combine(_folder, "replays", "test.sdrec");
        using var recorder = new ReplayRecorder(_client);
        recorder.Start(path, "a test");
        Assert.True(recorder.IsRecording);
        var serving = ServeAsync(Listen(), [new CatalogMessage(Catalog), Values(0), Values(1), Values(2)], request => Page(request, 0, 1, null), timeout.Token);
        await ConnectAsync(timeout.Token);
        await _client.RequestHistoryAsync(["lhm:/a"], 60, timeout.Token); // answered after everything sent before it

        Assert.Equal((path, 3), recorder.Stop());
        Assert.False(recorder.IsRecording);
        Assert.Null(recorder.Stop());

        var recording = SensorRecording.Load(path);
        Assert.Equal("a test", recording.Description);
        Assert.Equal(["lhm:/a", "lhm:/b"], Assert.Single(recording.Catalogs).Sensors.Select(s => s.Id));
        Assert.Equal([0L, 1000L, 2000L], recording.Frames.Select(f => f.OffsetMs));
        Assert.Equal([51.5f, null], recording.Frames[1].Values);
        _client.Dispose();
        await serving;
    }

    // ---- Recording --------------------------------------------------------------------------------------------------

    [Fact]
    public void ARecording_WritesARowPerSample_AndItsSummary() => WpfApp.Run(() =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        _client.Received(new CatalogMessage(Catalog)); // the recording takes the list from the client
        WpfApp.Settle();
        store.ApplyCatalog(Catalog);
        using var recorder = new RecordingService(store);
        Assert.Null(recorder.Start("Stress: test?"));
        for (var i = 0; i < 3; i++)
        {
            _client.Received(Values(i));
            WpfApp.Settle();
        }

        var summary = recorder.Stop()!;
        _client.Received(Values(3)); // too late
        WpfApp.Settle();

        Assert.Equal((3, false, "Stress: test?"), (summary.Samples, summary.InProgress, summary.Name));
        var lines = File.ReadAllLines(summary.CsvPath);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("Time,", lines[0], StringComparison.Ordinal);
        Assert.Contains("51.5", lines[2], StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(RecordingService.Directory, "broken.summary.json"), "{ \"Name\": ");
        Assert.Equal("Stress: test?", Assert.Single(recorder.List()).Name); // the broken one doesn't hide it
    });

    [Fact]
    public void ARecordingThatCantBeWritten_IsRefused_AndTheNextOneWorks() => WpfApp.Run(() =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(Catalog);
        using var recorder = new RecordingService(store);
        File.WriteAllText(RecordingService.Directory, "a file where the folder should be");

        Assert.NotNull(recorder.Start("Test"));
        Assert.False(recorder.IsRecording);
        Assert.Null(recorder.Running);
        Assert.Null(recorder.Stop());

        File.Delete(RecordingService.Directory);
        Assert.Null(recorder.Start("Test"));
        Assert.True(recorder.IsRecording);
        Assert.NotNull(recorder.Stop());
    });

    // ---- FanControl's profile ---------------------------------------------------------------------------------------

    [Fact]
    public void TheProfileFanControlLoaded_IsTakenOver_AndAPickInFanControlCountsAsTheUsers() => WpfApp.Run(() =>
    {
        var exe = Path.Combine(_folder, "FanControl.exe");
        var configurations = Directory.CreateDirectory(Path.Combine(_folder, "Configurations")).FullName;
        var cache = Path.Combine(configurations, "CACHE");
        File.WriteAllText(exe, "not a program: nothing here may start it");
        File.WriteAllText(Path.Combine(configurations, "Quiet.json"), "{}");
        File.WriteAllText(Path.Combine(configurations, "Loud.json"), "{}");
        File.WriteAllText(cache, """{ "CurrentConfigFileName": "Quiet.json" }""");
        using var fans = new FanProfileService(new AppSettings { FanControlExePath = exe });
        var (switched, byHand) = (new List<string>(), new List<string>());
        fans.ProfileSwitched += switched.Add;
        fans.ManuallySwitched += byHand.Add;

        fans.Refresh();
        Assert.Equal(["Loud", "Quiet"], fans.Configs.Select(c => c.Name));
        Assert.Equal("Quiet", fans.LastProfile);
        Assert.Empty(switched); // found, not switched

        File.WriteAllText(cache, """{ "CurrentConfigFile"""); // half written
        fans.Refresh();
        Assert.Equal("Quiet", fans.LastProfile);

        File.WriteAllText(cache, """{ "CurrentConfigFileName": "Loud.json" }""");
        fans.Refresh();
        var limit = Environment.TickCount64 + 20_000;
        while (switched.Count == 0 && Environment.TickCount64 < limit)
        {
            var frame = new DispatcherFrame();
            var wait = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            wait.Stop();
        }

        Assert.Equal(["Loud"], switched);
        Assert.Equal(["Loud"], byHand);
        Assert.Equal("Loud", fans.LastProfile);

        var gone = fans.SwitchAsync("Gone");
        while (!gone.IsCompleted && Environment.TickCount64 < limit)
        {
            var frame = new DispatcherFrame();
            var wait = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            wait.Stop();
        }

        Assert.True(gone.IsCompleted);
        Assert.Equal(Integrations.FanControl.SwitchOutcome.Failed, gone.Result.Outcome);
        Assert.Equal("Loud", fans.LastProfile);
        Assert.Single(switched);
    });
}
