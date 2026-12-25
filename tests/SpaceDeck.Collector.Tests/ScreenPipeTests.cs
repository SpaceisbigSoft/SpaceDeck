using System.Buffers.Binary;
using System.IO.Pipes;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Collector.Tests;

/// <summary>The cooler screen path in the collector: bridge screens, the relay's checks, and the real screen pipe server.</summary>
public sealed class ScreenPipeTests : IAsyncLifetime
{
    private const string HardwareId = "lianli:/LianLi/0";

    /// <summary>The app-pipe client the frames come from, unless a test says otherwise.</summary>
    private const long Sender = 1;

    private const string SenderName = "spacedeck-cli";

    private static readonly PluginCatalog WithScreen = new(
        [
            new PluginHardware("LianLi/0", "Lian Li GA II LCD", PluginHardwareKind.Cooler, new ScreenInfo(480, 480)),
            new PluginHardware("LianLi/w1", "Lian Li TL Wireless", PluginHardwareKind.Fans),
        ],
        [new PluginSensor("LianLi/0/coolant/temp", "LianLi/0", "Coolant", PluginSensorKind.Temperature)]);

    private readonly string _pipeName = $"SpaceDeckScreenTest-{Guid.NewGuid():N}";
    private readonly PluginBridgeSource _bridge = new();
    private readonly TestVerifier _verifier = new();
    private ScreenRelay _relay = null!;
    private ScreenPipeServer _server = null!;

