namespace SpaceDeck.Core.Dashboards;

/// <summary>The user's order of the cards on a <see cref="WidgetType.Devices"/> tile. Pure.</summary>
public static class CardOrder
{
    /// <summary>
    /// The cards in the user's order. One he never had when he moved the last card (a new drive) takes the place beside the card it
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

    /// <summary>Puts a card in the place of another one; a device that isn't there now keeps its place in the order.</summary>
    /// <param name="cards">The keys of all devices there are, also hidden ones, in the order they have now.</param>
    /// <param name="saved">The saved order.</param>
    public static List<string> Move(IReadOnlyList<string> cards, IReadOnlyList<string>? saved, string key, string target)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var order = cards.ToList();
        var (from, to) = (order.IndexOf(key), order.IndexOf(target));
        if (from >= 0 && to >= 0)
        {
            order.RemoveAt(from);
            order.Insert(to, key);
        }

        return WithGone(order, saved);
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
