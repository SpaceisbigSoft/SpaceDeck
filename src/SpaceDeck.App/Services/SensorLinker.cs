using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;

namespace SpaceDeck.App.Services;

/// <summary>
/// Points everything that used a sensor id at another one — dashboard tiles, alert rules, automation sensor rules,
/// calculated-sensor inputs, the History page and the sensor's rename/correction — when hardware changed and the old
/// sensor is gone. A switching rule and a calculated sensor go along only to the same kind of reading ("above 80" means
/// nothing for a fan): otherwise they keep the missing one, and say so. So does a
/// calculated sensor that has the new one already (A + A is no total) or would get another calculated one. What was set for
/// the sensor itself (alert limits, name, correction) goes along only to the same kind of reading on the same kind of hardware; otherwise it stays with the old one, should that come back.
/// </summary>
public sealed class SensorLinker
{
    private readonly SensorCustomizationService _customizations;
    private readonly AppSettings _settings;

    public SensorLinker(SensorCustomizationService customizations, AppSettings settings)
    {
        _customizations = customizations;
        _settings = settings;
    }

    /// <summary>Raised after the settings-level changes, so dashboards and alerts can update.</summary>
    public event Action<IReadOnlyList<(string OldId, string NewId)>>? Relinked;

    /// <summary>
    /// Raised after <see cref="Relinked"/> when one sensor of a device was replaced by a like one: the device that is gone,
    /// and the new sensor. The rest of that device can follow (<see cref="RestOfDevice"/>).
    /// </summary>
    public event Action<TileDevice, SensorItem>? OneReplaced;

    public void Relink(string oldId, SensorItem replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var newId = replacement.Id;
        if (oldId == newId)
        {
            return;
        }

        var known = _customizations.Known(oldId);
        var device = RestOfDevice.DeviceOf(oldId, _customizations);
        var isAlike = SensorMatcher.IsAlike(oldId, known, RelinkViewModel.CandidateOf(replacement));

        // Settings on the new id that are still those of a sensor that is gone stay apart: what can't join them waits for the
        // list that is offered next, also when the user says "Not now" and comes back to it.
        var arrived = _customizations.SettingsOf(_settings)
            .Replace(oldId, newId, isSameKind: known is null || known.Kind == replacement.Kind, isAlike, _customizations.MeantForAnother(newId));
        _settings.Save();
        _customizations.Replaced(oldId, newId, isAlike, arrived);

        Relinked?.Invoke([(oldId, newId)]);
        if (isAlike && device is not null)
        {
            OneReplaced?.Invoke(device, replacement);
        }
    }

    /// <summary>
    /// The same for all sensors of a device at once, each with its counterpart (<see cref="RestOfDevice"/>), also where the new
    /// device has the old one's ids. What the old sensors were stays known: tiles that undo brings back can still name them.
    /// </summary>
    public void Relink(RestOfDevice rest)
    {
        ArgumentNullException.ThrowIfNull(rest);
        var set = _customizations.SettingsOf(_settings);
        List<(SwappedSensor, IReadOnlyList<string>)> decided = [.. rest.Decides.Select(d => (d.Entry, set.LeftBy(d.Move, rest.Moves, rest.Stranded)))]; // before they move
        set.Move(rest.Moves, rest.Stranded);
        _settings.Save();
        _customizations.Settle(decided);

        // An id that is still there is another sensor's now: tiles are put right by their own card's name, not by the id.
        Relinked?.Invoke([.. rest.Moves.Where(m => m.Only is null).Select(m => (m.From, m.To))]);
    }
}
