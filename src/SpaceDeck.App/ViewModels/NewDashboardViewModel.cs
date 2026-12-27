using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.ViewModels;

/// <summary>One thing a new dashboard can start with.</summary>
/// <param name="LeftOut">What it does without on this PC, or why it can't be chosen; empty when there is nothing to say.</param>
public sealed record StarterChoice(DashboardStarter Starter, string Title, string Description, string LeftOut, bool IsAvailable)
{
    /// <summary>For a screen reader.</summary>
    public string FullText => string.Join(". ", new[] { Title, Description.TrimEnd('.'), LeftOut }.Where(s => s.Length > 0));
}

/// <summary>The new look's "New dashboard": a name, and what to start with.</summary>
public sealed partial class NewDashboardViewModel : ObservableObject
{
    private readonly IReadOnlyList<SensorItem> _sensors;
    private readonly Func<string, string> _uniqueName;

    /// <summary>The name still follows the choice: the user hasn't typed one.</summary>
    private bool _isAutomaticName = true;

    private readonly IReadOnlyList<ConnectedMonitor> _monitors;

    private StarterChoice _selected;

    /// <summary>"Show it on that screen now".</summary>
    [ObservableProperty]
    private bool _opensWindow = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameHint))]
    private string _name = "";

    /// <param name="uniqueName">Adds a number to a name that is taken.</param>
    /// <param name="start">What is chosen at first; null = an empty one.</param>
    /// <param name="monitors">The connected ones: a dashboard made for one of them can be shown there at once.</param>
    public NewDashboardViewModel(IReadOnlyList<SensorItem> sensors, Func<string, string> uniqueName, DashboardStarter? start = null, IReadOnlyList<ConnectedMonitor>? monitors = null)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(uniqueName);
        _sensors = sensors;
        _uniqueName = uniqueName;
        _monitors = monitors ?? [];
        Choices =
        [
            Choice(DashboardStarter.AllDevices, "A tile for every part of this PC, with graphs. Move and resize them as you like"),
            Choice(DashboardStarter.WideScreen, "1920 × 480. In its own window it fills a monitor of this size"),
            Choice(DashboardStarter.TallScreen, "480 × 1920. In its own window it fills a monitor of this size"),
            Choice(DashboardStarter.SquareScreen, "480 × 480"),
            new StarterChoice(DashboardStarter.Empty, "Empty", "Add tiles yourself", "", true),
        ];
        _selected = Choices.FirstOrDefault(c => c.Starter == start && c.IsAvailable) ?? Choices[^1]; // the others are for special screens
        TakeAutomaticName();
    }

    public IReadOnlyList<StarterChoice> Choices { get; }

    /// <summary>The small screen to start with: the kind that is connected, else the wide one.</summary>
    public static DashboardStarter SmallScreenFor(IReadOnlyList<ConnectedMonitor> monitors) =>
        !IsConnected(DashboardStarter.WideScreen, monitors) && IsConnected(DashboardStarter.TallScreen, monitors) ? DashboardStarter.TallScreen : DashboardStarter.WideScreen;

    /// <summary>A monitor of the chosen size is connected.</summary>
    public bool HasMonitor => IsConnected(Selected.Starter, _monitors);

    public bool ShowsAtOnce => HasMonitor && OpensWindow;

    private static bool IsConnected(DashboardStarter starter, IReadOnlyList<ConnectedMonitor> monitors) =>
        PlacedWindows.FullScreenFor(DashboardStarters.ScreenOf(starter), monitors) is not null;

    /// <summary>What a taken or blank name becomes; empty when the name is used as it is.</summary>
    public string NameHint
    {
        get
        {
            var name = Name.Trim();
            var final = FinalName;
            return name.Length == 0 ? $"Without a name it is called “{final}”."
                : final != name ? $"This name is taken. The new one is called “{final}”." : "";
        }
    }

    public StarterChoice Selected
    {
        get => _selected;
        set
        {
            if (value is not null && SetProperty(ref _selected, value)) // a list taken down says "none"
            {
                TakeAutomaticName();
                OnPropertyChanged(nameof(NameHint));
                OnPropertyChanged(nameof(HasMonitor));
            }
        }
    }

    private string FinalName => _uniqueName(string.IsNullOrWhiteSpace(Name) ? DashboardStarters.NameOf(Selected.Starter) : Name.Trim());

    /// <summary>The dashboard as chosen, not added yet.</summary>
    public DashboardDocument Create()
    {
        var doc = DefaultDashboard.CreateStarter(Selected.Starter, _sensors).Document;
        doc.Name = FinalName;
        return doc;
    }

    partial void OnNameChanged(string value) => _isAutomaticName = value == AutomaticName;

    private string AutomaticName => _uniqueName(DashboardStarters.NameOf(Selected.Starter));

    private void TakeAutomaticName()
    {
        if (_isAutomaticName)
        {
            Name = AutomaticName;
        }
    }

    private StarterChoice Choice(DashboardStarter starter, string description)
    {
        var result = DefaultDashboard.CreateStarter(starter, _sensors);
        var available = result.Document.Tiles.Any(t => t.Type is WidgetType.Section or WidgetType.BigNumber || (t.Type == WidgetType.Devices && _sensors.Count > 0));
        return new StarterChoice(starter, DashboardStarters.NameOf(starter), description,
            available ? result.LeftOutText
                : _sensors.Count == 0 ? "SpaceDeck has no readings yet. Wait for the first ones, then open this again."
                : "This PC has no readings for it.",
            available);
    }
}
