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
        if (SpaceDeck.App.Themes.SkinManager.NewLook)
        {
            // Words without a style ("Value", "for") are as large as the text in the boxes; the title is a heading like others.
            SetResourceReference(FontSizeProperty, "Skin.Size.Body");
            Heading.ClearValue(FontSizeProperty);
            RecordBox.Content = new System.Windows.Controls.TextBlock
            {
                Text = "Also record a session while this rule is active (History → Recordings)", // a tab there, no page of its own
                TextWrapping = TextWrapping.Wrap,
            };
        }

        SpaceDeck.App.Services.Appearance.Attach(this);
        model.RequestClose += () => DialogResult = true;
    }
}
