using System.Globalization;
using SpaceDeck.Core.PluginPipe;

namespace SpaceDeck.Core.Screens;

/// <summary>
/// The names the collector shows for the programs sending to a screen (the "from …" part of the screen pipe's status
/// line, <see cref="ScreenPipeCounts.Sender"/>). A name comes from the client's exe file name, which any program can
/// choose, so it is shown as a claim, not a fact: only a program in a folder that only administrators can change (an
/// installed copy) is shown by its bare name; any other is marked <see cref="UnverifiedSuffix"/>, so a look-alike
/// "SpaceDeck.exe" from a user's folder can't make the line say the screen is held by SpaceDeck. A name that isn't
/// plain printable text (control, format or bidirectional-override characters, too long) or that would break the
/// comma-separated list is replaced with "client N".
/// </summary>
public static class ScreenSenderNames
{
    /// <summary>Appended to the name of a program that isn't in an administrators-only folder.</summary>
    public const string UnverifiedSuffix = " (unverified)";

    /// <summary>
    /// The name to show for app-pipe client <paramref name="clientId"/> whose image is <paramref name="imagePath"/> (null
    /// if Windows couldn't say). <paramref name="installed"/>: the image is in a folder that only administrators (or
    /// SYSTEM, TrustedInstaller) can change.
    /// </summary>
    public static string Describe(string? imagePath, bool installed, long clientId)
    {
        // Split on either separator: the path is a Windows one, and Core is tested on any OS.
        var name = string.IsNullOrEmpty(imagePath)
            ? null
            : Path.GetFileNameWithoutExtension(imagePath[(imagePath.AsSpan().LastIndexOfAny('\\', '/') + 1)..]);
        if (name is null || !IsShowable(name))
        {
            return string.Create(CultureInfo.InvariantCulture, $"client {clientId}");
        }

        return installed ? name : name + UnverifiedSuffix;
    }

    /// <summary>
    /// Whether <paramref name="sender"/> (one entry of the status line's list) is the program <paramref name="programName"/>,
    /// verified or not. For a program recognising its own frames, not for a trust decision.
    /// </summary>
    public static bool IsProgram(string sender, string programName)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(programName);
        var bare = sender.EndsWith(UnverifiedSuffix, StringComparison.Ordinal) ? sender[..^UnverifiedSuffix.Length] : sender;
        return bare.Equals(programName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Printable text of 1–64 characters (the plugin pipe's name rule, <see cref="PluginPipeSession.IsValidName"/>) without
    /// the characters the status line uses to separate its parts (",", "·") or the parenthesis that would fake a suffix.
    /// </summary>
    private static bool IsShowable(string name) =>
        PluginPipeSession.IsValidName(name) && name.Trim().Length == name.Length && name.AsSpan().IndexOfAny(",·()") < 0;
}
