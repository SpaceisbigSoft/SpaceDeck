using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Checklist that builds a sidebar dashboard from hardware sections.</summary>
public partial class SidebarBuilderWindow : Window
{
    public SidebarBuilderWindow(SidebarBuilderViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        if (SpaceDeck.App.Themes.SkinManager.NewLook)
        {
            Width = 760; // the bar choices stand in one row each
        }

        SpaceDeck.App.Services.Appearance.Attach(this);
        SpaceDeck.App.Services.DialogRoom.Fit(this, growsWithText: SpaceDeck.App.Themes.SkinManager.NewLook);
        model.RequestClose += () => DialogResult = true;
    }
}
