using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>
/// The root of every Quiet Ruler template: gives its <see cref="ContentControl.ContentTemplate"/> the tile's
/// <see cref="QuietLook"/>, and puts the style's colours in place of the skin's for everything inside. So the symbols, graphs
/// and buttons shared with the new look, and whole tiles of it (<see cref="IsPlain"/>), stay readable on the style's dark
/// ground in a light skin too.
/// </summary>
public sealed class QuietTile : ContentControl
{
    public static readonly DependencyProperty TileProperty = DependencyProperty.Register(
        nameof(Tile), typeof(TileViewModel), typeof(QuietTile), new PropertyMetadata(null, (d, _) => ((QuietTile)d).Show()));

    /// <summary>The skin's keys and what stands for them here.</summary>
    private static readonly (string Skin, string Quiet)[] Keys =
    [
        ("Skin.Text", "Quiet.Text"), ("Skin.TextMuted", "Quiet.TextSecondary"), ("Skin.TextFaint", "Quiet.TextMuted"),
        ("Skin.Background", "Quiet.Background"), ("Skin.Base", "Quiet.Background"), ("Skin.Surface", "Quiet.Panel"),
        ("Skin.Card.Background", "Quiet.Panel"), ("Skin.Card.Border", "Quiet.PanelEdge"), ("Skin.Card.BorderThickness", "Quiet.Card.Border"),
        ("Skin.Card.Padding", "Quiet.Card.Padding"), ("Skin.Card.Radius", "Quiet.Card.Radius"),
        ("Skin.Rule", "Quiet.Line"), ("Skin.RuleStrong", "Quiet.Edge"), ("Skin.Grid", "Quiet.Line"), ("Skin.Track", "Quiet.Edge"),
        ("Skin.Fill", "Quiet.Fill"), ("Skin.FullLoad", "Quiet.FullLoad"), ("Skin.Warning", "Quiet.Warning"), ("Skin.Critical", "Quiet.Critical"),
        ("Skin.Ok", "Quiet.TextSecondary"), ("Skin.Control.Edge", "Quiet.Button.Edge"), ("Skin.Hover", "Quiet.Button.Hover"),
        ("Skin.Accent", "Quiet.Text"), ("Skin.OnAccent", "Quiet.Background"), ("Skin.Font.Body", "Quiet.Font"), ("Skin.Font.Display", "Quiet.Font"),
    ];

    private bool _isPlain;

    public QuietTile()
    {
        Focusable = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
    }

    public TileViewModel? Tile
    {
        get => (TileViewModel?)GetValue(TileProperty);
        set => SetValue(TileProperty, value);
    }

    /// <summary>The template is the new look's own, so it gets the tile itself.</summary>
    public bool IsPlain
    {
        get => _isPlain;
        set
        {
            _isPlain = value;
            Show(); // a template sets its dependency properties first, whatever the order in the XAML
        }
    }

    private void Show()
    {
        foreach (var (skin, quiet) in Keys)
        {
            if (!Resources.Contains(skin) && TryFindResource(quiet) is { } value)
            {
                Resources[skin] = value;
            }
        }

        if (Tile is not { } tile || IsPlain)
        {
            Content = Tile;
            return;
        }

        var look = QuietLook.Of(tile);
        look.TakeColours(key => TryFindResource(key) as Brush ?? SkinManager.Brush("Skin.Line"));
        Content = look;
    }
}
