using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Screens.Art;

/// <summary>A further reading a design may show, ready to draw. The model leaves out (null) what this PC doesn't have.</summary>
/// <param name="Number">"46", "1,980", "6.1"; "—" without a reading now.</param>
/// <param name="Unit">"%", "GHz", "W", "GB", "RPM".</param>
/// <param name="Share">How full a bar is, 0–1; null without a reading, or when it isn't known what full would be (never for %).</param>
public sealed record ArtReading(string Number, string Unit, double? Share = null)
{
    public bool HasValue => Number != UnitFormatter.Missing;

    /// <summary>What there is in all, for memory: "8" of "6.1 / 8 GB"; empty otherwise.</summary>
    public string Total { get; init; } = "";

    /// <summary>The share as "76"; "—" without one.</summary>
    public string Percent => Share is { } share ? Math.Round(share * 100).ToString(CultureInfo.InvariantCulture) : UnitFormatter.Missing;

    /// <summary>"46 %", "1,980 MHz"; "—" without a reading.</summary>
    public string Text => !HasValue ? UnitFormatter.Missing : Unit == "%" ? Number + "%" : $"{Number} {Unit}";

    /// <summary>"6.1/8 GB"; the same as <see cref="Text"/> without a total.</summary>
    public string OfTotal => HasValue && Total.Length > 0 ? $"{Number}/{Total} {Unit}" : Text;

    /// <summary>There is such a sensor, but no reading now.</summary>
    public static ArtReading None(string unit) => new(UnitFormatter.Missing, unit);

    public static ArtReading Load(double? percent, IFormatProvider? culture = null) =>
        Usable(percent) is { } p ? new(p.ToString("0", culture), "%", Math.Clamp(p / 100, 0, 1)) : None("%");

    /// <param name="maximum">The highest seen, for the share.</param>
    /// <param name="inGigahertz">"5.5 GHz" for a processor, "1,980 MHz" for a graphics card.</param>
    public static ArtReading Clock(double? megahertz, double? maximum, bool inGigahertz, IFormatProvider? culture = null)
    {
        var unit = inGigahertz ? "GHz" : "MHz";
        return Usable(megahertz) is { } f ? new(inGigahertz ? (f / 1000).ToString("0.0", culture) : f.ToString("N0", culture), unit, ShareOf(f, maximum)) : None(unit);
    }

    public static ArtReading Power(double? watts, double? maximum, IFormatProvider? culture = null) =>
        Usable(watts) is { } w ? new(w.ToString("0", culture), "W", ShareOf(w, maximum)) : None("W");

    /// <param name="total">Null when it isn't known: no share then.</param>
    public static ArtReading Memory(double? usedGigabytes, double? total, IFormatProvider? culture = null) =>
        Usable(usedGigabytes) is not { } used ? None("GB")
            : new(used.ToString(used >= 9.95 && (total is null || total >= 24) ? "0" : "0.0", culture), "GB", ShareOf(used, total))
            {
                Total = Usable(total) is { } all ? all.ToString(all < 1 ? "0.0" : "0", culture) : "", // the 512 MB of graphics in the processor aren't 1 GB
            };

    /// <param name="share">Of its full speed, as the fan bars show it.</param>
    public static ArtReading Fan(double? rpm, double? share, IFormatProvider? culture = null) =>
        Usable(rpm) is { } speed ? new(speed.ToString("N0", culture), "RPM", share) : None("RPM");

    private static double? Usable(double? value) => value is { } v && double.IsFinite(v) ? v : null;

    private static double? ShareOf(double value, double? maximum) => Usable(maximum) is > 0 and var all ? Math.Clamp(value / all, 0, 1) : null;
}

/// <summary>A past temperature.</summary>
/// <param name="Share">Its place on the scale, 0–1, as <see cref="PumpDisplayValue.Fraction"/>.</param>
/// <param name="Value">In the user's unit.</param>
public readonly record struct ArtPast(double Share, double Value);

/// <summary>
/// Everything a design may show. Anything can be missing (null, or an empty history): a design then leaves out its label too and
/// uses the room, or shows something else. The first four are <see cref="PumpDisplayValue"/>s with state, limits and peak.
/// </summary>
public sealed record ArtModel
{
    /// <summary>The four main readings, the notice and the alert, as the other ready-made displays show them.</summary>
    public required PumpDisplayModel Readings { get; init; }

    /// <summary>The processor's temperature, or the first reading there is: for a design with one big number.</summary>
    public PumpDisplayValue Main => Readings.Main;

    public PumpDisplayValue? Cpu => Find(PumpDisplayPart.Cpu);

