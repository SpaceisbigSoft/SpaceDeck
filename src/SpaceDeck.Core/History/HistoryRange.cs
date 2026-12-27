namespace SpaceDeck.Core.History;

/// <summary>One point of a <see cref="HistoryLine"/>: its time and the average, lowest and highest value it stands for.</summary>
/// <param name="AtUnixMs">The time of the point (the middle of what it combines).</param>
/// <param name="Average">NaN = no reading here: the line breaks.</param>
/// <param name="Low">Equal to <paramref name="Average"/> where one sample is one point.</param>
/// <param name="High">As <paramref name="Low"/>.</param>
public readonly record struct HistoryPoint(long AtUnixMs, float Average, float Low, float High)
{
    public bool IsGap => float.IsNaN(Average);
}

/// <summary>One sensor over a range, oldest point first.</summary>
public sealed record HistoryLine(string SensorId, IReadOnlyList<HistoryPoint> Points)
{
    /// <summary>The point with the highest <see cref="HistoryPoint.High"/>; null without a reading.</summary>
    public HistoryPoint? Highest { get; init; }

    /// <summary>The point with the lowest <see cref="HistoryPoint.Low"/>; null without a reading.</summary>
    public HistoryPoint? Lowest { get; init; }

    /// <summary>The average over the time with readings; NaN without any.</summary>
    public float Average { get; init; } = float.NaN;

    /// <summary>
    /// At least at some points, <see cref="HistoryPoint.Low"/> and <see cref="HistoryPoint.High"/> are the lowest and highest average, not reading: a
    /// calculated sensor whose inputs are only stored combined, where the collector recorded no results of its own (the inputs' peaks needn't have come at the same moment).
    /// </summary>
    public bool FromAverages { get; init; }
}

/// <summary>What a <see cref="HistoryMark"/> stands for.</summary>
public enum HistoryMarkKind
{
    /// <summary>An alert that reached its warning limit.</summary>
    Warning,

    /// <summary>An alert that reached its critical limit.</summary>
    Critical,

    /// <summary>Windows crashed (blue screen) or the PC stopped without shutting down.</summary>
    Crash,

    /// <summary>A recording the user made.</summary>
    Recording,

    /// <summary>Another fan profile was chosen, by the user or by a rule.</summary>
    FanProfile,
}

/// <summary>Something that happened at a time or over a span, marked on the charts.</summary>
/// <param name="ToUnixMs">Null = a moment.</param>
/// <param name="Text">One line in plain words: "GPU hot spot 96 °C, warns at 95".</param>
/// <param name="SensorId">The sensor it is about, if any.</param>
public sealed record HistoryMark(HistoryMarkKind Kind, long FromUnixMs, long? ToUnixMs, string Text, string? SensorId = null);

/// <summary>What the History page shows for one range.</summary>
/// <param name="PointMs">The time one point stands for: an extreme's time is only that exact.</param>
public sealed record HistoryRangeData(long FromUnixMs, long ToUnixMs, long PointMs, IReadOnlyList<HistoryLine> Lines);
