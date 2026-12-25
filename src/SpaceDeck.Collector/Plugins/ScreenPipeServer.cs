using System.IO.Pipes;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// Hosts <c>\\.\pipe\SpaceDeck.Screen</c> (<c>docs/SCREEN-PIPE.md</c> §3): SpaceDeck's FanControl plugin connects and
/// reads cooler screen frames, which it sends to the cooler. Collector → plugin only; nothing the client sends is accepted.
/// </summary>
/// <remarks>
/// <para>Access and instances as the plugin pipe (<see cref="PluginPipeServer"/>): SYSTEM, administrators and the
/// collector's own account only, FirstPipeInstance, at most <see cref="MaxInstances"/> instances, and the same client check
/// (<see cref="PluginPipeClient"/>: FanControl in a folder no untrusted account can write to, running as SYSTEM or
/// elevated) before a byte is written. One client at a time: a newly verified connection
/// replaces the older one (the newest is the live FanControl).</para>
/// <para>Frames come from <see cref="ScreenRelay.Mailbox"/>: each is written once, the newest per screen, never one older
/// than 5 s, and paced by <see cref="ScreenPipePacer"/>: written the moment a token is there, at most 30 a second in all
/// on average and 6 at once (the plugin disconnects above 30 a second on average). A client that doesn't take a frame
/// within <see cref="WriteTimeout"/>, or writes anything, is disconnected.</para>
/// </remarks>
public sealed partial class ScreenPipeServer : BackgroundService
{
    internal const int MaxInstances = 2;

    /// <summary>A frame not taken by the client within this long ends the connection (the plugin reads all the time).</summary>
    internal static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long the collector's stop waits at most for the black picture to be written.</summary>
    private static readonly TimeSpan LastPictureLimit = TimeSpan.FromSeconds(1);

    /// <summary>Then this long for the plugin to read it, before the pipe closes.</summary>
    private static readonly TimeSpan LastPictureWrite = TimeSpan.FromMilliseconds(250);

    private const int MaxLoggedReasons = 1000;

    private readonly ScreenRelay _relay;
    private readonly IPluginClientVerifier _verifier;
    private readonly ILogger<ScreenPipeServer> _logger;
    private readonly string _pipeName;
    private readonly TimeProvider _time;

    /// <summary>Guards <see cref="_current"/> and <see cref="_loggedReasons"/>.</summary>
    private readonly Lock _gate = new();

    /// <summary>Reasons logged so far, per kind (create, connect, rejected, failed), so one kind can't use up another's room.</summary>
    private readonly Dictionary<string, HashSet<string>> _loggedReasons = new(StringComparer.Ordinal);
    private Connection? _current;
    private long _nextConnectionId;

    /// <summary>Pipe instances of ours that exist (listening or connected).</summary>
    private readonly PipeInstances _instances = new();

    /// <param name="pipeName">Tests pass a unique name; the collector uses <see cref="ScreenPipeProtocol.PipeName"/>.</param>
    public ScreenPipeServer(ScreenRelay relay, IPluginClientVerifier verifier, ILogger<ScreenPipeServer> logger,
        string? pipeName = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(relay);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(logger);
        _relay = relay;
        _verifier = verifier;
        _logger = logger;
        _pipeName = pipeName ?? ScreenPipeProtocol.PipeName;
        _time = timeProvider ?? TimeProvider.System;
        relay.Mailbox.FrameReady += WakeCurrent;
    }

    /// <summary>One verified connection. <see cref="Wake"/> is released when a frame is waiting.</summary>
    private sealed class Connection(long id, CancellationTokenSource cancellation) : IDisposable
    {
        public long Id { get; } = id;

        public CancellationTokenSource Cancellation { get; } = cancellation;

        public SemaphoreSlim Wake { get; } = new(0, 1);

        public void Signal()
        {
            try
            {
                if (Wake.CurrentCount == 0)
                {
                    Wake.Release();
                }
            }
            catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
            {
                // Already signalled, or the connection just ended.
            }
        }

        public void Dispose() => Wake.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connections = new List<Task>();
        var started = false;

        // An instance whose wait for a client failed (e.g. a client that left before it was connected). It is closed
        // only once the next listening instance exists, so a failure never leaves the name without an instance of ours.
        NamedPipeServerStream? failed = null;
        LogListening(_logger, _pipeName);
        var idle = RestIdleScreensAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;

