using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>A page of the new look's menu.</summary>
/// <param name="key">See <see cref="Core.Navigation.PageMap"/>.</param>
/// <param name="icon">Outline in a 16 x 16 box, drawn with a thin pen.</param>
/// <param name="page">Its view model; a <see cref="TabbedPageViewModel"/> gets a tab strip beside the title.</param>
public sealed partial class MenuPage(string key, string title, string icon, object page) : ObservableObject
{
    /// <summary>The page that is open.</summary>
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>"1 warning" on Alerts; null for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    private StatusBadge? _badge;

    public string Key => key;

    public string Title => title;

    public Geometry Icon { get; } = Outline(icon);

    public object Page => page;

    public TabbedPageViewModel? Tabs => page as TabbedPageViewModel;

    /// <summary>A gap stands above it in the menu.</summary>
    public bool StartsGroup { get; init; }

    /// <summary>Stands at the bottom of the menu.</summary>
    public bool IsAtBottom { get; init; }

    /// <summary>For screen readers, and the tooltip where the menu shows icons only.</summary>
    public string SpokenName => Badge is { } badge ? $"{Title}, {badge.Text}" : Title;

    private static Geometry Outline(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}

/// <summary>The menu's icons. Drawn here because Windows' icon font has no fan and no plain thermometer.</summary>
internal static class MenuIcons
{
    public const string Dashboard = "M2,2 H6.5 V8.5 H2 Z M9.5,2 H14 V5 H9.5 Z M9.5,7.5 H14 V14 H9.5 Z M2,11 H6.5 V14 H2 Z";
    public const string Thermometer = "M6.5,9.2 V3 A1.5,1.5 0 0 1 9.5,3 V9.2 A2.9,2.9 0 1 1 6.5,9.2 Z M8,6 V11.5";
    public const string Chart = "M2,14 H14 M2,10.5 L6,6.5 L9,9 L14,3.5";
    public const string Bell = "M3.5,11.5 C4.5,10.5 4.5,9 4.5,6 A3.5,3.5 0 0 1 11.5,6 C11.5,9 11.5,10.5 12.5,11.5 Z M6.7,14 H9.3";
    public const string Fan = "M8,6.6 C5.6,5.4 5.8,1.8 8.6,1.8 C10.9,1.8 10.9,4.6 9.2,7.3 M9.2,8.7 C11.45,7.2 14.45,9.2 13.05,11.6 C11.9,13.6 9.5,12.2 8,9.4 M6.8,8.7 C6.95,11.4 3.75,13 2.35,10.6 C1.2,8.6 3.6,7.2 6.8,7.3";
    public const string Shield = "M8,1.8 L13.2,3.6 V7.8 C13.2,11 11,13.2 8,14.4 C5,13.2 2.8,11 2.8,7.8 V3.6 Z";
    public const string Screen = "M1.8,2.8 H14.2 V11 H1.8 Z M8,11 V13.8 M5.2,13.8 H10.8";
    public const string Gear = "M6.9,3.1 L7.1,1.4 L8.9,1.4 L9.1,3.1 L10.65,3.75 L12,2.65 L13.35,4 L12.25,5.35 L12.9,6.9 L14.6,7.1 L14.6,8.9 L12.9,9.1 "
        + "L12.25,10.65 L13.35,12 L12,13.35 L10.65,12.25 L9.1,12.9 L8.9,14.6 L7.1,14.6 L6.9,12.9 L5.35,12.25 L4,13.35 L2.65,12 L3.75,10.65 "
        + "L3.1,9.1 L1.4,8.9 L1.4,7.1 L3.1,6.9 L3.75,5.35 L2.65,4 L4,2.65 L5.35,3.75 Z M5.9,8 A2.1,2.1 0 1 1 10.1,8 A2.1,2.1 0 1 1 5.9,8 Z";
}
