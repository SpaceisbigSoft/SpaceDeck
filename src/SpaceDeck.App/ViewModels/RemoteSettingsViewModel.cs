using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;

namespace SpaceDeck.App.ViewModels;

/// <summary>One paired browser in Settings.</summary>
public sealed record RemoteDeviceRow(RemoteDevice Device, string Name, string Seen);

/// <summary>Settings → Network dashboard and Phone notifications (ntfy).</summary>
public sealed partial class RemoteSettingsViewModel : ObservableObject
{
    private readonly RemoteServer _server;
    private readonly NtfyService _ntfy;
    private readonly AppSettings _settings;

    [ObservableProperty]
    private string _portText = "";

    /// <summary>The extra data port as typed; empty = none.</summary>
    [ObservableProperty]
    private string _dataPortText = "";

    /// <summary>What came of applying the port, for the new look (null: nothing applied yet).</summary>
    [ObservableProperty]
    private string? _portStatus;

    [ObservableProperty]
    private string? _dataPortStatus;

    [ObservableProperty]
    private string? _ntfyStatus;

    public RemoteSettingsViewModel(RemoteServer server, NtfyService ntfy, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(server);
        _server = server;
        _ntfy = ntfy;
        _settings = settings;
        PortText = settings.Remote.Port.ToString(CultureInfo.InvariantCulture);
        DataPortText = DataPortString(settings.Remote.DataPort);
        server.DevicesChanged += RefreshDevices;
        server.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RemoteServer.Settings))
            {
                OnPropertyChanged(nameof(Pin));
            }
            else if (e.PropertyName == nameof(RemoteServer.Addresses))
            {
                OnAddressesChanged();
            }
        };
        ntfy.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NtfyService.IsEnabled))
            {
                OnPropertyChanged(nameof(NtfyEnabled)); // also switched on the Alerts page
            }
        };
        RefreshDevices();
    }

    public RemoteServer Server => _server;

    public bool Enabled
    {
        get => _settings.Remote.Enabled;
        set
        {
            if (_settings.Remote.Enabled != value)
            {
                _settings.Remote.Enabled = value;
                _settings.Save();
                OnPropertyChanged();
                _ = ApplyAsync();
            }
        }
    }

    public bool AllowControl
    {
        get => _settings.Remote.AllowControl;
        set
        {
            _settings.Remote.AllowControl = value;
            _settings.Save();
            OnPropertyChanged();
            _server.Reload(); // the phones show or hide the choice
        }
    }

    /// <summary>/data.json in LibreHardwareMonitor's format. Takes effect at once (the server checks it per request).</summary>
    public bool ServeLhmJson
    {
        get => _settings.Remote.ServeLhmJson;
        set
        {
            _settings.Remote.ServeLhmJson = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(DataAddressText));
            OnPropertyChanged(nameof(HasDataEndpoints));
        }
    }

    /// <summary>/metrics for Prometheus. Takes effect at once.</summary>
    public bool ServePrometheus
    {
        get => _settings.Remote.ServePrometheus;
        set
        {
            _settings.Remote.ServePrometheus = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(DataAddressText));
            OnPropertyChanged(nameof(HasDataEndpoints));
        }
    }

    /// <summary>The data endpoints answer without a paired token. Takes effect at once.</summary>
    public bool DataWithoutPairing
    {
        get => _settings.Remote.DataWithoutPairing;
        set
        {
            _settings.Remote.DataWithoutPairing = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool HasDataEndpoints => _settings.Remote.ServeLhmJson || _settings.Remote.ServePrometheus;

    /// <summary>"http://192.168.1.20:8085/data.json" lines for the endpoints that are on (the data port if set).</summary>
    public string DataAddressText
    {
        get
        {
            var remote = _settings.Remote;
            var address = _server.Addresses.FirstOrDefault();
            if (address is null)
            {
                return "No network connection found.";
            }

            if (remote.DataPort is >= 1024 and <= 65535 && remote.DataPort != remote.Port) // as the server decides
            {
                address = address[..address.LastIndexOf(':')] + ":" + remote.DataPort.ToString(CultureInfo.InvariantCulture);
            }

            var lines = new List<string>();
            if (remote.ServeLhmJson)
            {
                lines.Add(address + "/data.json");
            }

            if (remote.ServePrometheus)
            {
                lines.Add(address + "/metrics");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public string Pin => _settings.Remote.Pin;

    /// <summary>"http://192.168.1.20:8187" lines.</summary>
    public string AddressText => _server.Addresses.Count == 0 ? "No network connection found." : string.Join(Environment.NewLine, _server.Addresses);

    /// <summary>The first of them, for the QR code; null without a network. The PIN is never in the code.</summary>
    public string? MainAddress => _server.Addresses.FirstOrDefault();

    public ObservableCollection<RemoteDeviceRow> Devices { get; } = [];

    public bool HasNoDevices => Devices.Count == 0;

    [RelayCommand]
    private async Task ApplyPortAsync()
    {
        if (!int.TryParse(PortText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        {
            PortText = _settings.Remote.Port.ToString(CultureInfo.InvariantCulture);
            PortStatus = "Not saved: the port is a number from 1024 to 65535.";
            return;
        }

        if (port == _settings.Remote.DataPort)
        {
            PortText = _settings.Remote.Port.ToString(CultureInfo.InvariantCulture);
            PortStatus = "Not saved: this is already the extra port for other programs.";
            return;
        }

        _settings.Remote.Port = port;
        _settings.Save();
        PortStatus = "Saved.";
        OnAddressesChanged();
        await ApplyAsync();
    }

    /// <summary>Empty or 0 turns the extra port off; otherwise 1024–65535 and not the dashboard's own port.</summary>
    [RelayCommand]
    private async Task ApplyDataPortAsync()
    {
        var text = DataPortText.Trim();
        var port = 0;
        if (text.Length > 0
            && (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
                || (port != 0 && (port is < 1024 or > 65535 || port == _settings.Remote.Port))))
        {
            DataPortText = DataPortString(_settings.Remote.DataPort);
            DataPortStatus = "Not saved: the port is a number from 1024 to 65535, and not the one of the phone page.";
            return;
        }

        _settings.Remote.DataPort = port;
        _settings.Save();
        DataPortText = DataPortString(port);
        DataPortStatus = port == 0 ? "Saved. There is no extra port." : "Saved.";
        OnPropertyChanged(nameof(DataAddressText));
        if (Enabled)
        {
            await ApplyAsync();
        }
    }

    private static string DataPortString(int port) => port == 0 ? "" : port.ToString(CultureInfo.InvariantCulture);

    [RelayCommand]
    private void NewPin() => _server.NewPin();

    [RelayCommand]
    private void Forget(RemoteDeviceRow? row)
    {
        if (row is not null)
        {
            _server.AskAndForget(row.Device);
        }
    }

    [RelayCommand]
    private void OpenInBrowser()
    {
        if (_server.Addresses.FirstOrDefault() is { } address)
        {
            CollectorServiceStatus.OpenWebUrl(address);
        }
    }

    // ── ntfy ──────────────────────────────────────────────────────────

    public bool NtfyEnabled
    {
        get => _ntfy.IsEnabled;
        set => _ntfy.IsEnabled = value;
    }

    public string NtfyServer
    {
        get => _settings.Ntfy.Server;
        set
        {
            _settings.Ntfy.Server = string.IsNullOrWhiteSpace(value) ? NtfySettings.DefaultServer : value.Trim();
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(NtfyTokenSentInClear));
        }
    }

    public string NtfyTopic
    {
        get => _settings.Ntfy.Topic;
        set
        {
            _settings.Ntfy.Topic = string.IsNullOrWhiteSpace(value) ? NtfySettings.NewTopic() : value.Trim();
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public string? NtfyAccessToken
    {
        get => _settings.Ntfy.AccessToken;
        set
        {
            _settings.Ntfy.AccessToken = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(NtfyTokenSentInClear));
        }
    }

    /// <summary>True when an access token is set and the server is plain http:// (the token travels unencrypted).</summary>
    public bool NtfyTokenSentInClear =>
        _settings.Ntfy.AccessToken is not null
        && _settings.Ntfy.Server.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private async Task TestNtfyAsync()
    {
        NtfyStatus = "Sending…";
        NtfyStatus = await _ntfy.PublishAsync("SpaceDeck", "Test notification: phone alerts are working.", critical: false, force: true)
                     ?? "Sent. It should appear in the ntfy app within a few seconds.";
    }

    /// <summary>The server address is free text (and can come from a restored backup): only ever opened as a web address.</summary>
    [RelayCommand]
    private void OpenTopic() => NtfyStatus = CollectorServiceStatus.OpenWebUrl(_ntfy.TopicUrl) ? null : "The server must be an http:// or https:// address.";

    private async Task ApplyAsync()
    {
        try
        {
            await _server.ApplyAsync();
        }
        finally
        {
            OnAddressesChanged();
        }
    }

    private void OnAddressesChanged()
    {
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(MainAddress));
        OnPropertyChanged(nameof(DataAddressText));
    }

    private void RefreshDevices()
    {
        Devices.Clear();
        foreach (var d in _settings.Remote.AllPaired.OrderByDescending(d => d.LastSeen ?? d.Paired))
        {
            var seen = d.LastSeen is { } s ? $"last seen {Appearance.When(s.LocalDateTime, isKept: true)}" : $"paired {Appearance.When(d.Paired.LocalDateTime, isKept: true)}";
            Devices.Add(new RemoteDeviceRow(d, d.Name, d.DataOnly ? $"{seen}, sensor data only" : seen));
        }

        OnPropertyChanged(nameof(HasNoDevices));
    }
}
