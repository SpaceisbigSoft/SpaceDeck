using System.Text.Json.Nodes;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

/// <summary>Updating from 0.2.3, and going back to it and forward again, loses nothing of a dashboard.</summary>
public sealed class OlderVersionTests : IDisposable
{
    /// <summary>The kinds of tile 0.2.3 can read.</summary>
    private static readonly string[] KindsOf023 =
    [
        "BigNumber", "Gauge", "Bar", "Sparkline", "Chart", "Rails", "Fans", "List", "Label", "FanProfiles", "CoreMap", "Clock", "Uptime", "Throughput",
        "Text", "Section", "Image",
    ];

    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-older-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathOf(string id) => Path.Combine(_dir, id + ".json");

    private static string Read(string path) => File.ReadAllText(path).ReplaceLineEndings("\n").Trim();

    /// <summary>The default dashboard with a tile of every kind, a sidebar and a cooler screen, written by 0.2.3 itself.</summary>
    [Theory]
    [InlineData("main", 22)]
    [InlineData("sidebar", 7)]
    [InlineData("cooler", 4)]
    public void AFileFrom023_IsSavedAsItWas(string name, int tiles)
    {
        var old = Read(Path.Combine(AppContext.BaseDirectory, "Files-0.2.3", name + ".json"));
        var id = (string)JsonNode.Parse(old)!["id"]!;
        File.WriteAllText(PathOf(id), old);
        var repo = new DashboardRepository(_dir);
        for (var i = 0; i < 2; i++)
        {
            var doc = Assert.Single(repo.LoadAll());
            Assert.Null(repo.LoadProblem);
            Assert.Equal(tiles, doc.Tiles.Count);
            Assert.All(doc.Tiles, t => Assert.True(t is { Layout: null, BigRows: null, PeakRows: null, RowOrder: null })); // new abilities are off
            Assert.Null(doc.MoveGroups);
            repo.Save(doc);
            Assert.Equal(old, Read(PathOf(id)));
        }

        // Undo and duplicate have it all too.
        var loaded = Assert.Single(repo.LoadAll());
        Assert.Equal(old, DashboardRepository.Serialize(DashboardRepository.FromSnapshot(DashboardRepository.Serialize(loaded))).ReplaceLineEndings("\n"));
        Assert.Equal(tiles, loaded.Clone("Copy").Tiles.Count);
    }

    /// <summary>Fails for a new kind of tile until <c>DashboardRepository.LaterKinds</c> has it.</summary>
    [Fact]
    public void WhatOnlyThisVersionKnows_StandsWhere023LeavesItAlone()
    {
        var file = Saved(Newer());

        Assert.All(file["tiles"]!.AsArray(), t => Assert.Contains((string)t!["type"]!, KindsOf023));
        Assert.Null(file["screen"]);
        Assert.Equal(1920, (int)file["monitor"]!["width"]!);
        Assert.Equal([.. Enum.GetNames<WidgetType>().Except(KindsOf023), "Section"], file["unreadTiles"]!.AsArray().Select(t => (string)t!["type"]!).OrderBy(t => t == "Section"));
    }

    /// <summary>0.2.3 shows a section it doesn't know as the processor.</summary>
    [Theory]
    [InlineData("cooling", 1)]
    [InlineData("voltages", 1)]
    [InlineData("cpu", 2)]
    public void ASectionOnlyThisVersionKnows_IsSetAside(string section, int left)
    {
        var doc = new DashboardDocument
        {
            Id = "a",
            Name = "A",
            Tiles = [new TileSpec { Type = WidgetType.Section, Section = section, ColSpan = 3, RowSpan = 6 }, new TileSpec { Type = WidgetType.Clock, Row = 6, ColSpan = 3, RowSpan = 2 }],
        };
        SectionBars.Normalize(doc.Tiles[0]);
        Assert.Equal(left, Saved(doc)["tiles"]!.AsArray().Count);
        var back = Assert.Single(new DashboardRepository(_dir).LoadAll());
        Assert.Equal((section, null), (back.Tiles[0].Section, back.UnreadTiles)); // first again
        Assert.Equal(DashboardRepository.Serialize(doc), DashboardRepository.Serialize(back));
    }

