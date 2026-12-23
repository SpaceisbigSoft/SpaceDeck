namespace SpaceDeck.App.ViewModels;

/// <summary>The Settings page of the new look. A stand-in until it has a view of its own: the three earlier pages as tabs.</summary>
public sealed class SettingsPageViewModel(SettingsViewModel settings, DiagnosticsViewModel diagnostics, AboutViewModel about)
    : TabbedPageViewModel(
        new PageTab("settings", "General", settings),
        new PageTab("diagnostics", "Troubleshooting", diagnostics),
        new PageTab("about", "About and updates", about));
