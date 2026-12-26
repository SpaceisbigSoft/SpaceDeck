using System.ComponentModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>A row a section can show, switched on and off with a checkbox.</summary>
/// <param name="Default">On in a new section.</param>
public sealed record SectionOption(string Key, string Label, bool Default)
{
    /// <summary>On in a new dashboard group (<see cref="SectionLayouts.Part"/>), where that differs.</summary>
    public bool? PartDefault { get; init; }
}

/// <summary>A kind of section (CPU, GPU, RAM…) and the rows it offers.</summary>
public sealed record SectionKind(string Key, string Title, string Glyph, IReadOnlyList<SectionOption> Options)
{
    public IReadOnlyList<string> Defaults => DefaultsFor(null);

    /// <summary>What is on when <see cref="TileSpec.Rows"/> is null, for a section laid out like this (<see cref="TileSpec.Layout"/>).</summary>
    public IReadOnlyList<string> DefaultsFor(string? layout) =>
        [.. Options.Where(o => SectionLayouts.IsPart(layout) ? o.PartDefault ?? o.Default : o.Default).Select(o => o.Key)];
}

/// <summary>One planned row: a label and up to three sensors (shown right-aligned), or a sub-heading.</summary>
/// <remarks>Values fill the rightmost columns; a null keeps its column empty so the others stay aligned.</remarks>
/// <param name="GapBefore">A little space above the row (where the E-cores start after the P-cores).</param>
/// <param name="DefaultLabel">The row's key (what <see cref="TileSpec.Labels"/> renames are keyed on): the automatic name it was first saved by.</param>
/// <param name="Total">For a memory-used row: the sensors whose sum is the memory's total (the bar's 100 %); else null.</param>
public sealed record SectionRowPlan(string Label, IReadOnlyList<SensorItem?> Values, bool IsHeading = false, bool GapBefore = false,
    string? DefaultLabel = null, IReadOnlyList<SensorItem>? Total = null)
{
    public string Key => DefaultLabel ?? Label;

    /// <summary>What it is called without a rename; the same as <see cref="Key"/> but for a few whose name changed since.</summary>
    public string AutomaticName { get; init; } = Label;
}

/// <summary>What a section tile will show, worked out from the current sensors.</summary>
public sealed record SectionPlan(SectionKind Kind, string? HardwareName, IReadOnlyList<SectionRowPlan> Rows)
{
    /// <summary>The section is set to a processor or graphics card that isn't there: no rows, never another device's.</summary>
    public bool IsMissing { get; init; }

    /// <summary>With <see cref="IsMissing"/>: the device's name as it was chosen or first seen, or null.</summary>
    public string? MissingName { get; init; }

    /// <summary>A cooling section's fan headers that are left out because nothing has turned there yet.</summary>
    public IReadOnlyList<SensorItem> UnusedFans { get; init; } = [];
}

/// <summary>A section the builder can offer on this PC (one per CPU/GPU, one each for the rest).</summary>
public sealed record SectionCandidate(SectionKind Kind, string? HardwareId, string Label, bool Recommended);

/// <summary>
/// Hardware sections for the sidebar (<see cref="WidgetType.Section"/>): which exist, which rows each offers, and
/// which sensors fill those rows. Sensor names follow LibreHardwareMonitor (Intel, AMD, NVIDIA, Super I/O chips).
/// </summary>
public static class Sections
{
    private const int MaxValues = 3;

    public static SectionKind Cpu { get; } = new("cpu", "CPU", "",
    [
        new("name", "Processor name", true),
        new("core_clock", "Clock per core", true),
        new("core_temp", "Temperature per core", true),
        new("core_load", "Load per core", false),
        new("temp", "Processor temperature", true),
        new("coolant", "Coolant temperature (liquid cooler)", true) { PartDefault = false }, // it has a group of its own there
        new("load", "Total load", true),
        new("power", "Processor power", true),
        new("vcore", "Core voltage", false) { PartDefault = true },
    ]);

    public static SectionKind Gpu { get; } = new("gpu", "GPU", "",
    [
        new("name", "Graphics card name", true),
        new("temp", "Temperature", true),
        new("hotspot", "Hot spot", false) { PartDefault = true },
        new("load", "Load", true),
        new("core_clock", "Core clock", true),
        new("mem_clock", "Memory clock", true),
        new("vram", "Video memory used", true),
        new("power", "Power", true),
        new("fan", "Fan", true),
    ]);

    public static SectionKind Memory { get; } = new("memory", "RAM", "",
    [
        new("name", "Part number", true) { PartDefault = false },
        new("load", "Load", true) { PartDefault = false },
        new("used", "Used", true),
        new("free", "Available", true),
        new("temps", "Module temperatures", false) { PartDefault = true },
    ]);

    public static SectionKind Storage { get; } = new("storage", "Drives", "",
    [
        new("temp", "Temperature", true),
        new("used", "Used space", true),
        new("activity", "Read / write rate", false),
    ]);

    public static SectionKind Network { get; } = new("network", "Network", "",
    [
        new("rate", "Download / upload rate", true),
        new("total", "Downloaded / uploaded today", false),
        new("utilization", "Utilization", false),
    ]);

    public static SectionKind Motherboard { get; } = new("motherboard", "Motherboard", "",
    [
        new("name", "Board name", true),
        new("temps", "Temperatures", true),
        new("fans", "Fans and pump", true),
        new("voltages", "Voltage rails", false),
    ]);

    public static SectionKind Battery { get; } = new("battery", "Battery", "",
    [
        new("charge", "Charge", true),
        new("rate", "Charge / discharge rate", true),
        new("time", "Time remaining", true),
        new("health", "Wear level", false),
    ]);

    public static SectionKind Cooling { get; } = new("cooling", "Cooling", "\uE9CA",
    [
        new("name", "Cooler name", true),
        new("coolant", "Coolant temperature", true),
        new("pump", "Pump", true),
        new("fans", "Driven fans", true),
    ]);

    public static SectionKind Voltages { get; } = new("voltages", "Voltages", "\uE945",
    [
        new("rails", "Voltage rails", true),
        new("battery", "CMOS battery", true),
    ]);

    public static IReadOnlyList<SectionKind> Kinds { get; } = [Cpu, Gpu, Memory, Storage, Network, Motherboard, Battery, Cooling, Voltages];

    public static SectionKind? Find(string? key) => Kinds.FirstOrDefault(k => k.Key == key);

    /// <summary>The sections this PC can show, in sidebar order, with sensible ones pre-selected.</summary>
    public static IReadOnlyList<SectionCandidate> Available(IReadOnlyList<SensorItem> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var result = new List<SectionCandidate>();
        foreach (var cpu in sensors.Where(s => s.HardwareKind == HardwareKind.Cpu).GroupBy(s => s.HardwareId))
        {
            result.Add(new SectionCandidate(Cpu, cpu.Key, $"CPU · {cpu.First().GroupName}", true));
        }

        var gpus = DefaultDashboard.GpusByImportance(sensors);
        for (var i = 0; i < gpus.Count; i++)
        {
            var hasTemp = gpus[i].Any(s => s.Kind == SensorKind.Temperature) && !GpuNames.IsAmdIntegrated(gpus[i][0].GroupName);
            result.Add(new SectionCandidate(Gpu, gpus[i][0].HardwareId, $"GPU · {gpus[i][0].GroupName}", i == 0 || hasTemp));
        }

        if (sensors.Any(s => s.HardwareKind == HardwareKind.Memory))
        {
            result.Add(new SectionCandidate(Memory, null, "RAM", true));
        }

        if (sensors.Any(s => s.HardwareKind == HardwareKind.Storage))
        {
            result.Add(new SectionCandidate(Storage, null, "Drives", true));
        }

        if (Adapters(sensors).Any())
        {
            result.Add(new SectionCandidate(Network, null, "Network", true));
        }

        if (sensors.Any(s => s.HardwareKind is HardwareKind.SuperIo or HardwareKind.EmbeddedController))
        {
            result.Add(new SectionCandidate(Motherboard, null, "Motherboard (temperatures, fans)", false));
        }

        if (sensors.Any(s => s.HardwareKind == HardwareKind.Battery))
        {
            result.Add(new SectionCandidate(Battery, null, "Battery", true));
        }

        return result;
    }

