using System.Globalization;
using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>
/// Against what 0.3.0 itself made (Data/first-dashboard-0.3.0.txt), not against today's code: the owner's PC shows what it did,
/// and an update knows which sensors 0.3.0 had chosen.
/// </summary>
public sealed class FirstDashboardOf030Tests
{
    private static readonly string File030 = Path.Combine(AppContext.BaseDirectory, "Data", "first-dashboard-0.3.0.txt");

    private sealed record Pc(string Name)
    {
        public List<HardwareInfo> Hardware { get; } = [];

        public List<SensorInfo> Sensors { get; } = [];

        /// <summary>"new: GPU core, 3 0 3 4, lhm:…", as 0.3.0 made it.</summary>
        public List<string> Tiles { get; } = [];
    }

    private static List<Pc> Read()
    {
        var pcs = new List<Pc>();
        foreach (var parts in File.ReadLines(File030).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')))
        {
            switch (parts[0])
            {
                case "pc":
                    pcs.Add(new Pc(parts[1]));
                    break;
                case "hw":
                    pcs[^1].Hardware.Add(new HardwareInfo(parts[1], parts[3], Enum.Parse<HardwareKind>(parts[2]), null, "lhm"));
                    break;
                case "sensor":
                    var (kind, hardware) = (Enum.Parse<SensorKind>(parts[1]), pcs[^1].Hardware[^1].Id);
                    pcs[^1].Sensors.Add(new SensorInfo($"{hardware}/{parts[1].ToLowerInvariant()}/{parts[2]}", hardware, parts[3], kind, "", "lhm",
                        kind == SensorKind.Voltage ? VoltageRails.InferNominal(parts[3]) : null));
                    break;
                default:
                    pcs[^1].Tiles.Add(string.Join('\t', parts[1..]));
                    break;
            }
        }

        return pcs;
    }

    private static void With(Pc pc, Action<IReadOnlyList<SensorItem>> look)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        var previous = AppSettings.Directory;
        AppSettings.UseDirectory(folder);
        try
        {
            using var client = new CollectorClient("SpaceDeck.App.Tests.None");
            var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
            store.ApplyCatalog(new SensorCatalog(1, [.. pc.Hardware], [.. pc.Sensors]));
            look(store.Sensors);
        }
        finally
        {
            AppSettings.UseDirectory(previous);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static string Line(string look, TileSpec t) =>
        string.Create(CultureInfo.InvariantCulture, $"{look}\t{t.Title}\t{t.Col} {t.Row} {t.ColSpan} {t.RowSpan}\t{string.Join(' ', t.Sensors)}");

    /// <summary>Core i9-14900K, RTX 3060 Ti, MSI Z790-A and a Lian Li cooler. Only the row heights and the pump's name were changed on purpose.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOwnersPc_StartsAsIn030(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var look = newLook ? "new" : "classic";
        var pcs = Read().Where(p => p.Name.StartsWith("owner", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, pcs.Count);
        foreach (var pc in pcs)
        {
            With(pc, sensors => Assert.Equal(
                pc.Tiles.Where(t => t.StartsWith(look + "\t", StringComparison.Ordinal)).Select(t => t.Replace("Motherboard pump", "Board pump", StringComparison.Ordinal)),
                DefaultDashboard.Create(sensors, topRows: 4).Tiles.Select(t => Line(look, t))));
        }
    });

    /// <summary>Else an update takes what it only chooses differently for new hardware, and makes a dashboard anew that was there already.</summary>
    [Fact]
    public void WhatV030Chose_IsKnown() => WpfApp.Run(true, () =>
    {
        foreach (var pc in Read())
        {
            static string Ids(IEnumerable<string> ids) => string.Join('\n', ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            With(pc, sensors => Assert.Equal(
                pc.Name + "\n" + Ids(pc.Tiles.Where(t => t.StartsWith("new\t", StringComparison.Ordinal)).SelectMany(t => t.Split('\t')[3].Split(' '))),
                pc.Name + "\n" + Ids(DefaultDashboard.Create(sensors, as030: true).Tiles.SelectMany(t => t.Sensors))));
        }
    });
}
