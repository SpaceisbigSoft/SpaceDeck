using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What a tile draws. Stored by name in JSON, so members can be reordered but not renamed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetType>))]
public enum WidgetType
{
    /// <summary>Label, big number + unit, scale bar, min/max.</summary>
    BigNumber,

    /// <summary>270° ring with the number in the middle.</summary>
    Gauge,

    /// <summary>Label + number on one line, a bar underneath.</summary>
    Bar,

    /// <summary>Number with a trend line filling the rest of the tile.</summary>
    Sparkline,

    /// <summary>Time chart of one or more sensors.</summary>
    Chart,

    /// <summary>Voltage rails with the ATX tolerance band.</summary>
    Rails,

    /// <summary>Fans and pump: RPM plus FanControl duty.</summary>
    Fans,

    /// <summary>Any sensors as name · value rows with thin bars.</summary>
    List,

    /// <summary>Text only: a section header or note.</summary>
    Label,

    /// <summary>Buttons that switch FanControl configs.</summary>
    FanProfiles,

    /// <summary>One cell per CPU core/thread, colored by load, temperature or clock (<see cref="TileSpec.Metric"/>).</summary>
    CoreMap,

    /// <summary>Time and date.</summary>
    Clock,

    /// <summary>How long Windows has been running.</summary>
    Uptime,

    /// <summary>Network adapter and drive transfer rates (found automatically).</summary>
    Throughput,

    /// <summary>Several values in one line of text, from a template like "CPU {1} · GPU {2}".</summary>
    Text,

    /// <summary>
    /// A hardware section (CPU, GPU, RAM, drives, network, motherboard, battery): an icon heading, the hardware's
    /// name and aligned rows of readings, chosen with <see cref="TileSpec.Section"/> and <see cref="TileSpec.Rows"/>.
    /// Made for the sidebar.
    /// </summary>
    Section,

    /// <summary>A picture or animated GIF (<see cref="TileSpec.Media"/>), filled or fitted, at an opacity.</summary>
    Image,

    /// <summary>The readings closest to their warning limit, nearest first (found automatically; 0.3.0).</summary>
    ClosestToLimit,

    /// <summary>What is wrong right now, with its button; one calm sentence when nothing is (0.3.0).</summary>
    ActiveWarnings,

    /// <summary>
    /// A device's card with its readings (<see cref="DeviceCards"/>; 0.3.1). <see cref="TileSpec.Hardware"/> is the device's key,
    /// <see cref="TileSpec.HiddenRows"/> has the sensor ids switched off, <see cref="TileSpec.Rows"/> those switched on beyond the
    /// defaults, also another device's, <see cref="TileSpec.RowOrder"/> their order with the headings' keys (<see cref="CardFlow"/>),
    /// <see cref="TileSpec.Labels"/> the user's heading by device key. Without a device it has a card for each, and is replaced by a
    /// tile for each (<see cref="DeviceTiles"/>): then the hidden rows and the order also have device keys.
    /// </summary>
    Devices,
}

/// <summary>One dashboard: a name and its tiles. Saved as one JSON file.</summary>
public sealed class DashboardDocument
{
    public const int CurrentVersion = 1;

    /// <summary>File-format version, for future migrations.</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>Stable id; also the file name.</summary>
    public string Id { get; set; } = NewId();

    public string Name { get; set; } = "Dashboard";

    /// <summary>Position among the dashboard tabs.</summary>
    public int Order { get; set; }

    public List<TileSpec> Tiles { get; set; } = [];

    /// <summary>A picture or animated GIF behind all tiles; null = none (the skin's background).</summary>
    public DashboardBackground? Background { get; set; }

    /// <summary>
    /// Set for a layout made for a cooler screen: edited in a frame of the screen's shape and drawn on the screen as
    /// exactly that area (<see cref="ScreenLayoutGrid"/>); null = an ordinary dashboard.
    /// </summary>
    public DashboardScreen? Screen { get; set; }

    /// <summary>
    /// "Move groups to fill a wide window" (<see cref="GroupFlow"/>). Null (dashboards from before 0.3.0) = false: every
    /// tile stays where it was put.
    /// </summary>
    public bool? MoveGroups { get; set; }

    /// <summary>
    /// Set on a dashboard SpaceDeck made by itself: what it looked like then (<see cref="AutomaticLayout"/>). While it still
    /// looks like that, it may be completed when more sensors arrive. Null = the user's own, or from before 0.3.0.
    /// </summary>
    public string? MadeAs { get; set; }

