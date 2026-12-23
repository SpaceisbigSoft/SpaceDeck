using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Tests;

public class NewLookTests
{
    [Fact]
    public void TheLookList_OffersEverySkinTwice_ClassicBelow()
    {
        var all = SkinManager.Available;
        var classic = all.SkipWhile(s => s.NewLook).ToList();

        Assert.Equal(15, classic.Count);
        Assert.All(classic, s => Assert.False(s.NewLook));
        Assert.Equal(classic.Select(s => s.Id), all.Take(15).Select(s => s.Id));
        Assert.Equal(classic.Select(s => s.Name), all.Take(15).Select(s => s.Name + ", classic"));
        Assert.Equal("Monochrome light", all[0].Name);
        Assert.Equal("As before 0.3", Assert.Single(classic.Select(s => s.Group).Distinct()));
        Assert.Equal("", Assert.Single(all.Take(15).Select(s => s.Group).Distinct()));
    }

    /// <summary>A mistake in a XAML style only shows when it is used: use each one once, in every skin.</summary>
    [Fact]
    public void EveryNewLookFileLoads_AndEveryControlStyleApplies() => OnStaThread(() =>
    {
        foreach (var skin in SkinManager.Available.Where(s => s.NewLook).SelectMany(s => s.Id == SkinManager.FluentSkin ? new[] { "FluentLight", "FluentDark" } : [s.Id]))
        {
            var panel = new StackPanel();
            foreach (var file in new[] { $"Skins/{skin}", $"NewLook/{skin}", "NewLookControls" })
            {
                panel.Resources.MergedDictionaries.Add(
                    (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/Themes/{file}.xaml", UriKind.Relative)));
            }

            var controls = panel.Resources.MergedDictionaries[^1];
            foreach (var key in controls.Keys.OfType<string>().Where(k => !k.StartsWith("Ui.FocusRing", StringComparison.Ordinal)))
            {
                var style = (Style)controls[key];
                var element = (FrameworkElement)Activator.CreateInstance(style.TargetType)!;
                element.SetResourceReference(FrameworkElement.StyleProperty, key);
                panel.Children.Add(element);
                element.IsEnabled = false;
                element.IsEnabled = true;
            }

            panel.Measure(new Size(400, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));

            Assert.All(panel.Children.OfType<Control>(), c => Assert.NotNull(c.Template));
            Assert.Equal(32, panel.Children.OfType<Button>().First(b => b.Style == controls["Ui.Button"]).ActualHeight);
        }
    });

    private static void OnStaThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException("Failed on the STA thread.", error);
        }
    }
}
