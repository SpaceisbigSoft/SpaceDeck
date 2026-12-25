using System.IO.Pipes;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Pipe;

/// <summary>
/// One connected UI client.
/// </summary>
/// <remarks>
/// Outgoing messages go through two lanes so a slow client can't stall the poll thread or lose a catalog:
/// control messages (hello, catalog, status, history) are queued in order, of a status only the newest
/// (<see cref="ControlQueue"/>); value frames
/// keep only the latest one. Value frames are only sent after the catalog they belong to.
/// <para>Any signed-in user can connect, so a session also guards the service against misbehaving clients: frames it
/// reads are small (<see cref="MaxClientFrameBytes"/>), a client may have only <see cref="MaxPendingHistory"/> history
/// answers outstanding (further requests wait until one is sent, so answers can't pile up), all clients together at
/// most <see cref="MaxPendingHistoryTotal"/> (so 32 clients can't hold gigabytes of answers), and a client that stops reading is dropped after <see cref="WriteTimeout"/> instead of
/// queueing answers in memory forever.</para>
/// <para>The stability logbook (<see cref="StabilityMessage"/>) goes out on the control lane too: after the catalog when
/// connecting, then whenever the stability monitor publishes (at most every few seconds).</para>
/// <para>Changes to machine-wide state (settings, min/max, cooler screen pictures, restarting the sensors or the cooler's
/// USB connection) are taken only from a client
/// <see cref="ClientAccess"/> allows, decided when it connected. Every collector status the client gets says whether it
/// may (<see cref="CollectorStatusMessage.ChangesRefused"/>), and a refused request is answered with that status, its
/// <see cref="CollectorStatusMessage.ConfigError"/> set to the reason (at most one such answer waits at a time).</para>
/// </remarks>
internal sealed partial class ClientSession
{
    /// <summary>
    /// Largest frame a client may send. Client messages are small (≤ 512 history ids, ≤ 10,000 reset ids, a cooler screen
    /// frame ≤ 256 KiB).
    /// </summary>
    internal const int MaxClientFrameBytes = 1024 * 1024;

    /// <summary>
    /// History requests a client may have outstanding (asked, answer not yet sent). The app usually has one or two;
    /// more wait (the read loop stops reading) instead of disconnecting it, so a burst of clicks doesn't drop the app.
    /// </summary>
    internal const int MaxPendingHistory = 8;

    /// <summary>
    /// History answers being prepared or waiting to be sent, across all clients (each can be several MB). Twice
    /// <see cref="MaxPendingHistory"/>: the app never has more than that many of its own outstanding, so it never waits
    /// on the CLI or a second app (a replay window talks to its own collector process). Requests over the limit wait
    /// for a slot; none is dropped.
    /// </summary>
    internal const int MaxPendingHistoryTotal = 2 * MaxPendingHistory;

    /// <summary>See <see cref="MaxPendingHistoryTotal"/>.</summary>
    private static readonly HistoryPlaces OwnHistory = new(MaxPendingHistoryTotal, queriesAtOnce: 2);

    /// <summary>
    /// Clients that may not change things (another signed-in user) share this instead, so theirs can't use up what the app of
    /// the user at the screen needs.
    /// </summary>
    private static readonly HistoryPlaces OthersHistory = new(MaxPendingHistory, queriesAtOnce: 1);

    /// <summary>The history slots a group of clients shares.</summary>
    private sealed class HistoryPlaces(int answers, int queriesAtOnce)
    {
        /// <summary>Answers being prepared or not yet sent.</summary>
        public SemaphoreSlim Answers { get; } = new(answers, answers);

        /// <summary>Queries running at once: disk reads are heavy.</summary>
        public SemaphoreSlim Queries { get; } = new(queriesAtOnce, queriesAtOnce);
    }

    /// <summary>Picked when the client connects, and kept: a slot goes back where it came from.</summary>
    private readonly HistoryPlaces _places;

    /// <summary>A client that hasn't taken a frame for this long has stopped reading and is disconnected.</summary>
    internal static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(30);

