using System.Collections.Concurrent;
using System.IO.Pipes;
using Microsoft.Extensions.Logging;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>What a client can make one session write to the log.</summary>
public sealed class ClientSessionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(ClientSession.MaxClientFrameBytes + 1)]
    public async Task AFrameOfAnImpossibleLength_OnlyDisconnects(int length)
    {
        var warnings = await RunAsync(BitConverter.GetBytes(length), isLogged: true);
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailure_IsLoggedOnlyForASessionThatIs(bool isLogged)
    {
        var payload = FrameCodec.Serialize(new RestartSensorsRequest());
        var warnings = await RunAsync([.. BitConverter.GetBytes(payload.Length), .. payload], isLogged);
        Assert.Equal(isLogged ? 1 : 0, warnings.Count);
    }

    /// <summary>One session that is sent this; returns the warnings once it has ended.</summary>
    private static async Task<IReadOnlyCollection<string>> RunAsync(byte[] sent, bool isLogged)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var name = $"SpaceDeckSessionTest-{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(timeout.Token), client.ConnectAsync(timeout.Token));
        var logger = new Warnings();
        var session = new ClientSession(1, server, new SensorHub(10, 1000), logger, new ClientAccess(null, "test"), rules: new Failing(), isLogged: isLogged);
        var run = session.RunAsync(timeout.Token);
        await client.WriteAsync(sent, timeout.Token);
        await run;
        Assert.False(timeout.IsCancellationRequested); // it ended by itself
        return logger.Lines;
    }

    private sealed class Failing : IPipeClientAccess
    {
        public ClientAccess Decide(NamedPipeServerStream pipe) => throw new NotSupportedException();

        public ClientAccess Confirm(NamedPipeServerStream pipe, ClientAccess access) => throw new NotSupportedException();
    }

    private sealed class Warnings : ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Lines.Enqueue(formatter(state, exception));
            }
        }
    }
}
