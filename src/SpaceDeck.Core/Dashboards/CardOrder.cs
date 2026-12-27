namespace SpaceDeck.Core.Dashboards;

/// <summary>The user's order of the cards on a <see cref="WidgetType.Devices"/> tile. Pure.</summary>
public static class CardOrder
{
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

        // After the one it stood behind.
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
