using System.Windows.Controls;

namespace SpaceDeck.App.Views;

/// <summary>Rename, hide or correct a sensor in the new look, inside <see cref="SensorEditWindow"/>.</summary>
public partial class SensorEditView : UserControl
{
    public SensorEditView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }
}
