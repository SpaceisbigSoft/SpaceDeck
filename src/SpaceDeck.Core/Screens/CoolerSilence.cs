using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Screens;

/// <summary>Whether the cooler doesn't answer now: then no picture reaches its screen, and none needs to be drawn.</summary>
public static class CoolerSilence
{
    public const string Text = "The cooler isn't answering. Its screen goes on once it does.";

    /// <param name="restart">What the collector says about the cooler; null from one before 0.3.0.</param>
    /// <param name="sources">Its source statuses, which is where an older one says it.</param>
    public static bool IsSilent(CoolerRestartMessage? restart, IEnumerable<SourceStatusEntry> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return restart is not null ? restart.SilentSinceUnixMs is not null : sources.Any(CoolerRestartText.SaysCoolerIsSilent);
    }
}
