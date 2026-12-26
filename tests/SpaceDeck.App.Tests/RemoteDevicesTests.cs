using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Remote;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Tests;

/// <summary>Paired devices, what each may open, and what the phone page is told. No port is opened here.</summary>
public sealed class RemoteDevicesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public RemoteDevicesTests() => AppSettings.UseDirectory(_folder);

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>A program's key ("for": "data") opens neither the dashboards nor the fan profiles; a browser's does.</summary>
    [Theory]
    [InlineData("""{"pin":"123456","name":"Home Assistant","for":"data"}""", true, StatusCodes.Status403Forbidden)]
    [InlineData("""{"pin":"123456","name":"Home Assistant","For":" DATA "}""", true, StatusCodes.Status403Forbidden)]
    [InlineData("""{"pin":"123456","name":"Phone"}""", false, StatusCodes.Status200OK)]
    public void APrograms_Key_OpensNoDashboard(string request, bool dataOnly, int status) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Remote.Pin = "123456";
        var pairing = Request();
        pairing.Request.ContentType = "application/json";
        pairing.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(request));
        Wait(pc.Server.PairAsync(pairing));

        Assert.Equal(StatusCodes.Status200OK, pairing.Response.StatusCode);
        Assert.Equal(dataOnly, Assert.Single(pc.Settings.Remote.AllPaired).DataOnly);
        Assert.Equal(dataOnly ? 0 : 1, pc.Settings.Remote.Devices.Count); // 0.2.3 opens everything to those
        Assert.NotEqual("123456", pc.Settings.Remote.Pin);

        pairing.Response.Body.Position = 0;
        using var answer = JsonDocument.Parse(pairing.Response.Body);
        var opened = false;
        var page = Request();
        page.Request.Headers.Authorization = "Bearer " + answer.RootElement.GetProperty("token").GetString();
        Wait(pc.Server.Authorized(page, (_, _) =>
        {
            opened = true;
            return Task.CompletedTask;
        }));
        Assert.Equal((!dataOnly, status), (opened, page.Response.StatusCode));
    });

    /// <summary>A typo gets no key at all, not one for everything; the PIN stays good for the next try.</summary>
    [Theory]
    [InlineData("metrics", "123456")]
    [InlineData("", "123456")]
    [InlineData("metrics", "000000")] // the same answer: it says nothing about the PIN
    public void AnUnknownPurpose_PairsNothing(string purpose, string pin) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Remote.Pin = "123456";
        var pairing = Request();
        pairing.Request.ContentType = "application/json";
        pairing.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { pin, name = "Prometheus", @for = purpose }));
        Wait(pc.Server.PairAsync(pairing));
        Assert.Equal(StatusCodes.Status400BadRequest, pairing.Response.StatusCode);
        Assert.Empty(pc.Settings.Remote.AllPaired);
        Assert.Equal("123456", pc.Settings.Remote.Pin);
    });

    /// <summary>Builds of 0.3.0 before its release had them among the devices.</summary>
    [Fact]
    public void AProgramAmongTheDevices_MovesToItsOwnList()
    {
        var (phone, program) = (RemoteTokens.Hash("a"), RemoteTokens.Hash("b"));
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "settings.json");
        File.WriteAllText(file, $$"""
            { "Remote": { "Devices": [ { "Name": "Phone", "TokenHash": "{{phone}}" }, { "Name": "Home Assistant", "TokenHash": "{{program}}", "DataOnly": true } ] } }
            """);
        var settings = AppSettings.Load();
        Assert.Equal("Phone", Assert.Single(settings.Remote.Devices).Name);
        Assert.Equal(("Home Assistant", true), (Assert.Single(settings.Remote.Programs).Name, settings.Remote.Programs[0].DataOnly));

        using var saved = JsonDocument.Parse(File.ReadAllText(file)); // at once, not with the next change
        Assert.Equal(1, saved.RootElement.GetProperty("Remote").GetProperty("Devices").GetArrayLength());
        Assert.Equal(1, saved.RootElement.GetProperty("Remote").GetProperty("Programs").GetArrayLength());
        Assert.DoesNotContain(program, BackupService.WithoutSecrets(File.ReadAllText(file)), StringComparison.Ordinal);
        Assert.Single(AppSettings.Load().Remote.Programs);
    }

    /// <summary>Its key is worthless at once, whether or not the settings could be saved; the user hears when not.</summary>
    [Fact]
    public void ARemovedDevice_IsOutAtOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(new RemoteDevice { Name = "Phone", TokenHash = RemoteTokens.Hash("key") });
        var file = Path.Combine(_folder, "settings.json");
        if (File.Exists(file))
        {
            File.Delete(file);
        }

        Directory.CreateDirectory(file); // a folder in the file's place: saving fails
        Assert.False(pc.Server.Forget(pc.Settings.Remote.Devices[0]));
        StorageNotices.Shared.Clear("save settings.json"); // the next test's notice bar is empty

        var page = Request();
        page.Request.Headers.Authorization = "Bearer key";
        Wait(pc.Server.Authorized(page, (_, _) => throw new InvalidOperationException("opened")));
        Assert.Equal(StatusCodes.Status401Unauthorized, page.Response.StatusCode);
    });

    /// <summary>Pages that show an older layout see it by the number in the next frame.</summary>
    [Fact]
    public void AChangedDashboard_RaisesTheRevision() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var before = pc.Server.Revision;
        pc.Dialogs.OnDashboardsChanged();
        Assert.True(pc.Server.Revision > before);
    });

    [Fact]
    public void ThePhonesPort_CantBeTheExtraPort() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Remote.DataPort = 8085;
        var model = new RemoteSettingsViewModel(pc.Server, new NtfyService(pc.Settings), pc.Settings) { PortText = "8085" };
        Wait(model.ApplyPortCommand.ExecuteAsync(null));
        Assert.Equal((RemoteSettings.DefaultPort, "8187"), (pc.Settings.Remote.Port, model.PortText));
        Assert.StartsWith("Not saved", model.PortStatus, StringComparison.Ordinal);
    });

    /// <summary>The lock outlives turning the server off and on, so what it says when it starts must too.</summary>
    [Fact]
    public void LockedPairing_IsSaidUntilANewPin() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Remote.Pin = "123456";
        Assert.StartsWith("Running", pc.Server.RunningStatus, StringComparison.Ordinal);
        for (var i = 0; i < PairingLimiter.MaxFailures; i++)
        {
            var guess = Request();
            guess.Connection.RemoteIpAddress = new System.Net.IPAddress([192, 168, 1, (byte)(10 + (i / PairingLimiter.FailuresBeforePause))]);
            guess.Request.ContentType = "application/json";
            guess.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("""{"pin":"000000"}"""));
            Wait(pc.Server.PairAsync(guess));
            Assert.Equal(StatusCodes.Status403Forbidden, guess.Response.StatusCode);
        }

        WpfApp.Settle();
        Assert.True(pc.Server.PairingLocked);
        Assert.Equal("Off", pc.Server.Status); // it isn't running here
        Assert.StartsWith("Pairing is locked", pc.Server.RunningStatus, StringComparison.Ordinal);

        pc.Server.NewPin();
        Assert.False(pc.Server.PairingLocked);
        Assert.StartsWith("Running", pc.Server.RunningStatus, StringComparison.Ordinal);
    });

    /// <summary>Also while a frame is stuck on its way to a browser that takes nothing.</summary>
    [Fact]
    public void ARemovedDevice_LosesItsStreamAtOnce() => WpfApp.Run(true, () =>
    {
        var device = new RemoteDevice { Name = "Phone" };
        using var pc = new Pc(device);
        var body = new StuckStream();
        var request = Request();
        request.Response.Body = body;
        request.RequestServices = new ServiceCollection().AddSingleton<IHostApplicationLifetime>(new Lifetime()).BuildServiceProvider();
        var stream = pc.Server.StreamAsync(request, device);
        for (var i = 0; i < 200 && !body.IsStuck; i++)
        {
            WpfApp.Settle();
            Thread.Sleep(10);
        }

        Assert.True(body.IsStuck);
        Assert.False(stream.IsCompleted);
        Assert.True(pc.Server.Forget(device));
        Wait(stream);
    });

    /// <summary>Requests that were under way when the device was removed.</summary>
    [Fact]
    public void ARemovedDevice_SwitchesNothing_AndIsNotSeenAgain() => WpfApp.Run(true, () =>
    {
        var device = new RemoteDevice { Name = "Phone" };
        using var pc = new Pc(device);
        pc.Settings.Remote.AllowControl = true;
        pc.Server.MarkSeen(device);
        pc.Server.Forget(device);
        var told = 0;
        pc.Server.DevicesChanged += () => told++;
        WpfApp.Settle();
        Assert.Equal((0, null), (told, device.LastSeen));

        var request = Request();
        request.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("""{"name":"Quiet"}"""));
        Wait(pc.Server.ProfileAsync(request, device));
        Assert.Equal(StatusCodes.Status401Unauthorized, request.Response.StatusCode);
    });

    /// <summary>A page asks for three things at once: one save.</summary>
    [Fact]
    public void ADeviceSeenThreeTimesAtOnce_IsSavedOnce() => WpfApp.Run(true, () =>
    {
        var device = new RemoteDevice { Name = "Phone" };
        using var pc = new Pc(device);
        var told = 0;
        pc.Server.DevicesChanged += () => told++;
        for (var i = 0; i < 3; i++)
        {
            pc.Server.MarkSeen(device);
        }

        WpfApp.Settle();
        Assert.Equal(1, told);
        Assert.NotNull(device.LastSeen);
    });

    [Fact]
    public void AnImpossiblePort_IsShownAsTheOneInUse() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Remote.Port = 80;
        Assert.StartsWith("Running on port 1024.", pc.Server.RunningStatus, StringComparison.Ordinal);
        Assert.All(pc.Server.Addresses, a => Assert.EndsWith(":1024", a, StringComparison.Ordinal));
    });

    /// <summary>Takes no byte until the write is canceled.</summary>
    private sealed class StuckStream : MemoryStream
    {
        private volatile bool _isStuck;

        public bool IsStuck => _isStuck;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _isStuck = true;
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => default;

        public CancellationToken ApplicationStopping => default;

        public CancellationToken ApplicationStopped => default;

        public void StopApplication()
        {
        }
    }

    private static DefaultHttpContext Request() => new() { Response = { Body = new MemoryStream() } };

    private static void Wait(Task task)
    {
        for (var i = 0; i < 200 && !task.IsCompleted; i++)
        {
            WpfApp.Settle();
            Thread.Sleep(10);
        }

        Assert.True(task.IsCompleted, "It took too long.");
        task.GetAwaiter().GetResult();
    }

    private sealed class Pc : IDisposable
    {
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc(params RemoteDevice[] devices)
        {
            Settings.Remote.Devices.AddRange(devices);
            var store = new SensorStore(_client, Settings, new SensorCustomizationService());
            var fans = new FanProfileService(Settings);
            Dialogs = new DialogService(store, Settings, fans);
            var status = (StatusLineService)RuntimeHelpers.GetUninitializedObject(typeof(StatusLineService)); // only listened to here
            Server = new RemoteServer(Settings, store, fans, Dialogs, status);
        }

        public AppSettings Settings { get; } = new();

        public DialogService Dialogs { get; }

        public RemoteServer Server { get; }

        public void Dispose()
        {
            Server.Dispose();
            _client.Dispose();
        }
    }
}
