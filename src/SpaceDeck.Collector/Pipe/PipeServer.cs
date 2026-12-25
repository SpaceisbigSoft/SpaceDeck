using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;

namespace SpaceDeck.Collector.Pipe;

/// <summary>
/// Accepts UI clients on <c>\\.\pipe\SpaceDeck</c> and runs a <see cref="ClientSession"/> for each.
/// </summary>
/// <remarks>
/// Access: any signed-in (authenticated) user may connect and read/write messages; only SYSTEM, administrators
/// and the account running the collector can create pipe instances. The first instance is created with
/// FirstPipeInstance so another process can't squat on the name before us; after that a listening or connected
/// instance always holds the name. At most <see cref="MaxSessions"/> clients are served at once, a part of them for one account
/// (<see cref="ClientPlaces"/>); others are disconnected right away.
/// <para>Network sign-ins are refused on every pipe (<see cref="CreateServer"/>): the collector serves this PC only.</para>
/// <para>What a client may change is decided when it connects and again at each change it asks for
/// (<see cref="IPipeClientAccess"/>): every client may read, but only SYSTEM, an elevated administrator, the collector's own account or the user at the console may
/// change collector settings, reset min/max or send cooler screen pictures.</para>
/// </remarks>
public sealed partial class PipeServer : BackgroundService
{
    /// <summary>Clients served at once (the app, the CLI…). Bounds what a flood of connections can cost; who gets one: <see cref="ClientPlaces"/>.</summary>
    internal const int MaxSessions = 32;

    /// <summary>When another process owns a pipe name at start, how often to try for it again.</summary>
    internal static readonly TimeSpan TakenRetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>Clients whose coming and going is logged in an hour: one that keeps reconnecting mustn't fill the day's log.</summary>
    private const int LoggedClientsPerHour = 200;

    private readonly SensorHub _hub;
    private readonly ILogger<PipeServer> _logger;
    private readonly string _pipeName;
    private readonly ScreenRelay? _screens;
    private readonly IPipeClientAccess _access;
    private int _nextSessionId;

    /// <param name="screens">Takes cooler screen frames from clients; null (a replay) ignores them.</param>
    /// <param name="access">Decides what each client may change; null = <see cref="ConsoleUserOrAdminAccess"/>.</param>
    public PipeServer(SensorHub hub, IOptions<CollectorOptions> options, ILogger<PipeServer> logger, ScreenRelay? screens = null,
        IPipeClientAccess? access = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _hub = hub;
        _logger = logger;
        _pipeName = options.Value.PipeName;
        _screens = screens;
        _access = access ?? new ConsoleUserOrAdminAccess();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sessions = new List<(Task Task, ClientAccess Access)>();
        var logged = new HourlyLogLimit(LoggedClientsPerHour, TimeProvider.System);
        var first = true;
        var full = false;
        var taken = false;

        // A client turned away (no place for it), or an instance whose wait failed. It is closed only once the next listening instance
        // exists, so the pipe name is never without an instance of ours (another process could take it over).
        NamedPipeServerStream? rejected = null;
        LogListening(_logger, _pipeName);

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = CreateServer(_pipeName, first);
                first = false;
                if (taken)
                {
                    taken = false;
                    LogPipeFree(_logger, _pipeName);
                }
            }
            catch (Exception ex) when (first && ex is IOException or UnauthorizedAccessException)
            {
                // Another collector, or a program squatting on the name. It may leave: keep trying (still as the first
                // instance, so this never joins another process's pipe), or the app couldn't connect until a restart.
                if (!taken)
                {
                    taken = true;
                    LogPipeTaken(_logger, ex, _pipeName);
                }

                await Task.Delay(TakenRetryDelay, stoppingToken).ConfigureAwait(false);
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Transient (e.g. instance limit); back off briefly.
                LogCreateFailed(_logger, ex);
                await Task.Delay(1000, stoppingToken).ConfigureAwait(false);
                continue;
            }

