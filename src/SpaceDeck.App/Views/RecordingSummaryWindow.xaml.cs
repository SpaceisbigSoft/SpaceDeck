using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Min/avg/max and time past limits for every sensor in one recording.</summary>
public partial class RecordingSummaryWindow : Window
{
    public RecordingSummaryWindow(RecordingSummaryViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        SpaceDeck.App.Services.Appearance.Attach(this);
        if (SpaceDeck.App.Themes.SkinManager.NewLook)
        {
            (MinColumn.Header, AvgColumn.Header, MaxColumn.Header) = ("Lowest", "Average", "Highest"); // as on its pages
            SensorList.ItemContainerStyle = (Style)Resources["Row"];
            (WarningColumn.DisplayMemberBinding, CriticalColumn.DisplayMemberBinding) = (null, null); // it would win over the template
            (WarningColumn.CellTemplate, CriticalColumn.CellTemplate) = ((DataTemplate)Resources["WarningTime"], (DataTemplate)Resources["CriticalTime"]);

            // Room for the symbols, and all columns side by side without a scroll bar.
            (SensorColumn.Width, HardwareColumn.Width, WarningColumn.Width, CriticalColumn.Width) = (190, 186, 102, 102);
            Width = 940;

            // The skin's text size, not the window's fixed 12 px: a skin with larger text gets wider columns and a wider window.
            var size = SpaceDeck.App.Themes.SkinManager.Double("Skin.Size.Small", 12);
            SensorList.FontSize = size;
            foreach (var column in ((GridView)SensorList.View).Columns)
            {
                var more = Math.Max(0, Math.Ceiling(column.Width * (size / 12 - 1)));
                column.Width += more;
                Width += more;
            }
        }
    }
}