    public PumpDisplayValue? Gpu => Find(PumpDisplayPart.Gpu);

    public PumpDisplayValue? Coolant => Find(PumpDisplayPart.Coolant);

    public PumpDisplayValue? Pump => Find(PumpDisplayPart.Pump);

    public ArtReading? CpuLoad { get; init; }

    public ArtReading? CpuClock { get; init; }

    public ArtReading? CpuPower { get; init; }

    public ArtReading? GpuLoad { get; init; }

    public ArtReading? GpuClock { get; init; }

    public ArtReading? GpuPower { get; init; }

    public ArtReading? VideoMemory { get; init; }

    public ArtReading? Memory { get; init; }

    /// <summary>The case fans.</summary>
    public ArtReading? Fans { get; init; }

    /// <summary>"8:41", "20:41": always there.</summary>
    public string Time { get; init; } = "";

    /// <summary>"PM"; empty where the clock has 24 hours.</summary>
    public string AmPm { get; init; } = "";

    /// <summary>"8:41 PM".</summary>
    public string FullTime => AmPm.Length > 0 ? $"{Time} {AmPm}" : Time;

    /// <summary>"Wed, Dec 23" or "Mi, 23. Dez".</summary>
    public string Date { get; init; } = "";

    /// <summary>The processor's last temperatures, the oldest first, at most about 90; empty without any.</summary>
    public IReadOnlyList<ArtPast> CpuHistory { get; init; } = [];

    public IReadOnlyList<ArtPast> GpuHistory { get; init; } = [];

    /// <summary>The time from the first point of the histories to now; shorter just after the start.</summary>
    public TimeSpan HistorySpan { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The same in words: "5 min", "40 s".</summary>
    public string HistoryText => HistorySpan.TotalMinutes >= 1 ? $"{Math.Round(HistorySpan.TotalMinutes):0} min" : $"{Math.Round(HistorySpan.TotalSeconds):0} s";

    /// <summary>What moves besides the readings (<see cref="ArtAnimator"/>); all 0 in a still picture.</summary>
    public ArtMotion Motion { get; init; }

    /// <summary>The worst passed limit in words, or that a coolant or pump reading is missing; null when all is well.</summary>
    public PumpDisplayAlert? Alert => Readings.Alert;

    /// <summary>"No readings since 7:30 PM"; empty while there are readings.</summary>
    public string Notice => Readings.Notice;

    /// <summary>Only the four main readings, no time, no extras.</summary>
    public static ArtModel Of(PumpDisplayModel readings) => new() { Readings = readings };

    /// <summary>
    /// The last minutes of a temperature as at most 90 points, each the average of a few seconds. The pieces of time are fixed,
    /// so the line moves on evenly instead of trembling.
    /// </summary>
    /// <param name="readings">Unix milliseconds and °C, the oldest first.</param>
    public static IReadOnlyList<ArtPast> Past(IEnumerable<(long Time, double Celsius)> readings, long now, TemperatureUnit unit)
    {
        ArgumentNullException.ThrowIfNull(readings);
        const int points = 90;
        const long piece = 300_000 / points;
        var past = new List<ArtPast>(points);
        foreach (var group in readings.Where(r => r.Time > now - (points * piece) && r.Time <= now && double.IsFinite(r.Celsius)).GroupBy(r => r.Time / piece))
        {
            var celsius = group.Average(r => r.Celsius);
            past.Add(new(Math.Clamp(celsius / 100, 0, 1), unit == TemperatureUnit.Fahrenheit ? (celsius * 9 / 5) + 32 : celsius));
        }

        return past.Count > points ? past[^points..] : past;
    }

    /// <summary>A history as so many points evenly spread over it, for bars or a smooth line; empty stays empty.</summary>
    public static IReadOnlyList<ArtPast> Resample(IReadOnlyList<ArtPast> history, int count)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count == 0 || count <= 0)
        {
            return [];
        }

