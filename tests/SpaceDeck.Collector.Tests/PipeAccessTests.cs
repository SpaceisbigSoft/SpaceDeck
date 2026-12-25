using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// Who may change machine-wide state through the collector's pipes (docs/PROTOCOL.md, Permissions): the rules, the token
/// reader against real pipes, the FanControl pipes' ACL and instance count, and the app pipe end to end with a client
/// that may and one that may not.
/// </summary>
public sealed class PipeAccessTests : IAsyncLifetime
{
    private const string Refusal = "refused by the test";
    private const string HardwareId = "lianli:/LianLi/0";
    private const string MeSid = "S-1-5-21-1-2-3-1001";
    private const string OtherSid = "S-1-5-21-1-2-3-1002";

    private readonly string _pipeName = $"SpaceDeckAccessTest-{Guid.NewGuid():N}";
    private readonly PluginBridgeSource _bridge = new();
    private SensorHub _hub = null!;
    private PollingService _polling = null!;
    private ScreenRelay _relay = null!;
    private readonly List<PipeServer> _servers = [];

    public async Task InitializeAsync()
    {
        _bridge.Open();
        _bridge.ApplyCatalog(1, new PluginCatalog(
            [new PluginHardware("LianLi/0", "Lian Li GA II LCD", PluginHardwareKind.Cooler, new ScreenInfo(480, 480))],
            []));
        _relay = new ScreenRelay(_bridge, NullLogger<ScreenRelay>.Instance);
        var options = Options.Create(new CollectorOptions { PollIntervalMs = 250, HistorySeconds = 60, PipeName = _pipeName });
        _hub = new SensorHub(options.Value.HistoryCapacity(), options.Value.PollIntervalMs);
        _polling = new PollingService(_hub, new PipeEndToEndTests.FakeFactory(), options, NullLogger<PollingService>.Instance,
            Path.Combine(Path.GetTempPath(), $"spacedeck-access-{Guid.NewGuid():N}.json")); // never touch the real collector.json
        await _polling.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.StopAsync(CancellationToken.None);
            server.Dispose();
        }