    /// <summary>
    /// The groups a dashboard can have for the parts of the PC on this PC: each processor and graphics card, cooling, memory and voltages. The
    /// sidebar builder (<see cref="Available"/>) doesn't offer the last kinds: there they are rows of the CPU and the motherboard.
    /// </summary>
    public static IReadOnlyList<SectionCandidate> AvailableParts(IReadOnlyList<SensorItem> sensors)
    {
        var devices = Available(sensors);
        bool Has(SectionKind kind) => Plan(new TileSpec { Type = WidgetType.Section, Section = kind.Key, Layout = SectionLayouts.Part }, sensors) is var plan
            && (plan.Rows.Count > 0 || plan.UnusedFans.Count > 0);
        return
        [
            .. devices.Where(c => c.Kind == Cpu || c.Kind == Gpu),
            .. new[] { Cooling }.Where(Has).Select(k => new SectionCandidate(k, null, k.Title, true)),
            .. devices.Where(c => c.Kind == Memory),
            .. new[] { Voltages }.Where(Has).Select(k => new SectionCandidate(k, null, k.Title, true)),
        ];
    }

    /// <summary>Works out the rows a section tile shows right now.</summary>
    /// <param name="includeHidden">Also list rows the user hid (the tile editor shows them so they can be shown again).</param>
    /// <param name="boardName">The motherboard's name from the catalog (its sensors sit on the Super I/O chip, so they don't carry it).</param>
    /// <param name="firstNames">The name first seen for a hardware id (<see cref="SensorCustomizationService.FirstHardware"/>), for sections saved without one.</param>
    public static SectionPlan Plan(TileSpec spec, IReadOnlyList<SensorItem> sensors, bool includeHidden = false, string? boardName = null, Func<string, string?>? firstNames = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(sensors);
        var kind = Find(spec.Section) ?? Cpu;
        var on = (spec.Rows ?? kind.DefaultsFor(spec.Layout)).ToHashSet(StringComparer.Ordinal);
        var rows = new List<SectionRowPlan>();
        List<SensorItem> unusedFans = [];
        string? name = null;
        if (IsGone(spec, sensors, firstNames, out var missingName))
        {
            return new SectionPlan(kind, null, []) { IsMissing = true, MissingName = missingName };
        }

        void Row(string key, string label, params SensorItem?[] values)
        {
            if (on.Contains(key) && values.Any(v => v is not null))
            {
                rows.Add(new SectionRowPlan(label, [.. values.Take(MaxValues)]));
            }
        }

        switch (kind.Key)
        {
            case "cpu":
            {
                var cpu = Hardware(spec, sensors, HardwareKind.Cpu, firstNames);
                name = cpu.FirstOrDefault()?.GroupName;
                // Fixed columns for the core rows (only the switched-on ones): clock · temperature · load.
                var columns = new[] { "core_clock", "core_temp", "core_load" }.Where(on.Contains).ToList();
                SensorItem? Of(CoreMap.CoreReadings core, string column) =>
                    column switch { "core_clock" => core.Clock, "core_temp" => core.Temperature, _ => core.Load };
                var cores = columns.Count > 0 ? CoreMap.Cores(cpu) : [];
                if (cores.Count > 0 && SkinManager.NewLook)
                {
                    columns.RemoveAll(c => cores.All(core => Of(core, c) is null)); // AMD has no temperature per core: no hole where it would be
                }

                if (columns.Count > 0)
                {
                    string? previousType = null;
                    foreach (var core in cores)
                    {
                        // Space between the P-cores and the E-cores.
                        var type = core.Label.StartsWith("E-", StringComparison.Ordinal) ? "E" : "P";
                        var gap = previousType is not null && previousType != type;
                        previousType = type;

                        SensorItem?[] values = [.. columns.Select(c => Of(core, c))];
                        if (values.Any(v => v is not null))
                        {
                            rows.Add(new SectionRowPlan(core.Label, values, GapBefore: gap));
                        }
                    }
                }

                // Package temperature and total load sit under the per-core temperature / load columns.
                SensorItem?[] Under(string column, SensorItem? value)
                {
                    var index = columns.IndexOf(column);
                    if (index < 0)
                    {
                        return [value];
                    }

                    var slots = new SensorItem?[columns.Count];
                    slots[index] = value;
                    return slots;
                }

                Row("temp", "Temperature", Under("core_temp", DefaultDashboard.Pick(cpu, HardwareKind.Cpu, SensorKind.Temperature, DefaultDashboard.CpuTemperatureNames, anyFallback: false)));
                if (on.Contains("coolant") && Coolant(sensors) is { } coolant)
                {
                    // The classic look's fallback isn't known to be the liquid's: it goes by its own name, and keeps its key.
                    var label = StatusNames.IsCoolant(coolant.Kind, coolant.OriginalName) ? "Coolant" : coolant.Name;
                    rows.Add(new SectionRowPlan(label, Under("core_temp", coolant), DefaultLabel: "Coolant"));
                }

                Row("load", "Load", Under("core_load", DefaultDashboard.Pick(cpu, HardwareKind.Cpu, SensorKind.Load, ["CPU Total"], anyFallback: false)));
                Row("power", "Power", DefaultDashboard.Pick(cpu, HardwareKind.Cpu, SensorKind.Power, ["CPU Package", "Package"], anyFallback: false));
                Row("vcore", "Vcore",
                    DefaultDashboard.Pick(sensors, HardwareKind.SuperIo, SensorKind.Voltage, ["Vcore", "CPU Vcore", "CPU Core"], anyFallback: false)
                    ?? DefaultDashboard.Pick(cpu, HardwareKind.Cpu, SensorKind.Voltage, DefaultDashboard.CpuVoltageNames, anyFallback: false));
                break;
            }

            case "gpu":
            {
                var gpu = Hardware(spec, sensors, HardwareKind.Gpu, firstNames);
                name = gpu.FirstOrDefault()?.GroupName;
                Row("temp", "Temperature", DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, DefaultDashboard.GpuTemperatureNames, anyFallback: false));
                Row("hotspot", "Hot spot", DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, ["GPU Hot Spot"], anyFallback: false));
                Row("core_clock", "Core clock", DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Clock, ["GPU Core"], anyFallback: false));
                Row("mem_clock", "Memory clock", DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Clock, ["GPU Memory"], anyFallback: false));
                // Load, VRAM, power and fan together at the end: the rows most often shown as bars.
                Row("load", "Load", DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Load, ["GPU Core", "D3D 3D"], anyFallback: false));
                var vram = DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.SmallData, ["GPU Memory Used", "D3D Dedicated Memory Used"], anyFallback: false);
                // Its total is the matching "... Total" sensor of the same card ("GPU Memory Total", "D3D Dedicated Memory Total").
                var vramTotal = vram is null
                    ? null
                    : gpu.FirstOrDefault(s => s.HardwareId == vram.HardwareId && s.Kind == SensorKind.SmallData
                        && s.OriginalName == vram.OriginalName.Replace("Used", "Total", StringComparison.Ordinal));
                if (on.Contains("vram") && vram is not null)
                {
                    rows.Add(new SectionRowPlan("VRAM used", [vram], Total: vramTotal is null ? null : [vramTotal]));
                }

                if (on.Contains("power") && DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Power, [.. GpuNames.PowerOrCoreNames], anyFallback: false) is { } watts)
                {
                    rows.Add(new SectionRowPlan(watts.OriginalName == GpuNames.CorePower ? "Core power" : "Power", [watts], DefaultLabel: "Power"));
                }

                Row("fan", "Fan",
                    gpu.FirstOrDefault(s => s.Kind == SensorKind.Fan)
                    ?? gpu.FirstOrDefault(s => s.Kind == SensorKind.Control));
                break;
            }

            case "memory":
            {
                var memory = sensors.Where(s => s.HardwareKind == HardwareKind.Memory).ToList();
                var physical = memory.Where(s => !s.GroupName.Contains("Virtual", StringComparison.OrdinalIgnoreCase)).ToList();
                // Part number and slots from Windows (the module names LibreHardwareMonitor reads can be garbled).
                var installed = MemoryModules.All;
                name = MemoryModules.PartNumbers(installed)
                    ?? memory.Select(s => s.GroupName).FirstOrDefault(n => IsModuleName(n) && !n.StartsWith("Memory module", StringComparison.Ordinal));
                Row("load", "Load", physical.FirstOrDefault(s => s.Kind == SensorKind.Load));
                var used = physical.FirstOrDefault(s => s.Kind == SensorKind.Data && s.OriginalName.Contains("Used", StringComparison.OrdinalIgnoreCase));
                var available = physical.FirstOrDefault(s => s.Kind == SensorKind.Data && s.OriginalName.Contains("Available", StringComparison.OrdinalIgnoreCase));
                if (on.Contains("used") && used is not null)
                {
                    // 100 % = all of it: used + available.
                    rows.Add(new SectionRowPlan("Used", [used], Total: available is null ? null : [used, available]));
                }

                if (on.Contains("free") && available is not null)
                {
                    // Out of the same total, so Used and Available together make one full bar.
                    rows.Add(new SectionRowPlan("Available", [available], Total: used is null ? null : [used, available]));
                }
                if (on.Contains("temps"))
                {
                    // One reading per installed module. A DDR5 module's thermal sensor also reports its fixed
                    // low/high/critical thresholds as temperatures; those are skipped.
                    var modules = memory
                        .Where(s => s.Kind == SensorKind.Temperature && !s.IsHidden && !s.IsAdvanced && !IsThreshold(s.OriginalName))
                        .GroupBy(s => s.HardwareId)
                        .Select(g => g.OrderBy(s => s.OriginalName.Length).First())
                        .ToList();
                    // Modules are read in slot order, as Windows lists them; with the same count, pair them up by order.
                    IReadOnlyList<MemoryModule> slots = installed.Count == modules.Count ? installed : Array.Empty<MemoryModule>();
                    var names = StickLabels(modules, slots);
                    for (var i = 0; i < modules.Count; i++)
                    {
                        var label = slots.Count > 0 ? slots[i].SlotLabel : modules.Count == 1 ? "Temperature" : $"Module {i + 1}";
                        rows.Add(new SectionRowPlan(names[i] ?? label, [modules[i]], DefaultLabel: label));
                    }
                }

                break;
            }

            case "storage":
                foreach (var drive in sensors.Where(s => s.HardwareKind == HardwareKind.Storage).GroupBy(s => s.HardwareId))
                {
                    var list = drive.ToList();
                    var before = rows.Count;
                    rows.Add(new SectionRowPlan(list[0].GroupName, [], IsHeading: true));
                    Row("temp", "Temperature",
                        DefaultDashboard.Pick(list, HardwareKind.Storage, SensorKind.Temperature, ["Composite Temperature", "Temperature"]));
                    Row("used", "Used space", list.FirstOrDefault(s => s.Kind == SensorKind.Load && s.OriginalName.Contains("Used", StringComparison.OrdinalIgnoreCase)));
                    if (on.Contains("activity"))
                    {
                        Row("activity", "Read", list.FirstOrDefault(s => s.Kind == SensorKind.Throughput && s.OriginalName.Contains("Read", StringComparison.OrdinalIgnoreCase)));
                        Row("activity", "Write", list.FirstOrDefault(s => s.Kind == SensorKind.Throughput && s.OriginalName.Contains("Write", StringComparison.OrdinalIgnoreCase)));
                    }

                    DropEmptyHeading(rows, before);
                }

                break;

            case "network":
                foreach (var adapter in Adapters(sensors))
                {
                    var before = rows.Count;
                    rows.Add(new SectionRowPlan(adapter[0].GroupName, [], IsHeading: true));
                    Row("rate", "Down", adapter.FirstOrDefault(s => s.Kind == SensorKind.Throughput && s.OriginalName.Contains("Download", StringComparison.OrdinalIgnoreCase)));
                    Row("rate", "Up", adapter.FirstOrDefault(s => s.Kind == SensorKind.Throughput && s.OriginalName.Contains("Upload", StringComparison.OrdinalIgnoreCase)));
                    Row("total", "Downloaded", adapter.FirstOrDefault(s => s.Kind == SensorKind.Data && s.OriginalName.Contains("Download", StringComparison.OrdinalIgnoreCase)));
                    Row("total", "Uploaded", adapter.FirstOrDefault(s => s.Kind == SensorKind.Data && s.OriginalName.Contains("Upload", StringComparison.OrdinalIgnoreCase)));
                    Row("utilization", "Utilization", adapter.FirstOrDefault(s => s.Kind == SensorKind.Load));
                    DropEmptyHeading(rows, before);
                }

                break;

            case "motherboard":
            {
                name = boardName ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Motherboard)?.GroupName;
                var board = sensors.Where(s => s.HardwareKind == HardwareKind.SuperIo && !s.IsHidden && !s.IsAdvanced).ToList();

                // An embedded controller has some more on ASUS boards (chipset, voltage converters, the chipset's fan) and all there is
                // on Framework's. What the chip reads under the same name stays the chip's, also when the user hid it, and an input without a probe is left out.
                var ofTheChip = sensors.Where(s => s.HardwareKind == HardwareKind.SuperIo && s.HasDelivered).Select(s => (s.Kind, s.OriginalName)).ToHashSet();
                board.AddRange(sensors.Where(s => s.HardwareKind == HardwareKind.EmbeddedController && !s.IsHidden && !s.IsAdvanced
                    && s.HasDelivered && !ofTheChip.Contains((s.Kind, s.OriginalName))));
                if (on.Contains("temps"))
                {
                    rows.AddRange(board.Where(s => s.Kind == SensorKind.Temperature).Select(s => new SectionRowPlan(s.Name, [s])));
                }

                if (on.Contains("fans"))
                {
                    rows.AddRange(board.Where(s => s.Kind == SensorKind.Fan).Select(s => new SectionRowPlan(s.ListName, [s], DefaultLabel: s.Name)));
                }

                if (on.Contains("voltages"))
                {
                    rows.AddRange(board.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true }).Select(s => new SectionRowPlan(s.Name, [s])));
                }

                break;
            }

            case "cooling":
            {
                var usable = sensors.Where(s => !s.IsHidden && !s.IsAdvanced).ToList();
                var coolant = usable.Where(s => IsCoolingGroupCoolant(s) && (s.HardwareKind == HardwareKind.Cooler || s.HasDelivered))
                    .OrderBy(s => s.HardwareKind == HardwareKind.Cooler ? 0 : 1).FirstOrDefault();
                var fans = usable.Where(s => s.Kind == SensorKind.Fan && s.HardwareKind != HardwareKind.Gpu).ToList(); // a graphics card's are in its own section
                var chosen = CoolingParts.Choose([.. fans.Select(f => new CoolingFan(f.OriginalName, f.HardwareKind == HardwareKind.Cooler, f.Duty is not null, HasTurned(f), f.Name))]);
                var pump = chosen.Pump is { } index ? fans[index] : null;
                var hasPumpRow = on.Contains("pump") && pump is not null;
                List<SectionRowPlan> fanRows = !on.Contains("fans") ? []
                    : [.. chosen.Fans.Select(i => new SectionRowPlan(FanLabel(fans[i], hasPumpRow ? pump : null), [fans[i]],
                        DefaultLabel: CoolingParts.FanKey(fans[i].Name, fans[i].OriginalName, fans[i].HardwareKind, hasPumpRow)))];
                Row("coolant", "Coolant", coolant);
                if (hasPumpRow)
                {
                    // Beside another pump's row it says whose it is; in the new look always, or by the user's own name, as everywhere else there.
                    var own = Themes.SkinManager.NewLook && pump!.IsRenamed && !pump.Name.Trim().Equals("Pump", StringComparison.OrdinalIgnoreCase) ? pump.Name : null;
                    var saysWhose = Themes.SkinManager.NewLook || fanRows.Any(r => r.Label.Contains("pump", StringComparison.OrdinalIgnoreCase));
                    rows.Add(new SectionRowPlan(own ?? (saysWhose ? PumpName(pump!.HardwareKind) : null) ?? CoolingParts.PumpKey, [pump], DefaultLabel: CoolingParts.PumpKey));
                }

                rows.AddRange(fanRows);

                unusedFans = [.. chosen.Unused.Select(i => fans[i])];
                name = (new[] { coolant, pump }.FirstOrDefault(s => s?.HardwareKind == HardwareKind.Cooler) ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Cooler))?.GroupName;
                break;
            }

            case "voltages":
            {
                // The Vcore isn't here: it has no nominal value, and the processor's section shows it.
                var rails = sensors.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true, IsHidden: false, IsAdvanced: false }).ToList();
                // The power supply reports the same rails again, by the same names; one that the board doesn't have stays, also
                // where another one has its voltage (a standby rail).
                static string RailName(SensorItem rail) => rail.OriginalName.Replace(" ", "", StringComparison.Ordinal).TrimStart('+').ToUpperInvariant();
                var ofTheBoard = rails.Where(s => s.HardwareKind != HardwareKind.Psu).Select(RailName).ToHashSet(StringComparer.Ordinal);
                rails.RemoveAll(s => s.HardwareKind == HardwareKind.Psu && ofTheBoard.Contains(RailName(s)));

                if (on.Contains("rails"))
                {
                    rows.AddRange(rails.Where(s => s.HasTolerance).OrderByDescending(s => s.Nominal).Select(s => new SectionRowPlan(s.Name, [s])));
                }

                Row("battery", PartRules.CmosBattery, rails.FirstOrDefault(s => !s.HasTolerance));
                break;
            }

            case "battery":
            {
                var battery = sensors.Where(s => s.HardwareKind == HardwareKind.Battery).ToList();
                Row("charge", "Charge", battery.FirstOrDefault(s => s.Kind == SensorKind.Level && s.OriginalName.Contains("Charge", StringComparison.OrdinalIgnoreCase)));
                Row("rate", "Rate", battery.FirstOrDefault(s => s.Kind == SensorKind.Power));
                Row("time", "Time left", battery.FirstOrDefault(s => s.Kind == SensorKind.TimeSpan));
                Row("health", "Wear", battery.FirstOrDefault(s => s.Kind == SensorKind.Level && s.OriginalName.Contains("Degradation", StringComparison.OrdinalIgnoreCase)));
                break;
            }
        }

        // The user's names for rows ("Slot 2" → "Top stick"), keyed on the automatic name.
        var hidden = includeHidden || spec.HiddenRows is not { Count: > 0 } ? null : spec.HiddenRows.ToHashSet(StringComparer.Ordinal);
        bool IsHidden(string key) => hidden is not null && (hidden.Contains(key) || (PartRules.CoreGroupOf(key) is { } group && hidden.Contains(group)));
        var renamed = rows.Where(r => !IsHidden(r.Key)).Select(r => r with
        {
            DefaultLabel = r.Key,
            Label = spec.Labels is { } labels && labels.TryGetValue(r.Key, out var custom) && !string.IsNullOrWhiteSpace(custom) ? custom : r.Label,
        }).ToList();
        return new SectionPlan(kind, on.Contains("name") ? name : null, PartRules.Sort(renamed, r => r.Key, r => r.IsHeading, spec)) { UnusedFans = unusedFans };
    }

    /// <summary>
    /// A cooling row's name. The motherboard's pump header is "Board pump", as on the main dashboard: beside the cooler's
    /// own "Pump" another "Pump" says nothing. A name the user gave wins, unless it is that very word.
    /// </summary>
    /// <param name="pump">The pump shown in the row "Pump"; null without one.</param>
    private static string FanLabel(SensorItem fan, SensorItem? pump) =>
        !StatusNames.IsPumpHeader(fan.Kind, fan.HardwareKind, fan.OriginalName, fan.Name) ? fan.Name
        : !fan.IsRenamed ? fan.OriginalName is "Pump" or "Pump Fan" ? PumpName(fan.HardwareKind)! : fan.OriginalName
        : pump is not null && fan.Name.Trim().Equals("Pump", StringComparison.OrdinalIgnoreCase) ? PumpName(fan.HardwareKind)!
        : fan.Name;

    private static string? PumpName(HardwareKind hardware) =>
        Themes.SkinManager.NewLook ? StatusNames.Pump(hardware) : StatusNames.ClassicPump(hardware);

    /// <summary>
    /// The sticks' names in the new look, as every other place there has them (<see cref="SensorStore.NameSticks"/>): the
    /// user's, else "DIMM 2" by the slot. Null = the section's own name for it; the classic look has only that.
    /// </summary>
    internal static IReadOnlyList<string?> StickLabels(IReadOnlyList<SensorItem> sticks, IReadOnlyList<MemoryModule> slots)
    {
        if (!Themes.SkinManager.NewLook)
        {
            return new string?[sticks.Count];
        }

        var bySlot = MemorySlots.StickNames([.. sticks.Select(s => s.OriginalName)], [.. slots.Select(m => m.Slot)]);
        return [.. sticks.Select((s, i) => s.IsRenamed ? s.Name : bySlot[i])];
    }

    /// <summary>
    /// A coolant temperature the cooling group can show: the cooler's, or that of a loop's probe on the motherboard. The board's
    /// counts only once it has given a reading: ASUS boards list "Water In" also without a probe.
    /// </summary>
    internal static bool IsCoolingGroupCoolant(SensorItem sensor) => sensor.Kind == SensorKind.Temperature
        && sensor.HardwareKind is HardwareKind.Cooler or HardwareKind.SuperIo or HardwareKind.EmbeddedController && CoolingParts.IsCoolant(sensor.OriginalName);

    /// <summary>
    /// The fan has been seen turning, now or on an earlier day; false for a header that reads 0 or never sent anything, null
    /// while its first reading is still awaited.
    /// </summary>
    internal static bool? HasTurned(SensorItem fan) =>
        fan.Value > 0 || fan.Max > 0 || fan.RememberedRpm > 0 ? true
        : fan.Value is null && fan.Max is null && fan.State.Kind != ReadingStateKind.NoReading ? null
        : false;

    /// <summary>A row of the per-core list ("P-Core 1", "E-Core 16", "Core 3"), by its automatic name (<see cref="CoreMap.Cores"/>).</summary>
    internal static bool IsCoreRow(string key)
    {
        var number = key.IndexOf("Core ", StringComparison.Ordinal);
        return number >= 0 && int.TryParse(key.AsSpan(number + 5), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    /// <summary>The same for a dashboard group (<see cref="PartHeight"/>).</summary>
    public static int FitRowSpan(SectionPlan plan, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(spec);
        if (!SectionLayouts.IsPart(spec.Layout))
        {
            return FitRowSpan(plan, showTitle: spec.Title != "");
        }

        // As PartLook sorts them: a core without a clock or a temperature isn't shown.
        var cores = plan.Kind != Sections.Cpu ? [] : plan.Rows.Where(r => PartRules.CoreGroupOf(r.Key) is not null)
            .Where(r => r.Values.Any(v => v?.Kind is SensorKind.Clock or SensorKind.Temperature)).ToList();
        var counts = new PartCoreCounts([.. cores.GroupBy(r => PartRules.CoreGroupOf(r.Key)).Select(g => g.Count())]);
        List<PartReading> rows =
        [
            .. plan.Rows.Where(r => !r.IsHeading && (plan.Kind != Sections.Cpu || PartRules.CoreGroupOf(r.Key) is null))
                .Select(r => (r.Key, Sensor: r.Values.OfType<SensorItem>().FirstOrDefault(), HasTotal: r.Total is not null)).Where(r => r.Sensor is not null)
                .Select(r => new PartReading(r.Key, r.Sensor!.Kind, r.Sensor.Nominal, r.HasTotal)),
        ];
        return Math.Clamp(PartHeight.RowsFor(PartHeight.Of(spec, rows, counts)), TileSpec.MinimumSize(WidgetType.Section).RowSpan, 40);
    }

    /// <summary>Grid rows a section needs to show every line (estimated from the skin's normal text size).</summary>
    public static int FitRowSpan(SectionPlan plan, bool showTitle)
    {
        ArgumentNullException.ThrowIfNull(plan);
        const double Line = 20;
        var height = 14.0 // tile padding (measured: rows are 20 px, the frame adds little)
            + (showTitle ? 28 : 0) // the heading carries the hardware name
            + plan.Rows.Sum(r => r.IsHeading || r.GapBefore ? Line + 8 : Line)
            + (plan.Rows.Count == 0 ? Line : 0); // "nothing to show" line
        var span = (int)Math.Ceiling((height + GridLayout.GapPx) / GridLayout.RowPitchPx);
        return Math.Clamp(span, TileSpec.MinimumSize(WidgetType.Section).RowSpan, 40);
    }

    /// <summary>
    /// A liquid cooler's coolant temperature (from SpaceDeck's FanControl plugin or a cooler LibreHardwareMonitor
    /// reads): a cooler temperature named for the liquid. Null without one: another temperature may not be the liquid's.
    /// The classic look still falls back to the cooler's first one, or a row people have would be gone after the update.
    /// </summary>
    internal static SensorItem? Coolant(IReadOnlyList<SensorItem> sensors)
    {
        var temperatures = sensors.Where(s => s is { HardwareKind: HardwareKind.Cooler, Kind: SensorKind.Temperature, IsHidden: false }).ToList();
        return temperatures.FirstOrDefault(s => Core.Status.StatusNames.IsCoolant(s.Kind, s.OriginalName))
            ?? (SkinManager.NewLook ? null : temperatures.FirstOrDefault(s => !s.IsAdvanced));
    }

    /// <summary>The kind of device a section can be set to, or null (RAM, drives… show everything there is).</summary>
    public static HardwareKind? DeviceKind(string? section) => section switch
    {
        "cpu" => HardwareKind.Cpu,
        "gpu" => HardwareKind.Gpu,
        _ => null,
    };

    /// <summary>What a CPU or GPU section can be set to: the main one, or each device there is.</summary>
    public static List<Option<string?>> Devices(string? section, IReadOnlyList<SensorItem> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        return
        [
            new("Main (automatic)", null),
            .. sensors.Where(s => s.HardwareKind == DeviceKind(section)).GroupBy(s => s.HardwareId).Select(g => new Option<string?>(g.First().GroupName, g.Key)),
        ];
    }

    /// <summary>The name to save with a chosen device (<see cref="TileSpec.HardwareName"/>).</summary>
    public static string? DeviceName(string? hardwareId, IReadOnlyList<SensorItem> sensors) =>
        hardwareId is null ? null : sensors.FirstOrDefault(s => s.HardwareId == hardwareId)?.GroupName;

    /// <summary>
    /// The device a section shows now: the one it was set to (<see cref="TiedHardware"/>), or null when that one is gone or
    /// the section picks one automatically.
    /// </summary>
    public static string? DeviceId(TileSpec spec, IReadOnlyList<SensorItem> sensors, Func<string, string?>? firstNames)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Hardware is not { } id || DeviceKind(spec.Section) is not { } kind ? null
            : TiedHardware.Resolve(id, spec.HardwareName ?? firstNames?.Invoke(id),
                sensors.Where(s => s.HardwareKind == kind).Select(s => (s.HardwareId, s.GroupName)).Distinct(), firstNames);
    }

    /// <summary>The section was set to a device that isn't there now.</summary>
    public static bool IsGone(TileSpec spec, IReadOnlyList<SensorItem> sensors, Func<string, string?>? firstNames, out string? name)
    {
        ArgumentNullException.ThrowIfNull(spec);
        name = null;
        if (spec.Hardware is not { } id || DeviceKind(spec.Section) is null || DeviceId(spec, sensors, firstNames) is not null)
        {
            return false;
        }

        name = spec.HardwareName ?? firstNames?.Invoke(id);
        return true;
    }

    /// <summary>The sensors of the chosen (or, for a section never set to one, the main) CPU/GPU.</summary>
    private static List<SensorItem> Hardware(TileSpec spec, IReadOnlyList<SensorItem> sensors, HardwareKind kind, Func<string, string?>? firstNames)
    {
        if (DeviceId(spec, sensors, firstNames) is { } id)
        {
            return [.. sensors.Where(s => s.HardwareId == id)];
        }

        return kind == HardwareKind.Gpu
            ? DefaultDashboard.GpusByImportance(sensors).FirstOrDefault() ?? new List<SensorItem>()
            : sensors.Where(s => s.HardwareKind == kind).GroupBy(s => s.HardwareId).Select(g => g.ToList()).FirstOrDefault() ?? new List<SensorItem>();
    }

    /// <summary>Real network adapters (virtual, loopback and tunnel adapters left out).</summary>
    private static IEnumerable<List<SensorItem>> Adapters(IReadOnlyList<SensorItem> sensors) =>
        sensors.Where(s => s.HardwareKind == HardwareKind.Network)
            .GroupBy(s => s.HardwareId)
            .Select(g => g.ToList())
            .Where(g => !IsVirtualAdapter(g[0].GroupName) && g.Any(s => s.Kind == SensorKind.Throughput));

    private static readonly string[] VirtualAdapterWords =
        ["vEthernet", "Loopback", "Bluetooth", "Teredo", "isatap", "Virtual", "VPN", "TAP-", "WAN Miniport", "Hyper-V"];

    private static bool IsVirtualAdapter(string name) =>
        VirtualAdapterWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] ThresholdWords = ["Limit", "Threshold", "Low", "High", "Critical", "Resolution", "Max", "Min"];

    /// <summary>A fixed threshold reported as a temperature (e.g. a DDR5 module's "Critical High"), not a reading.</summary>
    private static bool IsThreshold(string name) =>
        ThresholdWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>A memory module's name (from SPD), not LibreHardwareMonitor's "Generic/Total/Virtual Memory".</summary>
    private static bool IsModuleName(string name) =>
        !name.Contains("Generic", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("Total", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("Physical", StringComparison.OrdinalIgnoreCase);

    private static void DropEmptyHeading(List<SectionRowPlan> rows, int headingIndex)
    {
        if (rows.Count == headingIndex + 1)
        {
            rows.RemoveAt(headingIndex);
        }
    }
}

/// <summary>The choices for a section's bars in the tile editor and the sidebar builder (<see cref="SectionBars"/>).</summary>
public static class SectionBarChoices
{
    public static IReadOnlyList<Option<string>> Styles { get; } =
    [
        new("Segments, 10 % (10 steps)", SectionBars.Steps10),
        new("Segments, 5 % (20 steps)", SectionBars.Steps5),
        new("Segments, 2 % (50 steps)", SectionBars.Steps2),
        new("Solid (moves in 2 % steps)", SectionBars.Solid),
        new("Accent color with an end mark", SectionBars.Accent),
        new("Marker with low–high band", SectionBars.Marker),
    ];

    public static IReadOnlyList<Option<string>> FanNumbers { get; } =
    [
        new("RPM (1,031 RPM)", SectionBars.Rpm),
        new("Percent of maximum (45 %)", SectionBars.Percent),
    ];

    public static IReadOnlyList<Option<string>> NearMaxModes { get; } =
    [
        new("Whole bar turns amber, then red", SectionColours.Whole),
        new("Only the top end turns amber and red", SectionColours.Top),
        new("Off (alert limits only)", SectionColours.Off),
    ];

    public static IReadOnlyList<Option<string>> TextColors { get; } =
    [
        new("Ink (default)", SectionColours.Ink),
        new("Same as the bar", SectionColours.SameAsBar),
        new("A color of its own", SectionColours.Own),
    ];

    /// <summary>The near-maximum choice for a key (unknown keys get the default, the whole bar).</summary>
    public static Option<string> NearMax(string? key) => NearMaxModes.First(o => o.Value == SectionColours.NormalizeNearMax(key));

    /// <summary>The number-colour choice for a key (unknown keys get ink).</summary>
    public static Option<string> TextColor(string? key) => TextColors.First(o => o.Value == SectionColours.NormalizeTextColor(key));

    /// <summary>The style choice for a key (unknown keys get the default, 5 % segments).</summary>
    public static Option<string> Style(string? key) => Styles.First(o => o.Value == SectionBars.NormalizeStyle(key));

    /// <summary>The fan-number choice for a key (anything but "percent" is RPM).</summary>
    public static Option<string> FanNumber(string? key) => key == SectionBars.Percent ? FanNumbers[1] : FanNumbers[0];
}

/// <summary>
/// One value in a section row. A row's only value can show as one wide bar, with or without the number after it (the
/// row's <see cref="SectionRowBar"/>, in the section's bar style); fan numbers show as RPM or as a percentage of the
/// fan's maximum (FanControl's calibration, or the highest RPM seen).
/// </summary>
public sealed class SectionValue : ObservableObject, IDisposable
{
    private readonly SectionBars _bars;

    private readonly SectionColours _colours;

    /// <summary>The last <see cref="NearMaxLevel"/> announced, so the colours are re-read only when it changes.</summary>
    private ValueLevel _nearMax;

    /// <summary>The value's bar (and what its 100 % is); null when it shows as a number.</summary>
    private readonly SectionRowBar? _bar;

    /// <summary>A memory-used value's total (the bar's 100 %): the sum of these sensors; null for other values.</summary>
    private readonly IReadOnlyList<SensorItem>? _total;

    /// <summary>A fan's duty: its bar is full earlier at 100 % (<see cref="FanScale.ShownShare"/>). Read after the speed, which may stay the same.</summary>
    private readonly SensorItem? _duty;

    /// <param name="bars">The section's bar style and fan numbers.</param>
    /// <param name="bar">The value's bar (<see cref="SectionBars.RowBar"/>); null for a number.</param>
    /// <param name="colours">The section's near-maximum mode and number colour; null = <see cref="SectionColours.Default"/>.</param>
    public SectionValue(TileReading reading, SectionBars bars, SectionRowBar? bar = null, IReadOnlyList<SensorItem>? total = null, SectionColours? colours = null)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(bars);
        Reading = reading;
        _bars = bars;
        _colours = colours ?? SectionColours.Default;
        _bar = bar;
        _total = total;
        reading.PropertyChanged += OnReadingChanged;
        _duty = reading.Sensor.Duty;
        if (_duty is not null)
        {
            _duty.PropertyChanged += OnDutyChanged;
        }

        HighestSeenScale.Learned += OnLearned;
        if (_bar?.Kind == SectionBars.HighestKey)
        {
            BarLearning.Watch(reading.Sensor.Id);
        }

        _nearMax = NearMaxLevel;
    }

    public TileReading Reading { get; }

    /// <summary>The bar's colour: the tile's Color (or warning/critical), as the reading has it.</summary>
    public Brush Brush => Reading.Brush;

    /// <summary>
    /// How near its 100 % the bar is (<see cref="SectionColours.LevelOf"/>): Normal, Warning from the section's amber
    /// threshold (80 % by default), Critical from its red one (90 % by default); always Normal for a value without a
    /// bar, with near-maximum Off, or for a clock, voltage or other bar measured against its own readings (<see cref="HasRealMaximum"/>).
    /// </summary>
    public ValueLevel NearMaxLevel =>
        _colours.NearMax != SectionColours.Off && HasRealMaximum
            ? SectionColours.LevelOf(Fraction, _colours.NearMaxWarn, _colours.NearMaxCritical) switch
            {
                2 => ValueLevel.Critical,
                1 => ValueLevel.Warning,
                _ => ValueLevel.Normal,
            }
            : ValueLevel.Normal;

    /// <summary>
    /// The colour level of the whole bar: the reading's alert level, raised to <see cref="NearMaxLevel"/> when the whole
    /// bar shows it (<see cref="SectionColours.Whole"/>). The view colours the bar warning/critical from it, over the
    /// section's Color and the accent style's colour.
    /// </summary>
    public ValueLevel BarLevel => Max(Reading.Level, _colours.NearMax == SectionColours.Whole ? NearMaxLevel : ValueLevel.Normal);

    /// <summary>
    /// The bar's top end is coloured past <see cref="WarnPercent"/> and <see cref="CriticalPercent"/>
    /// (<see cref="SectionColours.Top"/>, for bars with a real 100 %).
    /// </summary>
    public bool TopZones => _colours.NearMax == SectionColours.Top && HasRealMaximum;

    /// <summary>The section's amber threshold, percent of the bar (<see cref="SectionColours.NearMaxWarn"/>).</summary>
    public int WarnPercent => _colours.NearMaxWarn;

    /// <summary>The section's red threshold, percent of the bar (<see cref="SectionColours.NearMaxCritical"/>).</summary>
    public int CriticalPercent => _colours.NearMaxCritical;

    /// <summary>
    /// The bar's 100 % is a real maximum, or power's held peak (<see cref="SectionColours.AppliesTo"/>), so being near it means something. A
    /// fan's speed counts only with FanControl's calibrated maximum: without one its 100 % is the highest speed seen, and
    /// a fan running steadily would look "at maximum" (2026-12-05, every uncalibrated board fan showed red).
    /// </summary>
    private bool HasRealMaximum => _bar is { } bar && SectionColours.AppliesTo(bar.Kind)
        && !(Kind == SensorKind.SmallData && ReadingRules.IsShareOfRam(Reading.Sensor.HardwareKind, Reading.Sensor.GroupName))
        && (bar.Kind != SectionBars.FansKey || Kind != SensorKind.Fan || FanScale.MaxFor(Reading.Sensor).Source == FanMaxSource.Calibration);

    /// <summary>
    /// The number's colour: warning/critical when the reading passes its alert limits; otherwise as the section chose
    /// (<see cref="SectionColours.TextColor"/>): the skin's ink (default, so a coloured section stays readable), the
    /// colour of the row's bar (with near-maximum colours in either mode; for a row without a bar the section's Color),
    /// or a colour of its own.
    /// </summary>
    public Brush TextBrush
    {
        get
        {
            if (Reading.Level != ValueLevel.Normal)
            {
                return Reading.Brush;
            }

            switch (_colours.TextColor)
            {
                case SectionColours.SameAsBar:
                    return NearMaxLevel switch
                    {
                        ValueLevel.Critical => SkinManager.Brush("Skin.Critical"),
                        ValueLevel.Warning => SkinManager.Brush("Skin.Warning"),
                        _ => IsAccentBar && IsBar ? SkinManager.Brush("Skin.Accent") : Reading.Brush,
                    };
                case SectionColours.Own:
                    return SkinManager.Brush($"Skin.Series.{_colours.TextAccent}");
                default:
                    return SkinManager.Brush("Skin.Text");
            }
        }
    }

    /// <summary>The value's 100 % is learned from its readings (a fan's speed, power, a bar without a fixed top).</summary>
    public bool HasLearnedMaximum => Kind is SensorKind.Fan or SensorKind.Power || _bar?.Kind == SectionBars.HighestKey;

    /// <summary>The row shows one wide bar (then the number, if <see cref="ShowNumber"/>) in place of the value columns.</summary>
    public bool IsBar => _bar is not null;

    /// <summary>The number shows: always without a bar, after the bar when the row asks for it.</summary>
    public bool ShowNumber => _bar is not { } bar || bar.ShowNumber;

    public FanBarStyle BarStyle => _bars.Style switch
    {
        SectionBars.Solid => FanBarStyle.Solid,
        SectionBars.Accent => FanBarStyle.Accent,
        SectionBars.Marker => FanBarStyle.Marker,
        _ => FanBarStyle.Segments,
    };

    /// <summary>Steps of a segmented bar (10, 20 or 50); the solid and accent bars ignore it.</summary>
    public int Segments => SectionBars.StepsOf(_bars.Style) ?? 10;

    public bool IsAccentBar => _bars.Style == SectionBars.Accent;

    public string DisplayValue => Kind == SensorKind.Fan && _bars.FanPercent ? Percent() : Reading.DisplayValue;

    /// <summary>
    /// The bar's fill (0–1), by what its 100 % is (<see cref="SectionBars.KindOf"/>): a fan's speed as a share of its
    /// maximum; power, clocks and the rest as a share of the highest seen; a voltage between the lowest and the highest seen; memory used as a share of its
    /// total; load, fan duty and other percentages out of 100 %; a temperature out of 100 °C (the reading is in °C
    /// whatever unit the app shows). Solid and accent bars move in 2 % steps; a segmented bar rounds to its own steps.
    /// </summary>
    public double Fraction
    {
        get
        {
            if (Reading.Value is not { } value || !float.IsFinite(value))
            {
                return double.NaN; // no reading: an empty bar at once, not one easing down from the old value
            }

            var share = _bar?.Kind == SectionBars.FansKey && Kind == SensorKind.Fan ? FanShare() : ShareOf(Reading.Value);
            var fraction = double.IsNaN(share) ? 0 : share;
            return BarStyle == FanBarStyle.Segments ? fraction : SectionBars.RoundToStep(fraction);
        }
    }

    /// <summary>
    /// The marker style's band, low end: the lowest reading since the collector started or its min/max was last reset,
    /// on the bar's own scale (<see cref="Fraction"/>); NaN when unknown (no band is drawn).
    /// </summary>
    public double LowFraction => SectionBars.Band(ShareOf(Reading.Sensor.Min), ShareOf(Reading.Sensor.Max)).Low;

    /// <summary>The marker style's band, high end: the highest reading since then (see <see cref="LowFraction"/>).</summary>
    public double HighFraction => SectionBars.Band(ShareOf(Reading.Sensor.Min), ShareOf(Reading.Sensor.Max)).High;

    /// <summary>
    /// A reading as a 0–1 share of the bar's 100 % (<see cref="SectionBars.KindOf"/>): a fan's maximum, the highest
    /// watts or reading seen, memory's total, 100 for load, duty and percentages, 100 °C for temperatures. A voltage's bar
    /// starts at the lowest reading seen (<see cref="SeenRange"/>). NaN without a reading or a known 100 %.
    /// </summary>
    private double ShareOf(double? value)
    {
        if (_bar?.Kind == SectionBars.HighestKey && Kind == SensorKind.Voltage)
        {
            return BarPeakScale.RangeFor(Reading.Sensor)?.ShareOf(value) ?? double.NaN;
        }

        double? max = _bar?.Kind switch
        {
            SectionBars.FansKey when Kind == SensorKind.Fan => FanScale.MaxFor(Reading.Sensor).MaxRpm,
            SectionBars.PowerKey => PowerScale.MaxFor(Reading.Sensor),
            SectionBars.MemoryKey => TotalValue(),
            SectionBars.HighestKey => BarPeakScale.MaxFor(Reading.Sensor),
            SectionBars.TemperatureKey => TemperatureEnd(),
            _ => 100,
        };
        return value is { } v && double.IsFinite(v) && max is { } m && double.IsFinite(m) && m > 0 ? Math.Clamp(v / m, 0, 1) : double.NaN;
    }

    /// <summary>100 °C; in the new look above a limit that is as high (<see cref="ReadingRules.MaximumOf"/>).</summary>
    private double TemperatureEnd() => SkinManager.NewLook ? ReadingRules.MaximumOf(ReadingStates.FactsOf(Reading.Sensor)) ?? 100 : 100;

    public string ToolTip
    {
        get
        {
            switch (Kind)
            {
                case SensorKind.Fan:
                {
                    var (max, source) = FanScale.MaxFor(Reading.Sensor);
                    var from = source switch
                    {
                        FanMaxSource.Calibration => "FanControl calibration",
                        FanMaxSource.FullDuty => "its speed at 100 % duty",
                        _ => "highest held for a few seconds",
                    };
                    return max is null ? Reading.DisplayValue : $"{Reading.DisplayValue} of {max.Value:N0} RPM max ({from})";
                }

                case SensorKind.Power when IsBar:
                    return PowerScale.MaxFor(Reading.Sensor) is { } watts
                        ? $"{Reading.DisplayValue} of {watts:N0} W max (highest held for a few seconds)"
                        : Reading.DisplayValue;
            }

            return _bar?.Kind switch
            {
                SectionBars.MemoryKey when TotalValue() is { } total => $"{Reading.DisplayValue} of {UnitFormatter.Format(Kind, (float)total)}",
                SectionBars.HighestKey when BarPeakScale.RangeFor(Reading.Sensor) is { } range => $"{Reading.DisplayValue} ({RangeWords.Of(range)})",
                SectionBars.HighestKey when BarPeakScale.MaxFor(Reading.Sensor) is { } max =>
                    $"{Reading.DisplayValue} of {UnitFormatter.Format(Kind, max)} max (highest held for a few seconds)",
                SectionBars.TemperatureKey => $"{Reading.DisplayValue} (the bar runs 0–{TemperatureEnd():0} °C)",
                _ => Reading.DisplayValue,
            };
        }
    }

    public void Dispose()
    {
        Reading.PropertyChanged -= OnReadingChanged;
        if (_duty is not null)
        {
            _duty.PropertyChanged -= OnDutyChanged;
        }

        HighestSeenScale.Learned -= OnLearned;
    }

    private SensorKind Kind => Reading.Sensor.Kind;

    /// <summary>The memory's total now (the sum of <see cref="_total"/>), or null while any part is unknown.</summary>
    private double? TotalValue()
    {
        if (_total is null)
        {
            return null;
        }

        double sum = 0;
        foreach (var sensor in _total)
        {
            if (sensor.Value is not { } value)
            {
                return null;
            }

            sum += value;
        }

        return sum;
    }

    /// <summary>The 100 % of this value's bar changed: it moves although the reading may be the same.</summary>
    private void OnLearned(string sensorId)
    {
        if (sensorId == Reading.Sensor.Id)
        {
            RefreshBar();
        }
    }

    private void OnDutyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorItem.Value))
        {
            RefreshBar();
        }
    }

    private void RefreshBar()
    {
        OnPropertyChanged(nameof(DisplayValue));
        OnPropertyChanged(nameof(Fraction));
        if (BarStyle == FanBarStyle.Marker)
        {
            OnPropertyChanged(nameof(LowFraction));
            OnPropertyChanged(nameof(HighFraction));
        }

        OnPropertyChanged(nameof(ToolTip));
        UpdateNearMax();
    }

    private void UpdateNearMax()
    {
        var level = NearMaxLevel;
        if (level != _nearMax)
        {
            _nearMax = level;
            OnPropertyChanged(nameof(NearMaxLevel));
            OnPropertyChanged(nameof(BarLevel));
            OnPropertyChanged(nameof(TextBrush));
        }
    }

    private static ValueLevel Max(ValueLevel a, ValueLevel b) => Rank(a) >= Rank(b) ? a : b;

    private static int Rank(ValueLevel level) => level switch
    {
        ValueLevel.Critical => 2,
        ValueLevel.Warning => 1,
        _ => 0,
    };

    /// <summary>
    /// The fan's speed as a 0–1 share of its 100 % (<see cref="FanScale.MaxFor"/>), full a little
    /// before it (<see cref="FanScale.ShownShare"/>), as a steady fan wobbles a few percent around its full speed.
    /// </summary>
    private double FanShare() =>
        FanScale.ShownShare(Reading.Sensor, HighestSeen.Fraction(Reading.Value, FanScale.MaxFor(Reading.Sensor).MaxRpm));

    private string Percent()
    {
        var (max, _) = FanScale.MaxFor(Reading.Sensor);
        return Reading.Value is not { } rpm || !float.IsFinite(rpm) ? "–"
            : max is > 0 ? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{FanShare() * 100:0} %")
            : rpm <= 0 ? "0 %" // stopped (or nothing connected): 0 % whatever the maximum
            : Reading.DisplayValue; // spinning but no maximum known yet: RPM rather than a made-up percentage
    }

    private void OnReadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TileReading.DisplayValue):
                RefreshBar();
                break;
            case nameof(TileReading.Brush):
                OnPropertyChanged(nameof(Brush));
                OnPropertyChanged(nameof(TextBrush));
                break;
            case nameof(TileReading.Level):
                OnPropertyChanged(nameof(BarLevel));
                OnPropertyChanged(nameof(TextBrush));
                break;
        }
    }
}

