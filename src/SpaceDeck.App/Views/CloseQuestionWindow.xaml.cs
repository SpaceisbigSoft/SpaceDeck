using System.Windows;
using System.Windows.Automation;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Views;

/// <summary>Asked the first time the main window is closed: go on in the tray, or end. Escape and Cancel leave the window open.</summary>
public partial class CloseQuestionWindow : Window
{
    /// <param name="offerStart">False when SpaceDeck starts with Windows already.</param>
    public CloseQuestionWindow(bool offerStart)
    {
        InitializeComponent();
        Appearance.Attach(this);
        Width *= Appearance.Scale;
        DialogRoom.Fit(this);
        SourceInitialized += (_, _) => MaxHeight = DialogRoom.Of(this).Height; // then it scrolls
        StartBox.Visibility = offerStart ? Visibility.Visible : Visibility.Collapsed;
        WhereToChange.Text = "You are asked only once. You can change it later in Settings, under "
            + LookWords.Pick("Window & tray.", "Start-up and tray.");
        AutomationProperties.SetHelpText(this, Explanation.Text);
        Loaded += (_, _) => Keep.Focus();
    }

    /// <summary>True: go on in the tray. False: end. Null: neither was chosen.</summary>
    public bool? KeepRunning { get; private set; }

    /// <summary>The box is ticked, and one of the two was chosen.</summary>
    public bool StartWithWindows => KeepRunning is not null && StartBox.Visibility == Visibility.Visible && StartBox.IsChecked == true;

    private void Keep_Click(object sender, RoutedEventArgs e) => Answer(true);

    private void Close_Click(object sender, RoutedEventArgs e) => Answer(false);

    private void Answer(bool keepRunning)
    {
        KeepRunning = keepRunning;
        Close();
    }
}
