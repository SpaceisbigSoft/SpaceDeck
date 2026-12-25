namespace SpaceDeck.Core.Automation;

/// <summary>What to do with the profile FanControl says it has loaded.</summary>
public enum LoadedVerdict
{
    /// <summary>Nothing: FanControl hasn't written down SpaceDeck's own switch yet, or just did.</summary>
    Ignore,

    /// <summary>Take it over without calling it anyone's choice.</summary>
    Adopt,

    /// <summary>The user picked it in FanControl.</summary>
    UserChoice,
}

/// <summary>
/// Tells SpaceDeck's own switches from the user's in FanControl's record of the loaded profile. The record follows a
/// switch a moment later; read in between it still names the old one, and what it names afterwards is no new choice.
/// Times are milliseconds of a clock nobody can set (Environment.TickCount64). Not thread-safe.
/// </summary>
public sealed class LoadedProfile
{
    /// <summary>How long a switch may take to show up in FanControl's record.</summary>
    public const long WaitMs = 30_000;

    private readonly Dictionary<string, long> _expected = new(StringComparer.OrdinalIgnoreCase);
    private string? _last;

    /// <summary>SpaceDeck asks FanControl for this profile (again, once it was handed over).</summary>
    public void Expect(string profile, long nowMs) => _expected[profile] = nowMs + WaitMs;

    /// <summary>The switch is not in the record yet.</summary>
    public bool IsExpected(string profile) => _expected.ContainsKey(profile);

    /// <summary>The switch didn't happen.</summary>
    public void Forget(string profile) => _expected.Remove(profile);

    /// <summary>SpaceDeck now goes by this profile, read from FanControl's record.</summary>
    public void Took(string profile) => _last = profile;

    /// <param name="loaded">What FanControl's record names.</param>
    /// <param name="shown">The profile SpaceDeck shows as the one in use.</param>
    /// <param name="isFollowing">The record was being watched, so a new name is a new choice.</param>
    public LoadedVerdict Judge(string loaded, string? shown, bool isFollowing, long nowMs)
    {
        foreach (var old in _expected.Where(e => e.Value <= nowMs).Select(e => e.Key).ToList())
        {
            _expected.Remove(old);
        }

        if (_expected.Remove(loaded))
        {
            _last = loaded; // confirmed; a later switch may already be on its way, so what is shown stays
            return LoadedVerdict.Ignore;
        }

        var isNew = !IsSame(loaded, _last);
        if (_expected.Count > 0 && (!isNew || _last is null))
        {
            _last = loaded;
            return LoadedVerdict.Ignore;
        }

        return isNew && isFollowing && !IsSame(loaded, shown) ? LoadedVerdict.UserChoice : LoadedVerdict.Adopt;
    }

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