    /// <summary>
    /// Set on a dashboard with a tile for every device ("All devices"): the keys of all devices it has had. A new one gets a tile
    /// by itself (<see cref="DeviceTiles.Missing"/>), one whose tile was removed doesn't. Null = any other dashboard.
    /// </summary>
    public List<string>? DeviceKeys { get; set; }

    /// <summary>
    /// What the first version's one tile for all devices had saved for devices that weren't there when it was replaced: taken
    /// over when they come (<see cref="DeviceTiles.Missing"/>). Null = nothing.
    /// </summary>
    public TileSpec? LateDevices { get; set; }

    /// <summary>Replaces a sensor id in every tile. Returns true if anything changed.</summary>
    public bool ReplaceSensor(string oldId, string newId)
    {
        var changed = false;
        foreach (var tile in Tiles)
        {
            if (tile.Type == WidgetType.Devices)
            {
                // Its sensors are found, not chosen: what the user switched on or off goes with the sensor.
                changed |= Replace(tile.Rows) | Replace(tile.HiddenRows) | Replace(tile.Only) | Replace(tile.RowOrder);
                if (tile.ReadingSizes?.Remove(oldId, out var size) == true)
                {
                    tile.ReadingSizes.TryAdd(newId, size);
                    changed = true;
                }
            }

            var index = tile.Sensors.IndexOf(oldId);
            if (index < 0)
            {
                continue;
            }

            if (tile.Sensors.Contains(newId))
            {
                tile.Sensors.RemoveAt(index);
            }
            else
            {
                tile.Sensors[index] = newId;
            }

            changed = true;
        }

        return changed;

        bool Replace(List<string>? ids)
        {
            var at = ids?.IndexOf(oldId) ?? -1;
            if (at < 0)
            {
                return false;
            }

            ids![at] = newId;
            if (ids.IndexOf(newId) != ids.LastIndexOf(newId))
            {
                ids.RemoveAt(at);
            }

            return true;
        }
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>A deep copy with a new id (and new tile ids).</summary>
    public DashboardDocument Clone(string name) => new()
    {
        Name = name,
        Order = Order,
        Tiles = [.. Tiles.Select(t => t.Clone())],
        Background = Background?.Clone(),
        Screen = Screen?.Clone(),
        MoveGroups = MoveGroups,
        DeviceKeys = DeviceKeys?.ToList(),
        LateDevices = LateDevices?.Clone(),
        UnreadTiles = UnreadTiles?.ToList(),
        OtherKeys = OtherKeys,
    };

    /// <summary>
    /// Tiles this version can't show (a kind only a newer one knows, or damaged), exactly as they were in the file: not on
    /// the dashboard, but saved with it, and tried again at every load. Null = none.
    /// </summary>
    public List<JsonElement>? UnreadTiles { get; set; }

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>A dashboard's background picture.</summary>
public sealed class DashboardBackground
{
    public const double MinOpacity = 0.05;

    /// <summary>The picture or GIF (SpaceDeck's own copy, see the app's media library).</summary>
    public string Path { get; set; } = "";

    public ImageFit Fit { get; set; } = ImageFit.Fill;

    /// <summary>0.05–1; lower lets the skin's background show through (dimmer, so readings stand out).</summary>
    public double Opacity { get; set; } = 1;

    public DashboardBackground Clone() => new() { Path = Path, Fit = Fit, Opacity = Opacity, OtherKeys = OtherKeys };

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>The screen a screen layout is made for, in its own pixels (the GA II LCD: 480 × 480).</summary>
public sealed class DashboardScreen
{
    /// <summary>Of a small monitor in the case (1920 × 480) or any other.</summary>
    public const int MaxSide = 7680;

    /// <summary>Of a cooler's screen (<see cref="Model.ScreenInfo"/>).</summary>
    public const int CoolerMaxSide = 1024;

    public int Width { get; set; } = 480;

    public int Height { get; set; } = 480;

    /// <summary>
    /// Too large for a cooler, so a Windows monitor: the dashboard's window draws the layout as large as fits. A cooler
    /// screen's layout keeps its size there, as before 0.3.0.
    /// </summary>
    [JsonIgnore]
    public bool IsMonitor => Width > CoolerMaxSide || Height > CoolerMaxSide;

    public DashboardScreen Clone() => new() { Width = Width, Height = Height, OtherKeys = OtherKeys };

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>
/// One tile: where it sits on the 12-column grid, what it shows and how. Sensors are referenced by their stable
/// collector ids, so a dashboard survives restarts; a sensor that disappears shows "not found" instead of failing.
/// </summary>
public sealed class TileSpec
{
    public string Id { get; set; } = DashboardDocument.NewId();

    public WidgetType Type { get; set; } = WidgetType.BigNumber;

    /// <summary>Left column, 0-based (0–11).</summary>
    public int Col { get; set; }

    /// <summary>Top row, 0-based. Rows have a fixed height; the grid grows downward.</summary>
    public int Row { get; set; }

    public int ColSpan { get; set; } = 3;

    public int RowSpan { get; set; } = 4;

    /// <summary>Overrides the default title (the sensor's name). Empty string hides the title.</summary>
    public string? Title { get; set; }

    /// <summary>Sensor ids. One for number widgets; any number for charts and lists.</summary>
    public List<string> Sensors { get; set; } = [];

    /// <summary>Body text for <see cref="WidgetType.Label"/> tiles.</summary>
    public string? Text { get; set; }

    /// <summary>Time span for charts and sparklines.</summary>
    public int WindowSeconds { get; set; } = 300;

    /// <summary>Fixed scale bottom; null = 0 / automatic.</summary>
    public double? ScaleMin { get; set; }

    /// <summary>Fixed scale top; null = automatic.</summary>
    public double? ScaleMax { get; set; }

    /// <summary>Digits after the decimal point; null = the default for the sensor kind.</summary>
    public int? Decimals { get; set; }

    /// <summary>Reading at or above which the tile turns to the warning color (in the sensor's base unit, e.g. °C).</summary>
    public double? Warning { get; set; }

    /// <summary>Reading at or above which the tile turns to the critical color.</summary>
    public double? Critical { get; set; }

    /// <summary>Skin series color index (0–5) for the normal state; null = the skin's ink.</summary>
    public int? Accent { get; set; }

    public bool ShowMinMax { get; set; } = true;

    /// <summary>
    /// What a <see cref="WidgetType.CoreMap"/> shows: "load", "temperature" or "clock". Sections saved before
    /// <see cref="Bars"/> existed kept their fan display here; loading moves it into the bar settings
    /// (<see cref="SectionBars.FromLegacy"/>).
    /// </summary>
    public string? Metric { get; set; }

    /// <summary>Which <see cref="WidgetType.Section"/>: "cpu", "gpu", "memory", "storage", "network", "motherboard", "battery".</summary>
    public string? Section { get; set; }

    /// <summary>Hardware id a section shows (a particular CPU or GPU); null = the main one.</summary>
    public string? Hardware { get; set; }

    /// <summary>
    /// The name <see cref="Hardware"/> (or the processor or graphics card of a single-sensor tile) had when it was chosen ("NVIDIA GeForce RTX 3060 Ti"): named when it is gone, and
    /// told apart from another device that got its id (<see cref="Customization.TiedHardware"/>). Null in older files.
    /// </summary>
    public string? HardwareName { get; set; }

    /// <summary>
    /// For a tile with several sensors, as <see cref="HardwareName"/>: sensor id → the name of its processor or graphics card
    /// when it was chosen. Null in older files, and without such a sensor. On a <see cref="WidgetType.Devices"/> tile of its readings of other devices.
    /// </summary>
    public Dictionary<string, string>? SensorDevices { get; set; }

    /// <summary>A section's rows that are switched on (option keys); null = the section's defaults.</summary>
    public List<string>? Rows { get; set; }

    /// <summary>A section's renamed rows: automatic name (e.g. "Slot 2") → the user's name (e.g. "Top stick").</summary>
    public Dictionary<string, string>? Labels { get; set; }

    /// <summary>A section's hidden rows, by automatic name (e.g. "System Fan #4").</summary>
    public List<string>? HiddenRows { get; set; }

    /// <summary>
    /// A section's rows shown as a wide bar, by automatic name like <see cref="HiddenRows"/>. When set, it decides alone
    /// (<see cref="SectionBars.RowBar"/>); null = a section saved before rows chose for themselves, which goes by
    /// <see cref="Bars"/> and <see cref="BarNumbers"/>.
    /// </summary>
    public List<string>? BarRows { get; set; }

    /// <summary>Of <see cref="BarRows"/>, the rows with their number after the bar; null = none.</summary>
    public List<string>? BarNumberRows { get; set; }

    /// <summary>One of <see cref="SectionLayouts"/>: how a section is laid out; null = the sidebar's list.</summary>
    public string? Layout { get; set; }

    /// <summary>With <see cref="Layout"/> "part": the rows shown as a big number, by automatic name, at most <see cref="SectionLayouts.MaxBigRows"/>.</summary>
    public List<string>? BigRows { get; set; }

    /// <summary>A section's rows that show their peak, by automatic name; null = none (sections from before 0.3.0).</summary>
    public List<string>? PeakRows { get; set; }

    /// <summary>A section's row order, by automatic name; rows not named follow in their automatic order. Null = automatic.</summary>
    public List<string>? RowOrder { get; set; }

    /// <summary>
    /// Read from sections saved before <see cref="BarRows"/>: the kinds of row shown as a wide bar, "fans", "load",
    /// "power", "memory" (<see cref="SectionBars"/>); null = none. Saving from the tile editor clears it.
    /// </summary>
    public List<string>? Bars { get; set; }

    /// <summary>A section's bar style: "steps10", "steps5", "steps2", "solid", "accent" or "marker"; null = "steps5".</summary>
    public string? BarStyle { get; set; }

    /// <summary>With <see cref="Bars"/>: the kinds of bar with their number after them, "fans", "load", "power", "memory"; null = none.</summary>
    public List<string>? BarNumbers { get; set; }

    /// <summary>Read only from files of early builds, where one switch put the number after every bar; saving clears it.</summary>
    public bool? BarNumber { get; set; }

    /// <summary>A section's fan numbers: "rpm" or "percent" (of the fan's maximum); null = "rpm".</summary>
    public string? FanNumbers { get; set; }

    /// <summary>
    /// How a section's bars show they are near their 100 % (<see cref="SectionColours"/>): "whole" (the whole bar),
    /// "top" (only its top end) or "off"; null = "whole".
    /// </summary>
    public string? NearMax { get; set; }

    /// <summary>
    /// With <see cref="NearMax"/>: percent of a bar's 100 % from which it shows the warning colour, 1–99; null = 80
    /// (<see cref="SectionColours.DefaultWarnPercent"/>).
    /// </summary>
    public int? NearMaxWarn { get; set; }

    /// <summary>
    /// With <see cref="NearMax"/>: percent from which a bar shows the critical colour, above <see cref="NearMaxWarn"/>,
    /// up to 100; null = 90 (<see cref="SectionColours.DefaultCriticalPercent"/>).
    /// </summary>
    public int? NearMaxCritical { get; set; }

    /// <summary>The colour of a section's numbers: "ink", "bar" (as the row's bar) or "own" (<see cref="TextAccent"/>); null = "ink".</summary>
    public string? TextColor { get; set; }

    /// <summary>With <see cref="TextColor"/> "own": the skin's series colour (0–5) for the section's numbers.</summary>
    public int? TextAccent { get; set; }

    /// <summary>The picture or GIF an <see cref="WidgetType.Image"/> tile shows (SpaceDeck's own copy).</summary>
    public string? Media { get; set; }

    /// <summary>How an <see cref="WidgetType.Image"/> tile's picture fills it; null = <see cref="ImageFit.Fill"/>.</summary>
    public ImageFit? Fit { get; set; }

    /// <summary>An <see cref="WidgetType.Image"/> tile's opacity, 0.05–1; null = 1.</summary>
    public double? Opacity { get; set; }

    /// <summary>
    /// On a <see cref="WidgetType.Devices"/> tile: the user's colour per kind of reading, <see cref="ReadingColour"/> name →
    /// "#rrggbb"; kinds not named have their default (<see cref="ReadingColours"/>). Null = all defaults.
    /// </summary>
    public Dictionary<string, string>? KindColours { get; set; }

    /// <summary>On a <see cref="WidgetType.Devices"/> tile: one colour ("#rrggbb") for all kinds of reading; null = by kind.</summary>
    public string? OneColour { get; set; }

    /// <summary>On a <see cref="WidgetType.Devices"/> tile: the sensor ids it starts with; null = the device's standard selection.</summary>
    public List<string>? Only { get; set; }

    /// <summary>On a <see cref="WidgetType.Devices"/> tile: sensor id → the size the user gave the reading, "4x1" (<see cref="CardSize"/>); not named = automatic.</summary>
    public Dictionary<string, string>? ReadingSizes { get; set; }

    public TileSpec Clone() => new()
    {
        Type = Type,
        Col = Col,
        Row = Row,
        ColSpan = ColSpan,
        RowSpan = RowSpan,
        Title = Title,
        Sensors = [.. Sensors],
        Text = Text,
        WindowSeconds = WindowSeconds,
        ScaleMin = ScaleMin,
        ScaleMax = ScaleMax,
        Decimals = Decimals,
        Warning = Warning,
        Critical = Critical,
        Accent = Accent,
        ShowMinMax = ShowMinMax,
        Metric = Metric,
        Section = Section,
        Hardware = Hardware,
        HardwareName = HardwareName,
        SensorDevices = SensorDevices is null ? null : new Dictionary<string, string>(SensorDevices, StringComparer.Ordinal),
        Rows = Rows?.ToList(),
        Labels = Labels is null ? null : new Dictionary<string, string>(Labels, StringComparer.Ordinal),
        HiddenRows = HiddenRows?.ToList(),
        BarRows = BarRows?.ToList(),
        BarNumberRows = BarNumberRows?.ToList(),
        Layout = Layout,
        BigRows = BigRows?.ToList(),
        PeakRows = PeakRows?.ToList(),
        RowOrder = RowOrder?.ToList(),
        Bars = Bars?.ToList(),
        BarStyle = BarStyle,
        BarNumbers = BarNumbers?.ToList(),
        BarNumber = BarNumber,
        FanNumbers = FanNumbers,
        NearMax = NearMax,
        NearMaxWarn = NearMaxWarn,
        NearMaxCritical = NearMaxCritical,
        TextColor = TextColor,
        TextAccent = TextAccent,
        Media = Media,
        Fit = Fit,
        Opacity = Opacity,
        KindColours = KindColours is null ? null : new Dictionary<string, string>(KindColours, StringComparer.Ordinal),
        OneColour = OneColour,
        Only = Only?.ToList(),
        ReadingSizes = ReadingSizes is null ? null : new Dictionary<string, string>(ReadingSizes, StringComparer.Ordinal),
        OtherKeys = OtherKeys,
    };

    /// <summary>Smallest sensible size for each widget, in cells.</summary>
    public static (int ColSpan, int RowSpan) MinimumSize(WidgetType type) => type switch
    {
        WidgetType.BigNumber => (2, 3),
        WidgetType.Gauge => (2, 3),
        WidgetType.Bar => (2, 2),
        WidgetType.Sparkline => (2, 3),
        WidgetType.Chart => (3, 3),
        WidgetType.Rails or WidgetType.Fans or WidgetType.List => (3, 2),
        WidgetType.Label => (1, 1),
        WidgetType.FanProfiles => (2, 2),
        WidgetType.CoreMap => (3, 3),
        WidgetType.Clock or WidgetType.Uptime => (2, 2),
        WidgetType.Throughput => (3, 2),
        WidgetType.Text => (2, 1),
        WidgetType.Section => (2, 2),
        WidgetType.Image => (1, 1),
        WidgetType.ClosestToLimit => (4, 2),
        WidgetType.ActiveWarnings => (3, 2),
        WidgetType.Devices => (3, 4),
        _ => (1, 1),
    };

    /// <summary>Size a newly added tile starts at.</summary>
    public static (int ColSpan, int RowSpan) DefaultSize(WidgetType type, int sensorCount) => type switch
    {
        WidgetType.BigNumber => (3, 4),
        WidgetType.Gauge => (3, 5),
        WidgetType.Bar => (3, 2),
        WidgetType.Sparkline => (2, 4),
        WidgetType.Chart => (6, 6),
        WidgetType.Rails or WidgetType.Fans or WidgetType.List => (4, Math.Clamp((int)Math.Ceiling(((sensorCount * 30) + 52) / (double)GridLayout.RowPitchPx), 2, 14)),
        WidgetType.Label => (12, 1),
        WidgetType.FanProfiles => (4, 2),
        WidgetType.CoreMap => (6, 5),
        WidgetType.Clock => (3, 3),
        WidgetType.Uptime => (3, 2),
        WidgetType.Throughput => (4, 5),
        WidgetType.Text => (6, 1),
        WidgetType.Section => (3, 6),
        WidgetType.Image => (4, 4),
        WidgetType.ClosestToLimit => (7, 2),
        WidgetType.ActiveWarnings => (5, 2),
        WidgetType.Devices => (DeviceTiles.ColSpan, 8),
        _ => (3, 3),
    };

    /// <summary>Widgets that take any number of sensors (the rest use the first).</summary>
    public static bool IsMultiSensor(WidgetType type) =>
        type is WidgetType.Chart or WidgetType.Rails or WidgetType.Fans or WidgetType.List or WidgetType.Text;

    /// <summary>Widgets that need no sensor at all.</summary>
    public static bool NeedsNoSensor(WidgetType type) =>
        type is WidgetType.Label or WidgetType.FanProfiles or WidgetType.CoreMap or WidgetType.Clock or WidgetType.Uptime or WidgetType.Throughput
            or WidgetType.Section or WidgetType.Image or WidgetType.ClosestToLimit or WidgetType.ActiveWarnings or WidgetType.Devices;

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}
