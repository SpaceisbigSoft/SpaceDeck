using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Readings;

/// <summary>One reading as <see cref="ClosestToLimit"/> weighs it.</summary>
/// <param name="Value">Null when there is none right now.</param>
/// <param name="Lowest">The lowest and highest since they were last reset, for the peak; null = unknown.</param>
public sealed record LimitReading(ReadingFacts Facts, string HardwareId, double? Value, double? Lowest = null, double? Highest = null);

/// <summary>A reading and how much of the way to its warning it has gone.</summary>
/// <param name="Key">Its part and kind ("sticks"); stays the same while the reading that stands for it changes.</param>
/// <param name="Share">1 = at the warning limit, more = past it. The reading's own, also while its mark is still held.</param>
/// <param name="PeakShare">The same for the peak; null when unknown.</param>
/// <param name="State">The state its mark has everywhere else: it stays until the reading is clearly back.</param>
/// <param name="IsPast">The reading itself is past its limit now, by the rule's own comparison.</param>
public sealed record ClosestEntry(string Key, ReadingFacts Facts, double Value, double Share, double? PeakShare, BarState State, bool IsPast)
{
    private const string PastIt = "past it";

    internal bool IsMarked => State >= BarState.Warning;

    /// <summary>"88 %", or "past it". Never "100 %" for a reading that is still within its limit.</summary>
    public string ShareText(IFormatProvider? culture = null) => IsPast ? PastIt : Percent(Share, culture);

    /// <summary>"92 %", "past it", or empty.</summary>
    public string PeakText(IFormatProvider? culture = null) => PeakShare is not { } peak ? "" : peak >= 1 ? PastIt : Percent(peak, culture);

    private static string Percent(double share, IFormatProvider? culture) =>
        Math.Min(99, Math.Round(share * 100)).ToString("0", culture ?? CultureInfo.CurrentCulture) + " %";
}

/// <summary>
/// The readings nearest to their warning limit, nearest first. Each is measured against its own warning level, not against
/// what it could reach at most: 70 % of memory that warns at 80 % has gone 88 % of the way. The limits are those of
/// <see cref="ReadingRules.LimitsOf"/>, so what is switched off or has no limit isn't here.
/// </summary>
/// <remarks>Not thread-safe: it remembers the order, so that two readings side by side don't keep changing places.</remarks>
public sealed class ClosestToLimit
{
    /// <summary>A reading passes the one before it only when it is this much nearer to its limit.</summary>
    public const double Margin = 0.02;

    /// <summary>
    /// And only after it has been for this long: a processor's temperature moves more than <see cref="Margin"/> every second, so
    /// two entries kept changing places. One that passes its limit goes ahead at once.
    /// </summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    private readonly List<string> _order = [];

    /// <summary>Since when one entry has been nearer than one that stands before it.</summary>
    private readonly Dictionary<(string Nearer, string Before), long> _nearerSince = [];

    /// <summary>The reading that stands for each group, and since when another one has been clearly nearer.</summary>
    private readonly Dictionary<string, (string Id, long? NearerSince)> _named = new(StringComparer.Ordinal);

