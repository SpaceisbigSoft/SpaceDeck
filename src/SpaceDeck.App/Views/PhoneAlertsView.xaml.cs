using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class PhoneAlertsView : UserControl
{
    public PhoneAlertsView()
    {
        InitializeComponent();
    }

    private void TokenBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is RemoteSettingsViewModel model)
        {
            TokenBox.Password = model.NtfyAccessToken ?? "";
        }
    }

    /// <summary>Saved when the box loses the focus (like the other text boxes), not on every key.</summary>
    private void TokenBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is RemoteSettingsViewModel model && !string.Equals(model.NtfyAccessToken ?? "", TokenBox.Password.Trim(), StringComparison.Ordinal))
        {
            model.NtfyAccessToken = TokenBox.Password;
        }
    }
}