/// <summary>A section row on screen: a label and up to three values in aligned columns (filled from the right).</summary>
public sealed class SectionRow : IDisposable
{
    public SectionRow(string label, bool isHeading, IReadOnlyList<SectionValue?> values, bool gapBefore = false, string? key = null)
    {
        Label = label;
        Key = key ?? label;
        IsHeading = isHeading;
        Margin = new System.Windows.Thickness(0, gapBefore ? 8 : 0, 0, 0);
        Values = values;

        // A row whose only reading shows as a bar: the label, one wide bar and (if chosen) the number, no value columns.
        if (!isHeading && values.OfType<SectionValue>().ToList() is [{ IsBar: true } bar])
        {
            WideBar = bar;
            return;
        }

        // Right-aligned: one value sits in the last column, two in the last two (so temperatures line up).
        var slots = new SectionValue?[3];
        var count = Math.Min(values.Count, slots.Length);
        for (var i = 0; i < count; i++)
        {
            slots[slots.Length - count + i] = values[i];
        }

        V1 = slots[0];
        V2 = slots[1];
        V3 = slots[2];
    }

    public string Label { get; }

    /// <summary>The row's automatic name, which hiding and renaming are keyed on.</summary>
    public string Key { get; }

    public bool IsHeading { get; }

    /// <summary>Extra space above the row (between P-cores and E-cores).</summary>
    public System.Windows.Thickness Margin { get; }

