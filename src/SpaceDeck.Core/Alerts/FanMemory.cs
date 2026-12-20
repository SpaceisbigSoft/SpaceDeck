using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Alerts;

/// <summary>
/// Remembers which fans have ever spun on this PC, and how fast, so a pump that never starts after a cold boot raises
/// its alert (without this, only a fan seen spinning since the collector started could). An empty header never spins, so
/// it stays silent. A speed counts once it has held for a few seconds: one misread poll doesn't arm a header.
/// </summary>
/// <param name="speeds">Sensor id → highest held RPM; kept in the settings.</param>
public sealed class FanMemory(IDictionary<string, float> speeds)
{
    /// <summary>After SpaceDeck starts, how long a remembered fan gets to spin up before 0 RPM counts.</summary>
    public const long StartDelayMs = 30_000;

    /// <summary>Above this a reading is a misread register.</summary>
    private const float MaxPlausibleRpm = 30_000;

    private readonly SustainedLevel _held = new();

    /// <summary>The remembered speed, or null for a fan never seen spinning.</summary>
    public float? For(string id) => speeds.TryGetValue(id, out var rpm) && float.IsFinite(rpm) && rpm > 0 ? rpm : null;

    /// <summary>Adds a reading. True when something new was remembered (and the settings want saving).</summary>
    public bool Add(string id, float? rpm, long nowMs)
    {
        if (_held.Add(id, nowMs, rpm, MaxPlausibleRpm) is not { } held)
        {
            return false;
        }

        // Only whether it passed a limit matters, so small steps aren't worth a write.
        if (For(id) is { } known && held < known * 1.1f)
        {
            return false;
        }

        speeds[id] = held;
        return true;
    }
}
