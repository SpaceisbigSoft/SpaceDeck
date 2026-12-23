using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A section as a dashboard group for one part of the PC (<see cref="SectionLayouts.Part"/>): up to three big numbers, then
/// rows, and for a processor its cores. The By part, Headroom and Quiet Ruler dashboards draw the same one.
/// </summary>
public sealed partial class PartLook : ObservableObject, IDisposable
{
    internal PartLook(SectionTile tile, SectionPlan plan, TileSpec spec, SensorStore store)
    {
        _ = (plan, store);
        PartName = string.IsNullOrWhiteSpace(spec.Title) ? tile.HardwareName ?? "" : spec.Title;
    }

    /// <summary>"CPU", "Graphics card", or the user's own heading.</summary>
    public string PartName { get; }

    /// <summary>"Core i9-14900K"; empty when unknown or already in the heading.</summary>
    public string DeviceName { get; private set; } = "";

    /// <summary>What the bars of this group have in common ("bars end at full speed"); empty when each says it itself.</summary>
    public string ScaleNote { get; private set; } = "";

    /// <summary>The rows shown as a big number (<see cref="TileSpec.BigRows"/>), at most three.</summary>
    public IReadOnlyList<PartRow> Big { get; private set; } = [];

    /// <summary>The other rows, in their order; without the cores.</summary>
    public IReadOnlyList<PartRow> Rows { get; private set; } = [];

    /// <summary>P-cores and E-cores, or one group for a processor with one kind; empty for other parts.</summary>
    public IReadOnlyList<PartCoreGroup> CoreGroups { get; private set; } = [];

    /// <summary>The worst state in the group.</summary>
    [ObservableProperty]
    private Core.Readings.BarState _state;

    public void Dispose()
    {
    }
}

/// <summary>One reading of a <see cref="PartLook"/>.</summary>
/// <param name="Key">The automatic name, which the tile's choices go by.</param>
/// <param name="Label">The user's name for it, else the automatic one.</param>
/// <param name="Bar">The reading; follows its sensor.</param>
/// <param name="ShowsBar">Off for clocks and Vcore, and where the user took the bar away.</param>
/// <param name="ShowsNumber">A row without a bar always has its number.</param>
/// <param name="ShowsPeak">The peak is ticked for this row.</param>
public sealed record PartRow(string Key, string Label, ReadingBar Bar, bool ShowsBar, bool ShowsNumber, bool ShowsPeak);

/// <summary>The cores of one kind.</summary>
public sealed partial class PartCoreGroup : ObservableObject
{
    /// <summary>"P-cores", "E-cores" or "Cores".</summary>
    public string Title { get; init; } = "";

    public IReadOnlyList<PartCore> Cores { get; init; } = [];

    /// <summary>"5,677 MHz" when all run alike, else "up to 4,382 MHz".</summary>
    [ObservableProperty]
    private string _clockText = "";

    /// <summary>"Peak 50 °C": the highest of any of them.</summary>
    [ObservableProperty]
    private string _peakText = "";
}

/// <summary>One core.</summary>
public sealed partial class PartCore : ObservableObject
{
    /// <summary>"1" to "16" within its kind.</summary>
    public string Number { get; init; } = "";

    /// <summary>"P1", "E16", or the number alone.</summary>
    public string ShortName { get; init; } = "";

    /// <summary>Its temperature; null when the processor reports none per core.</summary>
    public ReadingBar? Temperature { get; init; }

    /// <summary>Its clock; null when unknown.</summary>
    public ReadingBar? Clock { get; init; }

    /// <summary>Among the hottest of its kind.</summary>
    [ObservableProperty]
    private bool _isHottest;
}
