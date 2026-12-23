using System.Collections.ObjectModel;

namespace SpaceDeck.App.ViewModels;

/// <summary>Brings a list on screen up to date without replacing rows that stay: they keep their place, focus and animation.</summary>
internal static class KeyedRows
{
    public static void Sync<TRow, TData>(
        ObservableCollection<TRow> rows, IReadOnlyList<TData> data, Func<TRow, string> keyOfRow, Func<TData, string> keyOf, Func<TData, TRow> make, Action<TRow, TData> update)
    {
        for (var i = 0; i < data.Count; i++)
        {
            var key = keyOf(data[i]);
            var at = i;
            while (at < rows.Count && keyOfRow(rows[at]) != key)
            {
                at++;
            }

            if (at == rows.Count)
            {
                var row = make(data[i]);
                update(row, data[i]);
                rows.Insert(i, row);
                continue;
            }

            if (at != i)
            {
                rows.Move(at, i);
            }

            update(rows[i], data[i]);
        }

        while (rows.Count > data.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }
}
