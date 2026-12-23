namespace SpaceDeck.Core.Customization;

/// <summary>
/// Saving an edited list of ids when some of them aren't here right now (a device unplugged, a driver missing): an edit
/// never changes what the user couldn't see, so missing ids keep their place.
/// </summary>
public static class KeptOrder
{
    /// <summary>
    /// The new list: <paramref name="saved"/> with its missing ids where they were and the other places filled with
    /// <paramref name="chosen"/> in the user's order; what doesn't fit in those places follows at the end.
    /// </summary>
    /// <param name="saved">The list as it was saved, missing ids included.</param>
    /// <param name="chosen">What the user sees and chose, in order.</param>
    /// <param name="isPresent">True for an id the user could see (and so could have removed).</param>
    public static List<string> MergeKept(IReadOnlyList<string> saved, IReadOnlyList<string> chosen, Func<string, bool> isPresent)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(isPresent);
        var result = new List<string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var stillChosen = chosen.ToHashSet(StringComparer.Ordinal);
        var next = new Queue<string>(chosen.Distinct(StringComparer.Ordinal));
        foreach (var id in saved.Distinct(StringComparer.Ordinal))
        {
            if (stillChosen.Contains(id))
            {
                // A place the user kept: their next pick goes here (the same one, unless they changed the order).
                used.Add(next.Peek());
                result.Add(next.Dequeue());
            }
            else if (!isPresent(id) && used.Add(id))
            {
                result.Add(id);
            }
        }

        result.AddRange(next);
        return result;
    }

    /// <summary>
    /// The user's own choice with one more for a moment ("Show graph"), which takes the last one's place when there is no room.
    /// The choice itself is never changed.
    /// </summary>
    public static IReadOnlyList<T> WithGuest<T>(IReadOnlyList<T> own, T? guest, int max)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(own);
        return guest is null || own.Contains(guest) ? own : [.. own.Take(max - 1), guest];
    }

    /// <summary>
    /// As <see cref="MergeKept"/>, for a list whose first id has a meaning of its own (a difference's "A"): when the user
    /// put another one first, it is first, also before missing ids.
    /// </summary>
    public static List<string> MergeKeptFirst(IReadOnlyList<string> saved, IReadOnlyList<string> chosen, Func<string, bool> isPresent)
    {
        var result = MergeKept(saved, chosen, isPresent);
        if (chosen.Count > 0 && saved.FirstOrDefault(isPresent) is { } wasFirst && chosen[0] != wasFirst)
        {
            result.Remove(chosen[0]);
            result.Insert(0, chosen[0]);
        }

        return result;
    }
}
