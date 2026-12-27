using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A graphics card's memory in use as a percentage, for a card that only says how many MB (AMD's): worked out from its total. It has
/// the limits of the reading in MB, which stays the one that is saved, warned about and opened.
/// </summary>
internal sealed class MemoryShare
{
    private readonly SensorItem _used;
    private readonly SensorItem _total;
    private float? _full;

    private MemoryShare(SensorItem used, SensorItem total)
    {
        (_used, _total) = (used, total);
        Item = new SensorItem(new SensorInfo(used.Id + "#share", used.HardwareId, "GPU Memory Used", SensorKind.Load, "%", "calc", null), used.GroupName, used.HardwareKind, used.Display);
        Update();
    }

    public SensorItem Item { get; }

    /// <summary>Null when its total isn't known, and for graphics in the processor: their own part of the memory is always nearly full.</summary>
    public static MemoryShare? Of(SensorItem used) =>
        used is { Kind: SensorKind.SmallData, HardwareKind: HardwareKind.Gpu } && !ReadingRules.IsShareOfRam(used.HardwareKind, used.GroupName)
            && ReadingStates.MemoryPartsOf(used) is { Total: { } total } && TotalOf(total) is not null ? new(used, total) : null;

    public bool IsOf(SensorItem used) => ReferenceEquals(used, _used);

    /// <summary>After every update of the readings.</summary>
    public void Update()
    {
        if (TotalOf(_total) is not { } full)
        {
            return;
        }

        float? Share(float? value) => value is { } v ? v * 100 / full : null;
        if (full != _full || (_used.History.Count > 0 && (Item.History.Count == 0 || _used.History.FirstTime < Item.History.FirstTime)))
        {
            // At the start, and when the service has sent its earlier readings.
            _full = full;
            List<long> times = [];
            List<float?> values = [];
            _used.History.ForEach((time, value) =>
            {
                times.Add(time);
                values.Add(float.IsNaN(value) ? null : Share(value));
            });
            Item.History.Backfill([.. times], [.. values]);
        }

        Item.SetSwitchedOff(_used.State.Kind == ReadingStateKind.SwitchedOff);
        if (_used.UpdatedMs > 0)
        {
            Item.Update(Share(_used.Value), Share(_used.Min), Share(_used.Max), _used.UpdatedMs, _used.IsRepeated);
        }

        var limits = ReadingRules.LimitsOf(ReadingStates.FactsOf(_used))?.Rule;
        var rule = limits is null ? null : new AlertRule
        {
            SensorId = Item.Id, WarningAbove = limits.WarningAbove * 100 / full, CriticalAbove = limits.CriticalAbove * 100 / full,
            WarningBelow = limits.WarningBelow * 100 / full, CriticalBelow = limits.CriticalBelow * 100 / full,
        };
        if ((rule?.WarningAbove, rule?.CriticalAbove, rule?.WarningBelow, rule?.CriticalBelow) != (Item.Rule?.WarningAbove, Item.Rule?.CriticalAbove, Item.Rule?.WarningBelow, Item.Rule?.CriticalBelow))
        {
            Item.Rule = rule;
        }
    }

    /// <summary>All readings stopped.</summary>
    public void Stop()
    {
        if (Item.Value is not null)
        {
            Item.Blank();
        }
    }

    /// <summary>The total never changes: the last one stands in for a missed one.</summary>
    private static float? TotalOf(SensorItem total) => (total.Value ?? total.History.LastReading()?.Value) is { } full && float.IsFinite(full) && full > 0 ? full : null;
}
