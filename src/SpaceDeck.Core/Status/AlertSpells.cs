using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Status;

/// <summary>One alert as <see cref="AlertSpells"/> follows it.</summary>
/// <param name="IsHeld">Over for the moment, but it came back before: it stays until it has been over for a while.</param>
public sealed record AlertSpell(string SensorId, AlertLevel Level, DateTime Since, bool IsHeld);

/// <summary>
/// Joins the raises of a reading that keeps crossing its limit into one alert, so the status line neither blinks nor starts
/// its "since" again. An alert that is over once goes at once; one that came back within <see cref="Quiet"/> stays until it
/// has been over that long. For display only: notifications and the alert log follow every change.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
public sealed class AlertSpells
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);

    private readonly Dictionary<string, Spell> _spells = new(StringComparer.Ordinal);

    /// <summary>Call with every change, and about once a second.</summary>
    /// <param name="active">The alerts now; Since: when each reached its current level.</param>
    public IReadOnlyList<AlertSpell> Update(IReadOnlyList<(string SensorId, AlertLevel Level, DateTime Since)> active, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(active);
        foreach (var (id, level, since) in active)
        {
            if (!_spells.TryGetValue(id, out var spell) || (spell.ClearedAt is { } cleared && IsOver(cleared, now)))
            {
                _spells[id] = spell = new Spell { Start = since };
            }
            else if (spell.ClearedAt is not null)
            {
                spell.CameBack = true;
                spell.ClearedAt = null;
            }

            if (level == AlertLevel.Critical)
            {
                if (spell.CriticalSince is null || (spell.CriticalEndedAt is { } ended && IsOver(ended, now)))
                {
                    spell.CriticalSince = since;
                }

                spell.CriticalEndedAt = null;
            }
            else if (spell.Level == AlertLevel.Critical)
            {
                spell.CriticalEndedAt = now;
            }

            spell.Level = level;
        }

        var ids = active.Select(a => a.SensorId).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, spell) in _spells.Where(s => !ids.Contains(s.Key)).ToList())
        {
            spell.ClearedAt ??= now;
            if (IsOver(spell.ClearedAt.Value, now))
            {
                _spells.Remove(id);
            }
        }

        return [.. _spells
            .Where(s => s.Value.ClearedAt is null || s.Value.CameBack)
            .Select(s => new AlertSpell(s.Key, s.Value.Level,
                s.Value.Level == AlertLevel.Critical ? s.Value.CriticalSince ?? s.Value.Start : s.Value.Start, s.Value.ClearedAt is not null))];
    }

    /// <summary>A clock set back counts as over: nothing may be held for hours.</summary>
    private static bool IsOver(DateTime from, DateTime now) => now - from >= Quiet || now < from;

    private sealed class Spell
    {
        public DateTime Start { get; init; }

        public AlertLevel Level { get; set; }

        public DateTime? CriticalSince { get; set; }

        public DateTime? CriticalEndedAt { get; set; }

        public DateTime? ClearedAt { get; set; }

        public bool CameBack { get; set; }
    }
}
