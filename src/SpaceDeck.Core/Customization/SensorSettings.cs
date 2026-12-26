using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;

namespace SpaceDeck.Core.Customization;

/// <summary>What uses one sensor, and what happens to it when another sensor takes over.</summary>
/// <param name="HasOwnLimits">The new sensor has alert limits of its own already: those stay, the old sensor's go.</param>
/// <param name="Own">What the user changed about the sensor itself: "name", "correction".</param>
/// <param name="Hidden">The user hid it.</param>
/// <param name="HasOwnName">The same for that: the new sensor's own stays.</param>
/// <param name="IsDisplaced">Without a counterpart, and another sensor's limits take this one's place.</param>
/// <param name="IsNameDisplaced">The same for its name or correction.</param>
/// <param name="Blocked">Calculated sensors that keep the old one: they have the new sensor already, and A + A is no total.</param>
public sealed record SensorUses(
    int Tiles = 0, bool Limits = false, bool HasOwnLimits = false, int Rules = 0, int Calculated = 0, bool History = false,
    string? Own = null, bool HasOwnName = false, bool IsDisplaced = false, bool IsNameDisplaced = false, int Blocked = 0, bool Hidden = false)
{
    public bool IsEmpty => Tiles == 0 && !HasSettings;

    /// <summary>Something besides tiles.</summary>
    public bool HasSettings => Limits || Rules > 0 || Calculated > 0 || Blocked > 0 || History || Hidden || Own is not null;

    /// <summary>"2 tiles, alert limits, 1 switching rule".</summary>
    public string Text => string.Join(", ", new[]
    {
        Count(Tiles, "tile"),
        !Limits ? null : IsDisplaced ? "alert limits (removed)" : HasOwnLimits ? "alert limits (the new sensor keeps its own)" : "alert limits",
        Count(Rules, "switching rule"),
        Count(Calculated, "calculated sensor"),
        Count(Blocked, "calculated sensor") is { } blocked ? $"{blocked} (not changed, the new sensor is in it already)" : null,
        History ? "History" : null,
        Own is null ? null : IsNameDisplaced ? $"{Own} (removed)" : HasOwnName ? $"{Own} (the new sensor keeps its own)" : Own,
        Hidden ? "hidden" : null,
    }.OfType<string>());

    internal static string? Count(int n, string one) => n == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{n} {one}{(n == 1 ? "" : "s")}");
}

/// <summary>One sensor's settings go to another one.</summary>
/// <param name="Only">
/// The settings that were there when another device took the id (<see cref="SwappedSensor.Settings"/>); what was set since
/// is the new sensor's and stays. Null = all.
/// </param>
public sealed record SensorMove(string From, string To, IReadOnlyCollection<string>? Only = null)
{
    internal bool Takes(string key) => Only is null || Only.Contains(key);
}

/// <summary>
/// Everything that goes by a sensor's id outside the dashboards: alert limits, switching rules, calculated sensors, History,
/// and the user's own name and correction. Many ids can move at once, also to each other's places.
/// </summary>
public sealed class SensorSettings
{
    public const string LimitsKey = "limits";
    public const string HistoryKey = "history";

    /// <summary>The user's own name and correction.</summary>
    public const string OwnKey = "own";

    /// <summary>Apart from the name: the user can hide a new sensor that still has the old one's name.</summary>
    public const string HiddenKey = "hidden";

    private readonly List<AlertRule> _limits;
    private readonly IReadOnlyList<AutomationRule> _rules;
    private readonly IReadOnlyList<CalculatedSensor> _calculated;
    private readonly List<string> _history;
    private readonly Dictionary<string, SensorOverride> _own;

    /// <summary>The lists themselves, not copies: <see cref="Move"/> changes them.</summary>
    public SensorSettings(List<AlertRule> limits, IReadOnlyList<AutomationRule> rules, IReadOnlyList<CalculatedSensor> calculated, List<string> history,
        Dictionary<string, SensorOverride> own)
    {
        _limits = limits;
        _rules = rules;
        _calculated = calculated;
        _history = history;
        _own = own;
    }

    public static string KeyOf(AutomationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return "rule:" + rule.Id;
    }

    public static string KeyOf(CalculatedSensor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        return "calc:" + sensor.Id;
    }

