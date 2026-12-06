using System.IO.Pipes;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Core.Screens;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.Collector.Plugins;

/// <summary>Decides whether the process at the other end of the plugin pipe may feed readings. Swappable for tests.</summary>
public interface IPluginClientVerifier
{
    /// <summary>Null if the client is accepted; otherwise why not, for the log (identical reasons are logged once).</summary>
    /// <param name="processId">The client's process id (<c>GetNamedPipeClientProcessId</c>).</param>
    /// <param name="imagePath">Its full image path, or null if the process couldn't be opened.</param>
    /// <param name="token">The client's token (<see cref="PipeClientIdentity"/>), or null if it couldn't be read.</param>
    string? Check(int processId, string? imagePath, PipeClientToken? token);
}

/// <summary>
/// Production rule: the client must be FanControl.exe or FanControl.Service.exe, in a folder that passes FanControl
/// auto-detection's "no untrusted writer" rule (<see cref="FanControlLocator.UntrustedReason"/>). Anything another
/// account could have put there might be a look-alike feeding forged readings (which drive alerts and automation).
/// The image alone doesn't prove the process is what it says (another program of the user could start the real
/// FanControl.exe unelevated and get into it), so the client's token must also be SYSTEM (FanControl's service) or an
/// elevated administrator (FanControl's app requires elevation): <see cref="PipeClientRules.FanControlRefusal"/>.
/// </summary>
public sealed class FanControlClientVerifier : IPluginClientVerifier
{
    public const string AppExeName = FanControlLocator.ExeName;

    public const string ServiceExeName = "FanControl.Service.exe";

    public string? Check(int processId, string? imagePath, PipeClientToken? token)
    {
        // Reasons leave the process id out: they are logged once each, and every reconnect has a new id.
        if (string.IsNullOrEmpty(imagePath))
        {
            return "couldn't tell which program connected";
        }

        if (!IsFanControlImage(imagePath))
        {
            return $"{imagePath} isn't FanControl";
        }

        if (PipeClientRules.FanControlRefusal(token) is { } notElevated)
        {
            return $"{imagePath}: {notElevated}";
        }

        return FanControlLocator.UntrustedReason(imagePath);
    }

    /// <summary>
    /// True for a local path whose file name is FanControl.exe or FanControl.Service.exe. Network paths are refused: their
    /// permissions are the file server's, not this PC's.
    /// </summary>
    internal static bool IsFanControlImage(string imagePath)
    {
        if (imagePath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var name = Path.GetFileName(imagePath);
        return name.Equals(AppExeName, StringComparison.OrdinalIgnoreCase) || name.Equals(ServiceExeName, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The client check of the collector's FanControl pipes (plugin pipe and screen pipe): which process connected and
/// its token, then <see cref="IPluginClientVerifier"/> on its image and token. Run before a byte is read from or written
/// to the client.
/// </summary>
internal static class PluginPipeClient
{
    /// <summary>Null if the client process is accepted; otherwise why not.</summary>
    public static string? Check(NamedPipeServerStream pipe, IPluginClientVerifier verifier, out int processId)
    {
        if (!PipeClientIdentity.TryGetProcessId(pipe, out processId))
        {
            return "couldn't tell which process connected";
        }

        return verifier.Check(processId, FanControlLocator.TryGetImagePath(processId), PipeClientIdentity.Read(pipe));
    }

    /// <summary>
    /// The name to show for app-pipe client <paramref name="clientId"/> as a screen sender (<see cref="ScreenSenderNames"/>):
    /// its program's name (e.g. <c>spacedeck-cli</c>), marked unverified unless its exe passes the same "no untrusted
    /// writer" rule as FanControl (<see cref="FanControlLocator.UntrustedReason"/>; network paths never do), or "client N"
    /// if Windows can't tell which process connected or open it. For the screen status line only, never for a decision.
    /// </summary>
    public static string SenderNameOf(NamedPipeServerStream pipe, long clientId)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var path = PipeClientIdentity.TryGetProcessId(pipe, out var pid) ? FanControlLocator.TryGetImagePath(pid) : null;
        var installed = path is not null
            && !path.StartsWith(@"\\", StringComparison.Ordinal)
            && FanControlLocator.UntrustedReason(path) is null;
        return ScreenSenderNames.Describe(path, installed, clientId);
    }
}
