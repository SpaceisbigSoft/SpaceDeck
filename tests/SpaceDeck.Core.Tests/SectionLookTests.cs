using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

/// <summary>The new look's section bars, row texts and cooler screen sizes.</summary>
public class SectionLookTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static IReadOnlyList<BarPiece> Bar(int width, double fraction, BarState state = BarState.Normal, bool top = false, int steps = 20) =>
        BarPieces.Of(width, 1, steps, fraction, new(state, top), 80, 90);

    [Theory]
    [InlineData(65, 20, 2)] // the graphics card's section on the approved picture: 59 px
    [InlineData(79, 20, 3)]
    [InlineData(99, 20, 4)]
    [InlineData(39, 20, 1)]
    [InlineData(38, 10, 2)] // too narrow for 20
    [InlineData(18, 0, 0)] // for any: solid
    public void Steps_AreWholePixels(int width, int steps, int wide) => Assert.Equal((steps, wide), BarPieces.Fit(width, 1, 20));

    [Fact]
    public void FiftySteps_BecomeTwentyInANarrowSidebar()
    {
        Assert.Equal((50, 1), BarPieces.Fit(99, 1, 50));
        Assert.Equal((20, 3), BarPieces.Fit(80, 1, 50));
        Assert.Equal((10, 7), BarPieces.Fit(79, 1, 10)); // large steps never turn into small ones
    }

    [Fact]
    public void EveryStepIsEquallyWide_WithOnePixelBetween()
    {
        for (var width = 1; width <= 200; width++)
        {
            foreach (var fraction in new[] { double.NaN, 0, 0.004, 0.5, 0.97, 1, 1.4 })
            {
                var pieces = Bar(width, fraction);
                Assert.All(pieces, p => Assert.True(p.X >= 0 && p.Width > 0 && p.X + p.Width <= width));
                if (BarPieces.Fit(width, 1, 20).Steps > 0)
                {
                    Assert.Single(pieces.Select(p => p.Width).Distinct());
                    Assert.All(pieces.Zip(pieces.Skip(1)), p => Assert.Equal(p.First.X + p.First.Width + 1, p.Second.X));
                }
            }
        }
    }

    [Fact]
    public void LitSteps_FollowTheReading()
    {
        Assert.Equal(14, Bar(79, 0.69).Count(p => p.State == BarState.Normal));
        Assert.Equal(19, Bar(79, 0.97, BarState.Critical).Count(p => p.State == BarState.Critical));
        Assert.Equal(1, Bar(79, 0.001).Count(p => p.State is not null)); // turning, however slowly
        Assert.All(Bar(79, double.NaN), p => Assert.Null(p.State));
    }

    [Fact]
    public void FullLoad_KeepsItsSteps()
    {
        var pieces = Bar(59, 0.93, BarState.FullLoad);
        Assert.Equal(20, pieces.Count);
        Assert.Equal(19, pieces.Count(p => p.State == BarState.FullLoad));
        Assert.All(pieces.Zip(pieces.Skip(1)), p => Assert.Equal(1, p.Second.X - (p.First.X + p.First.Width)));
    }

    [Fact]
    public void AReadingBetweenTwoSteps_DoesNotFlicker()
    {
        Assert.Equal((14, 15), (BarPieces.Lit(0.72, 20), BarPieces.Lit(0.73, 20)));
        Assert.Equal((14, 14), (BarPieces.Lit(0.72, 20, 14), BarPieces.Lit(0.73, 20, 14)));
        Assert.Equal((15, 15), (BarPieces.Lit(0.72, 20, 15), BarPieces.Lit(0.73, 20, 15)));
        Assert.Equal(15, BarPieces.Lit(0.74, 20, 14)); // clearly past it
        Assert.Equal((20, 0), (BarPieces.Lit(1, 20, 19), BarPieces.Lit(0, 20, 1))); // both ends are reached
        Assert.Equal(15, BarPieces.Lit(0.73, 20, 3));
    }

    [Fact]
    public void TopEnd_ColoursOnlyWhatIsPastTheThresholds()
    {
        static string Letters(IEnumerable<BarPiece> pieces) => string.Concat(pieces.Select(p => p.State?.ToString()[0] ?? '-'));
        Assert.Equal(new string('N', 16) + "WWC-", Letters(Bar(59, 0.95, BarState.Critical, top: true)));
        Assert.Equal(new string('N', 16) + "W---", Letters(Bar(59, 0.85, BarState.Warning, top: true)));
        Assert.Equal(new string('N', 18) + "FF", Letters(Bar(59, 1, BarState.FullLoad, top: true)));
        Assert.Equal("NWC-", Letters(Bar(100, 0.95, BarState.Critical, top: true, steps: 0)));
    }

    [Fact]
    public void SolidBar_IsOnePiece()
    {
        Assert.Equal([new BarPiece(0, 60, BarState.Normal), new BarPiece(60, 40, null)], Bar(100, 0.6, steps: 0));
        Assert.Equal([new BarPiece(0, 100, BarState.Normal)], Bar(100, 1, steps: 0));
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 69.4f, null, "69 °C")]
    [InlineData(SensorKind.Clock, 5400f, null, "5,400 MHz")]
    [InlineData(SensorKind.Power, 94.6f, null, "95 W")]
    [InlineData(SensorKind.Voltage, 1.2341f, null, "1.234 V")]
    [InlineData(SensorKind.SmallData, 5222f, 8192.0, "5.1 of 8 GB")]
    [InlineData(SensorKind.Data, 18.23f, null, "18.2 GB")]
    [InlineData(SensorKind.Fan, null, null, "–")]
    public void RowTexts_AreAsOnTheApprovedPicture(SensorKind kind, float? value, double? total, string expected) =>
        Assert.Equal(expected, SectionText.Of(kind, value, total, null, TemperatureUnit.Celsius, Us));

    [Theory]
    [InlineData(SensorKind.Temperature, 40f, null, "888 °C")]
    [InlineData(SensorKind.Fan, 980f, null, "8,888 RPM")]
    [InlineData(SensorKind.Fan, 12_000f, null, "88,888 RPM")]
    [InlineData(SensorKind.Load, null, null, "888 %")]
    [InlineData(SensorKind.Voltage, 1.3f, null, "8.888 V")]
    [InlineData(SensorKind.SmallData, null, 8192.0, "8.8 of 8 GB")]
    [InlineData(SensorKind.Throughput, null, null, "888.8 MB/s")]
    public void WidestText_HoldsTheColumn(SensorKind kind, float? highest, double? total, string expected) =>
        Assert.Equal(expected, SectionText.Widest(kind, highest, total, TemperatureUnit.Celsius, Us));

    [Fact]
    public void ShortClock_IsForTheNarrowSidebar()
    {
        Assert.Equal("5.4 GHz", SectionText.ShortClock(5400, Us));
        Assert.Equal("–", SectionText.ShortClock(null, Us));
    }

    /// <summary>The GA II LCD: 480 pixels, 4 % kept free at each edge.</summary>
    private static double PixelsPerGrid => 480 * 0.92 / ScreenLayoutGrid.For(480, 480).HeightPx;

    [Fact]
    public void CoolerScreen_IsReadableAtArmsLength()
    {
        var main = CoolerTileSizes.For(6, 5, true, false);
        Assert.Equal(CoolerTileLayout.Main, main.Layout);
        Assert.InRange(main.Number * PixelsPerGrid, 120, 160);
        Assert.InRange(main.Label * PixelsPerGrid, 31, 33);
        Assert.InRange(main.CriticalBar * PixelsPerGrid, 19, 21);

        var small = CoolerTileSizes.For(3, 3, true, false);
        Assert.Equal(CoolerTileLayout.Small, small.Layout);
        Assert.InRange(small.Number * PixelsPerGrid, 56, 80);
        Assert.InRange(small.Label * PixelsPerGrid, 27.5, 29);

        var pump = CoolerTileSizes.For(6, 3, true, false);
        Assert.Equal(CoolerTileLayout.Line, pump.Layout);
        Assert.InRange(pump.Label * PixelsPerGrid, 27.5, 29);
    }

    [Fact]
    public void CoolerTiles_FitTheirCells()
    {
        for (var columns = 2; columns <= 12; columns++)
        {
            for (var rows = 3; rows <= 12; rows++)
            {
                foreach (var (title, minMax) in new[] { (true, false), (false, false), (true, true) })
                {
                    var t = CoolerTileSizes.For(columns, rows, title, minMax);
                    Assert.All(new[] { t.Label, t.Number, t.MinMax, t.Unit, t.LabelRoom }, size => Assert.True(size > 0)); // WPF refuses a font size of 0
                    var used = t.Layout == CoolerTileLayout.Line ? t.LabelHeight
                        : (title ? t.LabelHeight : 0) + t.NumberHeight + CoolerTileSizes.Gap + t.Mark
                            + (minMax ? Math.Ceiling(t.MinMax * CoolerTileSizes.TextLine) + CoolerTileSizes.Gap : 0);
                    var height = (rows * GridLayout.RowPitchPx) - GridLayout.GapPx;
                    Assert.True(used <= height + 1, $"{columns} x {rows}, title {title}, min/max {minMax}: {used} of {height}");
                }
            }
        }
    }

    [Fact]
    public void BuiltInScreen_HasTheCoolantFirstInTheNewLook()
    {
        static ScreenSensor S(string id, HardwareKind hardware, SensorKind kind, string name) => new(id, id, hardware, kind, name, false);
        var picks = new CoolerScreenPicks(
            S("cpu", HardwareKind.Cpu, SensorKind.Temperature, "CPU Package"), S("gpu", HardwareKind.Gpu, SensorKind.Temperature, "GPU Core"),
            S("coolant", HardwareKind.Cooler, SensorKind.Temperature, "Coolant"), S("pump", HardwareKind.Cooler, SensorKind.Fan, "Pump"));
        string[] Titles(CoolerScreenPicks p, bool newLook) => [.. CoolerScreenLayout.Create(p, 480, 480, newLook).Tiles.Select(t => t.Title!)];

        Assert.Equal(["CPU package", "GPU", "Coolant", "Pump"], Titles(picks, false));
        Assert.Equal(["CPU package", "Coolant", "GPU core", "Cooler pump"], Titles(picks, true));
        Assert.Equal(["CPU package", "Coolant", "Cooler pump"], Titles(picks with { Gpu = null }, true));
        Assert.Equal("Motherboard pump", Titles(picks with { Pump = S("header", HardwareKind.SuperIo, SensorKind.Fan, "Pump Fan") }, true)[^1]);
        Assert.Equal(["Coolant", "GPU core"], Titles(picks with { Cpu = null, Pump = null }, true));
    }

    [Theory]
    [InlineData(0x60, 0xA5, 0xFA, "Light blue")]
    [InlineData(0xED, 0xED, 0xEC, "White")]
    [InlineData(0x15, 0x15, 0x15, "Black")]
    [InlineData(0xA8, 0xA2, 0x9E, "Gray")]
    [InlineData(0xFB, 0x92, 0x3C, "Orange")]
    [InlineData(0x1D, 0x4E, 0xD8, "Blue")]
    public void Colours_HavePlainNames(byte r, byte g, byte b, string expected) => Assert.StartsWith(expected, ColorNames.For(r, g, b).Replace("Light orange", "Orange"), StringComparison.Ordinal);

    [Fact]
    public void ColoursOfOneName_AreNumbered() =>
        Assert.Equal(["Gray", "Gray 2", "Black"], ColorNames.Distinct([(0x84, 0x7E, 0x78), (0x80, 0x80, 0x80), (0, 0, 0)]));
}
