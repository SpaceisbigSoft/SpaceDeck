using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ReadingColoursWindow : Window
{
    public ReadingColoursWindow(ReadingColoursViewModel model)
    {
        DataContext = model;
        InitializeComponent();
    }
}