    /// <summary>What is set for this id now, one key each.</summary>
    public IReadOnlyList<string> KeysOf(string id) =>
    [
        .. _limits.Exists(r => r.SensorId == id) ? new[] { LimitsKey } : [],
        .. _history.Contains(id) ? new[] { HistoryKey } : [],
        .. HasOwn(id) ? new[] { OwnKey } : [],
        .. IsHidden(id) ? new[] { HiddenKey } : [],
        .. _rules.Where(r => r.SensorId == id).Select(KeyOf),
        .. _calculated.Where(c => c.Inputs.Contains(id)).Select(KeyOf),
    ];

    /// <param name="only">As <see cref="SensorMove.Only"/>.</param>
    /// <param name="moves">All that would move with it.</param>
    /// <param name="stranded">See <see cref="Move"/>.</param>
    public SensorUses UsesOf(string id, IReadOnlyCollection<string>? only, IReadOnlyList<SensorMove> moves, IReadOnlyList<SensorMove> stranded)
    {
        ArgumentNullException.ThrowIfNull(moves);
        bool Has(string key) => only is null || only.Contains(key);
        var limits = Has(LimitsKey) && _limits.Exists(r => r.SensorId == id);
        var own = Has(OwnKey) && HasOwn(id) ? _own[id] : null;
        var (limitsGo, limitsLost) = Places(LimitsKey, _limits.Select(r => r.SensorId), moves, stranded);
        var (ownGo, ownLost) = Places(OwnKey, _own.Keys.Where(HasOwn), moves, stranded);
        return new SensorUses(
            Limits: limits,
            HasOwnLimits: limits && limitsLost.Contains(id),
            IsDisplaced: limits && limitsGo.Values.Contains(id) && !limitsGo.ContainsKey(id) && !limitsLost.Contains(id),
            Rules: _rules.Count(r => r.SensorId == id && Has(KeyOf(r))),
            Calculated: _calculated.Count(c => c.Inputs.Contains(id) && Has(KeyOf(c)) && !IsBlocked(c, id, moves)),
            Blocked: _calculated.Count(c => c.Inputs.Contains(id) && Has(KeyOf(c)) && IsBlocked(c, id, moves)),
            History: _history.Contains(id) && Has(HistoryKey),
            Hidden: IsHidden(id) && Has(HiddenKey),
            Own: own is null ? null : Words(own),
            HasOwnName: own is not null && ownLost.Contains(id),
            IsNameDisplaced: own is not null && ownGo.Values.Contains(id) && !ownGo.ContainsKey(id) && !ownLost.Contains(id));
    }

    /// <summary>What <see cref="Move"/> would leave on the old number: it still goes by the wrong reading afterwards, and the user has to know.</summary>
    /// <param name="move">One of <paramref name="moves"/> or <paramref name="stranded"/>.</param>
    public IReadOnlyList<string> LeftBy(SensorMove move, IReadOnlyList<SensorMove> moves, IReadOnlyList<SensorMove> stranded)
    {
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(moves);
        var id = move.From;
        var here = KeysOf(id).Where(move.Takes);
        if (moves.Contains(move))
        {
            var blocked = _calculated.Where(c => IsBlocked(c, id, moves)).Select(KeyOf).ToHashSet(StringComparer.Ordinal);
            return [.. here.Where(blocked.Contains)];
        }

        var limitsGone = Places(LimitsKey, _limits.Select(r => r.SensorId), moves, stranded).Go.ContainsValue(id);
        var ownGone = Places(OwnKey, _own.Keys.Where(HasOwn), moves, stranded).Go.ContainsValue(id);
        var hiddenGone = Places(HiddenKey, _own.Keys.Where(IsHidden), moves, stranded).Go.ContainsValue(id);
        return [.. here.Where(k => !(k == LimitsKey && limitsGone) && !(k == OwnKey && ownGone) && !(k == HiddenKey && hiddenGone))];
    }

