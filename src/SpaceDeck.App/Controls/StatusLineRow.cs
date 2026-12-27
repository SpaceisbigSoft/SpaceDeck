using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The status line's words and buttons on its fixed height. Children, in this order: the sentence, its short form, the button,
/// the second button, and that one as a symbol. Where the whole sentence would be cut off, the short form takes its place, and
/// then the symbol the second button's. A line without a short form keeps the sentence. The buttons and the short form are to be
/// <see cref="Visibility.Hidden"/> by <see cref="Fit"/>: collapsed they would have no size to go by. The sentence keeps its
/// place unseen, for screen readers.
/// </summary>
public sealed class StatusLineRow : Panel
{
    private static readonly DependencyPropertyKey FitKey = DependencyProperty.RegisterReadOnly(
        nameof(Fit), typeof(int), typeof(StatusLineRow), new PropertyMetadata(0));

    public static readonly DependencyProperty FitProperty = FitKey.DependencyProperty;

    /// <summary>0: all of it; 1: the short sentence; 2: also the symbol instead of the second button.</summary>
    public int Fit => (int)GetValue(FitProperty);

    private UIElement Words => InternalChildren[Fit == 0 ? 0 : 1];

    private UIElement Second => InternalChildren[Fit == 2 ? 4 : 3];

    protected override Size MeasureOverride(Size availableSize)
    {
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        for (var i = 2; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Measure(unlimited);
        }

        double Room(int second) => Math.Max(0, availableSize.Width - InternalChildren[2].DesiredSize.Width - InternalChildren[second].DesiredSize.Width);
        bool IsWhole(int words)
        {
            InternalChildren[words].Measure(new Size(Room(3), double.PositiveInfinity));
            return InternalChildren[words].DesiredSize.Height <= availableSize.Height;
        }

        var hasShort = InternalChildren[1] is TextBlock { Text.Length: > 0 };
        SetValue(FitKey, !hasShort || IsWhole(0) ? 0 : IsWhole(1) ? 1 : 2);
        var room = new Size(Room(Fit == 2 ? 4 : 3), availableSize.Height);
        InternalChildren[0].Measure(room);
        InternalChildren[1].Measure(room);
        return new Size(
            Words.DesiredSize.Width + InternalChildren[2].DesiredSize.Width + Second.DesiredSize.Width,
            new[] { Words, InternalChildren[2], Second }.Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        InternalChildren[Fit == 2 ? 3 : 4].Arrange(new Rect(0, 0, 0, 0));
        var right = finalSize.Width;
        foreach (var button in new[] { Second, InternalChildren[2] })
        {
            var width = Math.Min(button.DesiredSize.Width, right);
            right -= width;
            button.Arrange(new Rect(right, 0, width, finalSize.Height));
        }

        InternalChildren[0].Arrange(new Rect(0, 0, right, finalSize.Height));
        InternalChildren[1].Arrange(new Rect(0, 0, right, finalSize.Height));
        return finalSize;
    }
}

/// <summary>Words that stand in for others a screen reader has already.</summary>
public sealed class UnspokenText : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