    public SectionValue? V1 { get; }

    public SectionValue? V2 { get; }

    public SectionValue? V3 { get; }

    /// <summary>The reading drawn as one wide bar across the row (a one-value row chosen as a bar); null otherwise.</summary>
    public SectionValue? WideBar { get; }

    public bool HasWideBar => WideBar is not null;

    /// <summary>For a memory row: the sensors whose sum is the memory's total; else null.</summary>
    internal IReadOnlyList<SensorItem>? Total { get; init; }

    /// <summary>The row's values in order (null for an empty column).</summary>
    public IReadOnlyList<SectionValue?> Values { get; }

    public void Dispose()
    {
        foreach (var value in Values)
        {
            value?.Reading.Dispose();
            value?.Dispose();
        }
    }
}

/// <summary>The live content of a section tile.</summary>
public sealed class SectionTile : ObservableObject, IDisposable
{
    private readonly SensorStore _store;
    private readonly SectionPlan _plan;
    private readonly List<SensorItem> _sensors;
    private bool _checking;

    // Sidebar numbers read better without decimals for these kinds ("5,677 MHz", "62 °C", "14 %"). Both carry the
    // tile's colour (the editor's "Color"), so the section's numbers and bars take it like any other tile's values.
    private readonly TileSpec _whole;
    private readonly TileSpec _automatic;
    private readonly TileSpec _spec;
    private SectionLook? _look;
    private PartLook? _part;