    public async Task InitializeAsync()
    {
        _bridge.Open();
        _relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance);
        _server = new ScreenPipeServer(_relay, _verifier, NullLogger<ScreenPipeServer>.Instance, _pipeName);
        await _server.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync(CancellationToken.None);
        _server.Dispose();
    }

    /// <summary>SOI, a frame header of the given size, a few scan bytes, EOI.</summary>
    private static byte[] Jpeg(int width, int height, byte marker = 0x42) =>
    [
        0xFF, 0xD8,
        0xFF, 0xC0, 0x00, 0x0B, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x01, 0x01, 0x11, 0x00,
        0xFF, 0xDA, 0x00, 0x02, marker, marker,
        0xFF, 0xD9,
    ];

    // ---- Bridge -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Bridge_PublishesTheScreen_AndFollowsTheLatestCatalog()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        Assert.True(_bridge.TryRefreshCatalog());
        Assert.Equal(new ScreenInfo(480, 480), _bridge.Catalog.Hardware[0].Screen);
        Assert.Null(_bridge.Catalog.Hardware[1].Screen);
        Assert.True(_bridge.HasScreens);
        Assert.True(_bridge.TryGetScreen(HardwareId, out var screen));
        Assert.Equal(480, screen.Width);
        Assert.False(_bridge.TryGetScreen("lianli:/LianLi/w1", out _));
        Assert.False(_bridge.TryGetScreen("lhm:/cpu/0", out _));

        // A plugin without the screen (an older build) takes it away again; the hardware itself stays.
        _bridge.ApplyCatalog(2, WithScreen with { Hardware = [new PluginHardware("LianLi/0", "Lian Li GA II LCD", PluginHardwareKind.Cooler)] });
        Assert.True(_bridge.TryRefreshCatalog());
        Assert.Null(_bridge.Catalog.Hardware[0].Screen);
        Assert.False(_bridge.HasScreens);
        Assert.Equal(2, _bridge.Catalog.Hardware.Count);

        // The same catalog again changes nothing.
        _bridge.ApplyCatalog(3, WithScreen with { Hardware = [new PluginHardware("LianLi/0", "Lian Li GA II LCD", PluginHardwareKind.Cooler)] });
        Assert.False(_bridge.TryRefreshCatalog());
    }

    [Theory]
    [InlineData("lianli:/LianLi/0", "LianLi/0")]
    [InlineData("lianli:/", null)]
    [InlineData("lhm:/cpu/0", null)]
    [InlineData(null, null)]
    public void Bridge_PluginIdOf_StripsThePrefix(string? hardwareId, string? expected)
    {
        Assert.Equal(expected, PluginBridgeSource.PluginIdOf(hardwareId));
    }

    // ---- Relay ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Relay_RefusesFramesForUnknownScreensWrongSizesAndBadMarkers()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        _relay.Submit(new ScreenFrameRequest("lianli:/LianLi/w1", Jpeg(480, 480)), Sender, SenderName); // no screen
        _relay.Submit(new ScreenFrameRequest("lhm:/cpu/0", Jpeg(480, 480)), Sender, SenderName);
        _relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(320, 240)), Sender, SenderName);
        _relay.Submit(new ScreenFrameRequest(HardwareId, [0xFF, 0xD8, 0x00]), Sender, SenderName);
        _relay.Submit(new ScreenFrameRequest(null!, Jpeg(480, 480)), Sender, SenderName);
        _relay.Submit(new ScreenFrameRequest(HardwareId, null!), Sender, SenderName);

        Assert.Equal(6, _relay.Dropped);
        Assert.Null(_relay.Mailbox.Take());
    }

    [Fact]
    public void Relay_BeforeThePluginListedItsDevices_FramesArentCountedAsRefused()
    {
        _relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480)), Sender, SenderName);
        Assert.Equal(0, _relay.Dropped);
        Assert.Empty(_relay.StatusEntries()); // nothing to say about a cooler nobody has seen
    }

    [Fact]
    public void Relay_KeepsAtMostSixFramesAtOnce_AndOnlyTheNewest()
    {
        var time = new ManualTimeProvider();
        var relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance, time);
        Assert.Equal(6, ScreenFrameRules.BurstFrames);
        _bridge.ApplyCatalog(1, WithScreen);
        for (var i = 1; i <= 6; i++)
        {
            relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, (byte)i)), Sender, SenderName); // each replaces the one before (dropped)
        }

        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 7)), Sender, SenderName); // a 7th at once: refused

        var frame = relay.Mailbox.Take();
        Assert.NotNull(frame);
        Assert.Equal("LianLi/0", frame.ScreenId);
        Assert.Equal(Jpeg(480, 480, 6), frame.Jpeg);
        Assert.Equal(6, relay.Dropped);
        Assert.Equal(0, relay.RefusedOtherSender);
    }

    [Fact]
    public void Relay_TakesFramesFromOneSenderPerScreen_CountsTheOthersApart_AndFreesTheScreenOnDisconnect()
    {
        var time = new ManualTimeProvider();
        var relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance, time);
        _bridge.ApplyCatalog(1, WithScreen);
        relay.SetConnected(true);

        // The test and the app interleaved: only the test's frames (it was first) pass.
        for (var i = 0; i < 10; i++)
        {
            relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, (byte)i)), 1, "spacedeck-cli");
            Assert.Equal(Jpeg(480, 480, (byte)i), relay.Mailbox.Take()?.Jpeg);
            relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 99)), 2, "SpaceDeck");
            Assert.Null(relay.Mailbox.Take());
            time.Advance(TimeSpan.FromMilliseconds(40));
        }

        Assert.Equal(10, relay.RefusedOtherSender);
        Assert.Equal(0, relay.Dropped);
        Assert.Equal("Screen pipe connected · 0 frames sent · 0 dropped · 0.0 frames/s · 10 refused (another sender) · from spacedeck-cli",
            Assert.Single(relay.StatusEntries()).Message);

        // The test disconnects: the app's next frame takes the screen.
        relay.ReleaseSender(1);
        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 100)), 2, "SpaceDeck");
        Assert.Equal(Jpeg(480, 480, 100), relay.Mailbox.Take()?.Jpeg);
        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 101)), 1, "spacedeck-cli");
        Assert.Null(relay.Mailbox.Take());
        Assert.EndsWith("· 11 refused (another sender) · from SpaceDeck", Assert.Single(relay.StatusEntries()).Message, StringComparison.Ordinal);

        // Three seconds without a frame from the app, and the next sender takes over.
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.EndsWith("· 11 refused (another sender)", Assert.Single(relay.StatusEntries()).Message, StringComparison.Ordinal);
        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 102)), 1, "spacedeck-cli");
        Assert.Equal(Jpeg(480, 480, 102), relay.Mailbox.Take()?.Jpeg);
    }

    [Fact]
    public void Relay_Status_SaysTheFramesASecondOverTheLastFiveSeconds()
    {
        var time = new ManualTimeProvider();
        var relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance, time);
        _bridge.ApplyCatalog(1, WithScreen);
        Assert.Equal("Screen pipe: FanControl's Lian Li plugin isn't connected · 0 frames sent · 0 dropped · 0.0 frames/s", Assert.Single(relay.StatusEntries()).Message);

        relay.SetConnected(true);
        for (var i = 0; i < 149; i++)
        {
            relay.CountSent(new PendingScreenFrame("LianLi/0", [], 0));
            time.Advance(TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 30));
        }

        var entry = Assert.Single(relay.StatusEntries());
        Assert.Equal(SourceStatus.Ok, entry.Status);
        Assert.Equal("Screen pipe connected · 149 frames sent · 0 dropped · 29.8 frames/s", entry.Message);

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("Screen pipe connected · 149 frames sent · 0 dropped · 0.0 frames/s", Assert.Single(relay.StatusEntries()).Message);
    }

    [Fact]
    public void Relay_Status_AppearsOnlyOnceAScreenIsKnown()
    {
        Assert.Empty(_relay.StatusEntries());

        _bridge.ApplyCatalog(1, WithScreen);
        var entry = Assert.Single(_relay.StatusEntries());
        Assert.Equal(ScreenPipeProtocol.StatusSource, entry.Source);
        Assert.Equal(SourceStatus.DeviceNotFound, entry.Status);
        Assert.Contains("0 frames sent", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Relay_TurnsAScreenBlack_WhenItsFramesStop()
    {
        var time = new ManualTimeProvider();
        var relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance, time);
        _bridge.ApplyCatalog(1, WithScreen);
        relay.SetConnected(true);
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take()); // never a screen SpaceDeck didn't use

        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 1)), Sender, SenderName);
        Assert.NotNull(relay.Mailbox.Take());
        time.Advance(TimeSpan.FromSeconds(19));
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());

        relay.SetConnected(false);
        time.Advance(TimeSpan.FromSeconds(1));
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());
        relay.SetConnected(true); // the plugin is back: the cooler still shows the old picture
        relay.RestIdleScreens();
        var black = relay.Mailbox.Take();
        Assert.Equal("LianLi/0", black?.ScreenId);
        Assert.Equal(ScreenRest.Black(new ScreenInfo(480, 480)), black?.Jpeg);
        Assert.Null(ScreenFrameRules.Validate(black!.Jpeg, new ScreenInfo(480, 480)));

        // Taken but never written (the connection broke): still due.
        Assert.True(relay.IsRestPending);
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());
        relay.SetConnected(false);
        relay.SetConnected(true);
        relay.RestIdleScreens();
        black = relay.Mailbox.Take(); // at once on the new connection
        relay.CountSent(Assert.IsType<PendingScreenFrame>(black));
        Assert.False(relay.IsRestPending);

        // Once more, for a plugin that was in its pause after a slow frame; then no more.
        time.Advance(ScreenFrameRules.RestAfter - TimeSpan.FromSeconds(1));
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());
        time.Advance(TimeSpan.FromSeconds(1));
        relay.RestIdleScreens();
        Assert.True(relay.IsRestPending); // a collector that stops now waits for this one too
        var second = Assert.IsType<PendingScreenFrame>(relay.Mailbox.Take());
        Assert.Equal(("LianLi/0", true), (second.ScreenId, second.Jpeg.SequenceEqual(ScreenRest.Black(new ScreenInfo(480, 480)))));
        relay.CountSent(second);
        Assert.False(relay.IsRestPending);
        time.Advance(TimeSpan.FromMinutes(5));
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());

        // Frames go on as before, and count from the new one.
        relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480, 2)), Sender, SenderName);
        Assert.Equal(Jpeg(480, 480, 2), relay.Mailbox.Take()?.Jpeg);
        relay.RestIdleScreens();
        Assert.Null(relay.Mailbox.Take());
    }

    // ---- Screen pipe ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Plugin_ReadsEachFrameOnce_InTheDocumentedFraming()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(PipeDirection.In, timeout.Token);
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);

        var jpeg = Jpeg(480, 480);
        _relay.Submit(new ScreenFrameRequest(HardwareId, jpeg), Sender, SenderName);
        var message = await ReadMessageAsync(pipe, timeout.Token);

        Assert.Equal(ScreenPipeProtocol.Encode("LianLi/0", jpeg), message);
        Assert.Equal("SDSF"u8.ToArray(), message[..4]);
        await WaitUntilAsync(() => _relay.Sent > 0, timeout.Token); // counted just after the write: a busy PC reads it first
        Assert.Equal(1, _relay.Sent);
        Assert.Equal(Environment.ProcessId, _verifier.LastProcessId);
        Assert.Equal(SourceStatus.Ok, Assert.Single(_relay.StatusEntries()).Status);

        // Nothing more is sent without a new frame (never a repeat).
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        quiet.CancelAfter(TimeSpan.FromMilliseconds(600));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            var read = await pipe.ReadAsync(new byte[1], quiet.Token);
            Assert.Fail($"The server sent {read} more byte(s) without a new frame.");
        });
    }

    [Fact]
    public async Task Stopping_SendsABlackPictureLast()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(PipeDirection.In, timeout.Token);
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);
        _relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480)), Sender, SenderName);
        await ReadMessageAsync(pipe, timeout.Token);

        var last = ReadMessageAsync(pipe, timeout.Token);
        await _server.StopAsync(timeout.Token);
        Assert.Equal(ScreenPipeProtocol.Encode("LianLi/0", ScreenRest.Black(new ScreenInfo(480, 480))), await last);

        _relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480)), Sender, SenderName);
        Assert.False(_relay.Mailbox.HasWaiting); // nothing after it
        Assert.Equal(0, await ReadOrClosedAsync(pipe, new byte[16], timeout.Token));
    }

    [Fact]
    public async Task RejectedClient_IsClosedWithoutAByte()
    {
        _verifier.Accept = false;
        _bridge.ApplyCatalog(1, WithScreen);
        _relay.Submit(new ScreenFrameRequest(HardwareId, Jpeg(480, 480)), Sender, SenderName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(PipeDirection.In, timeout.Token);

        Assert.Equal(0, await ReadOrClosedAsync(pipe, new byte[16], timeout.Token));
        Assert.False(_relay.IsConnected);
        Assert.Equal(0, _relay.Sent);
    }

    /// <summary>Another program that tries the pipe doesn't take the cooler's screen from FanControl.</summary>
    [Fact]
    public async Task ARejectedClient_DoesNotReplaceTheOneThatIsConnected()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var plugin = await ConnectAsync(PipeDirection.In, timeout.Token);
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);

        _verifier.Accept = false;
        await using var other = await ConnectAsync(PipeDirection.In, timeout.Token);
        Assert.Equal(0, await ReadOrClosedAsync(other, new byte[16], timeout.Token));
        Assert.True(_relay.IsConnected);

        var jpeg = Jpeg(480, 480);
        _relay.Submit(new ScreenFrameRequest(HardwareId, jpeg), Sender, SenderName);
        Assert.Equal(ScreenPipeProtocol.Encode("LianLi/0", jpeg), await ReadMessageAsync(plugin, timeout.Token));
    }

    [Fact]
    public async Task ClientThatWrites_IsDisconnected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(PipeDirection.InOut, timeout.Token);
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);

        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
        Assert.Equal(0, await ReadOrClosedAsync(pipe, new byte[16], timeout.Token));
        await WaitUntilAsync(() => !_relay.IsConnected, timeout.Token);
    }

    [Fact]
    public async Task NewerConnection_ReplacesTheOlder_AndGetsTheFrames()
    {
        _bridge.ApplyCatalog(1, WithScreen);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var older = await ConnectAsync(PipeDirection.In, timeout.Token);
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);
        await using var newer = await ConnectAsync(PipeDirection.In, timeout.Token);

        Assert.Equal(0, await ReadOrClosedAsync(older, new byte[16], timeout.Token));
        await WaitUntilAsync(() => _relay.IsConnected, timeout.Token);

        var jpeg = Jpeg(480, 480);
        _relay.Submit(new ScreenFrameRequest(HardwareId, jpeg), Sender, SenderName);
        Assert.Equal(ScreenPipeProtocol.Encode("LianLi/0", jpeg), await ReadMessageAsync(newer, timeout.Token));
    }

    private async Task<NamedPipeClientStream> ConnectAsync(PipeDirection direction, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", _pipeName, direction, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000, token);
        return pipe;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken token)
    {
        while (!condition())
        {
            await Task.Delay(20, token);
        }
    }

    /// <summary>Bytes read, or 0 once the server closed the pipe.</summary>
    private static async Task<int> ReadOrClosedAsync(NamedPipeClientStream pipe, byte[] buffer, CancellationToken token)
    {
        try
        {
            return await pipe.ReadAsync(buffer, token);
        }
        catch (IOException)
        {
            return 0; // broken pipe
        }
    }

    /// <summary>One SDSF message, read the way the plugin reads it: the fixed header, the id, the length, the payload.</summary>
    private static async Task<byte[]> ReadMessageAsync(NamedPipeClientStream pipe, CancellationToken token)
    {
        var header = await ReadExactlyAsync(pipe, ScreenPipeProtocol.HeaderBytes, token);
        var idLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));
        var id = await ReadExactlyAsync(pipe, idLength, token);
        var length = await ReadExactlyAsync(pipe, 4, token);
        var payload = await ReadExactlyAsync(pipe, (int)BinaryPrimitives.ReadUInt32LittleEndian(length), token);
        return [.. header, .. id, .. length, .. payload];
    }

    private static async Task<byte[]> ReadExactlyAsync(NamedPipeClientStream pipe, int count, CancellationToken token)
    {
        var buffer = new byte[count];
        await pipe.ReadExactlyAsync(buffer, token);
        return buffer;
    }

    private sealed class TestVerifier : IPluginClientVerifier
    {
        private int _lastProcessId;

        public bool Accept { get; set; } = true;

        public int LastProcessId => Volatile.Read(ref _lastProcessId);

        /// <summary>The token the server read for the last client (null: none read, or no client yet).</summary>
        public PipeClientToken? LastToken { get; private set; }

        public string? Check(int processId, string? imagePath, PipeClientToken? token)
        {
            LastToken = token;
            Volatile.Write(ref _lastProcessId, processId);
            return Accept && processId == Environment.ProcessId ? null : "test verifier rejects this client";
        }
    }
}
