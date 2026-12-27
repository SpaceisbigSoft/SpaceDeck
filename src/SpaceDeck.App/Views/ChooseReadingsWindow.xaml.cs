using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ChooseReadingsWindow : Window
{
    public ChooseReadingsWindow(ChooseReadingsViewModel model)
    {
        DataContext = model;
        InitializeComponent();
    }
}
