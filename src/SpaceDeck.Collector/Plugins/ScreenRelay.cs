using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// Cooler screen frames on their way from the app to SpaceDeck's FanControl plugin (<c>docs/SCREEN-PIPE.md</c>): app
/// clients <see cref="Submit"/> frames, which are checked against the screens the plugin listed, kept to one sender per
/// screen and rate-limited (<see cref="ScreenFrameGate"/>), then wait in <see cref="Mailbox"/> (newest only, at most 5 s)
/// for <see cref="ScreenPipeServer"/>. A screen whose frames stop gets a black picture (<see cref="ScreenRest"/>). Counts what happened to them for the <c>lianli-screen</c> status entry.
/// Thread-safe: any number of app sessions submit while the pipe server takes.
/// </summary>
public sealed partial class ScreenRelay
{
    private const int MaxLoggedReasons = 100;

    private readonly PluginBridgeSource _bridge;
    private readonly ILogger<ScreenRelay> _logger;
    private readonly ScreenFrameGate _gate;
    private readonly ScreenFrameRate _rate;
    private readonly ScreenRest _rest;

    /// <summary>Guards <see cref="_rest"/> and <see cref="_stopping"/>, together with the frames they are about, so a black picture never replaces a newer frame.</summary>
    private readonly Lock _restGate = new();
    private bool _stopping;
    private readonly Lock _logGate = new();
    private readonly HashSet<string> _loggedReasons = new(StringComparer.Ordinal);
    private long _sent;
    private long _refused;
    private long _refusedOtherSender;
    private volatile bool _connected;

    public ScreenRelay(PluginBridgeSource bridge, ILogger<ScreenRelay> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(logger);
        _bridge = bridge;
        _logger = logger;
        _gate = new ScreenFrameGate(timeProvider);
        _rate = new ScreenFrameRate(timeProvider);
        _rest = new ScreenRest(timeProvider);
        Mailbox = new ScreenFrameMailbox(timeProvider);
    }

    /// <summary>Frames waiting for the screen pipe, by the plugin's own hardware id.</summary>
    public ScreenFrameMailbox Mailbox { get; }

    /// <summary>Frames written to the plugin (since the collector started).</summary>
    public long Sent => Interlocked.Read(ref _sent);

    /// <summary>
    /// Frames that didn't reach the plugin: refused (unknown screen, wrong size or markers, over 30 a second) or dropped
    /// while waiting (a newer one came first, or 5 s passed). Frames refused because another program holds the screen are
    /// counted apart (<see cref="RefusedOtherSender"/>), so a test's drops aren't mixed with the app's.
    /// </summary>
    public long Dropped => Interlocked.Read(ref _refused) + Mailbox.Dropped;

    /// <summary>Frames refused because another client sends to the screen (since the collector started).</summary>
    public long RefusedOtherSender => Interlocked.Read(ref _refusedOtherSender);

    /// <summary>True while a verified plugin is connected to the screen pipe.</summary>
    public bool IsConnected => _connected;

    /// <summary>
    /// A frame from app client <paramref name="senderId"/> (the program <paramref name="senderName"/>, shown in the status
    /// line). Never throws and never answers: a frame that can't be used is counted (and its reason logged once), so a
    /// client can't make the collector do more than drop it.
    /// </summary>
    public void Submit(ScreenFrameRequest frame, long senderId, string senderName)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(senderName);

        // MessagePack can leave "non-nullable" fields null in a frame a client made by hand.
        if (frame.HardwareId is not { } hardwareId || frame.Jpeg is not { } jpeg)
        {
            Refuse("a frame without a hardware id or picture");
            return;
        }

        if (!_bridge.HasScreens)
        {
            return; // FanControl's plugin hasn't listed its devices yet (after a start): the app's next frame will do
        }

        if (!_bridge.TryGetScreen(hardwareId, out var screen) || PluginBridgeSource.PluginIdOf(hardwareId) is not { } screenId)
        {
            Refuse("a frame for hardware without a screen");
            return;
        }

        if (ScreenFrameRules.Validate(jpeg, screen) is { } problem)
        {
            Refuse(problem);
            return;
        }

        var verdict = _gate.TryAccept(screenId, senderId, senderName);
        if (verdict == ScreenFrameVerdict.AnotherSender)
        {
            // The app and a screen test at once: the one that was there first keeps the screen. Counted, not logged.
            Interlocked.Increment(ref _refusedOtherSender);
            return;
        }

        if (verdict != ScreenFrameVerdict.Accepted)
        {
            // Over 30 a second: expected now and then (a slow tick catching up), so counted but not logged.
            Interlocked.Increment(ref _refused);
            return;
        }

        bool put;
        lock (_restGate)
        {
            if (_stopping)
            {
                return; // the black picture is the last one
            }

            put = Mailbox.Put(screenId, jpeg);
            if (put)
            {
                _rest.FrameSent(screenId, screen);
            }
        }

