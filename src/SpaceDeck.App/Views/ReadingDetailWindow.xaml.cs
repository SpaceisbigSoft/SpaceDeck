using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ReadingDetailWindow : Window
{
    public ReadingDetailWindow(ReadingDetailViewModel model)
    {
        DataContext = model;
        InitializeComponent();
    }
}