    /// <summary>Call with every reading.</summary>
    /// <param name="nowMs">Any clock that only goes forward.</param>
    public IReadOnlyList<ClosestEntry> Update(IEnumerable<LimitReading> readings, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var entries = readings.Select(EntryOf).OfType<ClosestEntry>()
            .GroupBy(e => e.Key, StringComparer.Ordinal).Select(g => OneOf(g, nowMs)).ToDictionary(e => e.Key, StringComparer.Ordinal);

        _order.RemoveAll(k => !entries.ContainsKey(k));
        foreach (var gone in _named.Keys.Where(k => !entries.ContainsKey(k)).ToList())
        {
            _named.Remove(gone);
        }

        foreach (var fresh in entries.Values.Where(e => !_order.Contains(e.Key)).OrderByDescending(e => e.IsMarked).ThenByDescending(e => e.Share).ThenBy(e => e.Key, StringComparer.Ordinal).ToList())
        {
            var at = _order.FindIndex(k => entries[k].IsMarked == fresh.IsMarked ? entries[k].Share < fresh.Share : fresh.IsMarked);
            _order.Insert(at < 0 ? _order.Count : at, fresh.Key);
        }

        for (var i = 0; i < _order.Count; i++)
        {
            for (var j = i + 1; j < _order.Count; j++)
            {
                var pair = (_order[j], _order[i]);
                if (IsNearer(entries[_order[j]], entries[_order[i]]))
                {
                    _nearerSince.TryAdd(pair, nowMs);
                }
                else
                {
                    _nearerSince.Remove(pair);
                }
            }
        }

        // Every exchange puts one that is past its limit or a nearer one first, so this comes to an end.
        for (var isMoving = true; isMoving;)
        {
            isMoving = false;
            for (var i = 1; i < _order.Count; i++)
            {
                if (GoesAhead(entries[_order[i]], entries[_order[i - 1]]))
                {
                    (_order[i - 1], _order[i]) = (_order[i], _order[i - 1]);
                    isMoving = true;
                }
            }
        }

        // What stands in its new place, or is gone, has nothing left to wait for.
        foreach (var pair in _nearerSince.Keys.Where(p => _order.IndexOf(p.Before) is var before && (before < 0 || _order.IndexOf(p.Nearer) < before)).ToList())
        {
            _nearerSince.Remove(pair);
        }

        return [.. _order.Select(k => entries[k])];

        bool GoesAhead(ClosestEntry entry, ClosestEntry before) => entry.IsMarked != before.IsMarked ? entry.IsMarked
            : IsNearer(entry, before) && _nearerSince.TryGetValue((entry.Key, before.Key), out var since) && nowMs - since >= (long)Hold.TotalMilliseconds;
    }

    private static bool IsNearer(ClosestEntry entry, ClosestEntry before) => entry.Share > before.Share + Margin;

    /// <summary>
    /// How much of the way to its warning a value has gone; 1 = there. From 0 (temperatures: 0 °C) to an upper limit; for a
    /// voltage from its nominal value, to the limit on that side. Null when that can't be said: no limit, or only a lower
    /// one without a nominal value (a pump's smallest speed: any start would be made up).
    /// </summary>
    public static double? ShareOf(ReadingFacts reading, double? value)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (value is not { } v || !double.IsFinite(v) || ReadingRules.LimitsInEffect(reading) is not { } limits)
        {
            return null;
        }

