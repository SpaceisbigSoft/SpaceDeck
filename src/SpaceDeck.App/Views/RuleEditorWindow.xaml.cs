using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Add or edit one automation rule.</summary>
public partial class RuleEditorWindow : Window
{
    public RuleEditorWindow(RuleEditorViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        TimeCaption.Text = SpaceDeck.App.Themes.LookWords.Pick(TimeCaption.Text, "Between (like 22:30 or 10:30 PM, may cross midnight)");
        SpaceDeck.App.Services.Appearance.Attach(this);
        model.RequestClose += () => DialogResult = true;
    }
}
