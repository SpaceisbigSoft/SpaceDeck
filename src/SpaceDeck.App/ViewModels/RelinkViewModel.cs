using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Customization;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// Pick the sensor that replaces one that disappeared: best matches first, then the same readings of other hardware, or
/// search everything.
/// </summary>
public sealed partial class RelinkViewModel : ObservableObject
{
    private readonly SensorStore _store;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOthers))]
    private string _searchText = "";

    /// <param name="whatMoves">What the choice changes, when that isn't everything (<see cref="WhatMoves"/>).</param>
    public RelinkViewModel(SensorStore store, string missingId, string? whatMoves = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        MissingId = missingId;
        WhatMoves = whatMoves ?? WhatMoves;
        var known = store.Customizations.Known(missingId);
        MissingDescription = known is not null ? $"{known.Name} — {known.Hardware}" : missingId;
        if (store.SensorsById.TryGetValue(missingId, out var taker))
        {
            // Another device has the id now: name the one that is gone, and offer the taker's sensor first.
            if (known is not null && store.Customizations.FirstHardware(taker.HardwareId) is { } gone)
            {
                MissingDescription = $"{known.FirstName ?? known.Name} — {gone}";
            }

            Suggestions.Add(taker);
            WhatMoves = "Pick what replaces it. Only this tile changes: the new sensor keeps its own alert limits.";
        }

        var candidates = store.Sensors.Where(s => !s.IsHidden).Select(CandidateOf).ToList();
        Add(Suggestions, SensorMatcher.Suggest(missingId, known, candidates));
        Add(Others, SensorMatcher.OnOtherHardware(missingId, known, candidates));

        void Add(ObservableCollection<SensorItem> to, IReadOnlyList<SensorCandidate> found)
        {
            foreach (var match in found)
            {
                if (store.SensorsById.TryGetValue(match.Id, out var sensor))
                {
                    to.Add(sensor);
                }
            }
        }
    }

    internal static SensorCandidate CandidateOf(SensorItem sensor) =>
        new(sensor.Id, sensor.OriginalName, sensor.Kind, sensor.GroupName, sensor.HardwareKind);

    public string MissingId { get; }

    /// <summary>"GPU Core — NVIDIA GeForce RTX 3060 Ti", or the id if it was never seen by this version.</summary>
    public string MissingDescription { get; }

    /// <summary>What changes with the choice, said before it is made (<see cref="SensorLinker"/>).</summary>
    public string WhatMoves { get; } =
        "Pick what replaces it. Every tile and chart that used it switches to the new one. So does every automatic switching rule and "
        + "calculated sensor, if it is the same kind of reading. "
        + "Its alert limits, name and correction go along only to the same reading on the same kind of hardware.";

    public ObservableCollection<SensorItem> Suggestions { get; } = [];

    /// <summary>The same kind of reading on other hardware: no match, but the user may want one.</summary>
    public ObservableCollection<SensorItem> Others { get; } = [];

    /// <summary>They make room for what is searched.</summary>
    public bool ShowsOthers => Others.Count > 0 && string.IsNullOrWhiteSpace(SearchText);

    public ObservableCollection<SensorItem> SearchResults { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    public string SearchHeading => HasSuggestions ? "Or search all sensors" : "Search all sensors";

    public string? Result { get; private set; }

    public event Action? RequestClose;

    partial void OnSearchTextChanged(string value)
    {
        SearchResults.Clear();
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var sensor in _store.Sensors
                     .Where(s => words.All(w => s.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                                                || s.OriginalName.Contains(w, StringComparison.OrdinalIgnoreCase)
                                                || s.GroupName.Contains(w, StringComparison.OrdinalIgnoreCase)))
                     .Take(30))
        {
            SearchResults.Add(sensor);
        }
    }

    [RelayCommand]
    private void Choose(SensorItem? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        Result = sensor.Id;
        RequestClose?.Invoke();
    }
}
