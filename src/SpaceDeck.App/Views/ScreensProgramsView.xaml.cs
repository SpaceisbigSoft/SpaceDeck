using System.Windows.Controls;
using System.Windows.Navigation;
using SpaceDeck.App.Services;

namespace SpaceDeck.App.Views;

public partial class ScreensProgramsView : UserControl
{
    public ScreensProgramsView()
    {
        InitializeComponent();
    }

    private void Readme_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        CollectorServiceStatus.OpenWebUrl(e.Uri.AbsoluteUri);
    }
}
