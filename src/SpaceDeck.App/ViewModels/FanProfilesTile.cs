using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;

namespace SpaceDeck.App.ViewModels;

/// <summary>One profile button on a fan-profile tile.</summary>
public sealed partial class FanProfileChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isCurrent;

    public FanProfileChoice(string name, bool isCurrent)
    {
        Name = name;
        IsCurrent = isCurrent;
    }

    public string Name { get; }
}

/// <summary>Dashboard tile that switches FanControl configs, like the header picker.</summary>
public sealed partial class FanProfilesTile : ObservableObject, IDisposable
{
    private readonly FanProfileService _service;

    /// <summary>What <see cref="Status"/> last said about the list itself, to tell it from a switch that failed.</summary>
    private string? _listStatus;

    [ObservableProperty]
    private string? _status;

    public FanProfilesTile(FanProfileService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        if (service.Install is null)
        {
            service.Refresh();
        }

        Reload();
        service.ProfileSwitched += OnSwitched;
        service.Refreshed += OnRefreshed;
    }

    /// <summary>Takes over the service's list. Buttons whose profile is still there stay, with their keyboard focus.</summary>
    public void Reload()
    {
        TakeList();
        Status = _listStatus;
    }

    /// <summary>Someone had the service look again. Why a switch failed stays, unless there is something to say about the list.</summary>
    private void OnRefreshed()
    {
        var before = _listStatus;
        TakeList();
        if (_listStatus is not null || Status == before)
        {
            Status = _listStatus;
        }
    }

    private void TakeList()
    {
        FillChoices();
        if (_service.LastProfile is { } current)
        {
            MarkCurrent(current);
        }

        _listStatus = _service.Install is null ? "FanControl not found" : Choices.Count == 0 ? Themes.LookWords.Of("No saved FanControl configs") : null;
    }

    private void FillChoices()
    {
        if (!Choices.Select(c => c.Name).SequenceEqual(_service.Configs.Select(c => c.Name), StringComparer.Ordinal))
        {
            Choices.Clear();
            foreach (var config in _service.Configs)
            {
                Choices.Add(new FanProfileChoice(config.Name, isCurrent: false));
            }
        }
    }

    public ObservableCollection<FanProfileChoice> Choices { get; } = [];

    // Concurrent: the buttons stay on (and keep the keyboard focus) while FanControl is asked; the service keeps the order.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SwitchAsync(FanProfileChoice? choice)
    {
        if (choice is null)
        {
            return;
        }

        var result = await _service.SwitchAsync(choice.Name);
        Status = result.IsDone ? _listStatus : result.Message;
    }

    internal void OnSwitched(string name)
    {
        MarkCurrent(name);
        Status = _listStatus; // an earlier switch may have failed
    }

    private void MarkCurrent(string name)
    {
        if (!Choices.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            FillChoices(); // a profile saved in FanControl since the list was read
        }

        foreach (var choice in Choices)
        {
            choice.IsCurrent = string.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Dispose()
    {
        _service.ProfileSwitched -= OnSwitched;
        _service.Refreshed -= OnRefreshed;
    }
}