    private static readonly string ServerVersion =
        typeof(ClientSession).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private readonly int _id;
    private readonly NamedPipeServerStream _pipe;
    private readonly SensorHub _hub;
    private readonly ILogger _logger;
    private readonly bool _isLogged;
    private readonly ScreenRelay? _screens;
    private readonly IPipeClientAccess? _rules;

    /// <summary>What this client may change now: set on the read loop (a change request) and the poll thread (the user at
    /// the console changed), under <see cref="_accessLock"/>.</summary>
    private volatile ClientAccess _access;
    private readonly Lock _accessLock = new();
    private readonly ControlQueue _control = new();
    private readonly SemaphoreSlim _wake = new(0);
    private ValuesMessage? _latestValues;
    private int _sentCatalogVersion = -1;
    private readonly SemaphoreSlim _historySlots = new(MaxPendingHistory, MaxPendingHistory);

    /// <summary>Guards <see cref="_globalSlotsHeld"/> and <see cref="_closed"/>.</summary>
    private readonly Lock _historyLock = new();

    /// <summary><see cref="HistoryPlaces.Answers"/> this session holds: answers being prepared or not yet sent.</summary>
    private int _globalSlotsHeld;

    /// <summary>Set when the session ends: its global slots are given back, and no new ones are taken.</summary>
    private bool _closed;

    /// <summary>The client program's name for the screen status line, looked up at its first screen frame. Read loop only.</summary>
    private string? _senderName;

    /// <summary>The refusal answer queued and not yet written; null when none waits. Bounds what a refused client can queue.</summary>
    private CollectorStatusMessage? _queuedRefusal;

    /// <summary>The first refused request was logged (later ones aren't). Read loop only.</summary>
    private bool _refusalLogged;