        await _polling.StopAsync(CancellationToken.None);
        _polling.Dispose();
    }

    // ---- Rules ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(PipeClientRules.LocalSystemSid, false, 0u, 1u)] // the FanControl service, the CLI from a SYSTEM shell
    [InlineData(OtherSid, true, 2u, 1u)] // an elevated administrator anywhere, e.g. over Remote Desktop
    [InlineData(OtherSid, false, 1u, 1u)] // the user at the console (the owner's unelevated app)
    [InlineData(MeSid, false, 3u, 1u)] // the collector's own account (a replay or development collector)
    public void StateChange_IsAllowed(string sid, bool administrator, uint session, uint console)
    {
        Assert.Null(PipeClientRules.StateChangeRefusal(new PipeClientToken(sid, administrator, session), MeSid, console));
    }

    [Theory]
    [InlineData(OtherSid, false, 2u, 1u)] // another signed-in user, or Remote Desktop
    [InlineData(OtherSid, false, 1u, PipeClientRules.NoConsoleSession)] // nobody at the console (switching users)
    [InlineData(OtherSid, false, 0u, 0u)] // session 0 is never the console user
    [InlineData(MeSid + "0", false, 2u, 1u)] // not the collector's account, only a SID that starts like it
    public void StateChange_FromAnotherSession_IsRefused(string sid, bool administrator, uint session, uint console)
    {
        Assert.Equal(PipeClientRules.NotConsoleUser,
            PipeClientRules.StateChangeRefusal(new PipeClientToken(sid, administrator, session), MeSid, console));
    }

    [Fact]
    public void StateChange_FromAnUnreadableToken_IsRefused()
    {
        Assert.Equal(PipeClientRules.Unidentified, PipeClientRules.StateChangeRefusal(null, MeSid, 1));
        Assert.Equal(PipeClientRules.NotConsoleUser, PipeClientRules.StateChangeRefusal(new PipeClientToken("S-1-5-7", false, 2), MeSid, 1)); // anonymous
    }

    [Fact]
    public void FanControlClient_MustBeSystemOrElevated()
    {
        Assert.Null(PipeClientRules.FanControlRefusal(new PipeClientToken(PipeClientRules.LocalSystemSid, false, 0)));
        Assert.Null(PipeClientRules.FanControlRefusal(new PipeClientToken(OtherSid, true, 1)));
        Assert.NotNull(PipeClientRules.FanControlRefusal(new PipeClientToken(OtherSid, false, 1))); // unelevated, even at the console
        Assert.NotNull(PipeClientRules.FanControlRefusal(null));
    }

    [Fact]
    public void FanControlVerifier_RefusesAnUnelevatedFanControl_BeforeLookingAtTheFolder()
    {
        var verifier = new FanControlClientVerifier();
        var reason = verifier.Check(1234, @"C:\Program Files\FanControl\FanControl.exe", new PipeClientToken(OtherSid, false, 1));
        Assert.NotNull(reason);
        Assert.Contains("elevated", reason, StringComparison.Ordinal);
        Assert.Contains("isn't FanControl", verifier.Check(1234, @"C:\Tools\evil.exe", new PipeClientToken(OtherSid, true, 1)), StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_SaysWhoConnected()
    {
        Assert.Equal("SYSTEM", PipeClientRules.Describe(new PipeClientToken(PipeClientRules.LocalSystemSid, true, 0), 1));
        Assert.Equal("session 1 (console)", PipeClientRules.Describe(new PipeClientToken(OtherSid, false, 1), 1));
        Assert.Equal("session 2, elevated", PipeClientRules.Describe(new PipeClientToken(OtherSid, true, 2), 1));
        Assert.Equal("account unknown", PipeClientRules.Describe(null, 1));
    }

    // ---- Token reader (real pipes, real tokens) ---------------------------------------------------------------------

    [Theory]
    [InlineData(TokenImpersonationLevel.None, false)] // what clients did before: SecurityImpersonation
    [InlineData(TokenImpersonationLevel.Identification, false)] // what the app, the CLI and the plugin use
    [InlineData(TokenImpersonationLevel.Identification, true)] // ... after the client wrote
    [InlineData(TokenImpersonationLevel.Impersonation, false)]
    public async Task TokenReader_ReadsTheClientsAccountAndSession(TokenImpersonationLevel level, bool clientWritesFirst)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var name = $"SpaceDeckTokenTest-{Guid.NewGuid():N}";
        await using var server = PipeServer.CreateServer(name, firstInstance: true, maxInstances: 1);
        var waiting = server.WaitForConnectionAsync(timeout.Token);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, level);
        await client.ConnectAsync(5000, timeout.Token);
        await waiting;
        if (clientWritesFirst)
        {
            // Read first: the pipe has no buffer, so a write waits for the reader.
            var read = server.ReadAsync(new byte[1], timeout.Token);
            await client.WriteAsync(new byte[] { 1 }, timeout.Token);
            Assert.Equal(1, await read);
        }

        if (PipeClientIdentity.Read(server) is not { } token)
        {
            Assert.Fail("The client's token couldn't be read.");
            return;
        }

        using var me = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        Assert.Equal(me.User?.Value, token.UserSid);
        Assert.Equal((uint)self.SessionId, token.SessionId);
        Assert.Equal(new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator), token.IsElevated); // elevated test run or not
        Assert.True(PipeClientIdentity.TryGetProcessId(server, out var processId));
        Assert.Equal(Environment.ProcessId, processId);

        // The production rule lets the collector's own account change things (this test is both ends).
        var rules = new ConsoleUserOrAdminAccess();
        var access = rules.Decide(server);
        Assert.Null(access.ChangesRefused);
        Assert.Same(access, rules.Refresh(access));
        if (clientWritesFirst)
        {
            // Once something was read, the connection itself says who it is: what counts for a change.
            var confirmed = rules.Confirm(server, access with { IsVerified = false });
            Assert.True(confirmed.IsVerified);
            Assert.Null(confirmed.ChangesRefused);
        }
    }

    // ---- FanControl pipes: ACL and instances --------------------------------------------------------------------------

    [Fact]
    public async Task FanControlPipes_AreClosedToAuthenticatedUsers_TheAppPipeIsNot()
    {
        var authenticatedUsers = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        await using var fanControl = PipeServer.CreateServer($"SpaceDeckAclTest-{Guid.NewGuid():N}", true, 2, authenticatedUsers: false);
        var rules = Rules(fanControl);
        Assert.DoesNotContain(rules, r => r.IdentityReference.Equals(authenticatedUsers));
        Assert.Contains(rules, r => r.IdentityReference.Equals(system));
        Assert.Contains(rules, r => r.IdentityReference.Equals(administrators));

        await using var app = PipeServer.CreateServer($"SpaceDeckAclTest-{Guid.NewGuid():N}", true);
        Assert.Contains(Rules(app), r => r.IdentityReference.Equals(authenticatedUsers));

        // Nobody from another PC, on any of them.
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        Assert.Contains(rules, r => r.IdentityReference.Equals(network) && r.AccessControlType == AccessControlType.Deny);
        Assert.Contains(Rules(app), r => r.IdentityReference.Equals(network) && r.AccessControlType == AccessControlType.Deny);

        static List<PipeAccessRule> Rules(NamedPipeServerStream pipe) =>
            [.. pipe.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()];
    }

    [Fact]
    public async Task PipeInstances_UncountsBeforeClosing_AndWakesTheAcceptLoop()
    {
        using var instances = new PipeInstances();
        var name = $"SpaceDeckInstanceTest-{Guid.NewGuid():N}";
        var pipe = PipeServer.CreateServer(name, true, 2, authenticatedUsers: false);
        instances.Created();
        Assert.Equal(1, instances.Count);

        var wait = instances.WaitForCloseAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.False(wait.IsCompleted);
        await instances.CloseAsync(pipe);
        Assert.Equal(0, instances.Count);
        Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(5))); // woken by the close, not the 30 s

        // Nothing of ours is left: the next instance is a first instance again.
        await using var again = PipeServer.CreateServer(name, true, 2, authenticatedUsers: false);
    }

    // ---- App pipe, end to end ---------------------------------------------------------------------------------------

    [Fact]
    public async Task RefusedClient_IsToldUpFront_AndItsSettingsChangeIsAnsweredNotApplied()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(Refusal, timeout.Token);

        var first = await ReadStatusAsync(pipe, _ => true, timeout.Token);
        Assert.Equal(Refusal, first.ChangesRefused);
        Assert.Null(first.ConfigError);

        await FrameCodec.WriteAsync(pipe, new SetConfigRequest(900, true, null, Persist: true), timeout.Token);
        var answer = await ReadStatusAsync(pipe, s => s.ConfigError is not null, timeout.Token);
        Assert.Equal(Refusal, answer.ConfigError);
        Assert.Equal(Refusal, answer.ChangesRefused);
        Assert.Equal(250, answer.PollIntervalMs); // unchanged, so the app puts its switches back
        Assert.False(answer.StorageEnabled);

        await PipeEndToEndTests.WaitForPollsAsync(_hub, 2, timeout.Token); // a queued change would have been applied
        Assert.Equal(250, _hub.PollIntervalMs);
        Assert.False(_hub.CollectorStatus?.StorageEnabled);
    }

    [Fact]
    public async Task RefusedClient_CantResetMinMax()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(Refusal, timeout.Token);
        await ReadStatusAsync(pipe, _ => true, timeout.Token);

        await FrameCodec.WriteAsync(pipe, new ResetMinMaxRequest(null), timeout.Token);
        var answer = await ReadStatusAsync(pipe, s => s.ConfigError is not null, timeout.Token);
        Assert.Equal(Refusal, answer.ConfigError);

        await PipeEndToEndTests.WaitForPollsAsync(_hub, 2, timeout.Token);
        Assert.Null(_hub.CollectorStatus?.MinMaxResetUnixMs);
    }

    [Fact]
    public async Task RefusedClient_CantRestartSensors()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(Refusal, timeout.Token);
        var first = await ReadStatusAsync(pipe, _ => true, timeout.Token);
        Assert.True(first.CanRestartSensors); // offered, but refused for this client (the app shows why)

        await FrameCodec.WriteAsync(pipe, new RestartSensorsRequest(), timeout.Token);
        var answer = await ReadStatusAsync(pipe, s => s.ConfigError is not null, timeout.Token);
        Assert.Equal(Refusal, answer.ConfigError);
        Assert.False(_hub.TakeRestartSensorsRequest());
    }

    [Fact]
    public async Task ARefusedClient_DoesntChangeWhatIsRecorded_AndNobodyIsTold()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(Refusal, timeout.Token);
        await ReadStatusAsync(pipe, _ => true, timeout.Token);
        await FrameCodec.WriteAsync(pipe, new SetCalculatedRequest([]), timeout.Token);
        await FrameCodec.WriteAsync(pipe, new ResetMinMaxRequest(null), timeout.Token);

        // One answer, to the second request.
        await ReadStatusAsync(pipe, s => s.ConfigError is not null, timeout.Token);
        for (var polls = 0; polls < 3;)
        {
            var message = await FrameCodec.ReadAsync(pipe, timeout.Token);
            Assert.False(message is CollectorStatusMessage { ConfigError: not null });
            polls += message is ValuesMessage ? 1 : 0;
        }
    }

    [Fact]
    public async Task RestartingTheCooler_FromARefusedClient_IsAnswered_FromAnAllowedOne_PassedOn()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var presses = 0;
        _hub.CoolerUsbRestartRequested += press => presses += press is { SentUnixMs: 5 } && press.MayChange() ? 1 : 0;
        _hub.PublishCoolerRestart(new CoolerRestartMessage(CoolerRestartBlock.Answering));

        await using var refused = await ConnectAsync(Refusal, timeout.Token);
        await ReadStatusAsync(refused, _ => true, timeout.Token);
        await FrameCodec.WriteAsync(refused, new RestartCoolerUsbRequest(), timeout.Token);
        Assert.Equal(Refusal, (await ReadStatusAsync(refused, s => s.ConfigError is not null, timeout.Token)).ConfigError);
        Assert.Equal(0, Volatile.Read(ref presses));

        await using var allowed = await ConnectAsync(null, timeout.Token);
        Assert.IsType<HelloMessage>(await FrameCodec.ReadAsync(allowed, timeout.Token));
        Assert.Equal(CoolerRestartBlock.Answering, Assert.IsType<CoolerRestartMessage>(await FrameCodec.ReadAsync(allowed, timeout.Token)).Block);
        await FrameCodec.WriteAsync(allowed, new RestartCoolerUsbRequest(5), timeout.Token);
        while (Volatile.Read(ref presses) == 0)
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    [Fact]
    public async Task RefusedClient_ManyRequests_AtMostOneAnswerWaits()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var pipe = await ConnectAsync(Refusal, timeout.Token);
        await ReadStatusAsync(pipe, _ => true, timeout.Token);

        // Sent without reading: the answers must not pile up in the collector (at most one waits to be written; refusals
        // meanwhile get none), and the session keeps working.
        for (var i = 0; i < 200; i++)
        {
            await FrameCodec.WriteAsync(pipe, new SetConfigRequest(900, null, null), timeout.Token);
        }

        await FrameCodec.WriteAsync(pipe, new HistoryRequest(77, ["fake:/board/fan/0"], 60), timeout.Token);
        var answers = 0;
        while (true)
        {
            var message = await FrameCodec.ReadAsync(pipe, timeout.Token);
            Assert.NotNull(message);
            if (message is CollectorStatusMessage { ConfigError: Refusal })
            {
                answers++;
            }

            if (message is HistoryResponse { RequestId: 77 })
            {
                break; // reads still work, and everything queued before the answer has been read
            }
        }

        Assert.True(answers >= 1);
    }

    [Fact]
    public async Task ScreenFrames_FromARefusedClient_AreDropped_FromAnAllowedOne_Kept()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        byte[] jpeg =
        [
            0xFF, 0xD8,
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x01, 0xE0, 0x01, 0xE0, 0x01, 0x01, 0x11, 0x00,
            0xFF, 0xDA, 0x00, 0x02, 0x42, 0x42,
            0xFF, 0xD9,
        ];

        await using (var refused = await ConnectAsync(Refusal, timeout.Token))
        {
            await ReadStatusAsync(refused, _ => true, timeout.Token);
            await FrameCodec.WriteAsync(refused, new ScreenFrameRequest(HardwareId, jpeg), timeout.Token);
            while (_relay.Dropped == 0)
            {
                await Task.Delay(20, timeout.Token);
            }

            Assert.Null(_relay.Mailbox.Take());
        }

        await using var allowed = await ConnectAsync(null, timeout.Token);
        Assert.Null((await ReadStatusAsync(allowed, _ => true, timeout.Token)).ChangesRefused);
        await FrameCodec.WriteAsync(allowed, new ScreenFrameRequest(HardwareId, jpeg), timeout.Token);
        PendingScreenFrame? frame = null;
        while (frame is null)
        {
            await Task.Delay(20, timeout.Token);
            frame = _relay.Mailbox.Take();
        }

        Assert.Equal("LianLi/0", frame.ScreenId);
        Assert.Equal(1, _relay.Dropped);
    }

    [Fact]
    public async Task AChangeOfTheConsoleUser_IsToldToAConnectedClient_AndCountsAtOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var access = new SwitchedAccess { Refusal = Refusal };
        await using var pipe = await ConnectWithAsync(access, timeout.Token);
        Assert.Equal(Refusal, (await ReadStatusAsync(pipe, _ => true, timeout.Token)).ChangesRefused);

        access.Refusal = null; // back at the PC's own screen
        await ReadStatusAsync(pipe, s => s.ChangesRefused is null, timeout.Token);
        await FrameCodec.WriteAsync(pipe, new SetConfigRequest(900, null, null), timeout.Token);
        await ReadStatusAsync(pipe, s => s.PollIntervalMs == 900, timeout.Token);

        access.Refusal = Refusal;
        await FrameCodec.WriteAsync(pipe, new SetConfigRequest(700, null, null), timeout.Token);
        await ReadStatusAsync(pipe, s => s.ConfigError == Refusal, timeout.Token);
        Assert.Equal(900, _hub.PollIntervalMs);
    }

    /// <summary>Starts an app-pipe server whose clients are refused with <paramref name="refusal"/> (null: allowed) and connects to it.</summary>
    private Task<NamedPipeClientStream> ConnectAsync(string? refusal, CancellationToken token) => ConnectWithAsync(new FixedAccess(refusal), token);

    private async Task<NamedPipeClientStream> ConnectWithAsync(IPipeClientAccess access, CancellationToken token)
    {
        var name = $"{_pipeName}-{_servers.Count}";
        var server = new PipeServer(_hub, Options.Create(new CollectorOptions { PipeName = name }), NullLogger<PipeServer>.Instance, _relay,
            access);
        _servers.Add(server);
        await server.StartAsync(CancellationToken.None);

        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(5000, token);
        return pipe;
    }

    private static async Task<CollectorStatusMessage> ReadStatusAsync(Stream pipe, Func<CollectorStatusMessage, bool> wanted, CancellationToken token)
    {
        while (true)
        {
            var message = await FrameCodec.ReadAsync(pipe, token);
            Assert.NotNull(message);
            if (message is CollectorStatusMessage status && wanted(status))
            {
                return status;
            }
        }
    }

    private sealed class SwitchedAccess : IPipeClientAccess
    {
        public volatile string? Refusal;

        public ClientAccess Decide(NamedPipeServerStream pipe) => new(Refusal, "test client");

        public ClientAccess Refresh(ClientAccess access) => access with { ChangesRefused = Refusal };
    }

    private sealed class FixedAccess(string? refusal) : IPipeClientAccess
    {
        public ClientAccess Decide(NamedPipeServerStream pipe) => new(refusal, "test client");
    }
}