            if (rejected is not null)
            {
                await rejected.DisposeAsync().ConfigureAwait(false);
                rejected = null;
            }

            try
            {
                await server.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                LogCreateFailed(_logger, ex);
                rejected = server;
                await Task.Delay(100, stoppingToken).ConfigureAwait(false); // an error that stays mustn't spin
                continue;
            }

            sessions.RemoveAll(s => s.Task.IsCompleted);
            var access = Decide(server);
            if (!ClientPlaces.HasPlace([.. sessions.Select(s => s.Access)], access, MaxSessions))
            {
                if (!full && logged.TryTake())
                {
                    full = true;
                    LogTooManyClients(_logger, sessions.Count, access.Client);
                }

                rejected = server;
                continue;
            }

            full = false;
            var id = Interlocked.Increment(ref _nextSessionId);
            if (logged.TakeLeftOut() is > 0 and var leftOut)
            {
                LogClientsLeftOut(_logger, leftOut);
            }

            var session = new ClientSession(id, server, _hub, _logger, access, _screens, _access, isLogged: logged.TryTake());
            sessions.Add((session.RunAsync(stoppingToken), access));
        }

        if (rejected is not null)
        {
            await rejected.DisposeAsync().ConfigureAwait(false);
        }

        try
        {
            await Task.WhenAll(sessions.Select(s => s.Task)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Sessions log their own failures; shutdown proceeds regardless.
        }
    }

    /// <summary>What the client just accepted may change; a decision that fails refuses changes (it never ends the session).</summary>
    private ClientAccess Decide(NamedPipeServerStream server)
    {
        try
        {
            return _access.Decide(server);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ObjectDisposedException or System.Security.SecurityException)
        {
            return new ClientAccess(PipeClientRules.Unidentified, "account unknown");
        }
    }

    /// <summary>
    /// Creates one instance of a collector pipe with the access described on the class. The FanControl pipes (plugin
    /// and screen) use it with fewer instances and <paramref name="authenticatedUsers"/> false: only SYSTEM,
    /// administrators and the collector's own account may connect (FanControl runs elevated or as a service), so the
    /// kernel turns everyone else away before the collector looks at them.
    /// </summary>
    internal static NamedPipeServerStream CreateServer(string pipeName, bool firstInstance,
        int maxInstances = NamedPipeServerStream.MaxAllowedServerInstances, bool authenticatedUsers = true)
    {
        var security = new PipeSecurity();

        // Windows offers named pipes to other PCs through file sharing. Nobody needs that here, and a client's process id
        // can be made up over that route, so every network sign-in is refused (through \\localhost too). Programs on this PC,
        // services included, don't carry the network group.
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));
        if (authenticatedUsers)
        {
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                PipeAccessRights.ReadWrite,
                AccessControlType.Allow));
        }

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        // The account running the collector (SYSTEM as a service; you when debugging) must be able to add instances.
        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (identity.User is { } user)
            {
                security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            }
        }

        var options = PipeOptions.Asynchronous | (firstInstance ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            maxInstances,
            PipeTransmissionMode.Byte,
            options,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Listening on named pipe '{PipeName}'.")]
    private static partial void LogListening(ILogger logger, string pipeName);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Named pipe '{PipeName}' is already owned by another process, so the app can't connect until it is free (tried every 5 s). Is another collector running?")]
    private static partial void LogPipeTaken(ILogger logger, Exception ex, string pipeName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Named pipe '{PipeName}' is free again; the app can connect.")]
    private static partial void LogPipeFree(ILogger logger, string pipeName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} clients are connected and there is no place for another one of its account ({Client}); turning such clients away until one leaves.")]
    private static partial void LogTooManyClients(ILogger logger, int count, string client);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} more clients connected in the last hour weren't logged.")]
    private static partial void LogClientsLeftOut(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create or connect a pipe instance.")]
    private static partial void LogCreateFailed(ILogger logger, Exception ex);
}
