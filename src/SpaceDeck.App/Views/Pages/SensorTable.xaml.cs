using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Views.Pages;

/// <summary>The new look's table of sensors, used by All sensors, Fans and pump, and Voltages.</summary>
public partial class SensorTable : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = Property<IEnumerable>(nameof(ItemsSource));
    public static readonly DependencyProperty ActionsProperty = Property<SensorsViewModel>(nameof(Actions));
    public static readonly DependencyProperty ExtraHeadingProperty = Property<string>(nameof(ExtraHeading));
    public static readonly DependencyProperty ExtraTemplateProperty = Property<DataTemplate>(nameof(ExtraTemplate));
    public static readonly DependencyProperty EmptyProperty = Property<EmptyList>(nameof(Empty));
    public static readonly DependencyProperty ClearCommandProperty = Property<ICommand>(nameof(ClearCommand));

    public static readonly DependencyProperty ShowsExtraProperty = DependencyProperty.Register(
        nameof(ShowsExtra), typeof(bool), typeof(SensorTable), new PropertyMetadata(true));

    public static readonly DependencyProperty ButtonsInMenuProperty = DependencyProperty.Register(
        nameof(ButtonsInMenu), typeof(bool), typeof(SensorTable), new PropertyMetadata(false));

    public static readonly DependencyProperty MenuWordsProperty = DependencyProperty.Register(
        nameof(MenuWords), typeof(string), typeof(SensorTable), new PropertyMetadata(RareCommands));

    private const string RareCommands = "Hide, reset lowest and highest, correct";
    private const double ExtraWidth = 120;

    public SensorTable()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            SkinManager.SkinChanged -= OnSkinChanged; // static: only while shown
            SkinManager.SkinChanged += OnSkinChanged;
            UpdateColumns();
            ShowOrder();
        };
        Unloaded += (_, _) => SkinManager.SkinChanged -= OnSkinChanged;
    }

    /// <summary>A view (<see cref="ICollectionView"/>) of <see cref="SensorItem"/>s, grouped by hardware.</summary>
    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>What the buttons in a row do.</summary>
    public SensorsViewModel? Actions
    {
        get => (SensorsViewModel?)GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <summary>Heading of the column between "Now" and "Lowest".</summary>
    public string? ExtraHeading
    {
        get => (string?)GetValue(ExtraHeadingProperty);
        set => SetValue(ExtraHeadingProperty, value);
    }

    public DataTemplate? ExtraTemplate
    {
        get => (DataTemplate?)GetValue(ExtraTemplateProperty);
        set => SetValue(ExtraTemplateProperty, value);
    }

    /// <summary>What the line under the name says while that column doesn't fit (a graph has no words).</summary>
    public MissingColumns ExtraInWords { get; set; }

    /// <summary>Every row has the same type, so the heading is only "Sensor".</summary>
    public bool OneType
    {
        get => TypeHeading.Visibility != Visibility.Visible;
        set => TypeHeading.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The column between "Now" and "Lowest" fits, so a page can explain what is drawn there.</summary>
    public bool ShowsExtra
    {
        get => (bool)GetValue(ShowsExtraProperty);
        private set => SetValue(ShowsExtraProperty, value);
    }

    /// <summary>Rename and Limit have no room in the rows and stand in the menu of "…".</summary>
    public bool ButtonsInMenu
    {
        get => (bool)GetValue(ButtonsInMenuProperty);
        private set => SetValue(ButtonsInMenuProperty, value);
    }

    /// <summary>What the menu of "…" holds.</summary>
    public string MenuWords
    {
        get => (string)GetValue(MenuWordsProperty);
        private set => SetValue(MenuWordsProperty, value);
    }

    /// <summary>Shown while there are no rows.</summary>
    public EmptyList? Empty
    {
        get => (EmptyList?)GetValue(EmptyProperty);
        set => SetValue(EmptyProperty, value);
    }

    /// <summary>Behind the button of <see cref="Empty"/>.</summary>
    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    private ICollectionView? View => ItemsSource as ICollectionView;

    private static DependencyProperty Property<T>(string name) => DependencyProperty.Register(name, typeof(T), typeof(SensorTable));

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateColumns();
        }
    }

    /// <summary>Other fonts: the buttons must be measured first.</summary>
    private void OnSkinChanged() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateColumns);

    /// <summary>Column widths from the skin's font, so no usual value is cut off in any skin.</summary>
    private void UpdateColumns()
    {
        if (ActualWidth <= 0)
        {
            return;
        }

        var strong = TryFindResource("Skin.Weight.Strong") as FontWeight? ?? FontWeights.SemiBold; // as "Now" is drawn
        var columns = new SensorColumns(
            Now: Math.Max(112, Math.Max(WidthOf("0 RPM, stopped", strong), WidthOf("1,023.9 MB/s", strong))),
            Extra: ExtraWidth,
            Extreme: Math.Max(72, WidthOf("1,023.9 MB/s", FontWeights.Normal)),
            Limit: Math.Max(165, WidthOf("critical from 1,000 °C", FontWeights.Normal)))
            .Fit(Headings.ActualWidth > 0 ? Headings.ActualWidth : ActualWidth - 18, ButtonsRoom.DesiredSize.Width, MenuRoom.DesiredSize.Width,
                limitWords: Math.Max(WidthOf("Voltage · warns outside 3.135–3.465", FontWeights.Normal, "Skin.Size.Small"),
                    WidthOf("Temperature · warns 100, critical 105", FontWeights.Normal, "Skin.Size.Small")));
        ButtonsInMenu = columns.ButtonsInMenu;
        MenuWords = ButtonsInMenu ? "Rename, limit, hide, reset lowest and highest, correct" : RareCommands;
        ShowsExtra = columns.Extra > 0;
        ButtonsPlace.Width = (ButtonsInMenu ? MenuRoom : (FrameworkElement)ButtonsRoom).DesiredSize.Width;
        if (!TableRow.GetWidths(this).SequenceEqual(columns.Widths))
        {
            TableRow.SetWidths(this, columns.Widths);
        }

        SensorCell.SetMissing(this, (columns.Limit > 0 ? MissingColumns.None : MissingColumns.Limit) | (columns.Extra > 0 ? MissingColumns.None : ExtraInWords));
    }

    private double WidthOf(string text, FontWeight weight, string size = "Skin.Size.Body")
    {
        var family = TryFindResource("Skin.Font.Body") as FontFamily ?? FontFamily;
        return Math.Ceiling(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal),
            TryFindResource(size) as double? ?? FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace) + 1;
    }

    /// <summary>First click: smallest first; second: largest first; third: the hardware's own order again.</summary>
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string property } || View is not { } view)
        {
            return;
        }

        ListSortDirection? now = view.SortDescriptions is [var sorted, ..] && sorted.PropertyName == property ? sorted.Direction : null;
        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            if (now != ListSortDirection.Descending)
            {
                view.SortDescriptions.Add(new SortDescription(property, now is null ? ListSortDirection.Ascending : ListSortDirection.Descending));
            }
        }

        ShowOrder();
    }

    /// <summary>An arrow after the heading that sorts.</summary>
    private void ShowOrder()
    {
        foreach (var heading in Headings.Children.OfType<Panel>().Append(TypeHeading).SelectMany(p => p.Children.OfType<Button>()).Concat(Headings.Children.OfType<Button>()))
        {
            if (heading is { Tag: string property, Content: string text })
            {
                ListSortDirection? order = View?.SortDescriptions is [var sorted, ..] && sorted.PropertyName == property ? sorted.Direction : null;
                var word = text.Split(' ')[0];
                heading.Content = order switch
                {
                    ListSortDirection.Ascending => word + " ↑",
                    ListSortDirection.Descending => word + " ↓",
                    _ => word,
                };
                AutomationProperties.SetName(heading, order switch
                {
                    ListSortDirection.Ascending => $"{word}, sorted upwards",
                    ListSortDirection.Descending => $"{word}, sorted downwards",
                    _ => $"Sort by {word.ToLowerInvariant()}",
                });
            }
        }
    }

    /// <summary>The rarer commands of a row. Built when asked for, so rows stay light.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SensorItem sensor } button && Actions is { } actions)
        {
            Open(new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom }, sensor, actions, withButtons: ButtonsInMenu);
        }
    }

    /// <summary>A double click renames, as in the classic table. The buttons take their own clicks.</summary>
    private void Row_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: SensorItem sensor } && Actions?.CustomizeCommand is { } rename)
        {
            e.Handled = true;
            rename.Execute(sensor);
        }
    }

    /// <summary>Right click, or the menu key on one of the row's buttons: all of the row's commands.</summary>
    private void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SensorItem sensor } row || Actions is not { } actions)
        {
            return;
        }

        e.Handled = true;
        var byKeyboard = e.CursorLeft < 0;
        var menu = new ContextMenu
        {
            PlacementTarget = byKeyboard ? e.OriginalSource as UIElement ?? row : row,
            Placement = byKeyboard ? PlacementMode.Bottom : PlacementMode.MousePoint,
        };
        Open(menu, sensor, actions, withButtons: true);
    }

    private static void Open(ContextMenu menu, SensorItem sensor, SensorsViewModel actions, bool withButtons)
    {
        if (withButtons)
        {
            Add("Rename…", actions.CustomizeCommand);
            Add("Limit…", actions.EditLimitCommand);
        }

        Add(sensor.IsHidden ? "Show again" : "Hide", actions.ToggleHiddenCommand);
        Add("Reset lowest and highest", actions.ResetMinMaxCommand);
        Add("Correct the reading…", actions.CustomizeCommand);
        if (CalculatedSensor.IsCalculated(sensor.Id))
        {
            Add("Edit calculated sensor…", actions.EditCalculatedCommand);
        }

        menu.IsOpen = true;

        void Add(string text, ICommand command) => menu.Items.Add(new MenuItem { Header = text, Command = command, CommandParameter = sensor });
    }
}
