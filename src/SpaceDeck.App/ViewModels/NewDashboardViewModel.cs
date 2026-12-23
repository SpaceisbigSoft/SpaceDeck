using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>One thing a new dashboard can start with.</summary>
/// <param name="LeftOut">What it does without on this PC, or why it can't be chosen; empty when there is nothing to say.</param>
public sealed record StarterChoice(DashboardStarter Starter, string Title, string Description, string LeftOut, bool IsAvailable)
{
    public bool IsForScreen => DashboardStarters.ScreenOf(Starter) is not null;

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

    private StarterChoice _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameHint))]
    private string _name = "";

    /// <summary>The style of a screen's dashboard (<see cref="DashboardStyles"/>); null = the chosen look.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlain), nameof(IsHeadroom), nameof(IsQuiet))]
    private string? _style;

    /// <param name="uniqueName">Adds a number to a name that is taken.</param>
    public NewDashboardViewModel(IReadOnlyList<SensorItem> sensors, Func<string, string> uniqueName)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(uniqueName);
        _sensors = sensors;
        _uniqueName = uniqueName;
        Choices =
        [
            Choice(DashboardStarter.ByPart, "CPU, graphics card, cooling, memory, voltages and a chart"),
            Choice(DashboardStarter.Headroom, "How close everything is to its limit, in its own colours"),
            Choice(DashboardStarter.QuietRuler, "Every reading in its own box, with low, peak and limit"),
            Choice(DashboardStarter.WideScreen, "1920 × 480. In its own window it fills a monitor of this size"),
            Choice(DashboardStarter.TallScreen, "480 × 1920. In its own window it fills a monitor of this size"),
            Choice(DashboardStarter.SquareScreen, "480 × 480"),
            new StarterChoice(DashboardStarter.Empty, "Empty", "Add tiles yourself", "", true),
        ];
        _selected = Choices.First(c => c.IsAvailable);
        TakeAutomaticName();
    }

    public IReadOnlyList<StarterChoice> Choices { get; }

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
                OnPropertyChanged(nameof(ShowsStyles));
                OnPropertyChanged(nameof(NameHint));
            }
        }
    }

    public bool ShowsStyles => Selected.IsForScreen;

    public bool IsPlain
    {
        get => Style is null;
        set => Choose(value, null);
    }

    public bool IsHeadroom
    {
        get => Style == DashboardStyles.Headroom;
        set => Choose(value, DashboardStyles.Headroom);
    }

    public bool IsQuiet
    {
        get => Style == DashboardStyles.QuietRuler;
        set => Choose(value, DashboardStyles.QuietRuler);
    }

    private string FinalName => _uniqueName(string.IsNullOrWhiteSpace(Name) ? DashboardStarters.NameOf(Selected.Starter) : Name.Trim());

    /// <summary>The dashboard as chosen, not added yet.</summary>
    public DashboardDocument Create()
    {
        var doc = DefaultDashboard.CreateStarter(Selected.Starter, _sensors, Style).Document;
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

    private void Choose(bool chosen, string? style)
    {
        if (chosen) // the one that is unchecked says nothing
        {
            Style = style;
        }
    }

    private StarterChoice Choice(DashboardStarter starter, string description)
    {
        var result = DefaultDashboard.CreateStarter(starter, _sensors);
        var available = result.Document.Tiles.Any(t => t.Type is WidgetType.Section or WidgetType.BigNumber);
        return new StarterChoice(starter, DashboardStarters.NameOf(starter), description,
            available ? result.LeftOutText
                : _sensors.Count == 0 ? "SpaceDeck has no readings yet. Wait for the first ones, then open this again."
                : "This PC has no readings for it.",
            available);
    }
}