        // The critical limit stands in for a warning that isn't set, as on the scales (ReadingScale.Mark).
        var above = limits.Rule.WarningAbove ?? limits.Rule.CriticalAbove;
        var below = limits.Rule.WarningBelow ?? limits.Rule.CriticalBelow;
        double? high = above is not { } a ? null
            : reading.Nominal is { } from && from < a ? (v - from) / (a - from)
            : a > 0 ? v / a : null;
        double? low = below is { } b && reading.Nominal is { } nominal && nominal > b ? (nominal - v) / (nominal - b) : null;
        return high is null && low is null ? null : Math.Max(0, Math.Max(high ?? 0, low ?? 0));
    }

    /// <summary>The short name in the list: the row's own words ("RAM", "VRAM"), else as sentences name it.</summary>
    public static string NameOf(ReadingFacts reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var isFilling = ReadingRules.NearMaximumOf(reading) == NearMaximum.FillingUp;
        return (reading.Hardware, reading.Name) switch
        {
            (HardwareKind.Memory, _) when isFilling => "RAM",
            (HardwareKind.Gpu, _) when isFilling => "VRAM",
            (HardwareKind.Storage, _) when isFilling => DisplayNames.Short(reading.HardwareName),
            (HardwareKind.Gpu, "GPU Hot Spot") => "Hot spot",
            _ => StatusNames.For(reading.Name, reading.Kind, reading.Hardware, DisplayNames.Short(reading.HardwareName)),
        };
    }

    /// <summary>
    /// The same for the narrow list: a drive's two entries would both begin with its model, and that is where they are cut off.
    /// Which drive it is stands in the tooltip.
    /// </summary>
    public static string ShortNameOf(ReadingFacts reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return reading is { Hardware: HardwareKind.Cpu, Kind: SensorKind.Temperature, Name: "CPU Package" or "Core (Tctl/Tdie)" or "Core (Tdie)" or "CCDs Max (Tdie)" } ? "CPU" // "CPU pac…" beside "past it"
            : reading.Hardware != HardwareKind.Storage ? NameOf(reading)
            : ReadingRules.NearMaximumOf(reading) == NearMaximum.FillingUp ? "Drive space"
            : reading.Kind == SensorKind.Temperature ? "Drive temp"
            : NameOf(reading);
    }

    /// <summary>A limit the hardware reports as a temperature is nothing that could come closer to one.</summary>
    private static bool IsReading(ReadingFacts facts) => facts.Kind != SensorKind.Temperature || TemperatureNames.IsRealTemperature(facts.Name);

    private static ClosestEntry? EntryOf(LimitReading reading)
    {
        var facts = reading.Facts;
        if (!IsReading(facts) || ShareOf(facts, reading.Value) is not { } share)
        {
            return null;
        }

        var state = ReadingRules.Decide(facts, reading.Value, isFullLoad: false).State;
        var isPast = ReadingRules.Decide(facts with { Held = AlertLevel.Normal }, reading.Value, isFullLoad: false).State >= BarState.Warning;
        if (isPast)
        {
            share = Math.Max(share, 1);
        }

        if (share <= 0 && state < BarState.Warning)
        {
            return null;
        }

        // A voltage's worst can be its lowest.
        var peaks = new[] { ShareOf(facts, reading.Highest), facts.Nominal is null ? null : ShareOf(facts, reading.Lowest) }.OfType<double>().ToList();
        return new(KeyOf(facts, reading.HardwareId), facts, reading.Value!.Value, share, peaks.Count == 0 ? null : Math.Max(share, peaks.Max()), state, isPast);
    }

    /// <summary>
    /// One entry per part and kind: a processor's temperatures, all memory sticks, all drives, the rails. A graphics card's
    /// temperatures have limits of their own and stay apart.
    /// </summary>
    private static string KeyOf(ReadingFacts facts, string hardwareId) => (facts.Kind, facts.Hardware) switch
    {
        _ when ReadingRules.NearMaximumOf(facts) == NearMaximum.FillingUp => facts.Hardware == HardwareKind.Storage ? "drive space" : "memory of " + hardwareId,
        (SensorKind.Temperature, HardwareKind.Cpu) => "temperature of " + hardwareId,
        (SensorKind.Temperature, HardwareKind.Memory) => "sticks",
        (SensorKind.Temperature, HardwareKind.Storage) => "drives",
        (SensorKind.Temperature, HardwareKind.SuperIo or HardwareKind.Motherboard or HardwareKind.EmbeddedController) => "board",
        (SensorKind.Voltage, _) when facts.Nominal is { } nominal && !VoltageRails.IsBattery(nominal) => "rails",
        _ => facts.Id,
    };

    /// <summary>
    /// The nearest of a group; the one named before stays until another has been clearly nearer for <see cref="Hold"/>, or is past its
    /// limit: the hottest core changes with every reading.
    /// </summary>
    private ClosestEntry OneOf(IGrouping<string, ClosestEntry> group, long nowMs)
    {
        // Used memory comes in GB and in percent: the percentage is what its limit is set in.
        var all = group.Where(e => e.Facts.Kind == SensorKind.Load).ToList();
        if (all.Count == 0)
        {
            all = [.. group];
        }

        // One that is past its limit goes before all that are not, however near.
        var state = all.Max(e => e.State);
        var worst = state >= BarState.Warning ? all.FindAll(e => e.State == state) : all;
        var named = _named.GetValueOrDefault(group.Key);
        var chosen = worst.Find(e => e.Facts.Id == named.Id);
        long? since = chosen is not null && chosen.Share < worst.Max(e => e.Share) - Margin ? named.NearerSince ?? nowMs : null;
        if (chosen is null || nowMs - since >= (long)Hold.TotalMilliseconds)
        {
            since = null;
            chosen = worst.OrderByDescending(e => e.Share).ThenBy(e => ReadingRules.IsCpuCore(e.Facts.Kind, e.Facts.Hardware, e.Facts.Name))
                .ThenBy(e => e.Facts.Id, StringComparer.Ordinal).First();
        }

        _named[group.Key] = (chosen.Facts.Id, since);

        // The peak of the kind, whichever of them had it.
        return chosen with { PeakShare = all.Max(e => e.PeakShare) };
    }
}
