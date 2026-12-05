using System.IO.Pipes;

namespace SpaceDeck.Collector.Pipe;

/// <summary>What an app-pipe client may do, decided once when it connects (<see cref="IPipeClientAccess"/>).</summary>
/// <param name="ChangesRefused">
/// Null if the client may change machine-wide state: collector settings (<c>SetConfigRequest</c>), min/max
/// (<c>ResetMinMaxRequest</c>) and cooler screen pictures (<c>ScreenFrameRequest</c>). Otherwise why not, in words the
/// app shows (<c>CollectorStatusMessage.ChangesRefused</c>).
/// </param>
/// <param name="Client">Who connected, for the log ("session 1 (console)", "SYSTEM").</param>
public readonly record struct ClientAccess(string? ChangesRefused, string Client);

/// <summary>Decides what an app-pipe client may do. Swappable for tests.</summary>
public interface IPipeClientAccess
{
    /// <summary>Called once per connection, right after it is accepted and before anything is read from it.</summary>
    ClientAccess Decide(NamedPipeServerStream pipe);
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
        var client = PipeClientIdentity.Read(pipe);
        var console = PipeClientIdentity.ActiveConsoleSessionId();
        return new ClientAccess(PipeClientRules.StateChangeRefusal(client, _collectorUserSid, console), PipeClientRules.Describe(client, console));
    }
}