    /// <summary>
    /// The user put one sensor in the place of a missing one. What can't join what is on the new number, because that is still
    /// meant for a sensor that is gone, waits on the old one for the list that decides about both.
    /// </summary>
    /// <param name="isSameKind">The same kind of reading: a rule's or a calculation's value makes sense.</param>
    /// <param name="isAlike">See <see cref="SensorMatcher.IsAlike"/>: the limits, name and correction do too.</param>
    /// <param name="reserved">What is meant for another on the new number (<see cref="SwappedSensors.MeantForAnother"/>).</param>
    /// <returns>What the new number has now because the user wanted it (<see cref="SwappedSensors.Claim"/>).</returns>
    public IReadOnlyCollection<string> Replace(string from, string to, bool isSameKind, bool isAlike, IReadOnlyCollection<string> reserved)
    {
        ArgumentNullException.ThrowIfNull(reserved);
        var arrived = new HashSet<string>(StringComparer.Ordinal);
        if (isAlike && _limits.Find(r => r.SensorId == from) is { } limits)
        {
            if (!_limits.Exists(r => r.SensorId == to))
            {
                limits.SensorId = to;
                arrived.Add(LimitsKey);
            }
            else if (!reserved.Contains(LimitsKey))
            {
                _limits.Remove(limits); // the new sensor's own stay
            }
        }

        if (isAlike && _own.TryGetValue(from, out var own))
        {
            var there = _own.GetValueOrDefault(to) ?? new SensorOverride();
            var (name, hidden) = (HasOwn(from), own.Hidden);
            if (name && !HasOwn(to))
            {
                there = With(own, there.Hidden);
                arrived.Add(OwnKey);
                name = false;
            }

            if (hidden && !there.Hidden)
            {
                there = With(there, hidden: true);
                arrived.Add(HiddenKey);
                hidden = false;
            }

            // What the new sensor has itself stays; what is there for a gone one keeps this one's waiting.
            Put(to, there);
            Put(from, With(name && reserved.Contains(OwnKey) ? own : null, hidden && reserved.Contains(HiddenKey)));
        }

        var index = _history.IndexOf(from);
        if (index >= 0)
        {
            if (!_history.Contains(to))
            {
                _history[index] = to;
                arrived.Add(HistoryKey);
            }
            else if (!isAlike || !reserved.Contains(HistoryKey))
            {
                _history.RemoveAt(index);
                arrived.Add(HistoryKey);
            }
        }

        // Read straight from the settings on every check and frame (the automation engine restarts a rule's timers when its SensorId changes).
        foreach (var rule in _rules.Where(r => isSameKind && r.SensorId == from))
        {
            rule.SensorId = to;
            arrived.Add(KeyOf(rule));
        }

        foreach (var sensor in _calculated.Where(c => isSameKind && !CalculatedSensor.IsCalculated(to) && c.Inputs.Contains(from) && !c.Inputs.Contains(to)))
        {
            for (var i = 0; i < sensor.Inputs.Count; i++)
            {
                sensor.Inputs[i] = sensor.Inputs[i] == from ? to : sensor.Inputs[i];
            }

            arrived.Add(KeyOf(sensor));
        }

        return arrived;
    }

    /// <summary>Carries out all moves together, from how things are now.</summary>
    /// <param name="stranded">
    /// Ids another device has now, for whose old sensor there is no counterpart (To isn't used). Their old limits and names
    /// make room for one that moves there.
    /// </param>
    public void Move(IReadOnlyList<SensorMove> moves, IReadOnlyList<SensorMove> stranded)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(stranded);
        var (limitsGo, limitsLost) = Places(LimitsKey, _limits.Select(r => r.SensorId), moves, stranded);
        var limitsTaken = limitsGo.Values.ToHashSet(StringComparer.Ordinal);
        _limits.RemoveAll(r => !limitsGo.ContainsKey(r.SensorId) && (limitsLost.Contains(r.SensorId) || limitsTaken.Contains(r.SensorId)));
        foreach (var rule in _limits)
        {
            rule.SensorId = limitsGo.GetValueOrDefault(rule.SensorId, rule.SensorId);
        }

        var (ownGo, ownLost) = Places(OwnKey, _own.Keys.Where(HasOwn), moves, stranded);
        var (hiddenGo, hiddenLost) = Places(HiddenKey, _own.Keys.Where(IsHidden), moves, stranded);
        var before = new Dictionary<string, SensorOverride>(_own, StringComparer.Ordinal);
        foreach (var id in ownGo.Keys.Concat(ownGo.Values).Concat(ownLost).Concat(hiddenGo.Keys).Concat(hiddenGo.Values).Concat(hiddenLost).ToHashSet(StringComparer.Ordinal))
        {
            var own = ownGo.FirstOrDefault(p => p.Value == id) is { Key: { } source } ? before[source]
                : ownGo.ContainsKey(id) || ownLost.Contains(id) ? null : before.GetValueOrDefault(id);
            var stays = !hiddenGo.ContainsKey(id) && !hiddenLost.Contains(id) && before.GetValueOrDefault(id) is { Hidden: true };
            Put(id, With(own, stays || hiddenGo.ContainsValue(id)));
        }

