namespace SpaceDeck.Core.Dashboards;

/// <summary>The user's order of what is on a <see cref="WidgetType.Devices"/> tile. Pure.</summary>
public static class CardOrder
{
    /// <summary>
    /// They in the user's order. One that wasn't there when he last moved something (a new fan) takes the place beside the one it
    /// usually follows.
    /// </summary>
    public static IReadOnlyList<T> Sort<T>(IReadOnlyList<T> cards, Func<T, string> key, IReadOnlyList<string>? order)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(key);
        if (order is not { Count: > 0 })
        {
            return cards;
        }

        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in order)
        {
            places.TryAdd(id, places.Count);
        }

        var result = cards.Where(c => places.ContainsKey(key(c))).OrderBy(c => places[key(c)]).ToList();
        var next = 0; // before the first of its followers, until one that comes before it is there
        for (var i = 0; i < cards.Count; i++)
        {
            var at = result.IndexOf(cards[i]);
            if (at >= 0)
            {
                next = at + 1;
            }
            else
            {
                var place = i > 0 ? next : cards.Skip(1).Select(c => result.IndexOf(c)).FirstOrDefault(p => p >= 0);
                result.Insert(place, cards[i]);
                next = place + 1;
            }
        }

        return result;
    }

    /// <summary>The order with those of the saved one that aren't there now, each after the one it stood behind.</summary>
    public static List<string> WithGone(IReadOnlyList<string> now, IReadOnlyList<string>? saved)
    {
        ArgumentNullException.ThrowIfNull(now);
        var order = now.ToList();
        string? before = null;
        foreach (var id in saved ?? [])
        {
            if (!order.Contains(id))
            {
                order.Insert(before is null ? 0 : order.IndexOf(before) + 1, id);
            }

            before = id;
        }

        return order;
    }
}
