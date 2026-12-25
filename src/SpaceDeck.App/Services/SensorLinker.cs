using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Calculated;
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

        // Asked first: moving forgets what the old one was.
        var known = _customizations.Known(oldId);
        var device = RestOfDevice.DeviceOf(oldId, _customizations);
        var isAlike = SensorMatcher.IsAlike(oldId, known, RelinkViewModel.CandidateOf(replacement));

        // While the settings on the new id are still those of a sensor that is gone, none may join them: they couldn't be told
        // apart. All of them are moved together, by the list that is offered next.
        if (!isAlike || !_customizations.IsMeantForAnother(newId))
        {
            if (isAlike)
            {
                _customizations.Move(oldId, newId);
            }

            MoveSettings(oldId, newId, isSameKind: known is null || known.Kind == replacement.Kind, isAlike);
            _settings.Save();
        }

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
        _customizations.SettingsOf(_settings).Move(rest.Moves, rest.Stranded);
        _settings.Save();
        _customizations.Settle(rest.SwappedIds);

        // An id that is still there is another sensor's now: tiles are put right by their own card's name, not by the id.
        Relinked?.Invoke([.. rest.Moves.Where(m => m.Only is null).Select(m => (m.From, m.To))]);
    }

    private void MoveSettings(string oldId, string newId, bool isSameKind, bool isAlike)
    {
        // Alert rule: carry the user's limits over unless the new sensor already has its own.
        var rule = _settings.AlertRules.FirstOrDefault(r => r.SensorId == oldId);
        if (isAlike && rule is not null)
        {
            if (_settings.AlertRules.Any(r => r.SensorId == newId))
            {
                _settings.AlertRules.Remove(rule);
            }
            else
            {
                rule.SensorId = newId;
            }
        }

        var index = _settings.HistorySensors.IndexOf(oldId);
        if (index >= 0)
        {
            if (_settings.HistorySensors.Contains(newId))
            {
                _settings.HistorySensors.RemoveAt(index);
            }
            else
            {
                _settings.HistorySensors[index] = newId;
            }
        }

        // Automation sensor rules and calculated-sensor inputs are read straight from settings on every check/frame
        // (the automation engine restarts a rule's timers when its SensorId changes).
        foreach (var automation in _settings.Automation.Rules.Where(r => isSameKind && r.SensorId == oldId))
        {
            automation.SensorId = newId;
        }

        foreach (var calc in _settings.CalculatedSensors.Where(c => isSameKind && !CalculatedSensor.IsCalculated(newId) && !c.Inputs.Contains(newId)))
        {
            for (var i = 0; i < calc.Inputs.Count; i++)
            {
                if (calc.Inputs[i] == oldId)
                {
                    calc.Inputs[i] = newId;
                }
            }
        }
    }
}