    public SectionTile(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        _spec = spec;
        _whole = new TileSpec { Decimals = 0, Accent = spec.Accent };
        _automatic = new TileSpec { Accent = spec.Accent };
        var plan = Sections.Plan(spec, store.Sensors, boardName: store.MotherboardName, firstNames: store.Customizations.FirstHardware);
        _store = store;
        _plan = plan;
        var bars = SectionBars.Of(spec);
        var colours = SectionColours.Of(spec);
        Glyph = plan.Kind.Glyph;
        HardwareName = plan.HardwareName;
        Rows = [.. plan.Rows.Select(r => new SectionRow(r.Label, r.IsHeading,
            [.. r.Values.Select(s => s is null ? null : new SectionValue(new TileReading(s, SpecFor(s.Kind), store.Display), bars, BarOf(spec, r, s), r.Total, colours))],
            r.GapBefore, r.Key) { Total = r.Total })];
        IsEmpty = Rows.Count == 0;
        _sensors = [.. plan.Rows.SelectMany(r => r.Values).OfType<SensorItem>().Distinct()];
        foreach (var sensor in _sensors)
        {
            sensor.PropertyChanged += OnSensorChanged;
        }

        store.PropertyChanged += OnStoreChanged;
        State = FindState();
    }

    /// <summary>
    /// The section as a whole: live while anything in it has a value, else "Not found" (its device is gone), "Switched off", "Waiting for
    /// the graphics card" or "No reading since…".
    /// </summary>
    public ReadingState State { get; private set; }