    [Fact]
    public void BackTo023AndForwardAgain_LosesNothing()
    {
        var doc = Newer();
        var before = DashboardRepository.Serialize(doc);
        var file = Saved(doc);
        Assert.Equal(before, DashboardRepository.Serialize(Assert.Single(new DashboardRepository(_dir).LoadAll())));

        // 0.2.3 writes back the keys it doesn't know, after a change of its own.
        file["name"] = "Renamed";
        File.WriteAllText(PathOf(doc.Id), file.ToJsonString());
        doc.Name = "Renamed";
        Assert.Equal(DashboardRepository.Serialize(doc), DashboardRepository.Serialize(Assert.Single(new DashboardRepository(_dir).LoadAll())));

        var shared = Path.Combine(_dir, "shared.txt");
        DashboardRepository.Export(doc, shared);
        var imported = DashboardRepository.Import(shared);
        Assert.Equal((doc.Tiles.Count, 1920, null), (imported.Tiles.Count, imported.Screen!.Width, imported.UnreadTiles));
    }

    [Fact]
    public void AScreenChosenIn023SinceThen_Stays()
    {
        var file = Saved(Newer());
        file["screen"] = JsonNode.Parse("""{ "width": 480, "height": 480 }""");
        var doc = DashboardRepository.Deserialize(file.ToJsonString())!;
        Assert.Equal(480, doc.Screen!.Width);
        Assert.DoesNotContain("monitor", DashboardRepository.ForFile(doc), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("""{ "width": "wide" }""")]
    [InlineData("""{ "width": 0, "height": 99999 }""")]
    public void ADamagedMonitor_IsAnOrdinaryDashboard(string monitor) =>
        Assert.Null(DashboardRepository.Deserialize($$"""{ "tiles": [ { "type": "Clock" } ], "monitor": {{monitor}} }""")!.Screen);

    /// <summary>A shared file of the size allowed, full of tiles: this test would run for minutes if each were compared with all.</summary>
    [Theory]
    [InlineData("""{ "type": "Clock" }""")]
    [InlineData("""{ "type": 99 }""")]
    public void AnImportFullOfTiles_IsCut(string tile)
    {
        var many = string.Join(',', Enumerable.Repeat(tile, 90_000));
        var path = Path.Combine(_dir, "many.txt");
        File.WriteAllText(path, $$"""{ "tiles": [ { "type": "Label" }, {{many}} ], "unreadTiles": [ {{many}} ] }""");
        Assert.InRange(new FileInfo(path).Length, 1, DashboardRepository.MaxImportBytes);

        var doc = DashboardRepository.Import(path);
        Assert.InRange(doc.Tiles.Count, 1, DashboardRepository.MaxTiles);
        Assert.InRange(doc.UnreadTiles?.Count ?? 0, 0, DashboardRepository.MaxTiles);
    }

    private JsonObject Saved(DashboardDocument doc)
    {
        new DashboardRepository(_dir).Save(doc);
        return JsonNode.Parse(File.ReadAllText(PathOf(doc.Id)))!.AsObject();
    }

    /// <summary>A tile of every kind, those 0.2.3 knows first, and everything else that came with 0.3.0.</summary>
    private static DashboardDocument Newer()
    {
        var doc = new DashboardDocument
        {
            Id = "newer",
            Name = "Wide",
            MoveGroups = true,
            Screen = new DashboardScreen { Width = 1920, Height = 480 },
            Tiles = [.. Enum.GetValues<WidgetType>().OrderBy(t => KindsOf023.Contains(t.ToString()) ? 0 : 1).Select((type, i) => new TileSpec { Type = type, Row = i * 10, ColSpan = 6, RowSpan = 6 })],
        };
        var section = doc.Tiles.Single(t => t.Type == WidgetType.Section);
        (section.Section, section.Layout, section.BigRows, section.PeakRows, section.RowOrder) = ("cooling", SectionLayouts.Part, ["Coolant"], ["Pump"], ["Pump", "Coolant"]);
        SectionBars.Normalize(section);
        return doc;
    }
}