            // FirstPipeInstance whenever we hold no instance at all, so another process can't have taken the name in a gap.
            var first = _instances.Count == 0;
            try
            {
                server = PipeServer.CreateServer(_pipeName, first, MaxInstances, authenticatedUsers: false);
            }
            catch (UnauthorizedAccessException ex) when (!started)
            {
                // Another collector, or a program squatting on the name. It may leave: keep trying, still with
                // FirstPipeInstance, or the plugin could never connect until the service restarts.
                if (FirstTime("taken", _pipeName))
                {
                    LogPipeTaken(_logger, ex, _pipeName);
                }

                if (!await DelayAsync(PipeServer.TakenRetryDelay, stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                continue;
            }
            catch (Exception ex)
            {
                if (failed is not null && _instances.Count >= MaxInstances)
                {
                    // Every instance is taken: the failed one and a connected one, which holds the name. The failed one
                    // makes room for the next listener.
                    await _instances.CloseAsync(failed).ConfigureAwait(false);
                    failed = null;
                    continue;
                }

                // Usually all instances are connected (FanControl's app and service overlapping) until the older one is
                // replaced or times out: expected, so it isn't logged. Anything else is logged once.
                if (_instances.Count < MaxInstances && FirstTime("create", ex.Message))
                {
                    LogCreateFailed(_logger, ex);
                }

                // Back the moment an instance is closed (so the name is held again at once), or after a moment.
                if (!await _instances.WaitForCloseAsync(TimeSpan.FromMilliseconds(500), stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                continue;
            }

            started = true;
            _instances.Created();
            if (failed is not null)
            {
                await _instances.CloseAsync(failed).ConfigureAwait(false);
                failed = null;
            }

            try
            {
                await server.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (stoppingToken.IsCancellationRequested)
                {
                    await _instances.CloseAsync(server).ConfigureAwait(false);
                    break;
                }

                if (FirstTime("connect", ex.Message))
                {
                    LogCreateFailed(_logger, ex);
                }

                // Kept (it still holds the name) until the next listener exists; a short pause so a persistent error
                // can't spin.
                failed = server;
                if (!await DelayAsync(TimeSpan.FromMilliseconds(100), stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                continue;
            }

            connections.RemoveAll(t => t.IsCompleted);
            var id = Interlocked.Increment(ref _nextConnectionId);
            connections.Add(Task.Run(() => ServeAsync(id, server, stoppingToken), CancellationToken.None));
        }

        if (failed is not null)
        {
            await _instances.CloseAsync(failed).ConfigureAwait(false);
        }

        try
        {
            await Task.WhenAll(connections).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Connections log their own failures; shutdown proceeds regardless.
        }

        await idle.ConfigureAwait(false);
    }

    /// <summary>
    /// The cooler keeps the last frame for good, so the last thing it gets is a black picture, not numbers that grow old.
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_relay.RestAllAndStop())
            {
                var started = _time.GetTimestamp();
                while (_relay.IsRestPending && _relay.IsConnected && _time.GetElapsedTime(started) < LastPictureLimit)
                {
                    await Task.Delay(20, cancellationToken).ConfigureAwait(false);
                }

                await Task.Delay(LastPictureWrite, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Windows is in a hurry: stop without it.
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RestIdleScreensAsync(CancellationToken stoppingToken)
    {
        while (await DelayAsync(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false))
        {
            _relay.RestIdleScreens();
        }
    }

    public override void Dispose()
    {
        _instances.Dispose();
        base.Dispose();
    }

    private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Checks the client, takes over from the previous one, then writes frames until it leaves or is replaced.</summary>
    private async Task ServeAsync(long id, NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var connection = new Connection(id, cancellation);
        var processId = 0;
        try
        {
            var rejected = PluginPipeClient.Check(pipe, _verifier, out processId);
            if (rejected is null)
            {
                TakeOver(connection);
                rejected = await RunAsync(connection, pipe, cancellation.Token).ConfigureAwait(false);
            }

            if (rejected is null)
            {
                LogClientLeft(_logger, id);
            }
            else if (FirstTime("rejected", rejected))
            {
                LogClientRejected(_logger, id, processId, rejected);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Replaced by a newer connection, service stopping, or the client went away mid-write.
            LogClientLeft(_logger, id);
        }
        catch (Exception ex)
        {
            if (FirstTime("failed", $"{ex.GetType().FullName}: {ex.Message}"))
            {
                LogConnectionFailed(_logger, ex, id);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_current == connection)
                {
                    _current = null;
                    _relay.SetConnected(false);
                }
            }

            await _instances.CloseAsync(pipe).ConfigureAwait(false);
        }
    }

    /// <summary>This verified connection gets the frames from now on; an older one is closed.</summary>
    private void TakeOver(Connection connection)
    {
        Connection? replaced;
        lock (_gate)
        {
            // An older connection can get here last, when its check took longer: the newest is the live FanControl.
            if (_current is { } current && current.Id > connection.Id)
            {
                connection.Cancellation.Cancel();
            }

            connection.Cancellation.Token.ThrowIfCancellationRequested();
            replaced = _current;
            _current = connection;
            _relay.SetConnected(true);
        }

        LogClientConnected(_logger, connection.Id);
        connection.Signal(); // frames may already be waiting
        if (replaced is not null)
        {
            LogReplaced(_logger, replaced.Id, connection.Id);
            try
            {
                replaced.Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // It ended on its own meanwhile.
            }
        }
    }

    private void WakeCurrent()
    {
        Connection? current;
        lock (_gate)
        {
            current = _current;
        }

        current?.Signal();
    }

    /// <summary>
    /// Writes frames until the client closes the pipe (null) or breaks a rule (the reason). A read runs alongside: the
    /// client never writes, so it only ends when the client goes away (or sends something it mustn't).
    /// </summary>
    private async Task<string?> RunAsync(Connection connection, NamedPipeServerStream pipe, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var reader = WatchForCloseAsync(pipe, stop.Token);
        var writer = WriteFramesAsync(connection, pipe, stop.Token);
        var finished = await Task.WhenAny(reader, writer).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(reader, writer).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The other half, stopped because this one finished.
        }

        token.ThrowIfCancellationRequested(); // replaced or stopping: not a rejection
        return finished.IsCompletedSuccessfully ? await finished.ConfigureAwait(false) : null;
    }

    /// <summary>Null when the client closed the pipe; a reason when it wrote to it.</summary>
    private static async Task<string?> WatchForCloseAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        var buffer = new byte[1];
        try
        {
            var read = await pipe.ReadAsync(buffer, token).ConfigureAwait(false);
            return read == 0 ? null : "the client wrote to the screen pipe (it is collector → plugin only)";
        }
        catch (IOException)
        {
            return null; // broken pipe: the client went away
        }
    }

    private async Task<string?> WriteFramesAsync(Connection connection, NamedPipeServerStream pipe, CancellationToken token)
    {
        var pacer = new ScreenPipePacer(_relay.Mailbox, _time);
        while (true)
        {
            await connection.Wake.WaitAsync(token).ConfigureAwait(false);
            while (true)
            {
                if (pacer.TryTake(out var wait) is not { } frame)
                {
                    if (wait == TimeSpan.Zero)
                    {
                        break; // nothing waiting: until the next frame wakes the writer
                    }

                    // No token yet: back when one is due. The timer may round that up, but the frame waits in its slot
                    // (replaced by any newer one) and goes out then, so nothing is lost at up to 30 a second.
                    await Task.Delay(wait, _time, token).ConfigureAwait(false);
                    continue;
                }

                var message = ScreenPipeProtocol.Encode(frame.ScreenId, frame.Jpeg);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(WriteTimeout);
                    try
                    {
                        await pipe.WriteAsync(message, timeout.Token).ConfigureAwait(false);
                        await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        return "the client didn't take a frame for 10 seconds";
                    }
                }

                _relay.CountSent(frame);
            }
        }
    }

    private bool FirstTime(string kind, string reason)
    {
        lock (_gate)
        {
            if (!_loggedReasons.TryGetValue(kind, out var reasons))
            {
                reasons = new HashSet<string>(StringComparer.Ordinal);
                _loggedReasons.Add(kind, reasons);
            }

            return reasons.Count < MaxLoggedReasons && reasons.Add(reason);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Listening for FanControl's screen client on named pipe '{PipeName}'.")]
    private static partial void LogListening(ILogger logger, string pipeName);

    [LoggerMessage(Level = LogLevel.Error, Message = "Named pipe '{PipeName}' is already owned by another process; cooler screens are off until it is free (tried every 5 s). Is another collector running?")]
    private static partial void LogPipeTaken(ILogger logger, Exception ex, string pipeName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create or connect a screen pipe instance (further identical errors are not logged).")]
    private static partial void LogCreateFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Screen client {Id} (process {ProcessId}) disconnected: {Reason}. Further identical rejections are not logged.")]
    private static partial void LogClientRejected(ILogger logger, long id, int processId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Screen client {Id} connected.")]
    private static partial void LogClientConnected(ILogger logger, long id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Screen client {OldId} is replaced by client {NewId}.")]
    private static partial void LogReplaced(ILogger logger, long oldId, long newId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Screen client {Id} disconnected.")]
    private static partial void LogClientLeft(ILogger logger, long id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Screen client {Id} failed (further identical errors are not logged).")]
    private static partial void LogConnectionFailed(ILogger logger, Exception ex, long id);
}