        return [.. Enumerable.Range(0, count).Select(i =>
        {
            var at = count == 1 ? history.Count - 1 : i * (history.Count - 1) / (double)(count - 1);
            var (a, b) = (history[(int)at], history[Math.Min((int)at + 1, history.Count - 1)]);
            var s = at - (int)at;
            return new ArtPast(a.Share + ((b.Share - a.Share) * s), a.Value + ((b.Value - a.Value) * s));
        })];
    }

    /// <summary>
    /// A history as so many points at fixed, even places from the left to the right edge; while the picture moves the line glides
    /// through them to the left without a hop. The last one is the reading now. Empty stays empty.
    /// </summary>
    public IReadOnlyList<ArtPast> Trace(IReadOnlyList<ArtPast> history, int count)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count == 0 || count <= 0)
        {
            return [];
        }

        // A full history moves on; one that still grows gets narrower instead.
        const int full = 90;
        var last = history.Count - 1;
        var (offset, length) = history.Count >= full ? (Motion.Slide, (double)last) : (0d, last + Motion.Slide);
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            var at = Math.Min(last, (count == 1 ? length : i * length / (count - 1)) + offset);
            var (a, b) = (history[(int)at], history[Math.Min((int)at + 1, last)]);
            var s = at - (int)at;
            return new ArtPast(a.Share + ((b.Share - a.Share) * s), a.Value + ((b.Value - a.Value) * s));
        })];
    }

    /// <summary>The time and date as the culture writes them, in English where the displays' fonts lack its letters.</summary>
    /// <param name="hours">12 or 24, when the user chose one; null = as the culture has it.</param>
    public ArtModel At(DateTime now, IFormatProvider? culture = null, int? hours = null)
    {
        var info = culture as CultureInfo ?? CultureInfo.CurrentCulture;
        var pattern = hours switch { 12 => "h:mm tt", 24 => "HH:mm", _ => info.DateTimeFormat.ShortTimePattern };
        var hasHalves = pattern.Contains('t', StringComparison.Ordinal);
        var time = now.ToString(pattern.Replace("t", "", StringComparison.Ordinal).Trim(' ', '\u202F', '\u00A0'), info);
        var half = hasHalves ? now.ToString("tt", info) : "";
        half = hasHalves && half.Length == 0 ? now.ToString("tt", CultureInfo.InvariantCulture) : half; // German has no word for it
        var date = now.ToString(MonthFirst(info) ? "ddd, MMM d" : "ddd, d MMM", info);
        var english = CultureInfo.InvariantCulture;
        return this with
        {
            Time = ArtFonts.CanShow(ArtFont.InterRegular, time) ? time : now.ToString(hasHalves ? "h:mm" : "H:mm", english),
            AmPm = ArtFonts.CanShow(ArtFont.InterRegular, half) ? half : now.ToString("tt", english),
            Date = ArtFonts.CanShow(ArtFont.InterRegular, date) ? date : now.ToString("ddd, MMM d", english),
        };
    }

    private static bool MonthFirst(CultureInfo culture)
    {
        var pattern = culture.DateTimeFormat.MonthDayPattern;
        return pattern.IndexOf('M', StringComparison.Ordinal) < pattern.IndexOf('d', StringComparison.Ordinal);
    }

    private PumpDisplayValue? Find(PumpDisplayPart part) => Main.Part == part ? Main : Readings.Others.FirstOrDefault(o => o.Part == part);

    // The examples: for the settings' small pictures, the preview tool and the tests.

    /// <summary>A PC in a game, nothing wrong.</summary>
    public static ArtModel Example { get; } = Make(72, 74);

    /// <summary>The processor is above its warning limit.</summary>
    public static ArtModel Warning { get; } = Make(88, 74);

    /// <summary>The graphics card is above its critical limit.</summary>
    public static ArtModel Critical { get; } = Make(72, 91);

    /// <summary>The liquid is above its critical limit, both chips are fine.</summary>
    public static ArtModel HotCoolant { get; } = Make(72, 74, coolant: 52);

    /// <summary>Only the liquid's reading stopped.</summary>
    public static ArtModel LostCoolant { get; } = Make(72, 74, coolant: null);

    /// <summary>Everything at its limit of work, nothing too hot.</summary>
    public static ArtModel FullLoad { get; } = Make(84, 79, coolant: 41, pump: 3600) with
    {
        CpuLoad = new("100", "%", 1), CpuPower = new("253", "W", 1), GpuLoad = new("100", "%", 1), GpuPower = new("320", "W", 1),
    };

    /// <summary>All readings stopped a while ago.</summary>
    public static ArtModel NoReadings { get; } = Make(null, null, stopped: "No readings since 7:30 PM") with
    {
        CpuLoad = ArtReading.None("%"), CpuClock = ArtReading.None("GHz"), CpuPower = ArtReading.None("W"),
        GpuLoad = ArtReading.None("%"), GpuClock = ArtReading.None("MHz"), GpuPower = ArtReading.None("W"),
        VideoMemory = ArtReading.None("GB"), Memory = ArtReading.None("GB"), Fans = ArtReading.None("RPM"),
    };

    /// <summary>Every number as wide as it gets.</summary>
    public static ArtModel Wide { get; } = Make(100, 100, coolant: 100, pump: 3620) with
    {
        CpuLoad = new("100", "%", 1), CpuClock = new("5.75", "GHz", 1), CpuPower = new("253", "W", 1),
        GpuLoad = new("100", "%", 1), GpuClock = new("2,980", "MHz", 1), GpuPower = new("575", "W", 1),
        VideoMemory = new("23.9", "GB", 1) { Total = "24" }, Memory = new("127", "GB", 1) { Total = "128" }, Fans = new("3,000", "RPM", 1),
        Time = "12:58", AmPm = "PM", Date = "Wed, Dec 30",
    };

    public static ArtModel Fahrenheit { get; } = Make(72, 74, unit: TemperatureUnit.Fahrenheit);

    /// <summary>A PC with nothing but a processor temperature.</summary>
    public static ArtModel Bare { get; } = (Example with
    {
        Readings = PumpDisplayModel.Of(new(CpuFacts, 72, 75), null, null, null, culture: CultureInfo.GetCultureInfo("en-US"))!,
        CpuLoad = null, CpuClock = null, CpuPower = null, GpuLoad = null, GpuClock = null, GpuPower = null,
        VideoMemory = null, Memory = null, Fans = null, GpuHistory = [],
    });

    /// <summary>All of them by name, <see cref="Example"/> first.</summary>
    public static IReadOnlyList<(string Name, ArtModel Model)> Examples { get; } =
    [
        ("normal", Example), ("warning", Warning), ("critical", Critical), ("no-readings", NoReadings),
        ("hot-coolant", HotCoolant), ("lost-coolant", LostCoolant), ("full-load", FullLoad),
        ("wide", Wide), ("fahrenheit", Fahrenheit), ("bare", Bare),
    ];

    private static ReadingFacts CpuFacts => new("cpu", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package") { Rule = new AlertRule { WarningAbove = 85, CriticalAbove = 95 } };

    private static ArtModel Make(double? cpu, double? gpu, double? coolant = 30, double pump = 2910, string? stopped = null, TemperatureUnit unit = TemperatureUnit.Celsius)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var readings = PumpDisplayModel.Of(
            new(CpuFacts, cpu ?? 72, Math.Max(75, cpu ?? 0)),
            new(new ReadingFacts("gpu", SensorKind.Temperature, HardwareKind.Gpu, "GPU Core") { Rule = new AlertRule { WarningAbove = 80, CriticalAbove = 88 } }, gpu ?? 74, Math.Max(75, gpu ?? 0)),
            new(new ReadingFacts("coolant", SensorKind.Temperature, HardwareKind.Cooler, "Coolant") { Rule = new AlertRule { WarningAbove = 45, CriticalAbove = 50 } }, coolant, Math.Max(31, coolant ?? 0)),
            new(new ReadingFacts("pump", SensorKind.Fan, HardwareKind.Cooler, "Pump") { Maximum = 3620 }, pump, Math.Max(3056, pump)),
            stopped, unit, culture)!;
        return new ArtModel
        {
            Readings = readings,
            CpuLoad = new("46", "%", 0.46), CpuClock = new("5.5", "GHz", 0.96), CpuPower = new("142", "W", 0.71),
            GpuLoad = new("97", "%", 0.97), GpuClock = new("1,980", "MHz", 0.94), GpuPower = new("210", "W", 0.91),
            VideoMemory = new("6.1", "GB", 0.76) { Total = "8" }, Memory = new("18", "GB", 0.56) { Total = "32" },
            Fans = new("1,180", "RPM", 0.59),
            CpuHistory = Past([58, 60, 63, 61, 66, 70, 73, 71, 74, 72, 70, 73, 75, 72, 71, 74, 73, 72], cpu, unit),
            GpuHistory = Past([61, 63, 66, 68, 70, 71, 72, 73, 73, 74, 74, 73, 74, 75, 74, 74, 73, 74], gpu, unit),
        }.At(new DateTime(2026, 12, 23, 20, 41, 0), culture);
    }

    /// <summary>86 points through the given 18, so that <see cref="Resample"/> to 18 gives those again; the end climbs to the value now.</summary>
    private static IReadOnlyList<ArtPast> Past(double[] every5, double? now, TemperatureUnit unit)
    {
        if (now is null)
        {
            return [];
        }

        var climb = now.Value - every5[^1];
        ArtPast[] given = [.. every5.Select((v, i) =>
        {
            var celsius = v + (climb * Math.Max(0, i - 9) / 8);
            return new ArtPast(Math.Clamp(celsius / 100, 0, 1), unit == TemperatureUnit.Fahrenheit ? (celsius * 9 / 5) + 32 : celsius);
        })];
        return Resample(given, ((every5.Length - 1) * 5) + 1);
    }
}
