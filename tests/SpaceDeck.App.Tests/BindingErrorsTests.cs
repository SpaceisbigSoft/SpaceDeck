using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SpaceDeck.App.Tests;

/// <summary>
/// The other tests trust <see cref="BindingErrors"/> to notice a broken binding. These break one on purpose, so that a
/// listener that hears nothing fails here instead of passing everything.
/// </summary>
public sealed class BindingErrorsTests
{
    private sealed record Model(string Name);

    [Fact]
    public void ABrokenPath_IsFound_WithItsNumberAndName() => WpfApp.Run(() =>
    {
        var line = Assert.Single(Show(new Binding("Nmae")));
        Assert.Contains("Error: 40", line, StringComparison.Ordinal);
        Assert.Contains("Nmae", line, StringComparison.Ordinal);
        Assert.False(BindingErrors.IsMissingCanvas(line) || BindingErrors.IsWpfsOwn(line));
    });

    [Fact]
    public void ASourceThatIsNotThere_IsFound_AndOnlyTheCanvasIsExcused() => WpfApp.Run(() =>
    {
        var name = Assert.Single(Show(new Binding("Name") { ElementName = "Nobody" }));
        Assert.Contains("Error: 4 ", name, StringComparison.Ordinal);
        Assert.False(BindingErrors.IsMissingCanvas(name) || BindingErrors.IsWpfsOwn(name));

        var canvas = Assert.Single(Show(new Binding("ShowsRepairs") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Views.DashboardCanvas), 1) }));
        Assert.True(BindingErrors.IsMissingCanvas(canvas));

        var own = Assert.Single(Show(new Binding("HorizontalContentAlignment") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ItemsControl), 1) }));
        Assert.True(BindingErrors.IsWpfsOwn(own));
    });

    /// <summary>A broken binding inside a template counts as well: that is where nearly all of them are.</summary>
    [Fact]
    public void ABrokenPathInATemplate_IsFound() => WpfApp.Run(() =>
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Nmae"));
        var template = new DataTemplate { VisualTree = text };
        var errors = WpfApp.Show(() => new ContentControl { Content = new Model("x"), ContentTemplate = template }, 100, 50);
        Assert.Contains("Error: 40", Assert.Single(errors), StringComparison.Ordinal);
    });

    [Fact]
    public void AWorkingBinding_SaysNothing() => WpfApp.Run(() => Assert.Empty(Show(new Binding("Name"))));

    private static IReadOnlyList<string> Show(Binding binding) => WpfApp.Show(() =>
    {
        var text = new TextBlock { DataContext = new Model("x") };
        text.SetBinding(TextBlock.TextProperty, binding);
        return text;
    }, 100, 50);
}
