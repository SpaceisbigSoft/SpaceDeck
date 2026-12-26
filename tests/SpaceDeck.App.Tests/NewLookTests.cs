using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Themes;
using SpaceDeck.App.Views;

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
    public void EveryNewLookFileLoads_AndEveryControlStyleApplies() => WpfApp.Run(() =>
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

    /// <summary>The Fluent theme aligns every toggle button left and center, also the one inside a drop-down, which then was a dot.</summary>
    [Fact]
    public void ADropDown_OpensWithAClickAnywhere_AndATextBoxPadsOnce() => WpfApp.Run(() =>
    {
        var panel = new StackPanel();
        foreach (var file in new[] { "Skins/MonochromeDark", "NewLook/MonochromeDark", "NewLookControls" })
        {
            panel.Resources.MergedDictionaries.Add(
                (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/Themes/{file}.xaml", UriKind.Relative)));
        }

        var fluent = new Style(typeof(ToggleButton));
        fluent.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left));
        fluent.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        panel.Resources[typeof(ToggleButton)] = fluent;
        var box = new ComboBox { Width = 200 };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Ui.ComboBox");
        panel.Children.Add(box);
        var text = new TextBox { Text = "3.564", Width = 64, HorizontalAlignment = HorizontalAlignment.Left };
        text.SetResourceReference(FrameworkElement.StyleProperty, "Ui.TextBox");
        panel.Children.Add(text);
        panel.Measure(new Size(400, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));

        Assert.All(new[] { 10d, 100, 190 }, x => Assert.NotNull(VisualTreeHelper.HitTest(box, new Point(x, box.ActualHeight / 2))));

        // The padding once, not twice: the text starts where the grey hint stood, and a limit's four digits fit.
        Assert.InRange(text.GetRectFromCharacterIndex(0).X, 11, 15);
    });

    /// <summary>A tile that was dragged had its transform set to null; its bar then failed at every drawing.</summary>
    [Fact]
    public void ABar_Draws_WhereATransformAboveIsNull() => WpfApp.Run(() =>
    {
        var bar = new Ruler { Width = 100, Height = 20, Value = 0.5 };
        var above = new Border { Child = bar, RenderTransform = null, LayoutTransform = null };
        above.Measure(new Size(200, 100));
        above.Arrange(new Rect(0, 0, 200, 100));
        Assert.Equal(VisualTreeHelper.GetDpi(bar).DpiScaleX, PixelGrid.UnitOf(bar));
    });

    /// <summary>The deep blue clashed with the white on dashboards; the sidebar keeps it (owner, 2026-12-23).</summary>
    [Fact]
    public void FullLoad_IsQuietOnDashboards_AndDeepBlueInTheSidebar() => WpfApp.Run(true, () =>
    {
        var canvas = new DashboardCanvas();
        Assert.False(FullLoadTone.GetIsStrong(canvas));
        canvas.Stacked = true;
        Assert.True(FullLoadTone.GetIsStrong(canvas));

        var bar = new StepBar();
        var above = new Border { Child = bar };
        Assert.False(FullLoadTone.GetIsStrong(bar));
        FullLoadTone.SetIsStrong(above, true);
        Assert.True(FullLoadTone.GetIsStrong(bar));
    });

    [Fact]
    public void ANumberBelowItsName_StaysThere_WhenItGetsADigitLess() => WpfApp.Run(() =>
    {
        var name = new Border { Width = 80, Height = 19 };
        var number = new Border { Width = 40, Height = 19 };
        var panel = new SideBySidePanel { Gap = 8, RowGap = 0, Steady = 12, Children = { name, number } };

        double HeightWith(double width)
        {
            number.Width = width;
            panel.InvalidateMeasure(); // what the layout does by itself on screen
            panel.Measure(new Size(132, double.PositiveInfinity));
            return panel.DesiredSize.Height;
        }

        Assert.Equal(19, HeightWith(40));
        Assert.Equal(38, HeightWith(48));
        Assert.Equal(38, HeightWith(40));
        Assert.Equal(19, HeightWith(30));
    });
}