        // An id can be in two moves, of two cards that both had it: each takes its own settings.
        var targets = moves.ToLookup(m => m.From, StringComparer.Ordinal);
        string Target(string id, string key) => targets[id].FirstOrDefault(m => m.Takes(key))?.To ?? id;
        foreach (var rule in _rules)
        {
            if (rule.SensorId is { } id)
            {
                rule.SensorId = Target(id, KeyOf(rule));
            }
        }

        foreach (var sensor in _calculated)
        {
            var inputs = Inputs(sensor, moves);
            for (var i = 0; i < sensor.Inputs.Count; i++)
            {
                sensor.Inputs[i] = inputs.GetValueOrDefault(sensor.Inputs[i], sensor.Inputs[i]);
            }
        }

        List<string> history = [.. _history.Select(id => Target(id, HistoryKey)).Distinct(StringComparer.Ordinal)];
        _history.Clear();
        _history.AddRange(history);
    }

    /// <summary>
    /// For things a sensor has only one of. Go: old id → new. Lost: ids whose thing goes because the new sensor has its own,
    /// or another one got there first.
    /// </summary>
    private static (Dictionary<string, string> Go, HashSet<string> Lost) Places(string key, IEnumerable<string> having, IReadOnlyList<SensorMove> moves, IReadOnlyList<SensorMove> stranded)
    {
        var ids = having.ToHashSet(StringComparer.Ordinal);
        var going = moves.Where(m => ids.Contains(m.From) && m.Takes(key)).ToList();
        var taken = ids.Except(going.Select(m => m.From)).Except(stranded.Where(s => s.Takes(key)).Select(s => s.From)).ToHashSet(StringComparer.Ordinal);
        var go = new Dictionary<string, string>(StringComparer.Ordinal);
        var lost = new HashSet<string>(StringComparer.Ordinal);
        foreach (var move in going)
        {
            if (taken.Add(move.To))
            {
                go[move.From] = move.To;
            }
            else
            {
                lost.Add(move.From);
            }
        }

        return (go, lost);
    }

    private static bool IsBlocked(CalculatedSensor sensor, string id, IReadOnlyList<SensorMove> moves) =>
        moves.Any(m => m.From == id && m.Takes(KeyOf(sensor))) && !Inputs(sensor, moves).ContainsKey(id);

    /// <summary>The inputs of a calculated sensor that change. One stays where the new sensor is an input already: A + A is no total.</summary>
    private static Dictionary<string, string> Inputs(CalculatedSensor sensor, IReadOnlyList<SensorMove> moves)
    {
        var going = moves.Where(m => sensor.Inputs.Contains(m.From) && m.Takes(KeyOf(sensor))).DistinctBy(m => m.To).DistinctBy(m => m.From).ToDictionary(m => m.From, m => m.To, StringComparer.Ordinal);
        while (going.FirstOrDefault(g => sensor.Inputs.Exists(i => i == g.Value && !going.ContainsKey(i))) is { Key: { } blocked })
        {
            going.Remove(blocked); // its own place is taken again: look once more
        }

        return going;
    }

    private bool HasOwn(string id) => _own.TryGetValue(id, out var own) && !With(own, hidden: false).IsEmpty;

    private bool IsHidden(string id) => _own.TryGetValue(id, out var own) && own.Hidden;

    /// <summary>A copy of the name and correction (null = none), hidden or not.</summary>
    private static SensorOverride With(SensorOverride? own, bool hidden)
    {
        var copy = own?.Clone() ?? new SensorOverride();
        copy.Hidden = hidden;
        return copy;
    }

    private void Put(string id, SensorOverride own)
    {
        if (own.IsEmpty)
        {
            _own.Remove(id);
        }
        else
        {
            _own[id] = own;
        }
    }

    /// <summary>The sensors whose place in a calculated one the user looked at and changed; none when it kept its inputs.</summary>
    public static IReadOnlyCollection<string> ChangedInputs(CalculatedSensor? before, CalculatedSensor now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return before is null || before.Inputs.SequenceEqual(now.Inputs) ? [] : [.. before.Inputs.Union(now.Inputs)];
    }

    /// <summary>Set for a sensor that was replaced by hand, and couldn't go along (<see cref="Replace"/>).</summary>
    public bool IsWaiting(string id) => _limits.Exists(r => r.SensorId == id) || _history.Contains(id) || _own.ContainsKey(id);

    private static string Words(SensorOverride own)
    {
        var words = new[] { string.IsNullOrWhiteSpace(own.Name) ? null : "name", own.HasCorrection ? "correction" : null }.OfType<string>().ToList();
        return words.Count == 0 ? "name" : string.Join(" and ", words);
    }
}
