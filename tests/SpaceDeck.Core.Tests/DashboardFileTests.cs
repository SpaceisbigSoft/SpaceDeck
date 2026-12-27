using System.Collections;
using System.Reflection;
using System.Text.Json;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

/// <summary>What a dashboard file keeps: every setting, and tiles this version can't show.</summary>
public sealed class DashboardFileTests : IDisposable
{
    private const string WithBadTiles = """
        {
          "name": "Main", "style": "headroom",
          "tiles": [
            { "type": "Clock", "col": 0, "row": 0, "colSpan": 3, "rowSpan": 3 },
            { "type": "Hologram", "col": 3, "row": 0, "depth": 7 },
            { "type": "BigNumber", "col": "left" },
            { "type": 99 },
            5,
            null,
            { "type": "ClosestToLimit", "col": 0, "row": 4, "colSpan": 7, "rowSpan": 2 }
          ]
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-dashboards-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ATileThatCantBeRead_CostsOnlyThatTile_AndStaysInTheFile()
    {
        File.WriteAllText(Path.Combine(_dir, "main.json"), WithBadTiles);
        var repo = new DashboardRepository(_dir);
        var doc = Assert.Single(repo.LoadAll());

        Assert.Equal([WidgetType.Clock, WidgetType.ClosestToLimit], doc.Tiles.Select(t => t.Type).ToArray());
        Assert.Contains("4 tiles", repo.LoadProblem, StringComparison.Ordinal);
        Assert.Equal(WithBadTiles, File.ReadAllText(Path.Combine(_dir, "main.json"))); // loading writes nothing

        repo.Save(doc);
        doc = Assert.Single(repo.LoadAll());
        Assert.Equal(2, doc.Tiles.Count);
        Assert.Equal(4, doc.UnreadTiles!.Count);
        Assert.Equal(7, doc.UnreadTiles.Single(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("depth", out _)).GetProperty("depth").GetInt32());
        Assert.Null(repo.LoadProblem); // told once, not at every start
        Assert.Equal(4, doc.Clone("Copy").UnreadTiles!.Count);
        Assert.Equal(4, DashboardRepository.FromSnapshot(DashboardRepository.Serialize(doc)).UnreadTiles!.Count); // undo
    }

    [Fact]
    public void ATileSetAside_ComesBack_WhenItCanBeRead()
    {
        var doc = DashboardRepository.Deserialize("""
            { "tiles": [ { "type": "Clock", "col": 0, "row": 0, "colSpan": 3, "rowSpan": 3 } ],
              "unreadTiles": [ { "type": "Uptime", "col": 0, "row": 0, "colSpan": 3, "rowSpan": 2 }, { "type": "Label", "col": 6, "row": 0, "text": "Hi" } ] }
            """)!;

        Assert.Null(doc.UnreadTiles);
        Assert.Equal(3, doc.Tiles.Single(t => t.Type == WidgetType.Uptime).Row); // its place was taken: below
        Assert.Equal((6, 0), (doc.Tiles[2].Col, doc.Tiles[2].Row));
        Assert.DoesNotContain("unreadTiles", DashboardRepository.Serialize(doc), StringComparison.Ordinal);
    }

    /// <summary>Test builds of 0.3.0 had styles for a dashboard: such a file is an ordinary one now, and keeps the key.</summary>
    [Theory]
    [InlineData("\"headroom\"")]
    [InlineData("\"quiet\"")]
    [InlineData("5")]
    public void ADashboardWithAStyle_IsAnOrdinaryOne(string style)
    {
        File.WriteAllText(Path.Combine(_dir, "main.json"), $$"""
            { "id": "main", "name": "Main", "style": {{style}}, "tiles": [
              { "type": "ActiveWarnings", "colSpan": 5, "rowSpan": 3 }, { "type": "ClosestToLimit", "col": 5, "colSpan": 7, "rowSpan": 3 },
              { "type": "Section", "section": "cpu", "layout": "part", "bigRows": ["Temperature"], "row": 3, "colSpan": 4, "rowSpan": 11 } ] }
            """);
        var repo = new DashboardRepository(_dir);
        var doc = Assert.Single(repo.LoadAll());
        Assert.Null(repo.LoadProblem);
        Assert.Equal((3, null), (doc.Tiles.Count, doc.UnreadTiles));
        Assert.Equal(["Temperature"], doc.Tiles[2].BigRows);

        repo.Save(doc);
        doc = Assert.Single(repo.LoadAll());
        Assert.Equal(3, doc.Tiles.Count);
        Assert.Equal(style, doc.OtherKeys!["style"].GetRawText());
    }

    [Theory]
    [InlineData("{ nope")]
    [InlineData("""{ "name": 5, "tiles": [] }""")] // damage outside the tiles
    [InlineData("""{ "tiles": { "type": "Hologram" } }""")]
    public void OtherDamage_StillCountsForTheWholeFile(string json) =>
        Assert.ThrowsAny<JsonException>(() => DashboardRepository.Deserialize(json));

    [Fact]
    public void AHandCopiedFile_IsRenamed_NotRewritten()
    {
        const string text = """{ "name": "By hand",   "tiles": [ { "type": "Clock", "windowSeconds": 5 } ] }"""; // a value every save would change
        File.WriteAllText(Path.Combine(_dir, "Main copy.json"), text);
        var doc = Assert.Single(new DashboardRepository(_dir).LoadAll());
        Assert.Equal(text, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir))));
        Assert.Equal(doc.Id, Assert.Single(new DashboardRepository(_dir).LoadAll()).Id);
    }

    [Fact]
    public void AHandCopiedFileWithADamagedVersion_IsShown_AndSavedUnderItsOwnName()
    {
        // Read from its copy, so it isn't renamed now (as one that can't be renamed at all).
        var path = Path.Combine(_dir, "Main copy.json");
        File.WriteAllText(path, "{ nope");
        File.WriteAllText(path + ".bak", """{ "name": "By hand" }""");
        var repo = new DashboardRepository(_dir);
        var doc = Assert.Single(repo.LoadAll());
        doc.Name = "Changed";
        repo.Save(doc);
        Assert.Equal("Changed", DashboardRepository.Deserialize(File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.json"))))!.Name);
        repo.Delete(doc.Id);
        Assert.Empty(Directory.GetFiles(_dir, "*.json"));
    }

    [Fact]
    public void Apply_SavesFirst_AndAFailureChangesNothing()
    {
        var repo = new DashboardRepository(_dir);
        string Text(string id, string name) => DashboardRepository.Serialize(new DashboardDocument { Id = id, Name = name });
        repo.Apply([new("a", null, Text("a", "A")), new("b", null, Text("b", "B"))]);
        Assert.Equal(["A", "B"], repo.LoadAll().Select(d => d.Name));

        var changes = new LayoutChange[] { new("b", Text("b", "B"), null), new("a", Text("a", "A"), Text("a", "A2")), new("c", null, Text("c", "C")) };
        Directory.CreateDirectory(Path.Combine(_dir, "c.json.tmp")); // "c" can't be written
        Assert.ThrowsAny<Exception>(() => repo.Apply(changes));
        Assert.Equal(["A", "B"], repo.LoadAll().Select(d => d.Name));

        Directory.Delete(Path.Combine(_dir, "c.json.tmp"));
        repo.Apply(changes);
        Assert.Equal(["A2", "C"], repo.LoadAll().Select(d => d.Name));
    }

    [Fact]
    public void NullsAmongTheRowNames_AreDropped()
    {
        var tile = Assert.Single(DashboardRepository.Deserialize("""
            { "tiles": [ { "type": "Section", "section": "cpu", "rowOrder": [ "Load", null ], "hiddenRows": [ null ], "bigRows": [], "labels": { "Load": null, "Power": "W" } } ] }
            """)!.Tiles);
        Assert.Equal(["Load"], tile.RowOrder);
        Assert.Empty(tile.HiddenRows!);
        Assert.Empty(tile.BigRows!); // none, which isn't the automatic ones
        Assert.Equal(["Power"], tile.Labels!.Keys);
        Assert.Null(tile.PeakRows);
        Assert.Equal(["Load", "Power"], SectionRowOrder.Sort(["Power", "Load"], r => r, _ => false, tile.RowOrder));
    }

    [Fact]
    public void Import_TakesTheReadableTiles_AndRefusesAFileWithNone()
    {
        var path = Path.Combine(_dir, "shared.json");
        File.WriteAllText(path, WithBadTiles);
        Assert.Equal((2, 4), (DashboardRepository.Import(path).Tiles.Count, DashboardRepository.Import(path).UnreadTiles!.Count));

        File.WriteAllText(path, """{ "tiles": [ { "type": "Hologram" } ] }""");
        Assert.Throws<InvalidDataException>(() => DashboardRepository.Import(path));
    }

    [Fact]
    public void ANumberTooBigForAScale_DoesNotStopSaving()
    {
        var doc = DashboardRepository.Deserialize("""{ "tiles": [ { "type": "Gauge", "scaleMax": 1e999, "warning": 80 } ] }""")!;
        Assert.Equal((null, 80), (doc.Tiles[0].ScaleMax, doc.Tiles[0].Warning));
        doc.Tiles[0].Critical = double.NaN;
        Assert.Null(DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!.Tiles[0].Critical);
    }

    /// <summary>By reflection, so a setting added later can't be forgotten in Clone or lost in the file.</summary>
    [Fact]
    public void EverySetting_SurvivesTheFile_ACopy_ExportAndImport()
    {
        var tile = Filled(new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part });
        var doc = Filled(new DashboardDocument { Name = "Mine" });
        doc.Tiles = [tile, .. Enum.GetValues<WidgetType>().Select((type, i) => new TileSpec { Type = type, Row = 100 + (i * 20) })];
        var saved = WithoutIds(DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!);
        foreach (var name in new[] { "layout", "bigRows", "peakRows", "rowOrder", "unreadTiles", "moveGroups", "background", "screen" })
        {
            Assert.Contains($"\"{name}\"", saved, StringComparison.Ordinal);
        }

        Assert.All(Enum.GetNames<WidgetType>(), name => Assert.Contains($"\"{name}\"", saved, StringComparison.Ordinal));

        var again = DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!;
        Assert.Equal(doc.MadeAs, again.MadeAs); // in its own file, but not in a copy or import: those are the user's
        Assert.Null(again.Clone(doc.Name).MadeAs);
        Assert.Equal(saved, WithoutIds(again.Clone(doc.Name)));
        var path = Path.Combine(_dir, "out.json");
        DashboardRepository.Export(again, path);
        Assert.Equal(saved, WithoutIds(DashboardRepository.Import(path)));
        var repo = new DashboardRepository(Path.Combine(_dir, "stored"));
        repo.Save(again);
        Assert.Equal(saved, WithoutIds(Assert.Single(repo.LoadAll())));
    }

    private static string WithoutIds(DashboardDocument doc)
    {
        doc.Id = "x";
        doc.LateDevices?.Id = "x";
        doc.MadeAs = null; // belongs to the one dashboard, as its id does
        foreach (var tile in doc.Tiles)
        {
            tile.Id = "x";
        }

        return DashboardRepository.Serialize(doc);
    }

    /// <summary>Gives every setting that is still empty a value; fails for a type it doesn't know, so new ones are thought of.</summary>
    private static T Filled<T>(T item)
        where T : class
    {
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is not null))
        {
            if (property.GetValue(item) is { } value and not (null or IList { Count: 0 }) && !property.PropertyType.IsValueType)
            {
                continue;
            }

            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object? filled = type switch
            {
                _ when Nullable.GetUnderlyingType(property.PropertyType) is null && property.PropertyType.IsValueType => null, // has a value
                _ when type == typeof(string) => "x",
                _ when type == typeof(int) => 2,
                _ when type == typeof(double) => 0.5,
                _ when type == typeof(bool) => true,
                _ when type == typeof(ImageFit) => ImageFit.Fit,
                _ when type == typeof(List<string>) => new List<string> { "Row A", "Row B" },
                _ when type == typeof(List<TileSpec>) => null,
                _ when type == typeof(List<JsonElement>) => new List<JsonElement> { JsonDocument.Parse("""{ "type": "Hologram" }""").RootElement },
                _ when type == typeof(Dictionary<string, string>) => new Dictionary<string, string> { ["a"] = "b" },
                _ when type == typeof(Dictionary<string, JsonElement>) => new Dictionary<string, JsonElement> { ["later"] = JsonDocument.Parse("1").RootElement },
                _ when type == typeof(DashboardBackground) => new DashboardBackground { Path = @"C:\a.png" },
                _ when type == typeof(DashboardScreen) => new DashboardScreen(),
                _ when type == typeof(TileSpec) => new TileSpec { Type = WidgetType.Devices, HiddenRows = ["late"] },
                _ => throw new InvalidOperationException($"Give {property.Name} a value in this test."),
            };
            if (filled is not null)
            {
                property.SetValue(item, property.Name == nameof(TileSpec.Media) ? @"C:\a.png" : filled);
            }
        }

        return item;
    }
}
