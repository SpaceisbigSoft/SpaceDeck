using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;

namespace SpaceDeck.Collector.Pipe;

/// <summary>
/// What the collector knows about the Windows account at the other end of one of its pipes, read from the client's
/// token (<see cref="PipeClientIdentity.Read"/>). Plain data, so the rules (<see cref="PipeClientRules"/>) are tested
/// without real tokens.
/// </summary>
/// <param name="UserSid">The token's user, e.g. <c>S-1-5-18</c> for SYSTEM; null if Windows didn't say.</param>
/// <param name="IsElevated">An elevated token: Windows says so (<c>TokenElevation</c>), or the Administrators group is
/// enabled in it (an administrator with UAC off). A UAC-filtered administrator token is neither.</param>
/// <param name="SessionId">The Windows session the token belongs to (0 = services).</param>
public readonly record struct PipeClientToken(string? UserSid, bool IsElevated, uint SessionId)
{
    /// <summary>The token is LocalSystem's.</summary>
    public bool IsSystem => string.Equals(UserSid, PipeClientRules.LocalSystemSid, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Who may do what on the collector's pipes. Pure: the caller reads the token (<see cref="PipeClientIdentity"/>) and
/// the active console session.
/// </summary>
public static class PipeClientRules
{
    public const string LocalSystemSid = "S-1-5-18";

    /// <summary><c>WTSGetActiveConsoleSessionId</c> when no session is attached to the console (e.g. while switching).</summary>
    public const uint NoConsoleSession = uint.MaxValue;

    /// <summary>Shown by the app (Settings, min/max reset, cooler screens, restore) for a client in another session.</summary>
    public const string NotConsoleUser =
        "The collector takes changes (sensor settings, min/max resets, cooler screen pictures) only from the user signed in at this PC's screen or from a program run as administrator. This SpaceDeck runs in another Windows session (Remote Desktop or another signed-in user).";

    /// <summary>Shown by the app when the collector couldn't read the client's token at all.</summary>
    public const string Unidentified =
        "The collector couldn't tell which Windows account this program runs as, so it takes no changes (sensor settings, min/max resets, cooler screen pictures) from it.";

    /// <summary>
    /// Null if an app-pipe client may change machine-wide state (collector settings, min/max, cooler screens);
    /// otherwise the reason, for the user. Allowed: SYSTEM, an elevated administrator, the account the collector itself
    /// runs as (a replay or development collector started by this user), and a user in the active console session.
    /// Everyone else, and a client whose token couldn't be read, is refused.
    /// </summary>
    /// <param name="client">The client's token, or null if it couldn't be read.</param>
    /// <param name="collectorUserSid">The account the collector runs as (SYSTEM for the service).</param>
    /// <param name="activeConsoleSessionId"><c>WTSGetActiveConsoleSessionId</c>, read now.</param>
    public static string? StateChangeRefusal(PipeClientToken? client, string? collectorUserSid, uint activeConsoleSessionId)
    {
        if (client is not { } c)
        {
            return Unidentified;
        }

        if (c.IsSystem || c.IsElevated)
        {
            return null;
        }

        if (c.UserSid is not null && string.Equals(c.UserSid, collectorUserSid, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Session 0 is the services' session, never a user at the screen.
        return c.SessionId != 0 && activeConsoleSessionId != NoConsoleSession && c.SessionId == activeConsoleSessionId
            ? null
            : NotConsoleUser;
    }

    /// <summary>
    /// Null if the client of a FanControl pipe (plugin pipe, screen pipe) runs as SYSTEM (FanControl's service) or
    /// elevated (FanControl's app always is); otherwise why not, for the log. An unelevated process with FanControl's
    /// image could be a FanControl.exe another program of the user has got into.
    /// </summary>
    public static string? FanControlRefusal(PipeClientToken? client) => client switch
    {
        null => "couldn't read the client's Windows token",
        { IsSystem: true } or { IsElevated: true } => null,
        _ => "the client runs neither as SYSTEM (FanControl's service) nor elevated (FanControl's app)",
    };

    /// <summary>"SYSTEM", "session 1 (console)", "session 2, elevated": for the log.</summary>
    public static string Describe(PipeClientToken? client, uint activeConsoleSessionId)
    {
        if (client is not { } c)
        {
            return "account unknown";
        }

        if (c.IsSystem)
        {
            return "SYSTEM";
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"session {c.SessionId}{(c.SessionId == activeConsoleSessionId ? " (console)" : "")}{(c.IsElevated ? ", elevated" : "")}");
    }
}

/// <summary>
/// Reads the token of a pipe's client (Windows). First by impersonating the client
/// (<see cref="NamedPipeServerStream.RunAsClient"/>; the identification level SpaceDeck's clients and the FanControl
/// plugin connect with is enough to read a token), so the answer is about the connection itself, not a process id.
/// Windows may refuse that before the client has written anything (the screen pipe's client never writes); then the
/// token of the client's process (<c>GetNamedPipeClientProcessId</c>, <c>OpenProcessToken</c>; the service runs as
/// SYSTEM, which may open any process's token for query).
/// </summary>
internal static class PipeClientIdentity
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenQuery = 0x0008;
    private const int TokenSessionIdClass = 12;
    private const int TokenElevationClass = 20;

    /// <summary>The client's token, or null if neither way could read it.</summary>
    public static PipeClientToken? Read(NamedPipeServerStream pipe) => ReadConnection(pipe) ?? Take(ProcessToken(pipe));

    /// <summary>
    /// The token of the connection itself, never looked up by process id; null if Windows refuses (before the client has
    /// written anything it may).
    /// </summary>
    public static PipeClientToken? ReadConnection(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        return Take(ImpersonationToken(pipe));
    }

    /// <summary>Reads and closes a token handle.</summary>
    private static PipeClientToken? Take(IntPtr token)
    {
        if (token == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Describe(token);
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>The client's process id (<c>GetNamedPipeClientProcessId</c>).</summary>
    public static bool TryGetProcessId(NamedPipeServerStream pipe, out int processId)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var known = GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid);
        processId = known ? (int)pid : 0;
        return known;
    }

    /// <summary>The session attached to the physical console, or <see cref="PipeClientRules.NoConsoleSession"/>.</summary>
    public static uint ActiveConsoleSessionId() => WTSGetActiveConsoleSessionId();

    /// <summary>The account this process runs as (SYSTEM for the service).</summary>
    public static string? CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    /// <summary>The thread token while impersonating the client, opened as ourselves; zero if Windows refused.</summary>
    private static IntPtr ImpersonationToken(NamedPipeServerStream pipe)
    {
        // Bind both P/Invokes before impersonating (normally fails with ERROR_NO_TOKEN): finding a library while
        // impersonating at the identification level can fail.
        if (OpenThreadToken(GetCurrentThread(), TokenQuery, openAsSelf: true, out var unexpected))
        {
            CloseHandle(unexpected);
        }

        var token = IntPtr.Zero;
        try
        {
            pipe.RunAsClient(() =>
            {
                // Opened with the service's own rights (openAsSelf): an identification-level token can be read, but
                // can't be used to open anything, its own thread token included.
                if (!OpenThreadToken(GetCurrentThread(), TokenQuery, openAsSelf: true, out token))
                {
                    token = IntPtr.Zero;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
        {
            // ERROR_CANNOT_IMPERSONATE before the client wrote, or the client has gone: the process token is next.
        }

        return token;
    }

    /// <summary>The primary token of the client's process; zero if it couldn't be opened.</summary>
    private static IntPtr ProcessToken(NamedPipeServerStream pipe)
    {
        if (!TryGetProcessId(pipe, out var processId))
        {
            return IntPtr.Zero;
        }

        var process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (process == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            // TOKEN_DUPLICATE: WindowsPrincipal.IsInRole makes an identification copy of a primary token to check it
            // (only needed with UAC off; query alone still gives the user, session and TokenElevation).
            if (OpenProcessToken(process, TokenQuery | TokenDuplicate, out var token))
            {
                return token;
            }

            return OpenProcessToken(process, TokenQuery, out token) ? token : IntPtr.Zero;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static PipeClientToken? Describe(IntPtr token)
    {
        if (!GetTokenInformation(token, TokenSessionIdClass, out var sessionId, sizeof(int), out _))
        {
            return null;
        }

        var elevated = GetTokenInformation(token, TokenElevationClass, out var isElevated, sizeof(int), out _) && isElevated != 0;
        try
        {
            using var identity = new WindowsIdentity(token);
            if (!elevated)
            {
                try
                {
                    // UAC off: no elevation, but the Administrators group is enabled (CheckTokenMembership counts enabled
                    // groups only, so a UAC-filtered administrator token is not one).
                    elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
                {
                    // Not elevated, then; the session rule still applies.
                }
            }

            return new PipeClientToken(identity.User?.Value, elevated, unchecked((uint)sessionId));
        }
        catch (Exception ex) when (ex is ArgumentException or SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out uint clientProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenThreadToken(IntPtr thread, uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool openAsSelf, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint desiredAccess, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int informationClass, out int information, int informationLength, out int returnLength);
}
