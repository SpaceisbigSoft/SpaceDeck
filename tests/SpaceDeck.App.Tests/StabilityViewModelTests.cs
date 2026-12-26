using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The Stability page's texts.</summary>
public sealed class StabilityViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public StabilityViewModelTests() => AppSettings.UseDirectory(_folder);

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static StabilityMessage Message(string? problem, params CrashReport[] crashes)
    {
        var from = DateTimeOffset.UtcNow.AddHours(-10.5).ToUnixTimeMilliseconds();
        return new StabilityMessage(from, from, 0, 0, null, null, [], [], crashes, problem, false);
    }

    private SensorStore Store() => new(_client, new AppSettings(), new SensorCustomizationService()) { ConnectionState = ConnectionState.Connected };

    [Fact]
    public void CleanTime_IsNotClaimed_WhileTheLogCantBeRead() => WpfApp.Run(() =>
    {
        var store = Store();
        store.Stability = Message("Windows' System log couldn't be read.");
        var page = new StabilityViewModel(store);
        Assert.Equal("Not known", page.CleanText); // never read since the app started

        store.Stability = Message(null);
        Assert.Equal("10 hours without a hardware error or crash", page.CleanText);

        store.Stability = Message("Windows' System log couldn't be read.");
        Assert.StartsWith("10 hours without a hardware error or crash, as of ", page.CleanText, StringComparison.Ordinal);
    });

    [Fact]
    public void ACrashReport_FollowsTheTemperatureUnit() => WpfApp.Run(() =>
    {
        var store = Store();
        store.Stability = Message(null, new CrashReport("x", 1, 1, "Blue screen", 0, null, null, [0, 0, 0, 0], ["", "", "", ""], false, false, null, null, 0, 300,
            [new CrashSensorPeak("cpu", "CPU Package", "CPU", SensorKind.Temperature, 100, 100, 100, 100, 1)], null, 1));
        var page = new StabilityViewModel(store);
        Assert.Contains("100", Assert.Single(page.Crashes).Highlights, StringComparison.Ordinal);

        store.TemperatureUnit = TemperatureUnit.Fahrenheit;

        Assert.Contains("212", Assert.Single(page.Crashes).Highlights, StringComparison.Ordinal);
    });
}