    internal SectionPlan Plan => _plan;

    /// <summary>In place of the rows when there are none. The classic look has words of its own only where a device is gone or switched off.</summary>
    public string EmptyText => State.HasValue || (!SkinManager.NewLook && State.Kind != ReadingStateKind.SwitchedOff && (!_plan.IsMissing || _store.Sensors.Count == 0))
        ? "Nothing to show: no matching sensors, or every row is switched off."
        : State.TextWithDevice;

    /// <summary>The short name of the processor or graphics card the section was set to and that isn't there, else null.</summary>
    public string? MissingName => _plan.IsMissing && _store.Sensors.Count > 0
        ? _plan.MissingName is { } name ? DisplayNames.Short(name) : _plan.Kind == Sections.Gpu ? "a graphics card" : "a processor"
        : null;

    /// <summary>The button a missing device gets, worded as on a tile (<see cref="TileViewModel.ChooseText"/>).</summary>
    public string ChooseText => _plan.Kind == Sections.Gpu
        ? Themes.LookWords.Pick("Choose another graphics card", "Choose card…")
        : Themes.LookWords.Pick("Choose another processor", "Choose processor…");

    /// <summary>The state of a planned section without a tile (the network dashboard).</summary>
    internal static ReadingState StateOf(SectionPlan plan, SensorStore store)
    {
        if (store.Sensors.Count == 0)
        {
            return ReadingState.WaitingForSensors;
        }

        var name = plan.MissingName is { } missing ? DisplayNames.Short(missing) : null;
        var device = Sections.DeviceKind(plan.Kind.Key);
        var shown = device ?? (plan.Kind == Sections.Storage ? HardwareKind.Storage : plan.Kind == Sections.Network ? HardwareKind.Network : null);
        if (plan.Rows.Count == 0 && shown is { } hardware && store.IsSwitchedOff(hardware) && store.Sensors.All(s => s.HardwareKind != hardware))
        {
            return ReadingState.SwitchedOff(name);
        }

        if (plan.IsMissing || (plan.Rows.Count == 0 && device is { } kind && store.Sensors.All(s => s.HardwareKind != kind)))
        {
            return store.IsSettling ? ReadingState.WaitingFor(device!.Value)
                : plan.IsMissing ? ReadingState.NotFound(name)
                : ReadingState.Live; // automatic, and this PC has none: nothing is missing
        }

        return ReadingState.OfDevice([.. plan.Rows.SelectMany(r => r.Values).OfType<SensorItem>().Select(s => (s.State, s.LastReading))]);
    }

