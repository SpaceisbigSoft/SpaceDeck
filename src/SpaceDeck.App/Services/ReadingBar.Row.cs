using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Services;

/// <summary>The texts only a dashboard group's rows and big numbers ask for (Views/PartView.xaml).</summary>
public sealed partial class ReadingBar
{
    /// <summary>"95 W", "7.1 of 8 GB" on a graphics card; a power's maximum has a column of its own (<see cref="ScaleText"/>).</summary>
    [ObservableProperty]
    private string _valueText = "";

    /// <summary>The widest <see cref="ValueText"/> gets: holds its column.</summary>
    [ObservableProperty]
    private string _widestValue = "";

    /// <summary>The widest <see cref="Number"/> gets.</summary>
    [ObservableProperty]
    private string _widestNumber = "";

    /// <summary>In place of the value, in full: "No reading since 1:58 AM", "0 RPM, stopped"; empty while there is one.</summary>
    [ObservableProperty]
    private string _wordsText = "";

    /// <summary>The device is there but the reading stopped, and that is a problem (<see cref="ReadingStates.IsLostProblem"/>).</summary>
    [ObservableProperty]
    private bool _isLost;

    /// <summary>What a row's bar is measured by: "warns 80 %", "limits 85 and 95", "of 287", "no limit set", "+2.2 %"; empty where that is plain.</summary>
    [ObservableProperty]
    private string _scaleText = "";

    /// <summary>The same where that doesn't fit its column: "85 and 95".</summary>
    [ObservableProperty]
    private string _shortScaleText = "";

    /// <summary>Whether the bar's end is a real maximum or only the highest seen; null where that is plain (100 °C, 100 %).</summary>
    [ObservableProperty]
    private string? _scaleToolTip;

    /// <summary>"+2.2 %" from a voltage's nominal value; empty for others.</summary>
    [ObservableProperty]
    private string _deviationText = "";

    private void RefreshRow(ReadingFacts facts, ReadingScale scale, float? value, ReadingState state)
    {
        var isCardMemory = _sensor.HardwareKind == HardwareKind.Gpu && _sensor.Kind is SensorKind.Data or SensorKind.SmallData;
        var widest = scale.HasScale ? (float)scale.Maximum : _sensor.Max ?? value;
        ValueText = isCardMemory ? RowOf(facts, value) : Text;
        WidestValue = isCardMemory ? RowOf(facts, widest) : _sensor.Kind == SensorKind.TimeSpan ? UnitFormatter.WidestDuration : Format(widest);
        WidestNumber = Split(_sensor.Kind == SensorKind.TimeSpan ? UnitFormatter.WidestDuration : Format(widest)).Number;
        WordsText = IsLive ? "" : state.Text;
        IsLost = ReadingStates.IsLostProblem(_sensor);
        DeviationText = IsDeviation ? _sensor.SpacedDeviationText : "";

        var isPlainScale = _sensor.Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity;
        // By the limits that are set, not by the marks: a learned scale may reach its limit only later.
        ScaleText = IsDeviation ? DeviationText
            : !HasRuler ? ""
            : scale.HasLimitWords || _sensor.Kind == SensorKind.Temperature ? scale.Words.Narrow.Replace("warns at ", "warns ", StringComparison.Ordinal) // a narrow column
            : isPlainScale || isCardMemory ? ""
            : scale.IsSeenRange ? $"{scale.MinimumText}–{scale.MaximumText}"
            : "of " + scale.MaximumText;
        ShortScaleText = HasRuler && scale.HasLimitWords ? scale.Words.Shortest.Replace("warns at ", "warns ", StringComparison.Ordinal) : ScaleText;
        ScaleToolTip = !HasRuler || isPlainScale ? null
            : scale.IsSeenRange && BarPeakScale.RangeFor(_sensor) is { } range ? RangeWords.Sentence(range)
            : $"The bar ends at {Format((float)scale.Maximum)}, {(facts.TileMaximum is not null ? "as set for this tile" : !facts.MaximumIsReal || _sensor.Kind == SensorKind.Power ? "the highest seen" : _sensor.Kind == SensorKind.Fan ? "its full speed" : "all there is")}.";
    }
}
