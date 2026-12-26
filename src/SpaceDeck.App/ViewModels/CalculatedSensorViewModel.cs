using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

public sealed record CalcChoice(CalcOperation Operation, string Label);

/// <summary>An input whose sensor isn't there now.</summary>
/// <param name="IsSwitchedOff">Reading its kind of device is switched off: nothing has to take its place.</param>
public sealed record MissingInput(string Id, string Name, bool IsSwitchedOff = false)
{
    public string Note => IsSwitchedOff ? "switched off" : "missing";

    public bool CanReplace => !IsSwitchedOff;
}

/// <summary>Add or edit a calculated sensor: pick inputs, an operation, an optional factor/offset; live preview.</summary>
public sealed partial class CalculatedSensorViewModel : ObservableObject, IDisposable
{
    private readonly SensorStore _store;
    private readonly CalculatedSensor _sensor;
    private readonly Func<string, string?>? _pickReplacement;

    /// <summary>The inputs as last settled, missing ones included, and those of them the user sees under <see cref="Chosen"/>.</summary>
    private List<string> _inputs;
    private HashSet<string> _shown = [];

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private CalcChoice _selectedOperation = null!;

    [ObservableProperty]
    private string _factorText = "1";

    [ObservableProperty]
    private string _offsetText = "0";

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _preview = "";

    [ObservableProperty]
    private string? _error;

