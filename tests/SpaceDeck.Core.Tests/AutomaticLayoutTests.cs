using System.Text.Json;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

/// <summary>The first dashboard is completed when more sensors arrive, until somebody changes it.</summary>
public sealed class AutomaticLayoutTests
{
    private static DashboardDocument Made(params string[] sensors)
    {
        var doc = new DashboardDocument { Name = "Main", MoveGroups = true };
        for (var i = 0; i < sensors.Length; i++)
        {
            doc.Tiles.Add(new TileSpec { Title = sensors[i], Col = i % 4 * 3, Row = i / 4 * 4, Sensors = [sensors[i]], HardwareName = "Card" });
        }

        doc.Tiles.Add(new TileSpec { Type = WidgetType.Chart, Row = 20, Sensors = [.. sensors], SensorDevices = new() { [sensors[0]] = "Card" } });
        AutomaticLayout.Mark(doc);
        return doc;
    }

    private static DashboardDocument Reloaded(DashboardDocument doc) => DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!;

    [Fact]
    public void MoreSensors_CompleteIt_AlsoAfterARestart_AndFewerDoNot()
    {
        var shown = Reloaded(Made("gpu"));
        Assert.True(AutomaticLayout.IsUntouched(shown));
        Assert.True(AutomaticLayout.ShouldComplete(shown, Made("cpu", "gpu", "fan")));
        Assert.False(AutomaticLayout.ShouldComplete(shown, Made("gpu")));
        Assert.False(AutomaticLayout.ShouldComplete(Made("cpu", "gpu"), Made("cpu")));
    }

    [Fact]
    public void AnotherPlaceAmongTheTabs_IsNoChange()
    {
        var doc = Made("gpu");
        doc.Order = 3;
        Assert.True(AutomaticLayout.IsUntouched(Reloaded(doc)));
    }

    [Fact]
    public void AnyChange_MakesItTheUsers()
    {
        Action<DashboardDocument>[] changes =
        [
            d => d.Name = "Games",
            d => d.Tiles[0].Col++,
            d => d.Tiles[0].Title = "Mine",
            d => d.Tiles.RemoveAt(0),
            d => d.MoveGroups = false,
            d => d.Background = new DashboardBackground { Path = @"C:\a.png" },
            d => d.Screen = new DashboardScreen(),
        ];
        foreach (var change in changes)
        {
            var doc = Made("gpu");
            change(doc);
            Assert.False(AutomaticLayout.ShouldComplete(doc, Made("cpu", "gpu", "fan")));
        }
    }

    [Fact]
    public void AnOlderDashboard_ACopy_AndAnImportedOne_AreTheUsers()
    {
        var old = Made("gpu");
        old.MadeAs = null;
        Assert.False(AutomaticLayout.ShouldComplete(old, Made("cpu", "gpu")));
        Assert.DoesNotContain("madeAs", DashboardRepository.Serialize(old), StringComparison.Ordinal); // no new key in older files
        Assert.False(AutomaticLayout.IsUntouched(Made("gpu").Clone("Copy")));

        var path = Path.GetTempFileName();
        try
        {
            DashboardRepository.Export(Made("gpu"), path);
            Assert.Null(DashboardRepository.Import(path).MadeAs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>0.2.3 keeps the key without knowing it, so what it changes must count all the same.</summary>
    [Fact]
    public void AChangeInAnOlderVersion_CountsToo()
    {
        var json = DashboardRepository.Serialize(Made("gpu"));
        Assert.True(JsonDocument.Parse(json).RootElement.TryGetProperty("madeAs", out _));
        var edited = DashboardRepository.Deserialize(json.Replace("\"colSpan\": 3", "\"colSpan\": 4", StringComparison.Ordinal))!;
        Assert.NotNull(edited.MadeAs);
        Assert.False(AutomaticLayout.IsUntouched(edited));
    }
}
