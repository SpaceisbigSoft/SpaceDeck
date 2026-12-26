using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Export;
using SpaceDeck.Core.Remote;

namespace SpaceDeck.App.Remote;

/// <summary>
/// The network dashboard: a small web server (Kestrel) that shows the saved dashboards, live, in any browser on the
/// home network — a Steam Deck, a phone, another PC. Off by default; a device pairs once with the PIN shown in
/// Settings and then sends its token. Values are pushed every reading over Server-Sent Events. Optionally it also
/// serves read-only sensor data for other programs: /data.json (LibreHardwareMonitor's format) and /metrics
/// (Prometheus), on its own port too if set.
/// </summary>
/// <remarks>
/// Hardening: only private/link-local/loopback clients, Host must be an IP or this PC's name (DNS rebinding), small
/// request bodies, a cap on connections and live streams, PIN attempts limited per client and overall
/// (<see cref="PairingLimiter"/>: one client can't use up the overall limit, so it can't lock out the others; too many
/// failures from several clients lock pairing until "New PIN"; a new PIN resets the counts), pairing only accepts JSON (a web page can't send that
/// cross-site without a CORS preflight, which this server never answers), and the PIN changes after each successful
/// pairing. Responses forbid framing and sniffing, and the page's CSP only lets it talk to this server. Request
/// handlers never wait on the UI thread for authorization.
/// </remarks>
public sealed partial class RemoteServer : ObservableObject, IDisposable
{
    /// <summary>Kestrel connection cap: plenty for a few phones and tablets, bounded against floods.</summary>
    private const int MaxConnections = 100;

    /// <summary>Open event streams at once (every paired browser tab holds one).</summary>
    private const int MaxStreams = 32;

    /// <summary>Remote fan profile switches at most this often (each may show a UAC prompt on the PC).</summary>
    private static readonly TimeSpan MinSwitchInterval = TimeSpan.FromSeconds(2);

    /// <summary>The web client is one inline page; it only ever talks to this server.</summary>
    private const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src 'self'; " +
        "manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private readonly AppSettings _settings;
    private readonly SensorStore _store;
    private readonly FanProfileService _fans;
    private readonly DialogService _dialogs;
    private readonly StatusLineService _statusLine;
    private readonly Dispatcher _dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _clientsLock = new();

    /// <summary>The open streams. Each one's <c>Gone</c> ends it at once, also in the middle of a write to a slow browser.</summary>
    private readonly List<(RemoteDevice Device, Channel<string> Channel, CancellationTokenSource Gone)> _clients = [];

    private readonly PairingLimiter _pairing = new();
    private volatile IReadOnlyList<RemoteDevice> _devices = [];
    private volatile IReadOnlySet<string> _hostNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastSwitchUtc; // UI thread only
    private WebApplication? _app;

    /// <summary>Counts what <see cref="Reload"/> is for. Every frame carries it: a page that missed a reload sees it there. UI thread only.</summary>
    private long _revision;

    internal long Revision => _revision;

    private bool _reloadQueued; // UI thread only

    /// <summary>Counts the questions about the network's place: only the newest answer counts. UI thread only.</summary>
    private long _networkCheck;

    /// <summary>The extra port that serves only /data.json and /metrics while running; 0 = none.</summary>
    private volatile int _dataPort;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _status = "Off";

    [ObservableProperty]
    private int _clientCount;

    [ObservableProperty]
    private bool _pairingLocked;

    /// <summary>Running, and Windows calls every network this PC is on now public (a café, a hotel, or a home set so).</summary>
    [ObservableProperty]
    private bool _isOnPublicNetwork;

