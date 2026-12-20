using System.IO.Pipes;

namespace SpaceDeck.Collector.Pipe;

/// <summary>What an app-pipe client may do right now (<see cref="IPipeClientAccess"/>).</summary>
/// <param name="ChangesRefused">
/// Null if the client may change machine-wide state: collector settings (<c>SetConfigRequest</c>), min/max
/// (<c>ResetMinMaxRequest</c>) and cooler screen pictures (<c>ScreenFrameRequest</c>). Otherwise why not, in words the
/// app shows (<c>CollectorStatusMessage.ChangesRefused</c>).
/// </param>
/// <param name="Client">Who connected, for the log ("session 1 (console)", "SYSTEM").</param>
/// <param name="Token">The client's account, kept so the rule can be applied again when the user at the console changes.</param>
/// <param name="IsVerified">The token came from the connection itself, not from the client's process id.</param>
public sealed record ClientAccess(string? ChangesRefused, string Client, PipeClientToken? Token = null, bool IsVerified = false);

/// <summary>Decides what an app-pipe client may do. Swappable for tests.</summary>
public interface IPipeClientAccess
{
    /// <summary>Called when a connection is accepted and before anything is read from it.</summary>
    ClientAccess Decide(NamedPipeServerStream pipe);

    /// <summary>
    /// The same decision with today's console user (someone may have switched users or left Remote Desktop). Cheap: asks
    /// Windows for the console session only. Any thread.
    /// </summary>
    ClientAccess Refresh(ClientAccess access) => access;

    /// <summary>
    /// The decision that counts for a change: called after the request was read, when Windows lets the collector see
    /// the account behind the connection itself.
    /// </summary>
    ClientAccess Confirm(NamedPipeServerStream pipe, ClientAccess access) => Refresh(access);
}

/// <summary>
/// Production rule (<see cref="PipeClientRules.StateChangeRefusal"/>): SYSTEM, an elevated administrator, the
/// collector's own account, or the user in the active console session may change things; any other signed-in user
/// may only read (sensors, history, status).
/// </summary>
public sealed class ConsoleUserOrAdminAccess : IPipeClientAccess
{
    private readonly string? _collectorUserSid = PipeClientIdentity.CurrentUserSid();

    public ClientAccess Decide(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var token = PipeClientIdentity.ReadConnection(pipe);
        return Apply(token ?? PipeClientIdentity.Read(pipe), isVerified: token is not null);
    }

    public ClientAccess Refresh(ClientAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        var refusal = PipeClientRules.StateChangeRefusal(access.Token, _collectorUserSid, PipeClientIdentity.ActiveConsoleSessionId());
        return refusal == access.ChangesRefused ? access : Apply(access.Token, access.IsVerified);
    }

    public ClientAccess Confirm(NamedPipeServerStream pipe, ClientAccess access)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        ArgumentNullException.ThrowIfNull(access);

        // The account found through the process id is good enough to show, not to act on.
        return access.IsVerified ? Refresh(access)
            : PipeClientIdentity.ReadConnection(pipe) is { } token ? Apply(token, isVerified: true)
            : Apply(null, isVerified: false);
    }

    private ClientAccess Apply(PipeClientToken? client, bool isVerified)
    {
        var console = PipeClientIdentity.ActiveConsoleSessionId();
        return new ClientAccess(PipeClientRules.StateChangeRefusal(client, _collectorUserSid, console),
            PipeClientRules.Describe(client, console), client, isVerified);
    }
}
