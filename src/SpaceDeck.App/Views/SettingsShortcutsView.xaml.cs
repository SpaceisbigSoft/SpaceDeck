using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class SettingsShortcutsView : UserControl
{
    public SettingsShortcutsView()
    {
        InitializeComponent();
    }

    /// <summary>"Changes apply at once": a shortcut also when its box is left without Enter or Apply.</summary>
    private void Shortcut_FocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && DataContext is SettingsPageViewModel page)
        {
            page.Settings.ApplyChangedHotkeys();
        }
    }
}