    public RemoteServer(AppSettings settings, SensorStore store, FanProfileService fans, DialogService dialogs, StatusLineService status)
    {
        _settings = settings;
        _statusLine = status;
        _store = store;
        _fans = fans;
        _dialogs = dialogs;
        _dispatcher = Dispatcher.CurrentDispatcher;
        store.ValuesApplied += OnValues;
        store.CatalogApplied += Reload;
        store.CustomizationApplied += _ => Reload(); // a new name, or a hidden sensor
        dialogs.DashboardsChanged += Reload;
        fans.ProfileSwitched += OnProfileSwitched;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SensorStore.IsStale) && store.IsStale)
            {
                OnValues(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); // blank on the phones too
            }
            else if (e.PropertyName == nameof(SensorStore.IsSettling) && !store.IsSettling)
            {
                Reload(); // what is still missing now says "Not found" instead of "Waiting"
            }
            else if (e.PropertyName == nameof(SensorStore.SwitchedOff))
            {
                Reload(); // or "Switched off"
            }
            else if (e.PropertyName == nameof(SensorStore.TemperatureUnit))
            {
                Reload(); // the charts' axis
            }
        };
        status.PropertyChanged += (_, e) =>
        {
            // With readings the next frame brings it along.
            if (e.PropertyName == nameof(StatusLineService.Line) && store.IsStale && Themes.SkinManager.NewLook)
            {
                OnValues(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
        };
        Themes.SkinManager.SkinChanged += Reload;
        RefreshDevices();
    }

    public RemoteSettings Settings => _settings.Remote;

    /// <summary>Raised when the paired devices change (Settings refreshes its list).</summary>
    public event Action? DevicesChanged;

    /// <summary>
    /// "http://192.168.1.20:8187" for every local IPv4 address (what to type on the Steam Deck / phone). First the one that
    /// most likely works: a home-network address on an adapter with a router, not one of a VPN or a virtual machine.
    /// </summary>
    public IReadOnlyList<string> Addresses
    {
        get
        {
            try
            {
                return
                [
                    .. NetworkInterface.GetAllNetworkInterfaces()
                        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                        .Select(n => (n.NetworkInterfaceType, Ip: n.GetIPProperties()))
                        .SelectMany(n => n.Ip.UnicastAddresses.Select(a => (a.Address, Rank: Rank(a.Address, HasRouter(n.Ip), n.NetworkInterfaceType))))
                        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)
                                    && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                        .OrderBy(a => a.Rank)
                        .Select(a => $"http://{a.Address}:{Port}"),
                ];
            }
            catch (NetworkInformationException)
            {
                return [];
            }
        }
    }

    private static bool HasRouter(IPInterfaceProperties ip) =>
        ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));

    /// <summary>Lower = more likely the address another device at home can open.</summary>
    internal static int Rank(IPAddress address, bool hasRouter, NetworkInterfaceType type) =>
        (IsLocalNetwork(address) ? 0 : 4) + (hasRouter ? 0 : 2) + (type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp ? 1 : 0);

    /// <summary>Starts or stops the server to match the settings (call after changing them). Calls are serialized.</summary>
    public async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
            if (!Settings.Enabled)
            {
                Status = "Off";
                return;
            }

            var port = Port;
            var dataPort = Settings.DataPort is >= 1024 and <= 65535 && Settings.DataPort != port ? Settings.DataPort : 0;
            WebApplication? app = null;
            try
            {
                var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
                {
                    ContentRootPath = AppContext.BaseDirectory,
                    EnvironmentName = Environments.Production, // never the developer exception page
                });
                builder.Logging.ClearProviders();
                builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
                builder.WebHost.ConfigureKestrel(o =>
                {
                    o.ListenAnyIP(port);
                    if (dataPort != 0)
                    {
                        o.ListenAnyIP(dataPort);
                    }

                    o.Limits.MaxRequestBodySize = 8 * 1024;
                    o.Limits.MaxConcurrentConnections = MaxConnections;
                });
                _hostNames = HostNames();
                app = builder.Build();
                app.Use(Guard);
                app.Use(DataPortOnly);
                Map(app);
                _dataPort = dataPort;
                await app.StartAsync();
                _app = app;
                IsRunning = true;
                PairingLocked = _pairing.IsLocked;
                Status = RunningStatus;
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
                _ = CheckNetworkAsync();
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or UnauthorizedAccessException)
            {
                Status = dataPort == 0
                    ? $"Couldn't start on port {port}: {ex.Message}"
                    : $"Couldn't start on ports {port} and {dataPort}: {ex.Message}";
                if (app is not null)
                {
                    await app.DisposeAsync();
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The port it listens on: the setting, kept to what a port may be.</summary>
    private int Port => Math.Clamp(Settings.Port, 1024, 65535);

    /// <summary>Turning the server off and on doesn't unlock pairing: only a new PIN does.</summary>
    internal string RunningStatus => _pairing.IsLocked
        ? "Pairing is locked after too many wrong PINs. Press \"New PIN\" to pair a device. Paired devices still work."
        : (_dataPort == 0 ? $"Running on port {Port}." : $"Running on port {Port}, and on port {_dataPort} for /data.json and /metrics.")
        + " Windows may ask to allow SpaceDeck through the firewall: allow it on private networks.";

    /// <summary>A new PIN (paired devices stay paired); also unlocks pairing after too many wrong PINs.</summary>
    public void NewPin()
    {
        Settings.Pin = RemoteSettings.NewPin();
        _settings.Save();
        ResetPairingLimits();
        OnPropertyChanged(nameof(Settings));
    }

    /// <summary>A new PIN makes earlier wrong guesses meaningless, so the counters start over. UI thread.</summary>
    private void ResetPairingLimits()
    {
        _pairing.Reset();
        PairingLocked = false;
        if (IsRunning)
        {
            Status = RunningStatus;
        }
    }

    /// <summary>Another Wi-Fi, a cable: the addresses are different, and perhaps the place. On a thread of its own.</summary>
    private void OnNetworkChanged(object? sender, EventArgs e) => _ = _dispatcher.BeginInvoke(() =>
    {
        OnPropertyChanged(nameof(Addresses));
        _ = CheckNetworkAsync();
    });

    private async Task CheckNetworkAsync()
    {
        var check = ++_networkCheck;
        var isPublic = await Task.Run(NetworkPlace.IsPublic); // Windows can take a moment to answer
        if (check == _networkCheck) // else a newer check, or the end of the server, has the say
        {
            IsOnPublicNetwork = isPublic && IsRunning;
        }
    }

    /// <summary>Asks, then unpairs the device.</summary>
    public void AskAndForget(RemoteDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!_dialogs.Confirm($"Remove \"{device.Name}\"? To connect again it needs the PIN."))
        {
            return;
        }

        if (!Forget(device))
        {
            _dialogs.ShowError($"\"{device.Name}\" can't connect any more, but that couldn't be saved. If it is in the list again after the next start of SpaceDeck, remove it once more.");
        }
    }

    /// <summary>Unpairs a device and ends its open connections, at once. False when that couldn't be saved.</summary>
    internal bool Forget(RemoteDevice device)
    {
        Settings.Devices.Remove(device);
        Settings.Programs.Remove(device);
        RefreshDevices();
        lock (_clientsLock)
        {
            foreach (var client in _clients.Where(c => ReferenceEquals(c.Device, device)))
            {
                _ = client.Gone.CancelAsync(); // not Cancel: the stream would end in here, and change the list
            }
        }

        var isSaved = _settings.TrySave();
        DevicesChanged?.Invoke();
        return isSaved;
    }

    /// <summary>App exit: stop the server off the UI thread (handlers never wait for it) with a short deadline.</summary>
    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        CloseClients();
        if (_app is not { } app)
        {
            return;
        }

        _app = null;
        try
        {
            Task.Run(async () =>
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await app.StopAsync(deadline.Token).ConfigureAwait(false);
                await app.DisposeAsync().ConfigureAwait(false);
            }).Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // Exiting anyway.
        }
    }

    private async Task StopCoreAsync()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        CloseClients();
        if (_app is { } app)
        {
            _app = null;
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await app.StopAsync(deadline.Token);
            }
            catch (OperationCanceledException)
            {
                // Forced.
            }
            finally
            {
                await app.DisposeAsync();
            }
        }

        IsRunning = false;
        _networkCheck++;
        IsOnPublicNetwork = false;
    }

    // ── Routes ──────────────────────────────────────────────────────────

    private void Map(WebApplication app)
    {
        app.MapGet("/", ctx => ServePage(ctx));
        app.MapGet("/index.html", ctx => ServePage(ctx));
        app.MapGet("/manifest.webmanifest", ctx => ServeFile(ctx, "manifest.webmanifest", "application/manifest+json"));
        app.MapGet("/icon.svg", ctx => ServeFile(ctx, "icon.svg", "image/svg+xml"));
        app.MapPost("/api/pair", ctx => PairAsync(ctx));
        app.MapGet("/api/state", ctx => Authorized(ctx, StateAsync));
        app.MapGet("/api/history", ctx => Authorized(ctx, HistoryAsync));
        app.MapGet("/api/stream", ctx => Authorized(ctx, StreamAsync, allowQueryToken: true));
        app.MapPost("/api/profile", ctx => Authorized(ctx, ProfileAsync));
        app.MapGet("/data.json", ctx => DataAuthorized(ctx, Settings.ServeLhmJson, LhmJsonAsync));
        app.MapGet("/metrics", ctx => DataAuthorized(ctx, Settings.ServePrometheus, MetricsAsync));
    }

    /// <summary>The extra data port (like LibreHardwareMonitor's 8085) serves the integration endpoints only.</summary>
    private Task DataPortOnly(HttpContext ctx, Func<Task> next)
    {
        if (_dataPort != 0 && ctx.Connection.LocalPort == _dataPort && !IsDataPath(ctx.Request.Path))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        return next();
    }

    internal static bool IsDataPath(PathString path) =>
        path.Equals("/data.json", StringComparison.OrdinalIgnoreCase) || path.Equals("/metrics", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Home-network clients only, and a Host that is an IP address or one of this PC's own names (blocks DNS
    /// rebinding). Every response also forbids framing (clickjacking the profile buttons) and content sniffing.
    /// </summary>
    private Task Guard(HttpContext ctx, Func<Task> next)
    {
        var headers = ctx.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Content-Security-Policy"] = ContentSecurityPolicy;

        if (ctx.Connection.RemoteIpAddress is not { } remote || !IsLocalNetwork(remote))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        if (!IsAllowedHost(ctx.Request.Host.Host, _hostNames))
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        }

        return next();
    }

    /// <summary>The Host header's name is an IP address or one of <paramref name="hostNames"/>.</summary>
    internal static bool IsAllowedHost(string host, IReadOnlySet<string> hostNames) =>
        IPAddress.TryParse(host.Trim('[', ']'), out _) || hostNames.Contains(host);

    /// <summary>
    /// "localhost", this PC's name, and the name with a home-network suffix ("mypc.local", "mypc.lan"). Not
    /// "mypc." + anything: "mypc.attacker.example" would let a web page rebind. The network's own DNS suffixes aren't
    /// added either: they come from DHCP, so a hostile DHCP server could pick one. IP addresses always work.
    /// </summary>
    internal static HashSet<string> HostNames()
    {
        var machine = Environment.MachineName;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost", machine };
        string[] suffixes = ["local", "lan", "home", "home.arpa", "localdomain", "internal"];
        foreach (var suffix in suffixes)
        {
            names.Add($"{machine}.{suffix}");
        }

        return names;
    }

    internal static bool IsLocalNetwork(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal;
    }

    /// <summary>The page, marked with this PC's look: it names places of the menu before a device is paired.</summary>
    private static async Task ServePage(HttpContext ctx)
    {
        await using var stream = typeof(RemoteServer).Assembly.GetManifestResourceStream("SpaceDeck.Web.index.html")!;
        using var reader = new StreamReader(stream);
        var page = await reader.ReadToEndAsync(ctx.RequestAborted);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        await ctx.Response.WriteAsync(PageFor(page, Themes.SkinManager.NewLook), ctx.RequestAborted);
    }

    internal static string PageFor(string page, bool newLook) =>
        newLook ? page.Replace("<html lang=\"en\">", "<html lang=\"en\" data-look=\"new\">", StringComparison.Ordinal) : page;

    private static async Task ServeFile(HttpContext ctx, string name, string contentType)
    {
        await using var stream = typeof(RemoteServer).Assembly.GetManifestResourceStream($"SpaceDeck.Web.{name}");
        if (stream is null)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        ctx.Response.ContentType = contentType;
        ctx.Response.Headers.CacheControl = "no-cache";
        await stream.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
    }

    /// <summary>What a key may be asked for: nothing said = a browser, "data" = a program.</summary>
    internal static bool IsKnownPurpose(string? purpose) =>
        purpose is null || purpose.Trim().Equals("data", StringComparison.OrdinalIgnoreCase);

    internal async Task PairAsync(HttpContext ctx)
    {
        // JSON only: a cross-site form or no-cors fetch can't send it, so other web pages can't burn PIN attempts.
        if (!ctx.Request.HasJsonContentType())
        {
            ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        // Count the attempt before reading anything, so parallel requests can't all slip past the limit.
        switch (_pairing.TryAttempt(PairingLimiter.PeerKey(ctx.Connection.RemoteIpAddress)))
        {
            case PairingVerdict.PeerWaiting:
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests; // the page says "wait a minute"
                return;
            case PairingVerdict.PeerRefused or PairingVerdict.Locked:
                ctx.Response.StatusCode = StatusCodes.Status423Locked; // until "New PIN" on the PC: waiting won't help
                return;
        }

        PairRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<PairRequest>(ctx.Request.Body, JsonOptions, ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            request = null;
        }

        // A misspelled "for" must not become a key for everything. Before the PIN is looked at, so the answer says nothing about it.
        if (!IsKnownPurpose(request?.For))
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var pin = Settings.Pin;
        if (request?.Pin is not { } given || pin.Length == 0
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given.Trim()), Encoding.UTF8.GetBytes(pin)))
        {
            if (_pairing.IsLocked)
            {
                _ = _dispatcher.BeginInvoke(() =>
                {
                    if (!_pairing.IsLocked)
                    {
                        return; // a new PIN came first
                    }

                    PairingLocked = true;
                    if (IsRunning)
                    {
                        Status = RunningStatus;
                    }
                });
            }

            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var token = RemoteTokens.New(); // only its hash is kept
        var trimmed = request.Name?.Trim() ?? "";
        var name = trimmed.Length == 0 ? $"Device at {ctx.Connection.RemoteIpAddress}" : trimmed[..Math.Min(40, trimmed.Length)];
        var paired = await _dispatcher.InvokeAsync(
            () =>
            {
                // Two requests with the same PIN at once: only the first pairs (the PIN changes here, on the UI thread).
                if (!string.Equals(Settings.Pin, pin, StringComparison.Ordinal))
                {
                    return false;
                }

                (request.For is null ? Settings.Devices : Settings.Programs).Add(new RemoteDevice
                {
                    Name = name,
                    TokenHash = RemoteTokens.Hash(token),
                    Paired = DateTimeOffset.Now,
                    LastSeen = DateTimeOffset.Now,
                    DataOnly = request.For is not null,
                });
                Settings.Pin = RemoteSettings.NewPin(); // one PIN, one device
                _settings.Save();
                ResetPairingLimits();
                RefreshDevices();
                OnPropertyChanged(nameof(Settings));
                DevicesChanged?.Invoke();
                return true;
            },
            DispatcherPriority.Normal,
            ctx.RequestAborted);
        if (!paired)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { token, dataOnly = request.For is not null }), ctx.RequestAborted);
    }

    /// <summary>
    /// Runs <paramref name="handler"/> only for a paired device: token in the Authorization header (or ?token= for
    /// the event stream, as the page of 0.2 and older sends it). Its hash is checked against the stored hashes
    /// (<see cref="RemoteTokens"/>) in a snapshot, without the UI thread.
    /// </summary>
    internal async Task Authorized(HttpContext ctx, Func<HttpContext, RemoteDevice, Task> handler, bool allowQueryToken = false)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..]
            : allowQueryToken ? ctx.Request.Query["token"].ToString()
            : "";
        if (DeviceFor(token) is not { } device)
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (device.DataOnly)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden; // a program's token: /data.json and /metrics only
            return;
        }

        MarkSeen(device);
        await handler(ctx, device);
    }

    /// <summary>
    /// The integration endpoints: not found while their setting is off. Otherwise any home-network client (Guard has
    /// checked that) when "without pairing" is on, else only with a paired device's token: as a bearer token, or as
    /// the password of HTTP Basic auth (Home Assistant's integration can only send a user name and password).
    /// </summary>
    private async Task DataAuthorized(HttpContext ctx, bool enabled, Func<HttpContext, Task> handler)
    {
        if (!enabled)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!Settings.DataWithoutPairing)
        {
            if (DeviceFor(EndpointAuth.TokenFrom(ctx.Request.Headers.Authorization.ToString())) is not { } device)
            {
                ctx.Response.Headers.WWWAuthenticate = "Basic realm=\"SpaceDeck\", charset=\"UTF-8\"";
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            MarkSeen(device);
        }

        await handler(ctx);
    }

    /// <summary>
    /// The paired device with this token, or null: its hash is compared in constant time against the stored hashes
    /// (<see cref="RemoteTokens"/>) in a snapshot.
    /// </summary>
    private RemoteDevice? DeviceFor(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var given = RemoteTokens.Hash(token);
        return _devices.FirstOrDefault(d => RemoteTokens.HashesEqual(given, d.TokenHash));
    }

    /// <summary>Updates "last seen" in Settings at most every 10 minutes (pollers ask every few seconds).</summary>
    internal void MarkSeen(RemoteDevice device)
    {
        if (device.LastSeen is not { } seen || DateTimeOffset.Now - seen > TimeSpan.FromMinutes(10))
        {
            _ = _dispatcher.BeginInvoke(() =>
            {
                // A page asks for several things at once, and the device may have been removed meanwhile.
                if (!Settings.Devices.Contains(device) || (device.LastSeen is { } last && DateTimeOffset.Now - last <= TimeSpan.FromMinutes(10)))
                {
                    return;
                }

                device.LastSeen = DateTimeOffset.Now;
                _settings.Save();
                DevicesChanged?.Invoke();
            });
        }
    }

    /// <summary>/data.json: LibreHardwareMonitor's web-server tree (<see cref="LhmJson"/>).</summary>
    private async Task LhmJsonAsync(HttpContext ctx)
    {
        var (snapshot, unit) = await _dispatcher.InvokeAsync(
            () => (RemoteSnapshot.Export(_store), _store.TemperatureUnit), DispatcherPriority.Normal, ctx.RequestAborted);
        var json = LhmJson.Build(Environment.MachineName, snapshot.Hardware, snapshot.Sensors, unit);
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync(json, ctx.RequestAborted);
    }

    /// <summary>/metrics: Prometheus' text format (<see cref="PrometheusText"/>).</summary>
    private async Task MetricsAsync(HttpContext ctx)
    {
        var (snapshot, up, lastUpdate) = await _dispatcher.InvokeAsync(
            () => (RemoteSnapshot.Export(_store), _store.LiveState == ConnectionState.Connected,
                _store.LastUpdate is { } last ? new DateTimeOffset(last) : (DateTimeOffset?)null),
            DispatcherPriority.Normal, ctx.RequestAborted);
        var text = PrometheusText.Build(snapshot.Hardware, snapshot.Sensors, up, lastUpdate);
        ctx.Response.ContentType = PrometheusText.ContentType;
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync(text, ctx.RequestAborted);
    }

    private async Task StateAsync(HttpContext ctx, RemoteDevice device)
    {
        var json = await _dispatcher.InvokeAsync(
            () =>
            {
                if (_fans.Install is null)
                {
                    _fans.Refresh();
                }

                return RemoteSnapshot.State(_store, _dialogs.AllDashboards(), _fans, Settings, _statusLine.Line, Themes.SkinManager.NewLook, _revision);
            },
            DispatcherPriority.Normal,
            ctx.RequestAborted);
        ctx.Response.ContentType = "application/json";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync(json, ctx.RequestAborted);
    }

    private async Task HistoryAsync(HttpContext ctx, RemoteDevice device)
    {
        var ids = ctx.Request.Query["ids"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
        var seconds = int.TryParse(ctx.Request.Query["seconds"], out var s) ? s : 300;
        var samples = await _dispatcher.InvokeAsync(() => RemoteSnapshot.Samples(_store, ids, seconds), DispatcherPriority.Normal, ctx.RequestAborted);
        var json = RemoteSnapshot.History(samples); // here, not on the UI thread
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(json, ctx.RequestAborted);
    }

    /// <summary>Server-Sent Events: a "values" frame per reading, "reload" when dashboards/skin/sensors change.</summary>
    internal async Task StreamAsync(HttpContext ctx, RemoteDevice device)
    {
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest });
        var stopping = ctx.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var gone = new CancellationTokenSource(); // not disposed: Forget may still cancel it
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, stopping, gone.Token);
        lock (_clientsLock)
        {
            // Removed since its token was checked: Forget has closed the streams it saw, and this one wasn't among them.
            if (!_devices.Any(d => ReferenceEquals(d, device)))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            if (_clients.Count >= MaxStreams)
            {
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            _clients.Add((device, channel, gone));
        }

        try
        {
            _ = _dispatcher.BeginInvoke(UpdateClientCount);
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.WriteAsync("retry: 3000\n\n", cancel.Token);
            await ctx.Response.Body.FlushAsync(cancel.Token);
            await foreach (var message in channel.Reader.ReadAllAsync(cancel.Token))
            {
                await ctx.Response.WriteAsync(message, cancel.Token);
                await ctx.Response.Body.FlushAsync(cancel.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Browser went away, the device was removed, or the server is stopping.
        }
        catch (IOException)
        {
            // Connection dropped.
        }
        finally
        {
            lock (_clientsLock)
            {
                _clients.RemoveAll(c => ReferenceEquals(c.Channel, channel));
            }

            _ = _dispatcher.BeginInvoke(UpdateClientCount);
        }
    }

    internal async Task ProfileAsync(HttpContext ctx, RemoteDevice device)
    {
        if (!Settings.AllowControl)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        ProfileRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<ProfileRequest>(ctx.Request.Body, JsonOptions, ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            request = null;
        }

        if (string.IsNullOrWhiteSpace(request?.Name))
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var name = request.Name.Trim();
        var isPaired = true;
        var result = await await _dispatcher.InvokeAsync<Task<Integrations.FanControl.SwitchResult?>>(
            async () =>
            {
                if (!Settings.Devices.Contains(device)) // removed since its token was checked
                {
                    isPaired = false;
                    return null;
                }

                // A paired device must not be able to flood the PC with FanControl starts / UAC prompts.
                var now = DateTime.UtcNow;
                if (now - _lastSwitchUtc < MinSwitchInterval)
                {
                    return null;
                }

                _lastSwitchUtc = now;
                return await _fans.SwitchAsync(name);
            },
            DispatcherPriority.Normal,
            ctx.RequestAborted);
        ctx.Response.StatusCode = !isPaired ? StatusCodes.Status401Unauthorized
            : result is null ? StatusCodes.Status429TooManyRequests
            : result.IsDone
                ? StatusCodes.Status204NoContent
                : StatusCodes.Status409Conflict;
    }

    // ── Push ────────────────────────────────────────────────────────────

    private void OnValues(long timestamp)
    {
        if (ClientCount > 0)
        {
            Broadcast($"event: values\ndata: {RemoteSnapshot.Values(_store, timestamp, _dialogs.AllDashboards(), _statusLine.Line, Themes.SkinManager.NewLook, _revision, _fans.LastProfile)}\n\n");
        }
    }

    /// <summary>Tells the pages to fetch everything again: the dashboards, names or settings they show are different now.</summary>
    public void Reload()
    {
        _revision++;
        if (_reloadQueued || ClientCount == 0)
        {
            return;
        }

        // Once for changes that come together (undo saves several dashboards), and after all of them.
        _reloadQueued = true;
        _ = _dispatcher.BeginInvoke(() =>
        {
            _reloadQueued = false;
            Broadcast("event: reload\ndata: {}\n\n");
        });
    }

    /// <summary>At once, also while no readings come; the frames carry it too, for a change nobody announced.</summary>
    private void OnProfileSwitched(string name)
    {
        if (ClientCount > 0)
        {
            Broadcast($"event: profile\ndata: {JsonSerializer.Serialize(new { name })}\n\n");
        }
    }

    private void Broadcast(string message)
    {
        lock (_clientsLock)
        {
            foreach (var client in _clients)
            {
                client.Channel.Writer.TryWrite(message);
            }
        }
    }

    private void CloseClients()
    {
        lock (_clientsLock)
        {
            foreach (var client in _clients)
            {
                _ = client.Gone.CancelAsync();
            }

            _clients.Clear();
        }

        ClientCount = 0;
    }

    private void UpdateClientCount()
    {
        lock (_clientsLock)
        {
            ClientCount = _clients.Count;
        }
    }

    /// <summary>The token snapshot request handlers check (replaced on the UI thread when devices change).</summary>
    private void RefreshDevices() => _devices = [.. Settings.AllPaired];

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <param name="For">"data" for a program: its token opens only /data.json and /metrics.</param>
    private sealed record PairRequest(string? Pin, string? Name, string? For = null);

    private sealed record ProfileRequest(string? Name);
}
