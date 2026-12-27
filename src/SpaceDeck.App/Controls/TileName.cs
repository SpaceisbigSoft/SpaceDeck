using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A number or bar tile's parts below each other. A long <see cref="TileName"/> inside may take a second line when the tile
/// has that much room left below.
/// </summary>
public sealed class TileStack : StackPanel
{
    /// <summary>The tile's width while a name may take two lines; 0 = one line only.</summary>
    internal static readonly DependencyProperty NameWidthProperty = DependencyProperty.RegisterAttached("NameWidth", typeof(double), typeof(TileStack),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>What a second line took when it didn't fit, and the text size then; 0 before that.</summary>
    private (double Height, double TextSize) _second;

    protected override Size MeasureOverride(Size constraint)
    {
        var textSize = SkinManager.Double("Skin.Size.Body", 14);
        if (double.IsInfinity(constraint.Width) || double.IsInfinity(constraint.Height))
        {
            return MeasureWith(0, constraint); // how much room there is isn't known yet
        }

        if ((double)GetValue(NameWidthProperty) == 0)
        {
            // Every reading may come by here: don't try again what can't fit.
            var single = base.MeasureOverride(constraint);
            var second = _second is { Height: > 0 } known && known.TextSize == textSize ? known.Height : textSize * 1.3;
            if (single.Height + second > constraint.Height + 0.5)
            {
                return single;
            }
        }

        var size = MeasureWith(constraint.Width, constraint);
        if (size.Height <= constraint.Height + 0.5)
        {
            return size;
        }

        var one = MeasureWith(0, constraint);
        _second = (size.Height - one.Height, textSize);
        return one;
    }

    private Size MeasureWith(double nameWidth, Size constraint)
    {
        SetValue(NameWidthProperty, nameWidth);
        return base.MeasureOverride(constraint);
    }
}

/// <summary>
/// A tile's name around the TextBlock that shows it. Too long, it takes a second line inside a <see cref="TileStack"/> with
/// room for it, else it is cut at the front ("… hot spot temperature"): the end says which reading it is.
/// </summary>
[ContentProperty(nameof(Child))]
public sealed class TileName : Decorator
{
    private const string Cut = "…";

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(TileName),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>
    /// The words that may come beside the name with a state, one per line. Room for them counts from the start, so that a
    /// warning doesn't push the name onto a second line and the bar down.
    /// </summary>
    public static readonly DependencyProperty WordsProperty = DependencyProperty.Register(nameof(Words), typeof(string), typeof(TileName),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty BesideProperty = DependencyProperty.Register(nameof(Beside), typeof(double), typeof(TileName),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The least room this name had in this tile and type.</summary>
    private double _least = double.PositiveInfinity;
    private (string Text, double Tile, Size Line, string? Words, double Beside) _leastFor;
    private double _laidWidth = double.PositiveInfinity;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Words
    {
        get => (string)GetValue(WordsProperty);
        set => SetValue(WordsProperty, value);
    }

    /// <summary>What stands beside the name in every state, besides <see cref="Words"/>.</summary>
    public double Beside
    {
        get => (double)GetValue(BesideProperty);
        set => SetValue(BesideProperty, value);
    }

    /// <summary>The longest end of a name that fits, from the start of a word where one does.</summary>
    internal static string CutFront(string text, Func<string, bool> fits)
    {
        if (fits(text))
        {
            return text;
        }

        for (var i = 1; i < text.Length; i++)
        {
            if (text[i - 1] == ' ' && text[i] != ' ' && fits($"{Cut} {text[i..]}"))
            {
                return $"{Cut} {text[i..]}";
            }
        }

        for (var i = Math.Max(1, text.LastIndexOf(' ') + 1); i < text.Length; i++)
        {
            if (!char.IsLowSurrogate(text[i]) && fits(Cut + text[i..]))
            {
                return Cut + text[i..];
            }
        }

        return Cut;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is not TextBlock shown)
        {
            return base.MeasureOverride(constraint);
        }

        var text = Text ?? "";
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Size Try(string words, bool wraps, Size room)
        {
            shown.TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap;
            shown.Text = words;
            shown.Measure(room);
            return shown.DesiredSize;
        }

        var line = Try(text, false, unlimited);
        var cut = text;
        var lines = 1;
        _laidWidth = double.PositiveInfinity;
        if (!double.IsInfinity(constraint.Width))
        {
            var width = constraint.Width;
            var tile = (double)GetValue(TileStack.NameWidthProperty);
            var wraps = false;
            if (tile > 0)
            {
                var now = (text, tile, line, Words, Beside);
                if (_leastFor != now)
                {
                    (_leastFor, _least) = (now, double.PositiveInfinity);
                }

                // Once on two lines it stays there: a value beside it that gets a digit less must not move what is below.
                var free = Words is { Length: > 0 } words ? tile - Beside - Try(words, false, unlimited).Width : width;
                _least = Math.Max(0, Math.Min(_least, Math.Min(width, free)));
                wraps = line.Width > _least;
            }

            if (wraps)
            {
                width = line.Width > width ? width : _least; // still two lines where it would fit on one just now
                cut = CutFront(text, end => Try(end, true, new Size(width, double.PositiveInfinity)).Height < line.Height * 2.5);
                lines = 2;
            }
            else
            {
                cut = CutFront(text, end => Try(end, false, unlimited).Width <= width);
            }

            _laidWidth = width;
            Try(cut, lines > 1, new Size(width, double.PositiveInfinity));
        }

        if (cut == text)
        {
            shown.ClearValue(AutomationProperties.NameProperty);
        }
        else
        {
            AutomationProperties.SetName(shown, text);
        }

        return new Size(shown.DesiredSize.Width, Math.Max(shown.DesiredSize.Height, line.Height * lines));
    }

    /// <summary>The TextBlock breaks its lines anew for the width it is given: the one they were measured with.</summary>
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(0, 0, Math.Min(arrangeSize.Width, _laidWidth), arrangeSize.Height));
        return arrangeSize;
    }
}
