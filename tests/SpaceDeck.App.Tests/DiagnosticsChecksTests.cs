using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The setup checklist doesn't say "Everything is set up" while two programs may talk to one USB controller.</summary>
public sealed class DiagnosticsChecksTests : IDisposable
{
    private const string Title = "USB fan and cooler controllers";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public DiagnosticsChecksTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)] // the classic page stays as it was
    public void UsbControllersBesideFanControl_AreAWarningWithItsSwitch(bool newLook, bool controllers, bool expected) => WpfApp.Run(newLook, () =>
    {
        var fanControl = Path.Combine(_folder, "FanControl");
        Directory.CreateDirectory(Path.Combine(fanControl, "Configurations"));
        File.WriteAllText(Path.Combine(fanControl, "FanControl.exe"), "");
        var settings = new AppSettings { FanControlExePath = Path.Combine(fanControl, "FanControl.exe") };
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var checks = new DiagnosticsViewModel(store, fans, settings, new DialogService(store, settings, fans), new ReplayRecorder(_client));
        store.CollectorStatus = new CollectorStatusMessage(1000, true, true, controllers, 3600, true, true, "x", null);

        checks.Refresh();
        Assert.NotNull(fans.Install);
        var check = checks.Checks.SingleOrDefault(c => c.Title == Title);
        Assert.Equal(expected, check is not null);
        Assert.False(expected && checks.Summary == "Everything is set up.");
        if (check is not null)
        {
            Assert.Equal(DiagnosticState.Warning, check.State);
            var asked = 0;
            checks.ControllersSwitchWanted += () => asked++;
            check.Action!.Execute(null);
            Assert.Equal(1, asked);
        }
    });
}
