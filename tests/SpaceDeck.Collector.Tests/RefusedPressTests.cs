using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>"Restart cooler USB" pressed by someone who may not: nothing of it leaves the pipe, whatever the press says.</summary>
public sealed class RefusedPressTests
{
    [Fact]
    public async Task APressOfARefusedClient_IsNotPassedOn_AtAll()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // the collector's pipe has a Windows access list
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var hub = new SensorHub(10, 1000);
        var presses = 0;
        hub.CoolerUsbRestartRequested += _ => Interlocked.Increment(ref presses); // every one, also one that says it may not
        var name = $"SpaceDeckRefusedTest-{Guid.NewGuid():N}";
        using var server = new PipeServer(hub, Options.Create(new CollectorOptions { PipeName = name }), NullLogger<PipeServer>.Instance, access: new Refusing());
        await server.StartAsync(CancellationToken.None);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(5000, timeout.Token);
            for (var i = 0; i < 3; i++)
            {
                await FrameCodec.WriteAsync(pipe, new RestartCoolerUsbRequest(i), timeout.Token);
            }

            // Requests are taken in order: once this one is answered, the presses have been dealt with.
            await FrameCodec.WriteAsync(pipe, new HistoryRequest(77, ["any"], 60), timeout.Token);
            while (await FrameCodec.ReadAsync(pipe, timeout.Token) is not HistoryResponse { RequestId: 77 })
            {
            }

            Assert.Equal(0, Volatile.Read(ref presses));
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    private sealed class Refusing : IPipeClientAccess
    {
        public ClientAccess Decide(NamedPipeServerStream pipe) => new("refused by the test", "test client");
    }
}
