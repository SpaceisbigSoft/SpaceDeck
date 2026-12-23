namespace SpaceDeck.Core.Dashboards;

/// <summary>What one step did to one dashboard: its stored text before and after; null = it didn't exist.</summary>
public sealed record LayoutChange(string Id, string? Before, string? After)
{
    public LayoutChange Reversed() => new(Id, After, Before);
}

/// <summary>
/// Undo and redo for the dashboards, as snapshots of their stored text (<see cref="DashboardRepository.Serialize"/>), so
/// a step brings back exactly what was there: tile ids, section options and keys of newer versions included. A step holds
/// only the dashboards it changed, so undoing it leaves the others alone. In memory only; nothing here touches files.
/// </summary>
public sealed class LayoutHistory
{
    public const int MaxSteps = 100;

    /// <summary>Repeats of the same change (typing a name, nudging a tile) closer together than this are one step.</summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time;
    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private Dictionary<string, string> _current = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _editStart;

    /// <summary>The next change starts a new step, however soon it comes.</summary>
    private bool _sealed = true;

    public LayoutHistory(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    private sealed record Step(string Name, string? RepeatKey, long At, IReadOnlyList<LayoutChange> Changes);

    /// <summary>What undo takes back, e.g. "remove GPU power"; null when there is nothing.</summary>
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;

    /// <summary>What redo does again; null when there is nothing.</summary>
    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;

    public int UndoCount => _undo.Count;

    /// <summary>
    /// Records what changed since the last call as one step. Nothing changed: no step (false).
    /// </summary>
    /// <param name="name">Short, as it reads after "Undo: ".</param>
    /// <param name="dashboards">Every dashboard now: id → stored text.</param>
    /// <param name="repeatKey">Set for changes that come in fast repeats: steps with the same key soon after each other become one.</param>
    public bool Record(string name, IReadOnlyDictionary<string, string> dashboards, string? repeatKey = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var changes = Changes(_current, dashboards);
        if (changes.Count == 0)
        {
            return false;
        }

        var now = _time.GetTimestamp();
        _current = Copy(dashboards);
        _redo.Clear();
        if (!_sealed && repeatKey is not null && _undo.Count > 0 && _undo[^1] is { } last && last.RepeatKey == repeatKey
            && _time.GetElapsedTime(last.At, now) <= RepeatWindow)
        {
            _undo.RemoveAt(_undo.Count - 1);
            changes = Joined(last.Changes, changes);
            if (changes.Count == 0)
            {
                return true; // back where it was
            }
        }

        _undo.Add(new Step(name, repeatKey, now, changes));
        if (_undo.Count > MaxSteps)
        {
            _undo.RemoveAt(0);
        }

        _sealed = false;
        return true;
    }

    /// <summary>
    /// Takes in changes that are no step of the user's (the first dashboard, one made for a cooler screen): neither undo
    /// nor "Discard changes" reverts them.
    /// </summary>
    public void Track(IReadOnlyDictionary<string, string> dashboards)
    {
        foreach (var change in Changes(_current, dashboards))
        {
            // One the user has changed while editing keeps its start, or discarding would leave those changes in.
            if (_editStart is not null && _editStart.GetValueOrDefault(change.Id) == change.Before)
            {
                Set(_editStart, change.Id, change.After);
            }

            Set(_current, change.Id, change.After);
        }
    }

    /// <summary>
    /// Undoes the last step: <paramref name="apply"/> gets, per dashboard, what is there now (Before) and what must be
    /// there (After). When it returns false, nothing has moved and the step can be tried again.
    /// </summary>
    public bool Undo(Func<IReadOnlyList<LayoutChange>, bool> apply) => Move(_undo, _redo, apply, reverse: true);

    /// <summary>Does the last undone step again; see <see cref="Undo"/>.</summary>
    public bool Redo(Func<IReadOnlyList<LayoutChange>, bool> apply) => Move(_redo, _undo, apply, reverse: false);

    /// <summary>Editing begins: the state <see cref="ChangesToEditStart"/> goes back to.</summary>
    public void BeginEdit()
    {
        _editStart = Copy(_current);
        _sealed = true;
    }

    public void EndEdit()
    {
        _editStart = null;
        _sealed = true;
    }

    /// <summary>Something is different from when editing began.</summary>
    public bool HasEditChanges => _editStart is not null && ChangesToEditStart().Count > 0;

    /// <summary>What to apply to be back where editing began; empty when nothing changed or nobody is editing.</summary>
    public IReadOnlyList<LayoutChange> ChangesToEditStart() => _editStart is null ? [] : Changes(_current, _editStart);

    /// <summary>
    /// Rewrites every remembered dashboard after something outside the layout changed (a sensor got a new id): going back
    /// must not bring the old one back.
    /// </summary>
    public void Rewrite(Func<string, string> rewrite)
    {
        ArgumentNullException.ThrowIfNull(rewrite);
        _current = Rewritten(_current);
        _editStart = _editStart is null ? null : Rewritten(_editStart);
        foreach (var steps in new[] { _undo, _redo })
        {
            for (var i = 0; i < steps.Count; i++)
            {
                steps[i] = steps[i] with
                {
                    Changes = [.. steps[i].Changes.Select(c => new LayoutChange(c.Id, Text(c.Before), Text(c.After)))],
                };
            }
        }

        string? Text(string? text) => text is null ? null : rewrite(text);

        Dictionary<string, string> Rewritten(Dictionary<string, string> state) =>
            state.ToDictionary(p => p.Key, p => rewrite(p.Value), StringComparer.Ordinal);
    }

    private bool Move(List<Step> from, List<Step> to, Func<IReadOnlyList<LayoutChange>, bool> apply, bool reverse)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (from.Count == 0)
        {
            return false;
        }

        var step = from[^1];
        IReadOnlyList<LayoutChange> changes = reverse ? [.. step.Changes.Select(c => c.Reversed())] : step.Changes;
        if (!apply(changes))
        {
            return false;
        }

        from.RemoveAt(from.Count - 1);
        to.Add(step);
        foreach (var change in changes)
        {
            Set(_current, change.Id, change.After);
        }

        _sealed = true;
        return true;
    }

    /// <summary>What turns <paramref name="from"/> into <paramref name="to"/>.</summary>
    public static IReadOnlyList<LayoutChange> Changes(IReadOnlyDictionary<string, string> from, IReadOnlyDictionary<string, string> to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return
        [
            .. to.Where(p => from.GetValueOrDefault(p.Key) != p.Value).Select(p => new LayoutChange(p.Key, from.GetValueOrDefault(p.Key), p.Value)),
            .. from.Where(p => !to.ContainsKey(p.Key)).Select(p => new LayoutChange(p.Key, p.Value, null)),
        ];
    }

    /// <summary>Two steps as one; dashboards that end up as they began drop out.</summary>
    private static List<LayoutChange> Joined(IReadOnlyList<LayoutChange> first, IReadOnlyList<LayoutChange> second)
    {
        var joined = first.ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var change in second)
        {
            joined[change.Id] = joined.TryGetValue(change.Id, out var earlier) ? change with { Before = earlier.Before } : change;
        }

        return [.. joined.Values.Where(c => c.Before != c.After)];
    }

    private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string> state) => new(state, StringComparer.Ordinal);

    private static void Set(Dictionary<string, string> state, string id, string? text)
    {
        if (text is null)
        {
            state.Remove(id);
        }
        else
        {
            state[id] = text;
        }
    }
}
