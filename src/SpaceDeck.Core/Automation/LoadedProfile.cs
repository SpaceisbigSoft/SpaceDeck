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

    private readonly List<OwnSwitch> _expected = [];
    private string? _last;

    /// <summary>
    /// SpaceDeck asks FanControl for this profile. However long that takes (an administrator prompt can stay open for
    /// minutes), it is expected until <see cref="Landed"/> or <see cref="Forget"/> says how it went.
    /// </summary>
    public OwnSwitch Expect(string profile)
    {
        var expected = new OwnSwitch(profile);
        _expected.Add(expected);
        return expected;
    }

    /// <summary>FanControl was given the profile: its record, if it doesn't name it yet, follows within <see cref="WaitMs"/>.</summary>
    public void Landed(OwnSwitch expected, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(expected);
        expected.Until = nowMs + WaitMs;
    }

    /// <summary>The switch didn't happen. Others to the same profile are still expected.</summary>
    public void Forget(OwnSwitch expected) => _expected.Remove(expected);

    /// <summary>SpaceDeck now goes by this profile, read from FanControl's record.</summary>
    public void Took(string profile) => _last = profile;

    /// <param name="loaded">What FanControl's record names.</param>
    /// <param name="shown">The profile SpaceDeck shows as the one in use.</param>
    /// <param name="isFollowing">The record was being watched, so a new name is a new choice.</param>
    public LoadedVerdict Judge(string loaded, string? shown, bool isFollowing, long nowMs)
    {
        _expected.RemoveAll(e => e.Until <= nowMs);
        if (_expected.Find(e => IsSame(e.Profile, loaded)) is { } own)
        {
            _expected.Remove(own);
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

    /// <summary>One switch SpaceDeck asked for.</summary>
    public sealed class OwnSwitch(string profile)
    {
        public string Profile { get; } = profile;

        /// <summary>When it is given up; never, while nobody knows how it went.</summary>
        internal long Until { get; set; } = long.MaxValue;
    }

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
