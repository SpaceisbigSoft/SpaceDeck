namespace SpaceDeck.App.ViewModels;

/// <summary>The Screens page of the new look. A stand-in until it has tabs of its own: they are still in the settings.</summary>
public sealed class ScreensPageViewModel(SettingsViewModel settings) : TabbedPageViewModel(new PageTab("sidebar", "Sidebar", settings));
