using System.ComponentModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>The windows of the "Devices" tile; a test puts its own answers here.</summary>
internal sealed record DeviceDialogs(
    Func<DeviceCard, IReadOnlyList<SensorItem>, TileSpec, bool> ChooseReadings,
    Func<TileSpec, Action, bool> ChooseColours,
    Action<SensorItem, Brush> ShowReading,
    Func<string, string, string, string?> Prompt);

/// <summary>What the user changes on a "Devices" tile. Every change is one step for undo, and nothing else is saved.</summary>
public sealed partial class DashboardDocumentViewModel
{
    private DeviceDialogs? _deviceDialogs;

    internal DeviceDialogs DeviceDialogs
    {
        get => _deviceDialogs ??= new(_services.Dialogs.ChooseReadings, _services.Dialogs.ChooseReadingColours, _services.Dialogs.ShowReading, _services.Dialogs.Prompt);
        set => _deviceDialogs = value;
    }

    /// <summary>There is a "Devices" tile, so "Colors…" stands beside the dashboard's other buttons.</summary>
    public bool HasDevices => SkinManager.NewLook && DeviceTiles.Any();

    private IEnumerable<TileViewModel> DeviceTiles => Tiles.Where(t => t.Devices is not null);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsEmpty)) // after every change of the tiles
        {
            OnPropertyChanged(nameof(HasDevices));
        }
    }

    /// <summary>A reading as a large graph.</summary>
    internal void ShowReading(TileViewModel tile, DeviceCardReading reading) =>
        DeviceDialogs.ShowReading(tile.Devices!.SourceOf(reading), tile.Devices.Inks.Of(reading.Sensor.Kind));

    /// <summary>"Choose rows…" of one card.</summary>
    internal void ChooseReadings(TileViewModel tile, DeviceCardItem card)
    {
        var chosen = tile.Spec.Clone();
        var all = card.Card.AllSensorIds.Select(id => _services.Store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>().ToList();
        if (DeviceDialogs.ChooseReadings(card.Card, all, chosen) && Now(tile) is { } now
            && !(Same(chosen.HiddenRows, now.Spec.HiddenRows) && Same(chosen.Rows, now.Spec.Rows)))
        {
            Change(now, $"choose rows of {card.Title}", spec => (spec.HiddenRows, spec.Rows) = (OrNull(chosen.HiddenRows), OrNull(chosen.Rows)));
        }
    }

    /// <summary>"Colors…": one choice for all of the dashboard's devices. The cards show it while the window is open.</summary>
    [RelayCommand]
    private void ChooseReadingColours()
    {
        if (DeviceTiles.FirstOrDefault() is not { } first)
        {
            return;
        }

        void Show(TileSpec? colours)
        {
            foreach (var tile in DeviceTiles)
            {
                tile.Devices!.RefreshInks(colours);
            }
        }

        var chosen = first.Spec.Clone();
        var isDone = DeviceDialogs.ChooseColours(chosen, () => Show(chosen));
        if (isDone && DeviceTiles.Any(t => !SameColours(chosen.KindColours, t.Spec.KindColours) || chosen.OneColour != t.Spec.OneColour))
        {
            SaveNudges();
            foreach (var tile in DeviceTiles)
            {
                tile.Spec.KindColours = chosen.KindColours is { Count: > 0 } colours ? new(colours, StringComparer.Ordinal) : null;
                tile.Spec.OneColour = chosen.OneColour;
            }

            Save("change colors");
        }

        Show(null);
    }

    /// <summary>One place forward or back among the cards that are shown.</summary>
    internal void MoveCard(TileViewModel tile, string key, int by)
    {
        if (Now(tile)?.Devices is not { } devices)
        {
            return;
        }

        var shown = devices.Cards.Select(c => c.Key).ToList();
        var at = shown.IndexOf(key);
        if (at < 0 || at + by < 0 || at + by >= shown.Count)
        {
            return;
        }

        Change(tile, $"move {devices.Cards[at].Title}", spec => spec.RowOrder = CardOrder.Move(devices.AllKeys(), spec.RowOrder, key, shown[at + by]));
    }

    /// <summary>Asks for the card's heading.</summary>
    internal void RenameCard(TileViewModel tile, DeviceCardItem card)
    {
        if (DeviceDialogs.Prompt("Rename heading", "Heading", card.Title) is { } name && name.Trim() is { Length: > 0 } heading && heading != card.Title)
        {
            SetHeading(tile, card, heading);
        }
    }

    /// <summary>The device's own name again.</summary>
    internal void ResetCardName(TileViewModel tile, DeviceCardItem card) => SetHeading(tile, card, null);

    private void SetHeading(TileViewModel tile, DeviceCardItem card, string? heading) => Change(tile, $"rename {card.Title}", spec =>
    {
        var labels = new Dictionary<string, string>(spec.Labels ?? [], StringComparer.Ordinal);
        labels.Remove(card.Key);
        if (heading is not null)
        {
            labels[card.Key] = heading;
        }

        spec.Labels = labels.Count > 0 ? labels : null;
    });

    /// <summary>Switches off one reading of a card, as "Choose rows…" does.</summary>
    internal void HideReading(TileViewModel tile, DeviceCardItem card, DeviceCardReading reading) => Change(tile, $"hide {reading.Label}", spec =>
        DeviceCards.Choose(spec, card.Card, card.Card.Groups.SelectMany(g => g.SensorIds).Where(id => id != reading.Id)));

    internal void SetCardHidden(TileViewModel tile, DeviceCard card, bool hidden) => Change(tile, $"{(hidden ? "hide" : "show")} {card.Title}", spec =>
    {
        var rows = (spec.HiddenRows ?? []).Where(r => r != card.Key).ToList();
        if (hidden)
        {
            rows.Add(card.Key);
        }

        spec.HiddenRows = OrNull(rows);
    });

    internal void ShowAllCards(TileViewModel tile)
    {
        var hidden = (Now(tile)?.Devices?.HiddenCards ?? []).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        Change(tile, "show hidden devices", spec => spec.HiddenRows = OrNull(spec.HiddenRows?.Where(r => !hidden.Contains(r)).ToList()));
    }

    /// <summary>The tile stays as it is and only its cards follow, so what has the focus or was scrolled to stays too.</summary>
    private void Change(TileViewModel tile, string step, Action<TileSpec> change)
    {
        SaveNudges();
        if (Now(tile) is not { } now)
        {
            return;
        }

        change(now.Spec);
        now.Devices!.Refresh();
        Save(step);
    }

    /// <summary>The tile as it is after a window was open: a new sensor list makes all tiles again. Null = removed meanwhile.</summary>
    private TileViewModel? Now(TileViewModel tile) => DeviceTiles.FirstOrDefault(t => t.Id == tile.Id);

    private static List<string>? OrNull(List<string>? list) => list is { Count: > 0 } ? list : null;

    private static bool Same(List<string>? a, List<string>? b) => (a ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(b ?? []);

    private static bool SameColours(Dictionary<string, string>? a, Dictionary<string, string>? b) =>
        (a ?? []).OrderBy(c => c.Key, StringComparer.Ordinal).SequenceEqual((b ?? []).OrderBy(c => c.Key, StringComparer.Ordinal));
}
