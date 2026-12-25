using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Tests;

/// <summary>The header's fan profile picker and the dashboard tile, with a FanControl folder made up here. No program is started.</summary>
public sealed class FanProfilePickerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public FanProfilePickerTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Whoever looks for FanControl again (Settings, another page, the tray): the picker and the tiles follow.</summary>
    [Fact]
    public void FanControlFoundLater_TurnsThePickerOn_AndFillsTheTile() => WpfApp.Run(() =>
    {
        var settings = new AppSettings { SetupCompleted = true };
        using var fans = new FanProfileService(settings);
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var model = Make(settings, fans, client);
        using var tile = new FanProfilesTile(fans);

        Assert.Equal(fans.Install is not null, model.FanControlAvailable); // off, unless this PC has a FanControl of its own

        settings.FanControlExePath = MakeFanControl();
        fans.Refresh();
        Assert.True(model.FanControlAvailable);
        Assert.Equal(["Loud", "Quiet"], model.FanProfiles);
        Assert.Equal("Quiet", model.SelectedFanProfile);
        Assert.Equal((null, null), (model.FanProfileProblem, model.FanProfileStatus));
        Assert.Equal(["Loud", "Quiet"], tile.Choices.Select(c => c.Name));
        Assert.Equal("Quiet", Assert.Single(tile.Choices, c => c.IsCurrent).Name);
        Assert.Null(tile.Status);
    });

    [Fact]
    public void WhyASwitchFailed_StaysThroughARefresh_AndGoesWithTheNextSwitch() => WpfApp.Run(() =>
    {
        var exe = MakeFanControl();
        var settings = new AppSettings { SetupCompleted = true, FanControlExePath = exe };
        using var fans = new FanProfileService(settings);
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var model = Make(settings, fans, client);
        using var tile = new FanProfilesTile(fans);

        // Held open for writing, so the switcher can't open it: no program is started.
        using var held = new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        model.SelectedFanProfile = "Loud";
        Wait(() => model.FanProfileProblem is not null && model.SelectedFanProfile == "Quiet");
        tile.SwitchCommand.Execute(tile.Choices[0]);
        Wait(() => tile.Status is not null);

        fans.Refresh();
        Assert.NotNull(model.FanProfileProblem);
        Assert.NotNull(tile.Status);

        model.OnProfileSwitched("Quiet"); // the one the picker shows already
        Assert.Equal((null, "FanControl: Quiet"), (model.FanProfileProblem, model.FanProfileStatus));
        tile.OnSwitched("Quiet");
        Assert.Null(tile.Status);

        settings.LastFanProfile = "QUIET"; // as another version may have written it
        File.Delete(Path.Combine(_folder, "fc", "Configurations", "CACHE"));
        fans.Refresh();
        Assert.Equal("Quiet", model.SelectedFanProfile);
    });

    /// <summary>FanControl.exe with two configs, "Quiet" loaded. Returns the exe's path.</summary>
    private string MakeFanControl()
    {
        var configs = Path.Combine(_folder, "fc", "Configurations");
        var exe = Path.Combine(_folder, "fc", "FanControl.exe");
        Directory.CreateDirectory(configs);
        File.WriteAllBytes(exe, []);
        File.WriteAllText(Path.Combine(configs, "Quiet.json"), "{ \"a\": 1 }");
        File.WriteAllText(Path.Combine(configs, "Loud.json"), "{ \"a\": 1 }");
        File.WriteAllText(Path.Combine(configs, "CACHE"), """{ "CurrentConfigFileName": "Quiet.json" }""");
        return exe;
    }

    /// <summary>The real view model with every service as the app makes them, but no tray icon and no collector.</summary>
    private static MainViewModel Make(AppSettings settings, FanProfileService fans, CollectorClient client)
    {
        var services = new ServiceCollection();
        services.AddSingleton(settings).AddSingleton(fans).AddSingleton(client);
        services.AddSingleton((TrayService)RuntimeHelpers.GetUninitializedObject(typeof(TrayService))); // no icon on this PC; nothing here notifies
        services.AddSingleton(new DashboardRepository(Path.Combine(AppSettings.Directory, "dashboards")));
        foreach (var type in new[]
        {
            typeof(SensorCustomizationService), typeof(SensorLinker), typeof(ReplayRecorder), typeof(UpdateService), typeof(SensorStore), typeof(DialogService),
            typeof(AlertService), typeof(GlobalHotkeyService), typeof(NtfyService), typeof(RemoteServer), typeof(RemoteSettingsViewModel), typeof(SidebarService),
            typeof(SidebarSettingsViewModel), typeof(RecordingService), typeof(RecordingsViewModel), typeof(StabilityViewModel), typeof(HistoryLoader),
            typeof(HistoryMarks), typeof(AutomationService), typeof(AutomationViewModel), typeof(AlertsViewModel), typeof(DashboardViewModel),
            typeof(StatusLineService), typeof(CoolerScreenService), typeof(CoolerRestartViewModel), typeof(SensorsViewModel), typeof(VoltagesViewModel),
            typeof(FansViewModel), typeof(HistoryViewModel), typeof(SettingsViewModel), typeof(DiagnosticsViewModel), typeof(AboutViewModel),
            typeof(FanProfilesViewModel), typeof(ScreensPageViewModel), typeof(SettingsPageViewModel), typeof(MainViewModel),
        })
        {
            services.AddSingleton(type);
        }

        return services.BuildServiceProvider().GetRequiredService<MainViewModel>();
    }

    private static void Wait(Func<bool> done)
    {
        for (var i = 0; !done() && i < 500; i++)
        {
            Thread.Sleep(20);
            WpfApp.Settle();
        }

        Assert.True(done());
    }
}
