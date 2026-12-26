using System.Globalization;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Export;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

/// <summary>What other programs and SpaceDeck itself read again is the same in every language of Windows.</summary>
public sealed class AnyLanguageTests
{
    [Theory]
    [InlineData("de-DE")] // 45,5
    [InlineData("sv-SE")] // its own minus sign
    [InlineData("ar-SA")] // its own calendar
    [InlineData("tr-TR")] // its own i
    public void ExportsAndFiles_AreTheSame(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var expected = Texts();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal(expected, Texts());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static string[] Texts()
    {
        HardwareInfo[] hardware = [new("lhm:/lpc/nct6798d/0", "INTEL ITE", HardwareKind.SuperIo, null, "lhm")];
        var sensors = Enum.GetValues<SensorKind>().Select((kind, i) =>
            new ExportSensor($"lhm:/lpc/nct6798d/0/{i}", hardware[0].Id, "INFO " + kind, kind, "", -1234.5f - i, -4321.25f, 0.125f)).ToArray();
        var time = DateTimeOffset.FromUnixTimeMilliseconds(1_796_418_600_123);
        var kernelPower = new KernelPowerEvent(time, 12, 0x9F, [3, 2, 1, 0], 0, false, 0);
        var peaks = CrashReports.Summarize([new CrashRingData([new("t", "T", "H", SensorKind.Temperature)], [(5, [-1.5f])])], CrashReports.SensorWindow);
        var log = new WheaLogbook(0, TimeZoneInfo.Utc);
        log.Add(new(time.ToUnixTimeMilliseconds(), 17, false, "", "", null, null, 1), time.ToUnixTimeMilliseconds());
        return
        [
            LhmJson.Build("PC", hardware, sensors),
            PrometheusText.Build(hardware, sensors, up: true, time),
            CrashReportJson.Serialize(CrashReports.Build(kernelPower, null, null, peaks, new DumpInfo(null, null), 0, 7)),
            StabilityEvents.Query(StabilityEvents.WheaProvider, 41, 30),
            log.PerDay()[0].Day,
            DashboardRepository.Serialize(new DashboardDocument { Id = "a", Name = "INFO", Tiles = [new TileSpec { Id = "b", Type = WidgetType.Gauge, ScaleMax = -1.5 }] }),
            new SensorOverride { Scale = 1.5, Offset = -0.25 }.Apply(-3).ToString("R", CultureInfo.InvariantCulture),
        ];
    }
}
