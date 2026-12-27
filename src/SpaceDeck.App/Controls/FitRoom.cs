using System.Runtime.CompilerServices;

namespace SpaceDeck.App.Controls;

/// <summary>
/// How many items a tile lists, from what each view of it has room for (<see cref="FitPanel"/>). The same dashboard can be shown
/// twice at once, on the page and in a window of its own: with one number that both write, a wide and a narrow view would
/// overwrite each other's without end.
/// </summary>
/// <param name="takesMost">True: as many as the largest view has room for; a smaller one cuts off its own rest. False: as many
/// as the smallest, for a list that says how many it left out.</param>
/// <param name="changed">Gets the number whenever it is another one.</param>
public sealed class FitRoom(bool takesMost, Action<int> changed)
{
    // Weak: the tile outlives its views.
    private readonly ConditionalWeakTable<object, StrongBox<int>> _views = [];
    private int _fits;

    /// <summary>This view has room for so many.</summary>
    public void Set(object view, int fits)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (fits > 0)
        {
            _views.AddOrUpdate(view, new StrongBox<int>(fits));
            Choose();
        }
    }

    /// <summary>This view is gone or shows another tile. Without any view the last number stays.</summary>
    public void Forget(object view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (_views.Remove(view))
        {
            Choose();
        }
    }

    private void Choose()
    {
        var all = _views.Select(v => v.Value.Value).ToList();
        if (all.Count > 0 && (takesMost ? all.Max() : all.Min()) is var fits && fits != _fits)
        {
            _fits = fits;
            changed(fits);
        }
    }
}