    private ReadingState FindState() => StateOf(_plan, _store);

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        // All sensors change together when the readings stop: look once, after the last of them.
        if (e.PropertyName == nameof(SensorItem.State) && !_checking)
        {
            _checking = true;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            {
                _checking = false;
                UpdateState();
            });
        }
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.IsSettling) or nameof(SensorStore.SwitchedOff))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var state = FindState();
        if (state != State)
        {
            State = state;
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    public string Glyph { get; }

    /// <summary>The CPU/GPU/board name shown as the tile's heading (null when unknown or switched off).</summary>
    public string? HardwareName { get; }

    public IReadOnlyList<SectionRow> Rows { get; }

    /// <summary>
    /// The row with this key, for hiding and renaming; also a group of cores ("P-cores"), and a fan a cooling group found
    /// later. Null when the section doesn't show it.
    /// </summary>
    internal SectionRow? RowOf(string key) => Rows.FirstOrDefault(r => r.Key == key)
        ?? (Part.CoreGroups.FirstOrDefault(g => g.Key == key) is { } cores ? new SectionRow(cores.Title, false, [], key: key)
            : Part.Big.Concat(Part.Rows).FirstOrDefault(r => r.Key == key) is { } row ? new SectionRow(row.Label, false, [], key: key)
            : null);

    /// <summary>What the row with this key is called, also while it is hidden; the key when the section doesn't have it now.</summary>
    internal string NameOf(string key) =>
        Sections.Plan(_spec, _store.Sensors, includeHidden: true, firstNames: _store.Customizations.FirstHardware).Rows.FirstOrDefault(r => r.Key == key)?.Label
        ?? (_spec.Labels?.GetValueOrDefault(key) is { } custom && !string.IsNullOrWhiteSpace(custom) ? custom : key);

    /// <summary>The same section for the new look's view; made when that asks for it, so the classic look pays nothing.</summary>
    public SectionLook Look => _look ??= new SectionLook(this, _plan.Kind, _spec, _store);

    /// <summary>The same section as a dashboard group (<see cref="SectionLayouts.Part"/>); made when a view asks for it.</summary>
    public PartLook Part => _part ??= new PartLook(_plan, _spec, _store);

    /// <summary>No rows switched on, or this PC doesn't report them.</summary>
    public bool IsEmpty { get; }

    /// <summary>The sensors of this section whose bar's 100 % is learned (fans, power, bars without a fixed top).</summary>
    public IReadOnlyList<string> LearnedSensorIds() =>
        [.. Rows.SelectMany(r => r.Values).OfType<SectionValue>().Where(v => v.HasLearnedMaximum).Select(v => v.Reading.Sensor.Id).Distinct()];

    /// <summary>Forgets the learned 100 % of these sensors; the bars learn it again from the next held readings (a voltage from the lowest and highest since the service started).</summary>
    public void ResetLearnedMaximums(IReadOnlyList<string> sensorIds)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);
        FanScale.Reset(sensorIds);
        PowerScale.Reset(sensorIds);
        BarPeakScale.Reset(sensorIds);
    }

    public void Dispose()
    {
        _look?.Dispose();
        _part?.Dispose();
        _store.PropertyChanged -= OnStoreChanged;
        foreach (var sensor in _sensors)
        {
            sensor.PropertyChanged -= OnSensorChanged;
        }

        foreach (var row in Rows)
        {
            row.Dispose();
        }
    }

    /// <summary>A value's bar: only a row with one value can be one (<see cref="SectionBars.RowBar"/>).</summary>
    private static SectionRowBar? BarOf(TileSpec spec, SectionRowPlan row, SensorItem value) =>
        !row.IsHeading && row.Values.Count(v => v is not null) == 1
            ? SectionBars.RowBar(spec, row.Key, value.Kind, row.Total is not null)
            : null;

    private TileSpec SpecFor(SensorKind kind) =>
        kind is SensorKind.Temperature or SensorKind.Clock or SensorKind.Load or SensorKind.Power or SensorKind.Fan
            or SensorKind.Control or SensorKind.Level
            ? _whole
            : _automatic;
}