    /// <param name="pickReplacement">Asks which sensor replaces a missing one (<see cref="DialogService.PickReplacement"/>).</param>
    public CalculatedSensorViewModel(SensorStore store, CalculatedSensor? existing, Func<string, string?>? pickReplacement = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _sensor = existing?.Clone() ?? new CalculatedSensor();
        IsNew = existing is null;
        _pickReplacement = pickReplacement;
        _inputs = [.. _sensor.Inputs];

        var view = new ListCollectionView(store.Sensors);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorItem.GroupName)));
        view.Filter = Matches;
        Picker = view;

        Name = IsNew ? "" : _sensor.Name;
        // An unknown operation (saved by a newer version, or hand-edited) opens as the first choice instead of throwing.
        SelectedOperation = Operations.FirstOrDefault(o => o.Operation == _sensor.Operation) ?? Operations[0];
        FactorText = _sensor.Factor.ToString(CultureInfo.CurrentCulture);
        OffsetText = _sensor.Offset.ToString(CultureInfo.CurrentCulture);
        Chosen.CollectionChanged += (_, _) => OnPropertyChanged(nameof(First));
        ShowInputs(_inputs);
        store.ValuesApplied += OnValues;
        store.CatalogApplied += OnCatalog;
        store.PropertyChanged += OnStoreChanged;
    }

    public bool IsNew { get; }

    public string Title => IsNew ? "New calculated sensor" : "Edit calculated sensor";

    public IReadOnlyList<CalcChoice> Operations { get; } =
    [
        new(CalcOperation.Sum, "Sum (A + B + …), e.g. CPU + GPU power"),
        new(CalcOperation.Difference, "Difference (A − B − …), e.g. hot spot − core"),
        new(CalcOperation.Average, "Average, e.g. average case-fan speed"),
        new(CalcOperation.Max, "Highest of the inputs"),
        new(CalcOperation.Min, "Lowest of the inputs"),
    ];

    public ICollectionView Picker { get; }

    /// <summary>Inputs in order (the first one is "A").</summary>
    public ObservableCollection<SensorItem> Chosen { get; } = [];

    /// <summary>The input that is "A" on screen.</summary>
    public SensorItem? First => Chosen.FirstOrDefault();

    /// <summary>Inputs whose sensor isn't there now: kept, until the user replaces or removes them.</summary>
    public ObservableCollection<MissingInput> Missing { get; } = [];

    /// <summary>
    /// "A" decides something: the first of a difference, or whose unit the result has. The classic look speaks of it always.
    /// </summary>
    public bool OrderMatters => !Themes.SkinManager.NewLook || SelectedOperation.Operation == CalcOperation.Difference || Chosen.Select(c => c.Kind).Distinct().Count() > 1;

    public string InputsLabel => OrderMatters ? "Inputs (click sensors on the right; the first one is A)" : "Inputs (click sensors on the right)";

    public string KindHint =>
        (Chosen.Select(c => c.Kind).Distinct().Count() > 1 ? "The inputs measure different things; the result uses the first input's unit. " : "")
        + (Missing.Count > 0 ? "Missing inputs are kept, in case they come back. " : "")
        + (SilentInputs() is { Count: > 0 } silent && SelectedOperation.Operation is CalcOperation.Sum or CalcOperation.Difference
            ? $"There is no result while an input has no reading: {string.Join(", ", silent)}." : "");

    private List<string> SilentInputs() =>
        [.. Chosen.Where(c => c.Value is not { } v || float.IsNaN(v)).Select(c => c.Name).Concat(Missing.Select(m => m.Name))];

    /// <summary>
    /// The inputs to save: the chosen ones, with inputs that aren't present right now (device unplugged, collector not
    /// connected) in their old place. "A − B − C" stays that while A is missing.
    /// </summary>
    private List<string> Inputs() => KeptOrder.MergeKeptFirst(_inputs, [.. Chosen.Select(c => c.Id)], _shown.Contains);

    /// <summary>
    /// Shows these inputs as they are now. By id: a new sensor list has new objects, and a device that comes back while the
    /// window is open belongs among the chosen ones again, or saving would drop it.
    /// </summary>
    private void ShowInputs(List<string> inputs)
    {
        _inputs = inputs;
        Chosen.Clear();
        Missing.Clear();
        foreach (var id in inputs)
        {
            if (_store.SensorsById.TryGetValue(id, out var input))
            {
                Chosen.Add(input);
            }
            else
            {
                var known = _store.Customizations.Known(id);
                var name = _store.Customizations.Get(id)?.Name is { Length: > 0 } given ? given : known?.Name ?? id;
                Missing.Add(new MissingInput(id, known is { Hardware.Length: > 0 } ? $"{name} ({known.Hardware})" : name,
                    _store.IsSwitchedOff(ReadingState.KindOfId(id))));
            }
        }

        _shown = [.. Chosen.Select(c => c.Id)];
        UpdatePreview();
    }

    private void OnCatalog() => ShowInputs(Inputs());

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorStore.SwitchedOff))
        {
            ShowInputs(Inputs());
        }
    }

    /// <summary>"Replace…" next to a missing input: another sensor takes its place in this calculation.</summary>
    [RelayCommand]
    private void ReplaceMissing(MissingInput? input)
    {
        if (input is null || _pickReplacement?.Invoke(input.Id) is not { } replacement)
        {
            return;
        }

        if (CalculatedSensor.IsCalculated(replacement))
        {
            Error = "A calculated sensor can't be an input. Pick another one."; // it could end up counting itself
            return;
        }

        var inputs = Inputs();
        var at = inputs.IndexOf(input.Id);
        if (at < 0)
        {
            return; // it came back while the other window was open
        }

        if (inputs.Contains(replacement))
        {
            inputs.RemoveAt(at); // already an input: not twice
        }
        else
        {
            inputs[at] = replacement;
        }

        Error = null;
        ShowInputs(inputs);
        Picker.Refresh();
    }

    [RelayCommand]
    private void RemoveMissing(MissingInput? input)
    {
        if (input is not null)
        {
            Error = null;
            ShowInputs([.. Inputs().Where(id => id != input.Id)]);
        }
    }

    /// <summary>The result's kind and unit, from the first input; while that one is missing, as they were saved.</summary>
    private (SensorKind Kind, string Unit) ResultOf(string firstInput)
    {
        var present = _store.SensorsById.GetValueOrDefault(firstInput);
        var kind = present?.Kind
            ?? (_sensor is { Operation: CalcOperation.Difference, Kind: SensorKind.TemperatureDifference } ? SensorKind.Temperature : _sensor.Kind);

        // Temperature minus temperature is a gap, not a temperature (10 °C apart = 18 °F apart, not 50 °F).
        var isGap = SelectedOperation.Operation == CalcOperation.Difference && kind == SensorKind.Temperature;
        return (isGap ? SensorKind.TemperatureDifference : kind, present?.Unit ?? _sensor.Unit);
    }

    public CalculatedSensor? Result { get; private set; }

    public bool Deleted { get; private set; }

    public event Action? RequestClose;

    partial void OnSearchTextChanged(string value) => Picker.Refresh();

    partial void OnSelectedOperationChanged(CalcChoice value) => UpdatePreview();

    partial void OnFactorTextChanged(string value) => UpdatePreview();

    partial void OnOffsetTextChanged(string value) => UpdatePreview();

    [RelayCommand]
    private void Toggle(SensorItem? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        if (!Chosen.Remove(sensor))
        {
            Chosen.Add(sensor);
        }

        Error = null;
        Picker.Refresh(); // hidden/advanced inputs show only while chosen
        UpdatePreview();
    }

    [RelayCommand]
    private void MakeFirst(SensorItem? sensor)
    {
        if (sensor is not null && Chosen.IndexOf(sensor) is > 0 and var index)
        {
            Chosen.Move(index, 0);
            UpdatePreview();
        }
    }

    [RelayCommand]
    private void Save()
    {
        var inputs = Inputs();
        if (inputs.Count == 0)
        {
            Error = "Pick at least one input sensor.";
            return;
        }

        if (SelectedOperation.Operation == CalcOperation.Difference && inputs.Count < 2)
        {
            Error = "A difference needs two or more inputs.";
            return;
        }

        if (!TryParse(FactorText, out var factor) || !TryParse(OffsetText, out var offset))
        {
            Error = "Factor and offset must be numbers.";
            return;
        }

        // A default name lists the inputs, so with one missing the old name is the better one.
        _sensor.Name = !string.IsNullOrWhiteSpace(Name) ? Name.Trim() : Missing.Count > 0 ? _sensor.Name : DefaultName();
        (_sensor.Kind, _sensor.Unit) = ResultOf(inputs[0]); // reads the old operation and kind: before those change
        _sensor.Operation = SelectedOperation.Operation;
        _sensor.Inputs = inputs;
        _sensor.Factor = factor;
        _sensor.Offset = offset;
        Result = _sensor;
        RequestClose?.Invoke();
    }

    [RelayCommand]
    private void Delete()
    {
        Deleted = true;
        RequestClose?.Invoke();
    }

    public void Dispose()
    {
        _store.ValuesApplied -= OnValues;
        _store.CatalogApplied -= OnCatalog;
        _store.PropertyChanged -= OnStoreChanged;

        // The picker listens to the store's (app-lifetime) sensor list; without this every dialog opened stays alive
        // and is re-filtered on each new catalog.
        if (Picker is CollectionView view)
        {
            view.DetachFromSourceCollection();
        }
    }

    private void OnValues(long timestamp) => UpdatePreview();

    private void UpdatePreview()
    {
        OnPropertyChanged(nameof(KindHint));
        OnPropertyChanged(nameof(OrderMatters));
        OnPropertyChanged(nameof(InputsLabel));
        var inputs = Inputs();
        if (inputs.Count == 0)
        {
            Preview = "Pick input sensors on the right.";
            return;
        }

        if (!TryParse(FactorText, out var factor))
        {
            factor = 1;
        }

        TryParse(OffsetText, out var offset);
        var value = CalculatedSensor.Evaluate(SelectedOperation.Operation, [.. inputs.Select(id => (double?)_store.SensorsById.GetValueOrDefault(id)?.Value)], factor, offset);
        Preview = $"Now: {UnitFormatter.Format(ResultOf(inputs[0]).Kind, value is { } v ? (float)v : null, _store.TemperatureUnit)}";
    }

    private string DefaultName() => SelectedOperation.Operation switch
    {
        CalcOperation.Sum => string.Join(" + ", Chosen.Take(3).Select(c => c.Name)),
        CalcOperation.Difference => string.Join(" − ", Chosen.Take(3).Select(c => c.Name)),
        CalcOperation.Average => $"Average of {Chosen.Count}",
        CalcOperation.Max => $"Highest of {Chosen.Count}",
        _ => $"Lowest of {Chosen.Count}",
    };

    private static bool TryParse(string text, out double value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return false;
        }

        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value);
    }

    private bool Matches(object obj)
    {
        if (obj is not SensorItem item || CalculatedSensor.IsCalculated(item.Id))
        {
            return false; // no calculated inputs: avoids loops
        }

        if (item.IsAdvanced || item.IsHidden)
        {
            return Chosen.Contains(item);
        }

        return string.IsNullOrWhiteSpace(SearchText)
            || SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
                item.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || item.GroupName.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
