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

    protected override Size MeasureOverride(Size constraint)
    {
        if (double.IsInfinity(constraint.Width) || double.IsInfinity(constraint.Height))
        {
            return MeasureWith(0, constraint); // how much room there is isn't known yet
        }

        if ((double)GetValue(NameWidthProperty) == 0)
        {
            // Every reading may come by here: don't try again what can't fit.
            var single = base.MeasureOverride(constraint);
            if (single.Height + (SkinManager.Double("Skin.Size.Body", 14) * 1.3) > constraint.Height)
            {
                return single;
            }
        }

        var size = MeasureWith(constraint.Width, constraint);
        return size.Height > constraint.Height + 0.5 ? MeasureWith(0, constraint) : size;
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

    private (string Text, double Width) _wrapped;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// What always stands beside the name. With it, a word that comes there with a state doesn't decide whether the name
    /// takes a second line, so nothing below moves.
    /// </summary>
    public double Beside { get; set; }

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

        for (var i = text.LastIndexOf(' ') + 2; i < text.Length; i++)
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
        if (!double.IsInfinity(constraint.Width))
        {
            var width = constraint.Width;
            var tile = (double)GetValue(TileStack.NameWidthProperty);

            // Once on two lines it stays there: a value beside it that gets a digit less must not move what is below.
            var wraps = tile > 0 && (line.Width > (Beside > 0 ? tile - Beside : width) || _wrapped == (text, tile));
            if (wraps)
            {
                _wrapped = (text, tile);
                cut = CutFront(text, words => Try(words, true, new Size(width, double.PositiveInfinity)).Height < line.Height * 2.5);
            }
            else
            {
                cut = CutFront(text, words => Try(words, false, unlimited).Width <= width);
            }

            Try(cut, wraps, new Size(width, double.PositiveInfinity));
        }

        if (cut == text)
        {
            shown.ClearValue(AutomationProperties.NameProperty);
        }
        else
        {
            AutomationProperties.SetName(shown, text);
        }

        return shown.DesiredSize;
    }
}