        if (!put)
        {
            Refuse("more screens than the collector keeps frames for");
        }
    }

    /// <summary>
    /// Turns the screens black whose frames stopped <see cref="ScreenFrameRules.RestAfter"/> ago (called once a second). Without
    /// a plugin nothing can reach the cooler: they stay due until one is connected.
    /// </summary>
    internal void RestIdleScreens() => Rest(stopping: false);

    /// <summary>The collector stops: every screen that shows a frame turns black now, and no frame follows. True when a picture is on its way.</summary>
    internal bool RestAllAndStop() => Rest(stopping: true);

    private bool Rest(bool stopping)
    {
        lock (_restGate)
        {
            _stopping |= stopping;
            if (!_connected)
            {
                return false;
            }

            var due = _rest.TakeDue(stopping);
            foreach (var (screenId, black) in due)
            {
                Mailbox.Put(screenId, black);
                LogRested(_logger, screenId);
            }

            return due.Count > 0;
        }
    }

    /// <summary>
    /// A frame from an app client that may not drive cooler screens (<c>ClientAccess</c>: not the user at the
    /// console, not an administrator): dropped and counted; logged once. It never reaches the gate, so it can't hold a
    /// screen either.
    /// </summary>
    public void RefuseNotAllowed() => Refuse("a frame from a program that may not drive cooler screens (not the user at this PC's screen, not run as administrator)");

    /// <summary>App client <paramref name="senderId"/> disconnected: the screens it sent to are free for the next sender.</summary>
    public void ReleaseSender(long senderId) => _gate.Forget(senderId);

    internal void SetConnected(bool connected)
    {
        lock (_restGate)
        {
            _connected = connected;
            if (connected)
            {
                _rest.Reconnected();
            }
        }
    }

    /// <summary>A black picture is due but not written to the plugin yet.</summary>
    internal bool IsRestPending
    {
        get
        {
            lock (_restGate)
            {
                return _rest.IsWaiting;
            }
        }
    }

    /// <summary>A frame was written to the plugin.</summary>
    internal void CountSent(PendingScreenFrame frame)
    {
        lock (_restGate)
        {
            _rest.Written(frame.ScreenId, frame.Jpeg);
        }

        Interlocked.Increment(ref _sent);
        _rate.Count();
    }

    /// <summary>Frames a second written to the plugin over the last <see cref="ScreenFrameRate.Window"/>.</summary>
    public double FramesPerSecond => _rate.PerSecond();

    /// <summary>
    /// The status entry next to the <c>lianli</c> source: shown once the plugin has listed a screen or the pipe was used,
    /// so PCs without a screen cooler see nothing new. Ok while a plugin is connected and the cooler answers it (the plugin's
    /// <c>health</c> line); Error while the cooler doesn't; DeviceNotFound when it or the plugin is gone. The counts
    /// are <see cref="ScreenPipeCounts.Format"/>'s, with the frames a second over the last few seconds, the frames refused
    /// for another sender and the programs sending now.
    /// </summary>
    public IEnumerable<SourceStatusEntry> StatusEntries()
    {
        Mailbox.DropStale(); // once a poll: frames for an absent plugin don't sit in memory
        var connected = _connected;
        if (!connected && !_bridge.HasScreens && Sent == 0 && Dropped == 0 && RefusedOtherSender == 0)
        {
            yield break;
        }

        var senders = _gate.Senders();
        var counts = new ScreenPipeCounts(Sent, Dropped, FramesPerSecond, RefusedOtherSender, senders.Count == 0 ? null : string.Join(", ", senders)).Format();
        var (status, text) = connected
            ? _bridge.ScreenHealth() switch
            {
                PluginDeviceState.NotAnswering => (SourceStatus.Error, "The cooler isn't answering: nothing is being shown on its screen"),
                PluginDeviceState.Missing => (SourceStatus.DeviceNotFound, "Windows doesn't see the cooler: nothing is being shown on its screen"),
                _ => (SourceStatus.Ok, "Screen pipe connected"),
            }
            : (SourceStatus.DeviceNotFound, "Screen pipe: FanControl's Lian Li plugin isn't connected");
        yield return new SourceStatusEntry(ScreenPipeProtocol.StatusSource, status, $"{text} · {counts}");
    }

    private void Refuse(string reason)
    {
        Interlocked.Increment(ref _refused);
        bool first;
        lock (_logGate)
        {
            first = _loggedReasons.Count < MaxLoggedReasons && _loggedReasons.Add(reason);
        }

        if (first)
        {
            LogRefused(_logger, reason);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Cooler screen {ScreenId}: no new picture, so a black one is sent.")]
    private static partial void LogRested(ILogger logger, string screenId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped a cooler screen frame: {Reason}. Further frames dropped for the same reason are only counted.")]
    private static partial void LogRefused(ILogger logger, string reason);
}
