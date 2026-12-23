namespace SpaceDeck.Core.Dashboards;

/// <summary>A row in "Choose rows…", for moving it up and down (<see cref="SectionRowOrder.Move"/>).</summary>
/// <param name="Key">The row's automatic name.</param>
/// <param name="Group">Rows move only within their group: the big numbers, then the others.</param>
/// <param name="IsFixed">Doesn't move by itself (a core, a drive's name). Others jump over fixed neighbours as one block.</param>
public sealed record RowPlace(string Key, int Group, bool IsFixed = false);

/// <summary>The user's order of a section's rows (<see cref="TileSpec.RowOrder"/>).</summary>
public static class SectionRowOrder
{
    /// <summary>
    /// The rows in the user's order; rows it doesn't name follow in their automatic order. Headings (a drive's name) stay
    /// where they are and keep their own rows under them.
    /// </summary>
    public static IReadOnlyList<T> Sort<T>(IReadOnlyList<T> rows, Func<T, string> key, Func<T, bool> isHeading, IReadOnlyList<string>? order)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(isHeading);
        if (order is not { Count: > 0 })
        {
            return rows;
        }

        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in order)
        {
            places.TryAdd(name, places.Count);
        }

        var result = new List<T>(rows.Count);
        var block = new List<T>();
        foreach (var row in rows)
        {
            if (isHeading(row))
            {
                Flush();
                result.Add(row);
            }
            else
            {
                block.Add(row);
            }
        }

        Flush();
        return result;

        void Flush()
        {
            result.AddRange(block.OrderBy(r => places.GetValueOrDefault(key(r), int.MaxValue))); // stable
            block.Clear();
        }
    }

    /// <summary>Whether <see cref="Move"/> would change anything.</summary>
    public static bool CanMove(IReadOnlyList<RowPlace> rows, int index, bool up) => Neighbour(rows, index, up) is not null;

    /// <summary>The keys after moving one row past its neighbour (past all the cores at once); unchanged when it can't move.</summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<RowPlace> rows, int index, bool up)
    {
        var target = Neighbour(rows, index, up);
        var keys = rows.Select(r => r.Key).ToList();
        if (target is { } place)
        {
            var moved = keys[index];
            keys.RemoveAt(index);
            keys.Insert(place, moved);
        }

        return keys;
    }

    /// <summary>The index the row gets, or null when there is nothing to pass.</summary>
    private static int? Neighbour(IReadOnlyList<RowPlace> rows, int index, bool up)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var row = rows[index];
        var step = up ? -1 : 1;
        var next = index + step;
        if (row.IsFixed || !InGroup(next))
        {
            return null;
        }

        while (rows[next].IsFixed && InGroup(next + step) && rows[next + step].IsFixed)
        {
            next += step;
        }

        return next;

        bool InGroup(int i) => i >= 0 && i < rows.Count && rows[i].Group == row.Group;
    }
}