    /// <param name="access">What this client may change, decided when it connected.</param>
    /// <param name="rules">Decides it again at each change request and when the console user changes; null keeps <paramref name="access"/>.</param>
    /// <param name="screens">Where cooler screen frames go; null = none (a replay), and frames are ignored.</param>
    /// <param name="isLogged">Whether its coming and going, and how it failed, goes in the log.</param>
    public ClientSession(int id, NamedPipeServerStream pipe, SensorHub hub, ILogger logger, ClientAccess access, ScreenRelay? screens = null,
        IPipeClientAccess? rules = null, bool isLogged = true)
    {
        ArgumentNullException.ThrowIfNull(access);
        _isLogged = isLogged;
        _places = access.ChangesRefused is null ? OwnHistory : OthersHistory;
        _rules = rules;
        _id = id;
        _pipe = pipe;
        _hub = hub;
        _logger = logger;
        _access = access;
        _screens = screens;
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (_isLogged)
        {
            LogConnected(_logger, _id, _access.Client, _access.ChangesRefused is null ? "may" : "may not");
        }

        // Hello first, then subscribe, then the snapshot: anything published in between is queued after Hello,
        // and the snapshot is never older than what a subscription delivered.
        EnqueueControl(new HelloMessage(ProtocolInfo.Version, ServerVersion, _hub.PollIntervalMs));
        _hub.CatalogChanged += OnCatalog;
        _hub.ValuesPublished += OnValues;
        _hub.StatusChanged += OnStatus;
        _hub.CollectorStatusChanged += OnCollectorStatus;
        _hub.StabilityChanged += OnStability;
        _hub.CoolerRestartChanged += OnCoolerRestart;

        try
        {
            var (catalog, values, statuses) = _hub.Snapshot();
            if (_hub.CoolerRestart is { } coolerRestart)
            {
                // Before the statuses: when the app reads that the cooler is silent, it knows this collector can restart it.
                EnqueueControl(coolerRestart);
            }

            if (_hub.CollectorStatus is { } collectorStatus)
            {
                EnqueueControl(ForThisClient(collectorStatus));
            }

            EnqueueControl(new SourceStatusMessage(statuses));
            EnqueueControl(new CatalogMessage(catalog));
            if (_hub.Stability is { } stability)
            {
                // May also arrive through the event (published meanwhile); a second copy only repeats the same state.
                EnqueueControl(stability);
            }

            if (values is not null)
            {
                OnValues(values);
            }

            var writer = WriteLoopAsync(cts.Token);
            var reader = ReadLoopAsync(cts.Token);
            await Task.WhenAny(writer, reader).ConfigureAwait(false);
            await cts.CancelAsync().ConfigureAwait(false);

            try
            {
                await Task.WhenAll(writer, reader).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // Normal disconnect or shutdown.
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Client went away.
        }
        catch (Exception ex)
        {
            if (_isLogged)
            {
                LogSessionFailed(_logger, ex, _id);
            }
        }
        finally
        {
            _hub.CatalogChanged -= OnCatalog;
            _hub.ValuesPublished -= OnValues;
            _hub.StatusChanged -= OnStatus;
            _hub.CollectorStatusChanged -= OnCollectorStatus;
            _hub.StabilityChanged -= OnStability;
            _hub.CoolerRestartChanged -= OnCoolerRestart;
            ReleaseAllGlobalHistorySlots(); // answers that will never be sent
            _screens?.ReleaseSender(_id); // the screens it sent to are free for the next sender
            await _pipe.DisposeAsync().ConfigureAwait(false);
            _wake.Dispose();
            _historySlots.Dispose();
            if (_isLogged)
            {
                LogDisconnected(_logger, _id);
            }
        }
    }

    /// <summary>
    /// "SpaceDeck", "spacedeck-cli (unverified)": the client's program (<see cref="PluginPipeClient.SenderNameOf"/>), or
    /// its session number when Windows can't say.
    /// </summary>
    private string SenderName() => _senderName ??= PluginPipeClient.SenderNameOf(_pipe, _id);

    private void OnCatalog(SensorCatalog catalog) => EnqueueControl(new CatalogMessage(catalog));

    private void OnStatus(SourceStatusEntry[] statuses) => EnqueueControl(new SourceStatusMessage(statuses));

    private void OnCollectorStatus(CollectorStatusMessage status) => EnqueueControl(ForThisClient(status));

    private void OnStability(StabilityMessage stability) => EnqueueControl(stability);

    private void OnCoolerRestart(CoolerRestartMessage state) => EnqueueControl(state);

    /// <summary>The status as this client gets it: with why it may not change anything, when it may not.</summary>
    private CollectorStatusMessage ForThisClient(CollectorStatusMessage status) =>
        _access.ChangesRefused is { } refused ? status with { ChangesRefused = refused } : status;

    /// <summary>
    /// May this client make the change it just asked for? Decided again each time; the client is told when the answer
    /// differs from what its last status said.
    /// </summary>
    private bool MayChange()
    {
        if (_rules is { } rules)
        {
            SetAccess(a => rules.Confirm(_pipe, a));
        }

        return _access.ChangesRefused is null;
    }

    private void SetAccess(Func<ClientAccess, ClientAccess> decide)
    {
        string? before;
        ClientAccess after;
        lock (_accessLock)
        {
            before = _access.ChangesRefused;
            try
            {
                after = decide(_access);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or ObjectDisposedException or System.Security.SecurityException)
            {
                after = _access with { ChangesRefused = PipeClientRules.Unidentified };
            }

            _access = after;
        }

        if (before == after.ChangesRefused)
        {
            return;
        }

        LogAccessChanged(_logger, _id, after.Client, after.ChangesRefused is null ? "may" : "may not");
        if (_hub.CollectorStatus is { } status)
        {
            EnqueueControl(ForThisClient(status));
        }
    }

    /// <summary>
    /// A settings change or min/max reset from a client that may not make it: not applied. The client gets the current
    /// status with the reason as <see cref="CollectorStatusMessage.ConfigError"/> (the app shows it and puts its switches
    /// back), unless such an answer is still waiting to be written. The first one per session is logged.
    /// </summary>
    private void RefuseChange(string request)
    {
        if (!_refusalLogged && _isLogged)
        {
            _refusalLogged = true;
            LogChangeRefused(_logger, _id, request, _access.Client);
        }

        if (_hub.CollectorStatus is { } status)
        {
            var answer = ForThisClient(status) with { ConfigError = _access.ChangesRefused };
            if (Interlocked.CompareExchange(ref _queuedRefusal, answer, null) is null)
            {
                EnqueueControl(answer);
            }
        }
    }

    private void OnValues(ValuesMessage values)
    {
        Interlocked.Exchange(ref _latestValues, values);
        Wake();

        // Once a poll: a switch of users (or a return from Remote Desktop) changes what the app may do while it stays connected.
        if (_rules is { } rules)
        {
            SetAccess(rules.Refresh);
        }
    }

    private void EnqueueControl(IProtocolMessage message)
    {
        _control.Enqueue(message);
        Wake();
    }

    private void Wake()
    {
        try
        {
            // Cap the count: one pending wake is enough, the loop drains everything each time.
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Session is closing.
        }
    }

    private async Task WriteLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await _wake.WaitAsync(token).ConfigureAwait(false);

            while (_control.TryTake() is { } message)
            {
                if (message is CatalogMessage catalog)
                {
                    // The connect-time snapshot can land behind a newer catalog the event delivered (published between
                    // Snapshot() and the enqueue). Versions only grow within a collector run, so never step back: values
                    // carry the newer version and would all be dropped.
                    if (catalog.Catalog.Version < _sentCatalogVersion)
                    {
                        continue;
                    }

                    _sentCatalogVersion = catalog.Catalog.Version;
                }

                await WriteFrameAsync(message, token).ConfigureAwait(false);
                if (message is HistoryResponse)
                {
                    _historySlots.Release();
                    ReturnGlobalHistorySlot();
                }
                else if (message is CollectorStatusMessage written)
                {
                    Interlocked.CompareExchange(ref _queuedRefusal, null, written); // the next refusal may be answered
                }
            }

            var values = Interlocked.Exchange(ref _latestValues, null);
            if (values is not null && values.CatalogVersion == _sentCatalogVersion)
            {
                await WriteFrameAsync(values, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Writes one frame; a client that doesn't take it within <see cref="WriteTimeout"/> ends the session.</summary>
    private async Task WriteFrameAsync(IProtocolMessage message, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(WriteTimeout);
        try
        {
            await FrameCodec.WriteAsync(_pipe, message, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            if (_isLogged)
            {
                LogNotReading(_logger, _id);
            }

            throw new IOException("The client stopped reading.");
        }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            IProtocolMessage? message;
            try
            {
                message = await FrameCodec.ReadAsync(_pipe, MaxClientFrameBytes, token).ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                return; // not a client of ours: disconnected without a word, or any program could fill the log
            }

            switch (message)
            {
                case null:
                    return; // client disconnected

                case SetConfigRequest when !MayChange():
                    RefuseChange(nameof(SetConfigRequest));
                    break;

                case ResetMinMaxRequest when !MayChange():
                    RefuseChange(nameof(ResetMinMaxRequest));
                    break;

                case RestartSensorsRequest when !MayChange():
                    RefuseChange(nameof(RestartSensorsRequest));
                    break;

                case RestartCoolerUsbRequest when !MayChange():
                    RefuseChange(nameof(RestartCoolerUsbRequest));
                    break;

                case ScreenFrameRequest when !MayChange():
                    // The app doesn't send while refused (it shows why instead); counted as dropped, never answered.
                    _screens?.RefuseNotAllowed();
                    break;

                case SetCalculatedRequest when !MayChange():
                    // Sent by the app itself, not by a press: nothing to tell the user. Without it, history is worked out from averages.
                    break;

                case SetCalculatedRequest calculated:
                    _hub.RequestCalculated(calculated.Columns);
                    break;

                case HistoryRequest request:
                    // Asking faster than the answers are sent: wait for a slot instead of queueing more answers in
                    // the service's memory. Cancelled when the session ends.
                    await _historySlots.WaitAsync(token).ConfigureAwait(false);

                    // Disk reads can take a moment: answer off the read loop so other requests keep flowing.
                    _ = Task.Run(() => AnswerHistoryAsync(request, token), token);
                    break;

                case ResetMinMaxRequest reset:
                    LogResetRequested(_logger, _id, reset.SensorIds?.Length);
                    _hub.RequestResetMinMax(reset.SensorIds is null ? null : [.. reset.SensorIds.Where(id => id is not null).Take(10_000)]);
                    break;

                case ScreenFrameRequest frame:
                    // Checked, kept to one sender per screen, rate-limited and kept (newest only) by the relay; never answered.
                    _screens?.Submit(frame, _id, SenderName());
                    break;

                case RestartSensorsRequest:
                    LogRestartSensorsRequested(_logger, _id);
                    _hub.RequestRestartSensors();
                    break;

                case RestartCoolerUsbRequest press:
                    // Logged by the restarter, which knows what is only a repetition.
                    _hub.RequestCoolerUsbRestart(new CoolerRestartPress(press.SentUnixMs, $"client {_id}, {_access.Client}", MayChange));
                    break;

                case SetConfigRequest config:
                    LogConfigRequested(_logger, _id, config.PollIntervalMs, config.StorageEnabled, config.NetworkEnabled, config.ControllersEnabled,
                        config.MemoryTemperaturesEnabled, config.GpuEnabled, config.Persist);
                    _hub.RequestConfig(config);
                    break;

                default:
                    // Server-to-client message types sent by a client are ignored.
                    break;
            }
        }
    }

    private async Task AnswerHistoryAsync(HistoryRequest request, CancellationToken token)
    {
        // A slot is held from here until the answer is sent (WriteLoopAsync) or the session ends.
        try
        {
            await _places.Answers.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return; // session closing
        }

        lock (_historyLock)
        {
            if (_closed)
            {
                _places.Answers.Release();
                return;
            }

            _globalSlotsHeld++;
        }

        try
        {
            await _places.Queries.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ReturnGlobalHistorySlot(); // no answer will come
            return; // session closing
        }

        try
        {
            EnqueueControl(HistoryQuery.Answer(_hub, request, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) // any failure must still answer, or the client waits
        {
            LogHistoryFailed(_logger, ex, _id);
            EnqueueControl(new HistoryResponse(request.RequestId, [], [], []));
        }
        finally
        {
            _places.Queries.Release();
        }
    }

    /// <summary>Gives back one of this session's global history slots (an answer was sent, or none will come).</summary>
    private void ReturnGlobalHistorySlot()
    {
        lock (_historyLock)
        {
            if (_globalSlotsHeld > 0)
            {
                _globalSlotsHeld--;
                _places.Answers.Release();
            }
        }
    }

    /// <summary>The session ended: every slot it holds goes back, and requests still being answered take no new one.</summary>
    private void ReleaseAllGlobalHistorySlots()
    {
        lock (_historyLock)
        {
            _closed = true;
            if (_globalSlotsHeld > 0)
            {
                _places.Answers.Release(_globalSlotsHeld);
                _globalSlotsHeld = 0;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client {Id} stopped reading; disconnecting it.")]
    private static partial void LogNotReading(ILogger logger, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} reset min/max ({Count} sensors; empty = all).")]
    private static partial void LogResetRequested(ILogger logger, int id, int? count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} asked to restart the sensors.")]
    private static partial void LogRestartSensorsRequested(ILogger logger, int id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client {Id}: history query failed.")]
    private static partial void LogHistoryFailed(ILogger logger, Exception ex, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} connected ({Client}; {May} change settings, min/max and cooler screens).")]
    private static partial void LogConnected(ILogger logger, int id, string client, string may);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client {Id} ({Client}) may not change settings, min/max or cooler screens; refused its {Request} (further refusals of this client are not logged).")]
    private static partial void LogChangeRefused(ILogger logger, int id, string request, string client);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} ({Client}) {May} change settings, min/max and cooler screens from now on.")]
    private static partial void LogAccessChanged(ILogger logger, int id, string client, string may);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} disconnected.")]
    private static partial void LogDisconnected(ILogger logger, int id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client {Id} requested config: interval {IntervalMs}, storage {Storage}, network {Network}, controllers {Controllers}, memory temperatures {Memory}, graphics cards {Gpus}, save {Persist}.")]
    private static partial void LogConfigRequested(ILogger logger, int id, int? intervalMs, bool? storage, bool? network, bool? controllers, bool? memory, bool? gpus, bool persist);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client {Id} session failed.")]
    private static partial void LogSessionFailed(ILogger logger, Exception ex, int id);
}
