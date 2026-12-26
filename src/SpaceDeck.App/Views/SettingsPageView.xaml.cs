using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class SettingsPageView : UserControl
{
    /// <summary>Below this the groups stand as tabs above the rows, which need the width themselves.</summary>
    private const double RoomForList = 900;

    private readonly DispatcherTimer _foundTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private SettingsPageViewModel? _model;
    private SettingRow? _found;

    public SettingsPageView()
    {
        InitializeComponent();
        _foundTimer.Tick += (_, _) => MarkFound(null);
        SizeChanged += (_, e) => PlaceGroups(e.NewSize.Width < RoomForList);
        Loaded += (_, _) => Watch(DataContext as SettingsPageViewModel);
        Unloaded += (_, _) => Watch(null); // the view model lives as long as the app
        DataContextChanged += (_, _) => Watch(IsLoaded ? DataContext as SettingsPageViewModel : null);
    }

    private void PlaceGroups(bool narrow)
    {
        GroupTabs.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        GroupList.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Watch(SettingsPageViewModel? model)
    {
        if (_model is not null)
        {
            _model.RowWanted -= ShowWantedRow;
            _model.PropertyChanged -= OnModelChanged;
        }

        MarkFound(null);
        _model = model;
        if (_model is not null)
        {
            _model.RowWanted += ShowWantedRow;
            _model.PropertyChanged += OnModelChanged;
            ShowWantedRow(); // asked for before this view was there
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsPageViewModel.SelectedGroup))
        {
            RowScroller.ScrollToTop();
        }
    }

    // After the layout: the group's rows may only just be coming up.
    private void ShowWantedRow() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_model?.TakeWantedRow() is { } key && FindRow(Rows, key) is { } row)
        {
            row.BringIntoView();
            MarkFound(row);
            row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    });

    /// <summary>Marks the row the search jumped to for a few seconds.</summary>
    private void MarkFound(SettingRow? row)
    {
        _foundTimer.Stop();
        if (_found is not null)
        {
            _found.IsFound = false;
        }

        _found = row;
        if (row is not null)
        {
            row.IsFound = true;
            _foundTimer.Start();
        }
    }

    private static SettingRow? FindRow(DependencyObject parent, string key)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child is SettingRow row && row.Key == key ? row : FindRow(child, key)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
